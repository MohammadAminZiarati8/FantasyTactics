using System;
using System.IO;
using System.Linq;
using Game.Adapters;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("BackendContract")]
    public sealed class DeploymentTests : SessionFixture
    {
        private const string Account = LocalGameBackend.TestAccountId;

        [Test]
        public void TeamOrderLeaderAndCellsAreIndependentAndHaveNoBattleCost()
        {
            var original = Content.PrepareDeployment("m1");
            var swapped = original.Swap("aldric", "lyra");
            var reordered = swapped.Reorder("thorgar", "aldric", "lyra");
            var changed = reordered.WithLeader("aldric");
            Assert.That(original.TeamOrder[0].Position, Is.EqualTo(D7));
            Assert.That(swapped.TeamOrder.Select(h => h.Position.ToString()), Is.EqualTo(new[] { "C7", "D7", "E7" }));
            Assert.That(swapped.TeamOrder.Select(h => h.Id), Is.EqualTo(original.TeamOrder.Select(h => h.Id)));
            Assert.That(swapped.LeaderId, Is.EqualTo("lyra"));
            Assert.That(reordered.LeaderId, Is.EqualTo("lyra"));
            Assert.That(changed.LeaderId, Is.EqualTo("aldric"));
            Assert.That(changed.TeamOrder, Is.EqualTo(reordered.TeamOrder));
            foreach (var hero in changed.TeamOrder)
            {
                var before = original.TeamOrder.Single(h => h.Id == hero.Id);
                Assert.That(hero.Deck, Is.EqualTo(before.Deck));
                Assert.That(hero.DefinitionId, Is.EqualTo(before.DefinitionId));
                Assert.That(hero.Facing, Is.EqualTo(before.Facing));
                Assert.That(hero.Position, Is.EqualTo(swapped.TeamOrder.Single(h => h.Id == hero.Id).Position));
            }
            Assert.Throws<ArgumentException>(() => original.Swap("missing", "lyra"));
            Assert.Throws<ArgumentException>(() => original.Reorder("aldric", "aldric", "thorgar"));
            Assert.Throws<ArgumentException>(() => original.WithLeader(Enemy));

            var backend = new LocalGameBackend(Content, seed: () => 42);
            Rules.BattleState Open(DeploymentPlan plan, string id)
            {
                var result = BattleSession.Start(Store, backend, plan.Request(id, id));
                Store.Read(result.Confirmation.BattleId, out var saved);
                var state = saved.State;
                Assert.That(state.ActionsRemaining, Is.EqualTo(2));
                Assert.That(state.Now, Is.EqualTo(Rules.BattleTime.Zero));
                Assert.That(state.TurnCost, Is.EqualTo(Rules.BattleTime.Zero));
                Assert.That(state.Performance.PlayerCardPlays, Is.Zero);
                Assert.That(state.Random.Serialize(), Is.EqualTo(Dealt));
                Conserved(state);
                return state;
            }
            var positioned = Open(swapped, "swap");
            Assert.That(positioned.Active.Id, Is.EqualTo("aldric"));
            Assert.That(positioned.Active.Position, Is.EqualTo(new Rules.Cell(2, 6)));
            var left = Open(reordered, "order");
            var right = Open(changed, "leader");
            Assert.That(left.Order.Select(t => t.CombatantId), Is.EqualTo(new[]
                { "thorgar", Enemy, "aldric", "m1_enemy_2", "lyra", "m1_enemy_3" }));
            Assert.That(left.Opening.Candidate.Id, Is.EqualTo("storm_bolt"));
            Assert.That(right.LeaderId, Is.EqualTo("aldric"));
            Assert.That(Describe(right).Replace(right.Id, left.Id).Replace("leader=aldric", "leader=lyra"),
                Is.EqualTo(Describe(left)));
        }

        [Test]
        public void FixedMissionBindsCellsByHeroAndAllowsInspectionAndTurnReordering()
        {
            var content = ReadContent(changeCampaign: s => s.Replace("\"id\": \"m1\"", "\"id\": \"m1\", \"fixedDeployment\": true"));
            var plan = content.PrepareDeployment("m1");
            Assert.That(plan.FixedDeployment, Is.True);
            Assert.Throws<InvalidOperationException>(() => plan.Swap("aldric", "lyra"));
            var backend = new LocalGameBackend(content);
            var forged = Content.PrepareDeployment("m1").Swap("lyra", "aldric").Request(Account, "forged");
            Assert.That(backend.ConfirmStart(forged).Status, Is.EqualTo(StartStatus.InvalidRequest));
            Assert.That(plan.Inspection.Enemies.Count, Is.EqualTo(3));
            var request = plan.Reorder("lyra", "thorgar", "aldric").WithLeader("thorgar").Request(Account, "valid");
            var opened = BattleSession.Start(Store, backend, request);
            Assert.That(opened.Session.Current.Field.CellAt(D7).Occupant.Id, Is.EqualTo("aldric"));
            Assert.That(opened.Session.Current.Opening.CandidateId, Is.EqualTo("ranger_shot"));
            Assert.Throws<InvalidDataException>(() => ReadContent(changeCampaign: s =>
                s.Replace("\"id\": \"m1\"", "\"id\": \"m1\", \"fixedDeployment\": 1")));
        }

        [Test]
        public void InspectionExposesInitialEnemiesTerrainAndOnlyOptedInWaveData()
        {
            var plan = Content.PrepareDeployment("m1").Swap("thorgar", "lyra");
            var info = plan.Inspection;
            Assert.That((info.Columns, info.Rows), Is.EqualTo((8, 8)));
            Assert.That(info.Terrain.Single(t => t.Id == "oak").Position.ToString(), Is.EqualTo("B4"));
            Assert.That(info.Starts.Select(p => p.ToString()), Is.EqualTo(new[] { "D7", "C7", "E7" }));
            Assert.That(info.Enemies.Select(e => $"{e.DefinitionId}@{e.Position}:{e.Hp}/{e.Shield}"),
                Is.EqualTo(new[] { "blade@D4:64/0", "blade@B2:64/0", "bow@G2:52/0" }));
            Assert.That(info.Enemies[2].Abilities, Does.Contain("heavy_arrow"));
            Assert.That(info.Enemies[2].Abilities, Has.No.Member("bow_step"));
            Assert.That(plan.TeamOrder[1].Position.ToString(), Is.EqualTo("E7"));
            var survival = Content.PrepareDeployment("s1").Inspection;
            Assert.That(survival.Enemies.Count, Is.EqualTo(2));
            Assert.That(survival.Waves, Is.Empty);
            var revealed = ReadContent(changeCampaign: s => s.Replace("\"time\": 30", "\"time\": 30, \"reveal\": [\"time\"]"));
            var wave = revealed.PrepareDeployment("s1").Inspection.Waves.Single();
            Assert.That(wave.Time, Is.EqualTo(30));
            Assert.That(wave.Count, Is.Null);
            Assert.That(wave.Units, Is.Empty);
            Assert.That(wave.Cells, Is.Empty);
        }

        [Test]
        public void AHeroAndEnemyCannotShareAnInstanceIdEvenOnValidCells()
        {
            var content = ReadContent(changeCampaign: s => s.Replace("m2_enemy_2", "lyra"));
            var backend = new LocalGameBackend(content, seed: () => throw new InvalidOperationException());
            var request = content.PrepareDeployment("m2").Request(Account, "collision");
            Assert.That(backend.ConfirmStart(request).Status, Is.EqualTo(StartStatus.InvalidRequest));
            Assert.That(backend.Registered(request.RequestId), Is.Null);
        }

        [TestCase(-1, 0)]
        [TestCase(8, 6)]
        [TestCase(2, 6)] // Duplicate.
        [TestCase(1, 3)] // Oak.
        [TestCase(3, 5)] // Walkable but outside the zone.
        [TestCase(3, 3)] // Occupied by an enemy.
        public void ServerRejectsInvalidStartingCells(int x, int y)
        {
            var heroes = Input.TeamOrder.ToArray();
            heroes[0] = new SavedHero("aldric", "aldric", new CellPosition(x, y), Facing.North, heroes[0].Deck);
            RejectBeforeRegistration(new BattleStartRequest(Account, "attempt", "m1", "lyra", heroes));
        }

        [TestCase("missing hero")]
        [TestCase("duplicate")]
        [TestCase("leader")]
        [TestCase("definition")]
        [TestCase("facing")]
        [TestCase("missing copy")]
        [TestCase("shared copy")]
        [TestCase("wrong owner")]
        [TestCase("short deck")]
        [TestCase("unknown mission")]
        [TestCase("unsupported objective")]
        public void ServerRejectsBadTeamsAndUnsupportedMissions(string error)
        {
            var heroes = Input.TeamOrder.ToArray();
            var deck = heroes[0].Deck.ToArray();
            string mission = "m1", leader = "lyra", definition = "aldric";
            var facing = Facing.North;
            switch (error)
            {
                case "missing hero": heroes = heroes.Take(2).ToArray(); break;
                case "duplicate": heroes[2] = heroes[1]; break;
                case "leader": leader = Enemy; break;
                case "definition": definition = "thorgar"; break;
                case "facing": facing = Facing.South; break;
                case "missing copy": deck[0] = "unknown"; break;
                case "shared copy": deck[0] = "l01"; break;
                case "wrong owner": deck = heroes[2].Deck.ToArray(); break;
                case "short deck": deck = deck.Skip(1).ToArray(); break;
                case "unknown mission": mission = "bad"; break;
                case "unsupported objective": mission = "s1"; break;
            }
            heroes[0] = new SavedHero("aldric", definition, D7, facing, deck);
            RejectBeforeRegistration(new BattleStartRequest(Account, "attempt", mission, leader, heroes));
        }

        private void RejectBeforeRegistration(BattleStartRequest invalid)
        {
            int draws = 0;
            var backend = new LocalGameBackend(Content, seed: () => (ulong)++draws);
            var result = BattleSession.Start(Store, backend, invalid);
            Assert.That(result.Status, Is.EqualTo(StartStatus.InvalidRequest));
            Assert.That(result.Session, Is.Null);
            Assert.That(result.Confirmation, Is.Null);
            Assert.That(draws, Is.Zero);
            Assert.That(Store.Creates, Is.Zero);
            var valid = Content.PrepareDeployment("m1").Request(Account, invalid.RequestId);
            Assert.That(backend.ConfirmStart(valid).Confirmation.FirstConfirmedM1Start, Is.True);
        }
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Campaign"), Category("Board")]
    public sealed class CampaignTests
    {
        private static JObject Campaign()
        {
#if UNITY_EDITOR
            string path = Path.Combine(UnityEngine.Application.dataPath, "..", "..", "Content", "Campaign-Fields.json");
#else
            string path = Path.Combine(System.AppContext.BaseDirectory, "Campaign-Fields.json");
#endif
            return JObject.Parse(File.ReadAllText(path));
        }

        private static Battlefield Board(JObject data, JToken map)
        {
            var blocked = new List<Cell>();
            var opaque = new List<Cell>();
            foreach (var group in ((JObject)map["tiles"]).Properties())
            {
                var tile = data["tiles"][group.Name];
                var positions = group.Value.Values<string>().Select(At);
                if (!(bool)tile["walkable"]) blocked.AddRange(positions);
                if (!(bool)tile["transparent"]) opaque.AddRange(positions);
            }
            return new Battlefield((int)map["columns"], (int)map["rows"], blocked, opaque);
        }

        private static JToken TutorialMap(JObject data) =>
            data["fields"].Single(m => (string)m["id"] == "m1");

        private static BattleSetup TutorialBattle(JObject data)
        {
            // The field supplies enemy IDs and all positions. Hero IDs, facing and HP are test data.
            var map = TutorialMap(data);
            var heroIds = new[] { "aldric", "lyra", "thorgar" };
            var heroes = map["starts"].Values<string>().Select((label, i) =>
                new Combatant(heroIds[i], Team.Player, At(label), Facing.North, Vitals.Full(10)));
            var enemies = map["initial"].Select(e =>
                new Combatant((string)e["id"], Team.Enemy, At((string)e["cell"]), Facing.South, Vitals.Full(5)));
            return new BattleSetup(Board(data, map), heroes.Concat(enemies).ToArray());
        }

        [Category("Combat")]
        [Test]
        public void TutorialBattlePreservesRosterOrderAndTeamPerspective()
        {
            var data = Campaign();
            var battle = TutorialBattle(data);
            Assert.That(battle.Field.Columns, Is.EqualTo(8));
            Assert.That(battle.Field.Rows, Is.EqualTo(8));
            Assert.That(TutorialMap(data)["initial"].Select(e => (string)e["role"]),
                Is.EqualTo(new[] { "blade", "blade", "bow" }));
            Assert.That(battle.Combatants.Select(c => c.Id), Is.EqualTo(new[]
                { "aldric", "lyra", "thorgar", "m1_enemy_1", "m1_enemy_2", "m1_enemy_3" }));
            Assert.That(battle.Combatants.Select(c => c.Position), Is.EqualTo(new[]
                { At("D7"), At("C7"), At("E7"), At("D4"), At("B2"), At("G2") }));

            for (int i = 0; i < battle.Combatants.Count; i++)
            {
                var unit = battle.Combatants[i];
                TestContext.WriteLine($"{unit.Id} {unit.Team} {unit.Position}");
                var team = i < 3 ? Team.Player : Team.Enemy;
                var opponent = i < 3 ? Team.Enemy : Team.Player;
                Assert.That(unit.Team, Is.EqualTo(team));
                Assert.That(battle.OccupantAt(unit.Position, team), Is.EqualTo(Occupant.Ally));
                Assert.That(battle.OccupantAt(unit.Position, opponent), Is.EqualTo(Occupant.Enemy));
            }
            Assert.That(battle.OccupantAt(At("D6"), Team.Player), Is.EqualTo(Occupant.Empty));
            Assert.That(battle.OccupantAt(At("D6"), Team.Enemy), Is.EqualTo(Occupant.Empty));
        }

        [TestCase("oak", "B4", false)]
        [TestCase("tree", "G5", false)]
        [TestCase("log", "B6", true)]
        [TestCase("log", "F3", true)]
        public void TutorialObstaclesBlockMovementButOnlyTreesBlockSight(string tile, string label, bool transparent)
        {
            var data = Campaign();
            var map = TutorialMap(data);
            var board = Board(data, map);
            var cell = At(label);
            Assert.That(map["tiles"][tile].Values<string>(), Does.Contain(label));
            Assert.That(board.Walkable(cell), Is.False);
            Assert.That(board.HasLineOfSight(new Cell(cell.X - 1, cell.Y), new Cell(cell.X + 1, cell.Y)),
                Is.EqualTo(transparent));
        }

        [Category("Movement"), Category("Combat")]
        [Test]
        public void TutorialMoveAndMeleeUseTheCampaignLayout()
        {
            var battle = TutorialBattle(Campaign());
            var board = battle.Field;
            var moves = battle.MovementFor("aldric", 3);

            Assert.That(moves.PathTo(At("D5")), Is.EqualTo(new[] { At("D6"), At("D5") }));
            foreach (string target in new[] { "D7", "C7", "E7", "D4", "B6", "B4", "G5" })
                Assert.That(moves.CanStop(At(target)), Is.False, target);
            Assert.That(board.InMeleeReach(At("D7"), At("D4")), Is.False);
            Assert.That(board.InMeleeReach(At("D5"), At("D4")), Is.True);
            Assert.That(board.HasLineOfSight(At("A4"), At("D4")), Is.False);
            Assert.That(board.HasLineOfSight(At("A6"), At("D6")), Is.True);
        }

        internal static BattleSetup TutorialDeployment(BattleCatalog catalog, StarterTeam team) =>
            CatalogBattle(Campaign(), catalog, team);

        private static BattleSetup CatalogBattle(JObject data, BattleCatalog catalog, StarterTeam team)
        {
            var map = TutorialMap(data);
            Combatant Spawn(string id, string type, string cell)
            {
                var unit = catalog.Units[type];
                return new Combatant(id, unit.Team, At(cell), unit.Facing, unit.Vitals, unit.Id);
            }

            var heroes = team.Decks.Select((d, i) => Spawn(d.HeroId, d.HeroId, (string)map["starts"][i]));
            var enemies = map["initial"].Select(e => Spawn((string)e["id"], (string)e["unit"], (string)e["cell"]));
            return new BattleSetup(Board(data, map), heroes.Concat(enemies).ToArray());
        }

        [TestCase("A4", "D4", TargetRejection.BlockedSight)]
        [TestCase("A6", "D6", TargetRejection.None)]
        [Category("Targeting"), Category("Cards"), Category("Combat")]
        public void M1SightForSlingUsesRealTerrainInBothDirections(string from, string to, TargetRejection expected)
        {
            var data = Campaign();
            var field = Board(data, TutorialMap(data));
            var (catalog, _) = CatalogFixture.Read(CatalogFixture.Json());
            foreach (var (a, b) in new[] { (from, to), (to, from) })
            {
                var setup = new BattleSetup(field, new[]
                {
                    new Combatant("aldric", Team.Player, At(a), Facing.North, Vitals.Full(100)),
                    new Combatant("enemy", Team.Enemy, At(b), Facing.South, Vitals.Full(100), "blade")
                });
                var result = new TargetingQuery(setup, catalog).Evaluate("aldric", "sling", 1, "enemy");
                TestContext.WriteLine($"m1 {a} -> {b}: {result.Rejection}");
                Assert.That(result.Rejection, Is.EqualTo(expected));
            }
        }

        [Test, Category("Targeting"), Category("Cards"), Category("Combat")]
        public void M1CardAccessUsesTheDeployedInstanceAndItsDefinition()
        {
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var query = new TargetingQuery(CatalogBattle(Campaign(), catalog, team), catalog);
            Assert.That(query.Evaluate("lyra", "quick_shot", 1, "m1_enemy_1").IsValid, Is.True);
            Assert.That(query.Evaluate("aldric", "quick_shot", 1, "m1_enemy_1").Rejection,
                Is.EqualTo(TargetRejection.CardNotAllowed));
            Assert.That(query.Evaluate("lyra", "oak_strike", 1, "m1_enemy_1").Rejection,
                Is.EqualTo(TargetRejection.CardNotAllowed));
            Assert.That(query.Evaluate("m1_enemy_1", "bandit_arrow", 1, "aldric").Rejection,
                Is.EqualTo(TargetRejection.CardNotAllowed));
            Assert.That(query.Evaluate("m1_enemy_1", "blade_step", 1, "aldric").Rejection,
                Is.EqualTo(TargetRejection.UnsupportedEffect));
            Assert.That(query.Evaluate("m1_enemy_1", "bandit_cut", 1, "m1_enemy_2").Rejection,
                Is.EqualTo(TargetRejection.WrongTeam));
            Assert.That(query.Evaluate("m1_enemy_2", "bandit_guard", 1, "m1_enemy_2").IsValid, Is.True);
        }

        [Test, Category("Turns"), Category("Cards"), Category("Combat")]
        public void M1InterleavesStarterDecksAndMissionSpawnsAtZero()
        {
            var data = Campaign();
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var battle = CatalogBattle(data, catalog, team);
            var heroes = team.Decks.Select(d => new TurnParticipant(d.HeroId, catalog.Units[d.HeroId].Speed));
            var spawns = TutorialMap(data)["initial"];
            var enemies = spawns.Select(e =>
                new TurnParticipant((string)e["id"], catalog.Units[(string)e["unit"]].Speed));
            var turns = new TurnQueue(battle, heroes.ToArray(), enemies.ToArray());
            var initial = turns.Order;
            var ids = new[] { "aldric", "m1_enemy_1", "lyra", "m1_enemy_2", "thorgar", "m1_enemy_3" };
            var cells = new[] { "D7", "D4", "C7", "B2", "E7", "G2" };
            Assert.That(initial.Select(t => t.CombatantId), Is.EqualTo(ids));
            for (int i = 0; i < initial.Count; i++)
            {
                var turn = initial[i];
                var unit = battle.Combatants.Single(c => c.Id == turn.CombatantId);
                Assert.That(unit.Position, Is.EqualTo(At(cells[i])));
                Assert.That(turn.ReadyAt, Is.EqualTo(BattleTime.Zero));
                Assert.That(turn.Remaining, Is.EqualTo(BattleTime.Zero));
                Assert.That(turn.RegistrationOrder, Is.EqualTo(i + 1));
                TestContext.WriteLine($"{unit.Id} {cells[i]} readyAt={turn.ReadyAt} registration={turn.RegistrationOrder}");
                Assert.That(turns.TryStartNext(), Is.True);
                Assert.That(turns.ActiveId, Is.EqualTo(unit.Id));
                Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
                string cardId = unit.Team == Team.Player ? team.SharedUniversalId :
                    catalog.Units[(string)spawns[i / 2]["unit"]].BasicMoveId;
                turns.RecordAction(catalog.Cards[cardId].AtLevel(1));
                turns.EndTurn();
            }
        }

        [Test, Category("Cards"), Category("Movement"), Category("Combat")]
        public void TutorialStartsHaveTwoDistinctCopiesForMovementAndMelee()
        {
            var data = Campaign();
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var battle = CatalogBattle(data, catalog, team);
            var deck = team.Decks[0];
            var move = deck.Cards.Single(c => c.BaseId == team.SharedUniversalId);
            var hit = deck.Cards.First(c => catalog.Cards[c.BaseId].Effect == CardEffect.Melee);
            Assert.That(hit.CopyId, Is.Not.EqualTo(move.CopyId));
            var use = catalog.Cards[move.BaseId].NormalMoveFor(catalog.Units[deck.HeroId], move.Level);
            var path = battle.MovementFor(deck.HeroId, use.MovementRange).PathTo(At("D5"));
            Assert.That(path, Is.EqualTo(new[] { At("D6"), At("D5") }));
            Assert.That(battle.Field.InMeleeReach(path.Last(), At("D4")), Is.True);
            Assert.That(battle.OccupantAt(At("D4"), Team.Player), Is.EqualTo(Occupant.Enemy));
        }

        [Category("Movement"), Category("Combat")]
        [Test]
        public void ChangingEnemyStartInDataChangesLegalDestinations()
        {
            var data = Campaign();
            var original = TutorialBattle(data);
            TutorialMap(data)["initial"][0]["cell"] = "C6";
            var changed = TutorialBattle(data);

            var before = original.MovementFor("aldric", 3);
            var after = changed.MovementFor("aldric", 3);
            Assert.That(before.CanStop(At("C6")), Is.True);
            Assert.That(before.CanStop(At("D4")), Is.False);
            Assert.That(changed.OccupantAt(At("C6"), Team.Player), Is.EqualTo(Occupant.Enemy));
            Assert.That(changed.OccupantAt(At("D4"), Team.Player), Is.EqualTo(Occupant.Empty));
            Assert.That(after.CanStop(At("C6")), Is.False);
            Assert.That(after.PathTo(At("D4")), Is.EqualTo(new[] { At("D6"), At("D5"), At("D4") }));
        }

        [Test, Category("Movement")]
        public void TutorialTwoStepPreviewCanCrossLyraAndChangesSightWithoutMoving()
        {
            var battle = TutorialBattle(Campaign());
            var moves = battle.MovementFor("aldric", 2);
            Assert.That(moves.PathTo(At("D5")), Is.EqualTo(new[] { At("D6"), At("D5") }));
            Assert.That(moves.PathTo(At("B7")), Is.EqualTo(new[] { At("C7"), At("B7") }));
            Assert.That(battle.MovementFor("aldric", 1).CanStop(At("B7")), Is.False);
            foreach (var label in new[] { "D4", "C7", "D7", "E7", "A7", "B6" })
                Assert.That(moves.PathTo(At(label)), Is.Empty, label);
            var enemies = battle.Combatants.Where(c => c.Team == Team.Enemy);
            foreach (var enemy in enemies)
            {
                Assert.That(battle.Field.HasLineOfSight(At("D5"), enemy.Position), Is.True, enemy.Id);
                Assert.That(battle.Field.HasLineOfSight(At("B7"), enemy.Position),
                    Is.EqualTo(!enemy.Position.Equals(At("B2"))), enemy.Id);
            }
            Assert.That(battle.OccupantAt(At("D7"), Team.Player), Is.EqualTo(Occupant.Ally));
        }

        [Test]
        public void StartingCellsOnAllCampaignFieldsAreWalkable()
        {
            var data = Campaign();
            foreach (var map in data["fields"])
            {
                var board = Board(data, map);
                foreach (var label in map["starts"].Values<string>())
                    Assert.That(board.Walkable(At(label)), Is.True, (string)map["id"] + " " + label);
            }
        }

        [Test]
        public void SightIsSymmetricForEveryPairOfWalkableTutorialCells()
        {
            var data = Campaign();
            var board = Board(data, TutorialMap(data));
            var cells = (from x in Enumerable.Range(0, board.Columns)
                         from y in Enumerable.Range(0, board.Rows)
                         select new Cell(x, y)).Where(board.Walkable).ToArray();
            foreach (var a in cells)
                foreach (var b in cells)
                    Assert.That(board.HasLineOfSight(a,b), Is.EqualTo(board.HasLineOfSight(b,a)));
        }
    }
}

using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.CombatFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Combat"), Category("Battle"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class BattleOutcomeTests
    {
        private static void AssertClosed(Battle game, BattleOutcome expected, long plays, int kills)
        {
            var state = game.State;
            var key = state.Current;
            Assert.That(state.Phase, Is.EqualTo(BattlePhase.Completed));
            Assert.That(state.Active, Is.Null);
            Assert.That(key.ActorId, Is.Null);
            Assert.That(state.PendingFacing, Is.Null);
            Assert.That(state.ActionsRemaining, Is.Zero);
            Assert.That(state.Order, Is.Empty);
            foreach (var command in new[]
            {
                Move(key, 1, At("E5")), BasicMove(key, "step", At("D5")), ConfirmFacing(key), Exchange(key, 2),
                Wait(key), EndTurn(key), PlayCard(key, 2, "hero"), EnemyCard(key, "ward", "foe")
            })
            {
                Reject(game, command, CommandRejection.BattleCompleted);
                var result = game.Confirm(game.Select(command));
                Assert.That(result.Applied, Is.False);
                Assert.That(result.State, Is.SameAs(state));
                Assert.That(result.Outcome, Is.EqualTo(expected));
                Assert.That(result.Preview.Outcome, Is.EqualTo(expected));
                Assert.That(result.Performance.PlayerCardPlays, Is.EqualTo(plays));
                Assert.That(result.Performance.DefeatedEnemies, Is.EqualTo(kills));
            }
        }

        [TestCase(40, 0)]
        [TestCase(1, 39)]
        public void FirstActionVictoryConsumesExactlyOneCardWithoutRefillOrFutureTurn(int hp, int excess)
        {
            var game = Encounter(foe: Vitals.Full(hp));
            var before = game.State;
            var command = PlayCard(before.Current, 1, "foe");
            var old = game.Select(PlayCard(before.Current, 2, "hero"));
            var plan = game.Select(command);
            Assert.That(plan.ActionsRemaining, Is.Zero);
            Assert.That(plan.Outcome, Is.EqualTo(BattleOutcome.Victory));
            Assert.That(plan.Order, Is.Empty);
            Assert.That(plan.NextTurn.CombatantId, Is.Null);
            Assert.That(plan.Effects.Single().ExcessDamage, Is.EqualTo(excess));
            var result = game.Confirm(plan);
            Assert.That(result.Applied, Is.True);
            Assert.That(result.Effects, Is.SameAs(plan.Effects));
            Assert.That(result.State.Setup.Participants.Last().Vitals, Is.SameAs(result.Effects.Single().After));
            Assert.That(result.State.Heroes["hero"].Hand.Count, Is.EqualTo(7));
            Assert.That(result.State.Heroes["hero"].Graveyard.Single().InstanceId, Is.EqualTo(1));
            Assert.That(result.State.TurnCost, Is.EqualTo(new BattleTime(4)));
            Assert.That(result.State.Random.Serialize(), Is.EqualTo(before.Random.Serialize()));
            Assert.That(game.Confirm(old).Applied, Is.False);
            Assert.That(game.Confirm(plan).Applied, Is.False);
            Reject(game, command, CommandRejection.BattleCompleted);
            AssertClosed(new Battle(game.State), BattleOutcome.Victory, 1, 1);
            Assert.That(game.State.Revision, Is.EqualTo(1));
            Assert.That(before.Setup.Find("foe").Vitals.Hp, Is.EqualTo(hp));
            Assert.That(before.Outcome, Is.EqualTo(BattleOutcome.Ongoing));
            Assert.That(before.Order.Count, Is.EqualTo(2));
            Conserved(game.State);
        }

        [Test]
        public void VictoryCommandTraceCountsBothBanditsIndependentlyAndNeverShufflesOnFinalKill()
        {
            var vitals = Vitals.Full(40);
            var game = Encounter(foe: vitals, other: vitals);
            var start = game.State;
            Trace(start, "Start");
            var first = PlayCard(start.Current, 1, "foe");
            var plan = Play(game, first, true);
            Assert.That(plan.Outcome, Is.EqualTo(BattleOutcome.Ongoing));
            Assert.That(plan.Order.Select(t => t.CombatantId), Is.EqualTo(new[] { "hero", "other", "hero" }));
            Assert.That(plan.QueuePosition, Is.EqualTo(2));
            Assert.That(plan.NextTurn.RegistrationOrder, Is.EqualTo(4));
            var middle = game.State;
            Assert.That(middle.Setup.Find("foe"), Is.Null);
            Assert.That(middle.Setup.Find("other"), Is.SameAs(start.Setup.Find("other")));
            Assert.That(middle.Setup.Find("other").Vitals.Hp, Is.EqualTo(40));
            Assert.That(middle.Setup.Combatants.Select(c => c.Id), Is.EqualTo(new[] { "hero", "other" }));
            Assert.That(middle.Setup.Participants.Select(c => c.Id), Is.EqualTo(new[] { "hero", "foe", "other" }));
            Assert.That(middle.Performance.DefeatedEnemies, Is.EqualTo(1));
            Assert.That(middle.Setup.OccupantAt(At("E5"), Team.Player), Is.EqualTo(Occupant.Empty));
            Reject(game, first, CommandRejection.StaleRevision);
            Reject(game, PlayCard(middle.Current, 6, "foe"), CommandRejection.TargetingFailed);
            var last = PlayCard(middle.Current, 6, "other");
            Play(game, last, true);
            Reject(game, last, CommandRejection.BattleCompleted);
            Assert.That(game.State.TurnCost, Is.EqualTo(new BattleTime(8)));
            Assert.That(game.State.Heroes["hero"].Graveyard.Select(c => c.InstanceId), Is.EqualTo(new[] { 1, 6 }));
            Assert.That(game.State.Heroes["hero"].Hand.Count, Is.EqualTo(6));
            Assert.That(game.State.Revision, Is.EqualTo(2));
            AssertClosed(game, BattleOutcome.Victory, 2, 2);
            Assert.That(start.Setup.OccupantAt(At("E5"), Team.Player), Is.EqualTo(Occupant.Enemy));
            Assert.That(middle.Setup.Find("other").Vitals.Hp, Is.EqualTo(40));
        }

        [Test]
        public void RemovalReleasesTheCellForStoppingTraversalSightAndFacingWithoutLosingHistory()
        {
            var game = Encounter(foe: Vitals.Full(40), other: Vitals.Full(100), secondCell: "E2",
                targeting: new TargetingRules(combatantsBlockSight: true));
            var before = game.State;
            Assert.That(before.Preview(PlayCard(before.Current, 4, "other")).TargetRejection,
                Is.EqualTo(TargetRejection.BlockedSight));
            Play(game, PlayCard(before.Current, 1, "foe"));
            var state = game.State;
            var query = new TargetingQuery(state.Setup, state.Catalog, state.TargetingRules);
            Assert.That(query.ValidTargets("hero", "arrow", 1).Select(c => c.Id), Is.EqualTo(new[] { "other" }));
            Assert.That(query.Evaluate("foe", "bolt", 1, "hero").Rejection, Is.EqualTo(TargetRejection.UnknownActor));
            Assert.That(query.Evaluate("other", "ward", 1, "foe").Rejection, Is.EqualTo(TargetRejection.UnknownTarget));
            Reject(game, EnemyCard(new CommandIdentity(state.Id, "foe", state.Revision), "hit", "hero"),
                CommandRejection.WrongActor);
            var stop = new Battle(state);
            Play(stop, Move(state.Current, 2, At("E5")));
            Assert.That(stop.State.Setup.OccupantAt(At("E5"), Team.Player), Is.EqualTo(Occupant.Ally));
            Assert.That(stop.State.Setup.Participants.Single(c => c.Id == "foe").Position, Is.EqualTo(At("E5")));
            Assert.That(stop.State.Setup.Find("foe"), Is.Null);
            Assert.That(stop.State.Setup.Find("hero").Position, Is.EqualTo(At("E5")));
            var path = Play(game, Move(state.Current, 2, At("E4")));
            Assert.That(path.Path, Is.EqualTo(new[] { At("E6"), At("E5"), At("E4") }));
            Assert.That(path.SuggestedFacing, Is.EqualTo(Facing.North));
            Play(game, ConfirmFacing(game.State.Current));
            Assert.That(game.State.Active.Id, Is.EqualTo("other"));
            Assert.That(game.State.Order.Select(t => t.RegistrationOrder), Is.EqualTo(new long[] { 3, 4 }));
            Assert.Throws<ArgumentException>(() => new BattleSetup(state.Setup.Field, state.Setup.Participants));
        }

        [Test]
        public void KillingTheNextEnemyOnTheLastActionProjectsAndRegistersOnlySurvivors()
        {
            var game = Encounter(foe: Vitals.Full(40), ally: Vitals.Full(100), other: Vitals.Full(100));
            Play(game, PlayCard(game.State.Current, 2, "hero"));
            var last = Play(game, PlayCard(game.State.Current, 1, "foe"));
            Assert.That(last.QueuePosition, Is.EqualTo(3));
            Assert.That(game.State.Order.Select(t => t.CombatantId), Is.EqualTo(new[] { "ally", "other", "hero" }));
            Assert.That(game.State.Order.Select(t => t.RegistrationOrder), Is.EqualTo(new long[] { 3, 4, 5 }));
            Assert.That(game.State.Active.Id, Is.EqualTo("ally"));
            Assert.That(game.State.Performance.DefeatedEnemies, Is.EqualTo(1));
            var through = Play(game, Move(game.State.Current, 9, At("F5")));
            Assert.That(through.Path, Is.EqualTo(new[] { At("D6"), At("D5"), At("E5"), At("F5") }));
        }

        [TestCase("ally")]
        [TestCase("hero")]
        public void DefeatingTheNextHeroKeepsTheLeaderAndSkipsOnlyThatInstance(string leader)
        {
            var game = Encounter(ally: Vitals.Full(10), leader: leader);
            Assert.That(game.State.Active.Id, Is.EqualTo("hero"));
            var zones = game.State.Heroes;
            Play(game, Wait(game.State.Current));
            Play(game, EnemyCard(game.State.Current, "hit", "ally"));
            var middle = game.State;
            Assert.That(middle.LeaderId, Is.EqualTo(leader));
            Assert.That(middle.Outcome, Is.EqualTo(BattleOutcome.Ongoing));
            Assert.That(middle.Setup.Find("ally"), Is.Null);
            Assert.That(middle.Setup.Participants.Single(c => c.Id == "ally").Vitals.IsAlive, Is.False);
            Assert.That(middle.Setup.OccupantAt(At("D6"), Team.Player), Is.EqualTo(Occupant.Empty));
            Assert.That(middle.Order.Select(t => t.CombatantId), Is.EqualTo(new[] { "foe", "hero" }));
            Assert.That(middle.Heroes, Is.SameAs(zones));
            Reject(game, EnemyCard(middle.Current, "hit", "ally"), CommandRejection.TargetingFailed);
            Play(game, EndTurn(middle.Current));
            Assert.That(game.State.Active.Id, Is.EqualTo("hero"));
            Reject(game, PlayCard(game.State.Current, 2, "ally"), CommandRejection.TargetingFailed);
            Assert.That(game.State.LeaderId, Is.EqualTo(leader));
            Assert.That(game.State.Performance.PlayerCardPlays, Is.Zero);
            Assert.That(game.State.Performance.DefeatedEnemies, Is.Zero);
        }

        [TestCase("foe")]
        [TestCase("absent")]
        [TestCase("")]
        public void OnlyADeployedHeroCanBeSelectedLeader(string id) =>
            Assert.Throws<ArgumentException>(() => Encounter(leader: id));

        [Test]
        public void BypassingLethalHitPreservesFinalShieldAndCannotRedeployTheEndedBattle()
        {
            var game = Encounter(foe: Vitals.Full(100).TakeDamage(90).GrantShield(30), facing: Facing.North);
            var hit = Play(game, PlayCard(game.State.Current, 4, "foe")).Effects.Single();
            Assert.That(hit.IsLethal, Is.True);
            Assert.That(hit.BypassShield, Is.True);
            Assert.That((hit.After.Hp, hit.After.Shield, hit.ExcessDamage), Is.EqualTo((0, 30, 25)));
            Assert.That(game.State.Setup.Participants.Last().Vitals.Shield, Is.EqualTo(30));
            var error = Assert.Throws<ArgumentException>(() => new BattleState("new", game.State.Setup,
                game.State.Catalog, Array.Empty<HeroDeck>(), Array.Empty<CardCopy>(), game.State.Random));
            Assert.That(error.ParamName, Is.EqualTo("setup"));
        }

        [TestCase(10)]
        [TestCase(20)]
        public void DefeatCommandTraceRetainsPlayerPerformanceAfterLastHeroFalls(int hp)
        {
            var game = Encounter(hero: Vitals.Full(hp), foe: Vitals.Full(40), other: Vitals.Full(100), leader: "hero");
            Trace(game.State, "Start");
            Play(game, PlayCard(game.State.Current, 1, "foe"), true);
            Play(game, EndTurn(game.State.Current), true);
            var heroes = game.State.Heroes;
            if (hp == 20) Play(game, EnemyCard(game.State.Current, "hit", "hero"), true);
            var result = Play(game, EnemyCard(game.State.Current, "hit", "hero"), true);
            Assert.That(result.Outcome, Is.EqualTo(BattleOutcome.Defeat));
            Assert.That(game.State.TurnCost, Is.EqualTo(new BattleTime(hp / 2)));
            Assert.That(game.State.Heroes, Is.SameAs(heroes));
            Assert.That(game.State.LeaderId, Is.EqualTo("hero"));
            Assert.That(game.State.Setup.Find("hero"), Is.Null);
            Assert.That(game.State.Setup.OccupantAt(At("E6"), Team.Enemy), Is.EqualTo(Occupant.Empty));
            AssertClosed(game, BattleOutcome.Defeat, 1, 1);
        }
    }
}

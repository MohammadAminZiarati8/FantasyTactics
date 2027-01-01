using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Battle"), Category("Movement"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Combat"), Category("Targeting"), Category("Randomness")]
    public sealed class BattleTests
    {
        [Test, Category("Campaign")]
        public void M1CommandTraceUsesAttackAndShieldWithoutEffectsAndDefersTheLastRegistration()
        {
            var game = Tutorial();
            var initial = game.State;
            var hand = initial.Heroes["aldric"].Hand;
            var attack = hand[0];
            var shield = hand[1];
            Assert.That(attack.Definition.Effect, Is.EqualTo(CardEffect.Melee));
            Assert.That(shield.Definition.Effect, Is.EqualTo(CardEffect.Shield));
            var query = new TargetingQuery(initial.Setup, initial.Catalog);
            Assert.That(query.ValidTargets("aldric", attack.Copy.BaseId, attack.Copy.Level), Is.Empty);
            Trace(initial, "Start");
            var move = Move(initial.Current, attack.InstanceId, At("D5"));
            Trace(initial, "Preview", game.Select(move));
            var first = Play(game, move, true);
            Assert.That(first.Path, Is.EqualTo(new[] { At("D7"), At("D6"), At("D5") }));
            Assert.That(first.Origin, Is.EqualTo(At("D7")));
            Assert.That(first.Destination, Is.EqualTo(At("D5")));
            Assert.That(first.Cards.Single(), Is.SameAs(attack));
            Assert.That(first.SuggestedFacing, Is.EqualTo(Facing.North));
            Assert.That(first.TimeCost, Is.EqualTo(new BattleTime(5)));
            var middle = game.State;
            Assert.That(middle.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(middle.PendingFacing, Is.EqualTo(Facing.North));
            Assert.That(middle.Active.Position, Is.EqualTo(At("D5")));
            Assert.That(middle.ActionsRemaining, Is.EqualTo(1));
            Assert.That(middle.Heroes["aldric"].Hand, Is.EqualTo(hand.Skip(1)));
            Assert.That(middle.Heroes["aldric"].Graveyard.Single(), Is.SameAs(attack));
            Assert.That(middle.Setup.OccupantAt(At("D7"), Team.Player), Is.EqualTo(Occupant.Empty));
            Assert.That(middle.Setup.OccupantAt(At("D5"), Team.Player), Is.EqualTo(Occupant.Ally));
            Assert.That(middle.Setup.OccupantAt(At("D5"), Team.Enemy), Is.EqualTo(Occupant.Enemy));
            Assert.That(initial.Setup.OccupantAt(At("D7"), Team.Player), Is.EqualTo(Occupant.Ally));
            Assert.That(new TargetingQuery(middle.Setup, middle.Catalog)
                .Evaluate("aldric", attack.Copy.BaseId, 1, "m1_enemy_1").IsValid, Is.True);

            Play(game, ConfirmFacing(middle.Current, Facing.West), true);
            Assert.That(game.State.Heroes, Is.SameAs(middle.Heroes));
            Assert.That(game.State.Random, Is.SameAs(middle.Random));
            Assert.That(game.State.Active.Facing, Is.EqualTo(Facing.West));
            Assert.That(game.State.PendingFacing, Is.Null);
            Assert.That(game.State.ActionsRemaining, Is.EqualTo(1));
            var second = Move(game.State.Current, shield.InstanceId, At("C5"));
            Trace(game.State, "Preview", game.Select(second));
            var plan = Play(game, second, true);
            var pending = game.State;
            Assert.That(pending.Active.Id, Is.EqualTo("aldric"));
            Assert.That(pending.ActionsRemaining, Is.Zero);
            Assert.That(pending.TurnCost, Is.EqualTo(new BattleTime(9)));
            Assert.That(pending.Heroes["aldric"].Hand, Is.EqualTo(hand.Skip(2)));
            Assert.That(pending.Heroes["aldric"].DrawPile.Count, Is.EqualTo(8));
            Assert.That(pending.Order, Is.EqualTo(initial.Order));
            Assert.That(pending.Active.Facing, Is.EqualTo(plan.SuggestedFacing));
            Reject(game, second, CommandRejection.StaleRevision);
            Reject(game, Move(pending.Current, hand[2].InstanceId, At("C6")), CommandRejection.AwaitingFacing);
            var confirm = ConfirmFacing(pending.Current);
            // Resume using only the committed revision. Neither an uncommitted plan nor another move is needed.
            game = new Battle(pending);
            Play(game, confirm, true);
            Reject(game, confirm, CommandRejection.StaleRevision);
            var done = game.State;
            Assert.That(done.Active.Id, Is.EqualTo("m1_enemy_1"));
            Assert.That(done.Order.Last().ReadyAt, Is.EqualTo(plan.NextTurn.ReadyAt));
            Assert.That(done.Order.Last().RegistrationOrder, Is.EqualTo(7));
            var zones = done.Heroes["aldric"];
            Assert.That(zones.Hand, Is.EqualTo(hand.Skip(2).Concat(initial.Heroes["aldric"].DrawPile.Reverse().Take(2))));
            Assert.That(zones.DrawPile.Count, Is.EqualTo(6));
            Assert.That(zones.Graveyard, Is.EqualTo(hand.Take(2)));
            Assert.That(done.Setup.Combatants.Skip(1), Is.EqualTo(initial.Setup.Combatants.Skip(1)));
            Assert.That(done.Setup.Combatants[0].Vitals, Is.SameAs(initial.Active.Vitals));
            foreach (string id in new[] { "lyra", "thorgar" })
                Assert.That(done.Heroes[id], Is.SameAs(initial.Heroes[id]));
            Assert.That(done.Random.Serialize(), Is.EqualTo(initial.Random.Serialize()));
        }

        [TestCase(1, 3)]
        [TestCase(2, 3)]
        [TestCase(3, 3)]
        [TestCase(4, 4)]
        public void StepsConsumeRangeButNotAdditionalTime(int steps, int range)
        {
            var game = Duel(range: range);
            if (range == 3) Reject(game, Move(game.State.Current, 5, At("E2")), CommandRejection.OutOfRange);
            var actor = game.State.Active;
            var plan = Play(game, Move(game.State.Current, 5, new Cell(4, 5 - steps)));
            Assert.That(plan.Path.Count, Is.EqualTo(steps + 1));
            Assert.That(plan.TimeCost, Is.EqualTo(new BattleTime(4)));
            Assert.That(game.State.Active.Vitals, Is.SameAs(actor.Vitals));
            Assert.That(game.State.Active.DefinitionId, Is.EqualTo("knight"));
            Assert.That(game.State.Heroes["hero"].Exhausted, Is.Empty);
            Assert.That(game.State.Heroes["hero"].Graveyard.Single().InstanceId, Is.EqualTo(5));
            Assert.That(game.State.Catalog.Units["soldier"].MovementRange, Is.EqualTo(3));
            Assert.That(game.State.Catalog.Units["knight"].MovementRange, Is.EqualTo(range));
        }

        [TestCase(4, 4)]
        [TestCase(8, 8)]
        public void EveryDisplayedNeighborExecutesInOneStep(int directions, int count)
        {
            var state = Duel(range: 1, movement: new MovementRules(directions)).State;
            var plan = state.Preview(Move(state.Current, 5, At("F5")));
            Assert.That(plan.Destinations.Count, Is.EqualTo(count));
            Assert.That(plan.IsValid, Is.EqualTo(directions == 8));
            foreach (var destination in plan.Destinations)
            {
                var game = new Battle(state);
                foreach (var card in state.Heroes["hero"].Hand)
                    Assert.That(state.Preview(Move(state.Current, card.InstanceId, destination)).IsValid, Is.True);
                Assert.That(Play(game, Move(state.Current, 5, destination)).Path.Count, Is.EqualTo(2));
                Assert.That(game.State.Active.Position, Is.EqualTo(destination));
            }
        }

        [Test]
        public void DefaultDiagonalBreaksTiesNorthBeforeEastAndIgnoresSight()
        {
            var field = new Battlefield(9, 9, Array.Empty<Cell>(), new[] { At("F6"), At("E5") });
            var game = Duel(field: field);
            Assert.That(field.HasLineOfSight(At("E6"), At("F5")), Is.False);
            var preview = Play(game, Move(game.State.Current, 5, At("F5")));
            Assert.That(preview.Path, Is.EqualTo(new[] { At("E6"), At("E5"), At("F5") }));
        }

        [TestCase(1, 100, 8, 1)]
        [TestCase(2, 100, 6, 1)]
        [TestCase(2, 125, 24, 5)]
        [TestCase(1, 173, 800, 173)]
        public void CurrentCopyLevelAndExactSpeedDetermineBothCostAndReadiness(int level, int speed, int n, int d)
        {
            var game = Duel(level: level, speed: speed, handSize: 5);
            var state = game.State;
            var cheap = state.Preview(Move(state.Current, 11, At("E5")));
            Assert.That(cheap.TimeCost, Is.EqualTo(BattleTime.EffectiveCost(3, speed)));
            var plan = Play(game, Move(state.Current, 12, At("E5")));
            Assert.That(plan.TimeCost, Is.EqualTo(new BattleTime(n, d)));
            Assert.That(plan.NextTurn.ReadyAt, Is.EqualTo(plan.TimeCost));
            Assert.That(plan.Cards.Single().Copy.Level, Is.EqualTo(level));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Order.Last().ReadyAt, Is.EqualTo(plan.NextTurn.ReadyAt));
        }

        [Test, Category("Campaign")]
        public void PerActorOverridesInheritEachUnspecifiedPermission()
        {
            var allowAlly = Tutorial(new MovementRules(passAllies: false, traversal:
                new Dictionary<string, (bool?, bool?)> { ["aldric"] = (true, null) })).State;
            Assert.That(allowAlly.Preview(Move(allowAlly.Current, 4, At("B7"))).Path,
                Is.EqualTo(new[] { At("D7"), At("C7"), At("B7") }));
            var overrides = new Dictionary<string, (bool?, bool?)> { ["aldric"] = (null, true) };
            var rules = new MovementRules(passAllies: false, traversal: overrides);
            overrides.Clear();
            var game = Tutorial(rules);
            var state = game.State;
            Assert.That(state.Preview(Move(state.Current, 4, At("B7"))).Rejection, Is.EqualTo(CommandRejection.Unreachable));
            Assert.That(Tutorial().State.Preview(Move(state.Current, 4, At("B7"))).Path,
                Is.EqualTo(new[] { At("D7"), At("C7"), At("B7") }));
            Play(game, Move(state.Current, 4, At("D5")));
            Play(game, ConfirmFacing(game.State.Current));
            Reject(game, Move(game.State.Current, 5, At("D4")), CommandRejection.Occupied);
            var plan = Play(game, Move(game.State.Current, 5, At("D3")));
            Assert.That(plan.Path, Is.EqualTo(new[] { At("D5"), At("D4"), At("D3") }));
            Play(game, ConfirmFacing(game.State.Current));
            Reject(game, BasicMove(game.State.Current, "blade_step", At("D2")), CommandRejection.Unreachable);
        }

        [Test, Category("Campaign")]
        public void TeamAndDeploymentMustMatchBeforeCommittingAnyDeal()
        {
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var setup = CampaignTests.TutorialDeployment(catalog, team);
            var random = BattleRandom.FromSeed(42).Capture();
            var original = random.Serialize();
            BattleState Start(BattleSetup field, IReadOnlyList<HeroDeck> decks) =>
                new("m1", field, catalog, decks, team.Inventory, random);
            Assert.Throws<ArgumentException>(() => Start(setup, team.Decks.Skip(1).ToArray()));
            Assert.Throws<ArgumentException>(() => Start(
                new BattleSetup(setup.Field, setup.Combatants.Skip(1).ToArray()), team.Decks));
            foreach (string type in new[] { "blade", "lyra", "unknown" })
            {
                var roster = setup.Combatants.ToArray();
                roster[0] = new Combatant("actor", Team.Player, At("D7"), Facing.East, Vitals.Full(8), type);
                Assert.Throws<ArgumentException>(() => Start(new BattleSetup(setup.Field, roster), team.Decks));
            }
            var reversed = Start(setup, team.Decks.Reverse().ToArray());
            Assert.That(reversed.Active.Id, Is.EqualTo("thorgar"));
            Assert.That(reversed.Heroes["thorgar"].Hand.First().InstanceId, Is.EqualTo(4));
            Assert.That(random.Serialize(), Is.EqualTo(original));
        }

        [Test]
        public void CommandAndPreviewCollectionsAreReadOnly()
        {
            var game = Duel();
            var current = game.State;
            var move = Move(current.Current, 5, At("E5"));
            var plan = game.Select(move);
            Assert.Throws<NotSupportedException>(() => ((IList<int>)move.InstanceIds)[0] = 8);
            Assert.Throws<NotSupportedException>(() => ((IList<Cell>)plan.Path)[0] = At("A1"));
            Assert.Throws<NotSupportedException>(() => ((IList<Cell>)plan.Destinations).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<TurnEntry>)plan.Order).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<BattleCard>)plan.Cards).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<BattleCard>)current.Heroes["hero"].Hand).Clear());
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, CardZones>)current.Heroes).Clear());
            Assert.That(game.Confirm(plan).Applied, Is.True);
            Assert.That(game.State.Heroes["hero"].Graveyard.Single().InstanceId, Is.EqualTo(5));
            Assert.That(current.Heroes["hero"].Hand.Count, Is.EqualTo(4));
            Assert.That(game.Confirm(plan).Applied, Is.False);
        }

        [TestCase(1, true, null, false)]
        [TestCase(2, false, null, false)]
        [TestCase(2, true, null, true)]
        [TestCase(2, true, false, false)]
        [TestCase(2, false, true, true)]
        public void CorridorCountsTheOccupiedStep(int range, bool pass, bool? personal, bool reachable)
        {
            var field = new Battlefield(3, 1, Array.Empty<Cell>(), Array.Empty<Cell>());
            var rules = new MovementRules(passEnemies: pass,
                traversal: new Dictionary<string, (bool?, bool?)> { ["hero"] = (null, personal) });
            var game = Duel(range: range, movement: rules, field: field, hero: "A1", foe: "B1");
            Reject(game, Move(game.State.Current, 4, At("B1")), CommandRejection.Occupied);
            var command = Move(game.State.Current, 4, At("C1"));
            if (reachable) Assert.That(Play(game, command).Path.Count, Is.EqualTo(3));
            else Reject(game, command, range == 1 ? CommandRejection.OutOfRange : CommandRejection.Unreachable);
        }

        [TestCase(4)]
        [TestCase(8)]
        public void WallsAndClosedCornersBlockRoutes(int directions)
        {
            var field = new Battlefield(3, 3, new[] { At("B1"), At("A2") }, Array.Empty<Cell>());
            var game = Duel(movement: new MovementRules(directions), field: field, hero: "A1", foe: "C3");
            Reject(game, Move(game.State.Current, 4, At("B2")), CommandRejection.Unreachable);
            Reject(game, Move(game.State.Current, 4, At("A2")), CommandRejection.Impassable);
        }

        [Test, Category("Campaign")]
        public void RejectedCommandsDoNotChangeAnyPartOfTheRevision()
        {
            var game = Tutorial();
            var key = game.State.Current;
            Reject(game, null, CommandRejection.InvalidCommand);
            Reject(game, EndTurn(default), CommandRejection.WrongBattle);
            Reject(game, EndTurn(new CommandIdentity("m1", "lyra", 0)), CommandRejection.WrongActor);
            Reject(game, Wait(new CommandIdentity("m1", null, 0)), CommandRejection.WrongActor);
            Reject(game, Wait(new CommandIdentity("m1", "aldric", -1)), CommandRejection.StaleRevision);
            Reject(game, Move(key, 0, At("D5")), CommandRejection.InvalidCard);
            Reject(game, Move(key, 12, At("D5")), CommandRejection.CardNotInHand);
            Reject(game, Move(key, int.MaxValue, At("D5")), CommandRejection.CardNotInHand);
            int foreign = game.State.Heroes["lyra"].Hand.First().InstanceId;
            Reject(game, Move(key, foreign, At("D5")), CommandRejection.WrongOwner);
            Reject(game, Exchange(key, foreign), CommandRejection.WrongOwner);
            Reject(game, BasicMove(key, "blade_step", At("D5")), CommandRejection.WrongTeam);
            Reject(game, Move(key, 4, At("D7")), CommandRejection.Origin);
            Reject(game, Move(key, 4, At("C7")), CommandRejection.Occupied);
            Reject(game, Move(key, 4, new Cell(int.MinValue, int.MaxValue)), CommandRejection.OutsideField);
            Reject(game, Move(key, 4, At("B6")), CommandRejection.Impassable);
            Reject(game, Move(key, 4, At("A8")), CommandRejection.OutOfRange);
            Reject(game, ConfirmFacing(key), CommandRejection.NoPendingFacing);
            Reject(game, EndTurn(key), CommandRejection.WaitRequired);
            Play(game, Move(key, 4, At("D5")));
            var pending = game.State.Current;
            Reject(game, ConfirmFacing(pending, (Facing)42), CommandRejection.InvalidFacing);
            foreach (var invalid in new[] { Move(pending, 5, At("D6")), Wait(pending), Exchange(pending, 5), EndTurn(pending) })
                Reject(game, invalid, CommandRejection.AwaitingFacing);
            Play(game, ConfirmFacing(pending));
            Reject(game, Move(game.State.Current, 4, At("D6")), CommandRejection.CardNotInHand);
            Reject(game, Wait(game.State.Current), CommandRejection.AlreadyActed);
            Reject(game, ConfirmFacing(game.State.Current), CommandRejection.NoPendingFacing);
        }
    }
}

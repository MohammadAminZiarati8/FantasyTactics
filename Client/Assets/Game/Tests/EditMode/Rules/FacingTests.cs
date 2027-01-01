using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Targeting"), Category("Board"), Category("Combat"), Category("Turns"), Category("Cards")]
    public sealed class FacingTests
    {
        private static readonly Battlefield Field = new(10, 10, new[] { At("E5") }, Array.Empty<Cell>());
        private static readonly Cell Destination = At("D5");

        private static Combatant Hero(Facing facing) =>
            new("aldric", Team.Player, At("C3"), facing, Vitals.Full(100));

        private static Combatant Enemy(string id, Cell position) =>
            new(id, Team.Enemy, position, Facing.South, new Vitals(100, 100, 20, 50));

        private static TurnQueue Queue(BattleSetup setup, params TurnParticipant[] enemies) =>
            new(setup, new[] { new TurnParticipant("aldric") }, enemies);

        [TestCase(1, -1, Facing.North, Facing.East, Facing.East, Facing.North)]
        [TestCase(1, 1, Facing.East, Facing.East, Facing.South, Facing.South)]
        [TestCase(-1, 1, Facing.West, Facing.South, Facing.South, Facing.West)]
        [TestCase(-1, -1, Facing.North, Facing.North, Facing.West, Facing.West)]
        public void DiagonalsUseTheSameShortestTurnForAttacksAndMovement(int x, int y,
            Facing north, Facing east, Facing south, Facing west)
        {
            var expected = new[] { north, east, south, west };
            var shot = CatalogFixture.Read(CatalogFixture.Json()).Catalog.Cards["sling"];
            foreach (Facing current in Enum.GetValues(typeof(Facing)))
            foreach (int scale in new[] { 1, 3 })
            {
                var cell = new Cell(Destination.X + x * scale, Destination.Y + y * scale);
                var setup = new BattleSetup(Field, new[] { Hero(current), Enemy("foe", cell) });
                var turns = Queue(setup, new TurnParticipant("foe"));
                var actor = new Combatant("aldric", Team.Player, Destination, current, Vitals.Full(100));
                Assert.That(FacingRules.AfterUse(actor, cell, shot), Is.EqualTo(expected[(int)current]));
                Assert.That(FacingRules.SuggestAfterMove(setup, turns, "aldric", Destination),
                    Is.EqualTo(expected[(int)current]));
            }
        }

        [Test]
        public void DominantAxisWinsForEveryStartingFacing()
        {
            foreach (Facing current in Enum.GetValues(typeof(Facing)))
            {
                Assert.That(FacingRules.Towards(Destination, At("H3"), current), Is.EqualTo(Facing.East));
                Assert.That(FacingRules.Towards(Destination, At("F1"), current), Is.EqualTo(Facing.North));
                Assert.That(FacingRules.Towards(Destination, At("A6"), current), Is.EqualTo(Facing.West));
                Assert.That(FacingRules.Towards(Destination, At("C8"), current), Is.EqualTo(Facing.South));
            }
        }

        [TestCase("D2", 8, false, Facing.East)]
        [TestCase("D3", 8, false, Facing.North)]
        [TestCase("D3", 12, false, Facing.East)]
        [TestCase("D3", 12, true, Facing.North)]
        public void DestinationDistanceThenReadyTimeThenRegistration(string northCell, int northCost,
            bool reverse, Facing expected)
        {
            // Fixed deployment order. The old position is closer to the north enemy and the east route is obstructed.
            var setup = new BattleSetup(Field, new[]
                { Hero(Facing.West), Enemy("north", At(northCell)), Enemy("east", At("F5")) });
            var east = new TurnParticipant("east");
            var north = new TurnParticipant("north");
            var turns = reverse ? Queue(setup, north, east) : Queue(setup, east, north);
            Advance(turns, 3);
            Advance(turns, reverse ? northCost : 12);
            Advance(turns, reverse ? 12 : northCost);
            var order = turns.Order;
            Assert.That(order.Single(t => t.CombatantId == "east").ReadyAt, Is.EqualTo(new BattleTime(12)));
            Assert.That(order.Single(t => t.CombatantId == "north").ReadyAt, Is.EqualTo(new BattleTime(northCost)));
            Assert.That(FacingRules.SuggestAfterMove(setup, turns, "aldric", Destination), Is.EqualTo(expected));
            Assert.That(turns.Order, Is.EqualTo(order));
        }

        private static void Advance(TurnQueue turns, int cost)
        {
            Assert.That(turns.TryStartNext(), Is.True);
            turns.RecordAction(new CardLevel(cost, 1));
            turns.EndTurn();
        }

        [TestCase("F3", "G5", Facing.North)] // 8 < 9 despite the longer Manhattan route.
        [TestCase("D1", "G8", Facing.North)] // 16 < 18 despite the larger Chebyshev distance.
        public void DirectDistanceWinsOverGridMetricsAndEarlierRegistration(string nearer, string earlier,
            Facing expected)
        {
            var setup = new BattleSetup(Field, new[]
                { Hero(Facing.West), Enemy("first", At(earlier)), Enemy("second", At(nearer)) });
            var turns = Queue(setup, new TurnParticipant("first"), new TurnParticipant("second"));
            Assert.That(FacingRules.SuggestAfterMove(setup, turns, "aldric", Destination), Is.EqualTo(expected));
        }

        [Test]
        public void EqualDistanceUsesExactFractionsEvenWhenIndistinguishableAsDoubles()
        {
            var setup = new BattleSetup(Field, new[]
                { Hero(Facing.West), Enemy("east", At("F5")), Enemy("north", At("D3")) });
            var turns = Queue(setup, new TurnParticipant("east", int.MaxValue), new TurnParticipant("north", int.MaxValue - 1));
            Advance(turns, 3);
            Advance(turns, int.MaxValue - 1);
            Advance(turns, int.MaxValue - 2);
            var order = turns.Order;
            Assert.That(order[1].ReadyAt.CompareTo(order[2].ReadyAt), Is.Negative);
            Assert.That(order[1].RegistrationOrder, Is.GreaterThan(order[2].RegistrationOrder));
            Assert.That(FacingRules.SuggestAfterMove(setup, turns, "aldric", Destination), Is.EqualTo(Facing.North));
        }

        [Test]
        public void OnlyLivingDeployedAndRegisteredEnemiesQualify()
        {
            var actor = Hero(Facing.West);
            var east = Enemy("east", At("F5"));
            var north = Enemy("north", At("D4"));
            var setup = new BattleSetup(Field, new[] { actor, east, north });
            var turns = Queue(setup, new TurnParticipant("east"), new TurnParticipant("north"));
            var deployed = new BattleSetup(Field, new[] { actor, east });
            Assert.That(FacingRules.SuggestAfterMove(deployed, turns, actor.Id, Destination), Is.EqualTo(Facing.East));
            Assert.That(turns.Remove("east"), Is.True);
            Assert.That(FacingRules.SuggestAfterMove(setup, turns, actor.Id, Destination), Is.EqualTo(Facing.North));
            Assert.That(turns.Remove("north"), Is.True);
            Assert.That(FacingRules.SuggestAfterMove(setup, turns, actor.Id, Destination), Is.EqualTo(Facing.West));
        }

        [Test]
        public void InvalidActorOrDestinationCannotProduceASuggestion()
        {
            var setup = new BattleSetup(Field, new[] { Hero(Facing.West), Enemy("east", At("F5")) });
            var turns = Queue(setup, new TurnParticipant("east"));
            foreach (var cell in new[] { At("E5"), At("F5"), At("A0"), new Cell(int.MaxValue, 0) })
                Assert.Throws<ArgumentException>(() => FacingRules.SuggestAfterMove(setup, turns, "aldric", cell));
            Assert.Throws<ArgumentException>(() => FacingRules.SuggestAfterMove(setup, turns, null, Destination));
            Assert.Throws<ArgumentNullException>(() => FacingRules.SuggestAfterMove(setup, null, "aldric", Destination));
            Assert.Throws<ArgumentOutOfRangeException>(() => FacingRules.Towards(default, Destination, (Facing)9));
            turns.Remove("aldric");
            Assert.Throws<ArgumentException>(() => FacingRules.SuggestAfterMove(setup, turns, "aldric", Destination));
        }

        [Test, Category("Randomness")]
        public void RepeatedTargetChangesAndCancelledPreviewsPreserveEveryInput()
        {
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var random = BattleRandom.FromSeed(42);
            var cards = HeroCards.Deal(catalog, team.Decks, team.Inventory, random)["aldric"];
            var hand = cards.Hand.ToArray();
            var draw = cards.DrawPile.ToArray();
            var state = random.Capture().Serialize();
            var setup = new BattleSetup(Field, new[] { Hero(Facing.West), Enemy("foe", At("D3")) });
            var before = setup.Combatants.Select(c => (c.Position, c.Facing, c.Vitals, c.Vitals.Hp, c.Vitals.Shield)).ToArray();
            var query = new TargetingQuery(setup, catalog);
            var turns = Queue(setup, new TurnParticipant("foe"));
            Assert.That(turns.TryStartNext(), Is.True);
            var order = turns.Order;
            var preview = turns.PreviewEnd();
            var targets = query.ValidTargets("aldric", "sword_cut", 1);
            Assert.Throws<NotSupportedException>(() => ((IList<Combatant>)targets).Clear());
            for (int i = 0; i < 100; i++)
            {
                var card = hand[i % hand.Length];
                query.ValidTargets("aldric", card.Definition.Id, card.Copy.Level);
                var strike = query.Evaluate("aldric", "sword_cut", 1, "foe");
                Assert.That((strike.Amount, strike.FacingAfterUse), Is.EqualTo((24, Facing.East)));
                Assert.That(query.Evaluate("aldric", "sword_cut", 1, "aldric").IsValid, Is.False);
                Assert.That(FacingRules.SuggestAfterMove(setup, turns, "aldric", Destination), Is.EqualTo(Facing.North));
            }
            Assert.That(setup.Combatants.Select(c => (c.Position, c.Facing, c.Vitals, c.Vitals.Hp, c.Vitals.Shield)),
                Is.EqualTo(before));
            Assert.That(turns.Order, Is.EqualTo(order));
            Assert.That(turns.PreviewEnd(), Is.EqualTo(preview));
            Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
            Assert.That(turns.TurnCost, Is.EqualTo(BattleTime.Zero));
            Assert.That(turns.ActiveId, Is.EqualTo("aldric"));
            Assert.That(turns.ActionsRemaining, Is.EqualTo(2));
            Assert.That(turns.ExchangeUsed, Is.False);
            Assert.That(cards.Hand, Is.EqualTo(hand));
            Assert.That(cards.DrawPile, Is.EqualTo(draw));
            Assert.That(cards.Graveyard, Is.Empty);
            Assert.That(cards.Exhausted, Is.Empty);
            Assert.That(cards.ExchangeUsed, Is.False);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(state));
            turns.EndTurn();
            Assert.That(turns.Order.Last().RegistrationOrder, Is.EqualTo(3));
        }
    }
}

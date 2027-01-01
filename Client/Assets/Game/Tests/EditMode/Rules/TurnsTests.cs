using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;

namespace Game.Rules.Tests
{
    [Category("Turns")]
    public sealed class BattleTimeTests
    {
        [Test]
        public void NormalizesFractionsAndUsesExactBaseSpeed()
        {
            Assert.That(default(BattleTime), Is.EqualTo(new BattleTime(0)));
            Assert.That(BattleTime.Zero.Denominator, Is.EqualTo(BigInteger.One));
            Assert.That(BattleTime.EffectiveCost(10), Is.EqualTo(new BattleTime(10)));
            Assert.That(BattleTime.EffectiveCost(10, 125), Is.EqualTo(new BattleTime(8)));
            var third = BattleTime.EffectiveCost(1, 300);
            Assert.That(third, Is.EqualTo(new BattleTime(2, 6)));
            Assert.That(third.ToString(), Is.EqualTo("1/3"));
            Assert.That(third + third + third, Is.EqualTo(new BattleTime(1)));
        }

        [Test]
        public void ProductsSumsAndComparisonsStayExactBeyondInt64()
        {
            var max = BattleTime.EffectiveCost(int.MaxValue, 1);
            Assert.That(max, Is.EqualTo(new BattleTime(214748364700L)));
            var small = BattleTime.EffectiveCost(1, int.MaxValue);
            var large = new BattleTime(long.MaxValue) + max;
            Assert.That((large + small).CompareTo(large), Is.Positive);
            Assert.That(large + small - large, Is.EqualTo(small));
            Assert.That((large + small).Numerator > long.MaxValue, Is.True);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        public void RejectsNonPositiveCostsSpeedsAndDenominators(int bad)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BattleTime.EffectiveCost(bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => BattleTime.EffectiveCost(1, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattleTime(1, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattleTime(-1));
        }
    }

    [Category("Turns"), Category("Board"), Category("Combat"), Category("Cards")]
    public sealed class TurnsTests
    {
        private static TurnParticipant[] Roster(params string[] ids) =>
            ids.Select(id => new TurnParticipant(id)).ToArray();

        private static BattleSetup Deploy(string heroes = "hero", string enemies = "enemy")
        {
            Combatant Unit(string id, Team team, int x) =>
                new(id, team, new Cell(x, (int)team), Facing.North, Vitals.Full(10));
            return new BattleSetup(new Battlefield(10, 2, Array.Empty<Cell>(), Array.Empty<Cell>()),
                heroes.Split(' ').Select((id, i) => Unit(id, Team.Player, i))
                    .Concat(enemies.Split(' ').Select((id, i) => Unit(id, Team.Enemy, i))).ToArray());
        }

        private static TurnQueue Duel(int speed = 100, int waiting = 3, int exchange = 3, int limit = 2) =>
            new(Deploy(), new[] { new TurnParticipant("hero", speed) }, Roster("enemy"),
                waitingCost: waiting, exchangeCost: exchange, actionLimit: limit);

        private static CardLevel Cost(int cost) => new(cost, 1);

        private static void Start(TurnQueue turns, string id, int time)
        {
            Assert.That(turns.TryStartNext(), Is.True);
            Assert.That(turns.ActiveId, Is.EqualTo(id));
            Assert.That(turns.Now, Is.EqualTo(new BattleTime(time)));
            Assert.That(turns.Order[0].IsActive, Is.True);
            Assert.That(turns.Order[0].Remaining, Is.EqualTo(BattleTime.Zero));
        }

        private static void Play(TurnQueue turns, string id, int time, int cost)
        {
            Start(turns, id, time);
            turns.RecordAction(Cost(cost));
            turns.EndTurn();
            Assert.That(turns.Now, Is.EqualTo(new BattleTime(time)));
        }

        private static string Ids(IEnumerable<TurnEntry> order) =>
            string.Join(" ", order.Select(t => t.CombatantId));

        [TestCase("z b y a", "e2 e1", "z e2 b e1 y a")]
        [TestCase("c b a", "e2 e1 e4 e3 boss", "c e2 b e1 a e4 e3 boss")]
        public void UnequalTeamsFollowOnlyTheirOrders(string heroes, string enemies, string expected)
        {
            var players = Roster(heroes.Split(' '));
            var foes = Roster(enemies.Split(' '));
            // Swap both deployments without changing either order. Leader is not a scheduling input.
            var other = Deploy(string.Join(" ", heroes.Split(' ').Reverse()),
                string.Join(" ", enemies.Split(' ').Reverse()));
            var turns = new TurnQueue(other, players, foes);
            Assert.That(Ids(turns.Order), Is.EqualTo(expected));
            Assert.That(turns.Order, Is.EqualTo(new TurnQueue(Deploy(heroes, enemies), players, foes).Order));
            Assert.That(turns.Order.All(t => t.ReadyAt.Equals(BattleTime.Zero)), Is.True);
            Assert.That(turns.Order.Select(t => t.RegistrationOrder),
                Is.EqualTo(Enumerable.Range(1, players.Length + foes.Length)));
            Array.Reverse(players);
            Array.Reverse(foes);
            Assert.That(Ids(turns.Order), Is.EqualTo(expected));
            Assert.That(Ids(new TurnQueue(other, players, foes).Order), Is.Not.EqualTo(expected));
        }

        [TestCase("h1 h1", "a b")]
        [TestCase("h1 h2", "a a")]
        [TestCase("h1", "a b")]
        [TestCase("h1 h2", "a")]
        [TestCase("h1 H2", "a b")]
        [TestCase("h1 h2", "a unknown")]
        [TestCase("h1 a", "h2 b")]
        [TestCase("h1 h2", "h1 b")]
        public void EachDeploymentMustBeRegisteredExactlyOnceOnItsOwnTeam(string heroes, string enemies)
        {
            var setup = Deploy("h1 h2", "a b");
            Assert.Throws<ArgumentException>(() =>
                new TurnQueue(setup, Roster(heroes.Split(' ')), Roster(enemies.Split(' '))));
        }

        [Test]
        public void RejectsMissingParticipantsAndInvalidSettings()
        {
            var heroes = Roster("hero");
            var enemies = Roster("enemy");
            Assert.Throws<ArgumentNullException>(() => new TurnQueue(null, heroes, enemies));
            Assert.Throws<ArgumentNullException>(() => new TurnQueue(Deploy(), null, enemies));
            Assert.Throws<ArgumentNullException>(() => new TurnQueue(Deploy(), heroes, null));
            Assert.Throws<ArgumentException>(() => new TurnQueue(Deploy(), heroes, Array.Empty<TurnParticipant>()));
            Assert.Throws<ArgumentException>(() => new TurnQueue(Deploy(), new TurnParticipant[1], enemies));
            foreach (string id in new[] { null, "", " ", "enemy " })
                Assert.Throws<ArgumentException>(() => new TurnParticipant(id));
            foreach (int bad in new[] { -1, 0 })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => Duel(speed: bad));
                Assert.Throws<ArgumentOutOfRangeException>(() => Duel(waiting: bad));
                Assert.Throws<ArgumentOutOfRangeException>(() => Duel(limit: bad));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => Duel(exchange: -1));
        }

        [Test]
        public void OnlySelectionMovesTheClockAndTheLastActionEndsTheTurn()
        {
            var turns = Duel();
            Start(turns, "hero", 0);
            turns.RecordAction(Cost(3));
            Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
            Assert.That(turns.ActionsRemaining, Is.EqualTo(1));
            Assert.That(turns.TurnCost, Is.EqualTo(new BattleTime(3)));
            Assert.That(turns.TryStartNext(), Is.False);
            turns.RecordAction(Cost(5));
            Assert.That(turns.ActiveId, Is.Null);
            Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
            Assert.Throws<InvalidOperationException>(() => turns.RecordAction(Cost(1)));
            Assert.Throws<InvalidOperationException>(() => turns.EndTurn());
            Assert.That(turns.Order[1].ReadyAt, Is.EqualTo(new BattleTime(8)));
            Play(turns, "enemy", 0, 9);
            Start(turns, "hero", 8);
            Assert.That(turns.ActionsRemaining, Is.EqualTo(2));
            Assert.That(turns.TurnCost, Is.EqualTo(BattleTime.Zero));
        }

        [Test]
        public void ShortTurnsCanRunConsecutively()
        {
            var turns = Duel();
            Play(turns, "hero", 0, 3);
            Play(turns, "enemy", 0, 8);
            Play(turns, "hero", 3, 3);
            Play(turns, "hero", 6, 3);
            Start(turns, "enemy", 8);
        }

        [TestCase(3, 11, 18, 11)]
        [TestCase(3, 12, 18, 12)]
        [TestCase(3, 18, 0, 13)]
        [TestCase(3, 0, 0, 13)]
        [TestCase(5, 18, 0, 15)]
        [TestCase(5, 10, 9, 15)]
        public void Decision170UsesOnlyFutureCooldownsAndAnIndependentCap(int cap, int first, int second, int ready)
        {
            var rules = new TurnRules(waitingCost: 7, enemyWaitingCap: cap);
            var turns = new TurnQueue(Deploy(), Roster("hero"), Roster("enemy"), rules);
            Play(turns, "hero", 0, 12);
            Play(turns, "enemy", 0, 10);
            Start(turns, "enemy", 10);
            var ends = new[] { second, first }.Where(n => n != 0).Select(n => new BattleTime(n)).ToArray();
            var order = turns.Order;
            var preview = turns.PreviewForcedEnd(ends);
            Assert.That(turns.Order, Is.EqualTo(order));
            Assert.That(preview.Single(t => t.IsPreview).ReadyAt, Is.EqualTo(new BattleTime(ready)));
            turns.EndForcedTurn(ends);
            MatchesPreview(turns, preview);
            if (ready >= 12) Start(turns, "hero", 12);
            else Start(turns, "enemy", ready);
        }

        [Test]
        public void ForcedWaitPreservesFractionalCooldownAndAddsNothingAfterAnAction()
        {
            var turns = Duel();
            Play(turns, "hero", 0, 20);
            Play(turns, "enemy", 0, 10);
            Start(turns, "enemy", 10);
            var ends = new[] { new BattleTime(32, 3), new BattleTime(10), new BattleTime(31, 3) };
            Assert.That(turns.PreviewForcedEnd(ends).Single(t => t.IsPreview).Remaining, Is.EqualTo(new BattleTime(1, 3)));
            turns.RecordAction(Cost(4));
            var preview = turns.PreviewForcedEnd(ends);
            turns.EndForcedTurn(ends);
            MatchesPreview(turns, preview);
            Assert.That(turns.Order[0].ReadyAt, Is.EqualTo(new BattleTime(14)));
        }

        [Test]
        public void PaidExchangeCanUseTheLastActionButCannotOverdrawTheBudget()
        {
            var rules = new TurnRules(exchangeActions: 2, exchangeCost: 0);
            var turns = new TurnQueue(Deploy(), Roster("hero"), Roster("enemy"), rules);
            Start(turns, "hero", 0);
            var preview = turns.PreviewExchange();
            turns.RecordExchange();
            MatchesPreview(turns, preview);
            Start(turns, "enemy", 0);
            turns.RecordAction(Cost(4));
            var order = turns.Order;
            Assert.Throws<InvalidOperationException>(() => turns.RecordExchange());
            Assert.Throws<InvalidOperationException>(() => turns.PreviewExchange());
            Assert.That(turns.Order, Is.EqualTo(order));
            Assert.That(turns.ActionsRemaining, Is.EqualTo(1));
            Assert.That(turns.ExchangesUsed, Is.Zero);
        }

        [TestCase("enemy", 4, "enemy")]
        [TestCase("hero", 4, "hero")]
        [TestCase("enemy", 3, "hero")]
        [TestCase("hero", 3, "enemy")]
        public void Decision147OrdersReadinessBeforeFreshRegistration(string early, int cost, string first)
        {
            string late = early == "hero" ? "enemy" : "hero";
            var turns = Duel();
            Play(turns, "hero", 0, early == "hero" ? 2 : 6);
            Play(turns, "enemy", 0, early == "enemy" ? 2 : 6);
            foreach (var t in turns.Order)
                TestContext.WriteLine($"start {t.CombatantId} readyAt={t.ReadyAt} registration={t.RegistrationOrder}");
            Play(turns, early, 2, 8);
            Play(turns, late, 6, cost);
            foreach (var t in turns.Order)
            {
                TestContext.WriteLine($"next  {t.CombatantId} readyAt={t.ReadyAt} registration={t.RegistrationOrder}");
                Assert.That(t.RegistrationOrder, Is.EqualTo(t.CombatantId == early ? 5 : 6));
                Assert.That(t.ReadyAt, Is.EqualTo(new BattleTime(t.CombatantId == early ? 10 : 6 + cost)));
            }
            Start(turns, first, 6 + cost);
            Assert.That(turns.Order[1].Remaining, Is.EqualTo(new BattleTime(4 - cost)));
        }

        [Test]
        public void ThreeWayTieIgnoresTeamAndInitialOrderEvenAfterRemoval()
        {
            var turns = new TurnQueue(Deploy("a z"), Roster("a", "z"), Roster("enemy"));
            Play(turns, "a", 0, 6);
            Play(turns, "enemy", 0, 4);
            Play(turns, "z", 0, 2);
            Play(turns, "z", 2, 8);
            Play(turns, "enemy", 4, 6);
            Play(turns, "a", 6, 4);
            Assert.That(Ids(turns.Order), Is.EqualTo("z enemy a"));
            Assert.That(turns.Remove("enemy"), Is.True);
            Assert.That(turns.Order.Select(t => t.RegistrationOrder), Is.EqualTo(new long[] { 7, 9 }));
            Start(turns, "z", 10);
            Assert.That(turns.Order[1].Remaining, Is.EqualTo(BattleTime.Zero));
        }

        private static TurnQueue KnightAtTen(int waiting = 3)
        {
            var turns = new TurnQueue(Deploy("knight mage", "archer boss"),
                Roster("knight", "mage"), Roster("archer", "boss"), waitingCost: waiting);
            Play(turns, "knight", 0, 10);
            Play(turns, "archer", 0, 15);
            Play(turns, "mage", 0, 17);
            Play(turns, "boss", 0, 20);
            Start(turns, "knight", 10);
            return turns;
        }

        private static void MatchesPreview(TurnQueue turns, IReadOnlyList<TurnEntry> preview)
        {
            var actual = turns.Order;
            Assert.That(preview[0].IsActive, Is.True);
            Assert.That(preview.Count(t => t.IsPreview), Is.EqualTo(1));
            Assert.That(actual.All(t => !t.IsActive && !t.IsPreview), Is.True);
            Assert.That(actual.Select(t => (t.CombatantId, t.ReadyAt, t.RegistrationOrder, t.Remaining)),
                Is.EqualTo(preview.Skip(1).Select(t => (t.CombatantId, t.ReadyAt, t.RegistrationOrder, t.Remaining))));
        }

        [TestCase(3, false, false, 13, "knight knight archer mage boss")]
        [TestCase(5, false, false, 15, "knight archer knight mage boss")]
        [TestCase(8, false, false, 18, "knight archer mage knight boss")]
        [TestCase(5, true, false, 18, "knight archer mage knight boss")]
        [TestCase(5, true, true, 21, "knight archer mage boss knight")]
        public void Decision148PreviewsExactlyOneProposedTurn(int selected, bool firstPlayed, bool exchange,
            int readyAt, string expected)
        {
            var turns = KnightAtTen();
            if (firstPlayed) turns.RecordAction(Cost(3));
            if (exchange) turns.RecordExchange();
            var before = turns.Order;
            Assert.That(before.Select(t => t.Remaining), Is.EqualTo(
                new[] { 0, 5, 7, 10 }.Select(n => new BattleTime(n))));
            var preview = turns.PreviewAction(Cost(selected));
            var proposed = preview.Single(t => t.IsPreview);
            Assert.That(Ids(preview), Is.EqualTo(expected));
            Assert.That(proposed.ReadyAt, Is.EqualTo(new BattleTime(readyAt)));
            Assert.That(proposed.Remaining, Is.EqualTo(new BattleTime(readyAt - 10)));
            Assert.That(proposed.RegistrationOrder, Is.EqualTo(9));
            Assert.That(turns.Order, Is.EqualTo(before));
            Assert.That(turns.Now.RemainingUntil(new BattleTime(60)), Is.EqualTo(new BattleTime(50)));
            turns.RecordAction(Cost(selected));
            if (!firstPlayed) turns.EndTurn();
            Assert.That(turns.Now, Is.EqualTo(new BattleTime(10)));
            MatchesPreview(turns, preview);
            if (readyAt == 13)
            {
                Start(turns, "knight", 13);
                Assert.That(turns.Order.Select(t => t.Remaining), Is.EqualTo(
                    new[] { 0, 2, 4, 7 }.Select(n => new BattleTime(n))));
                Assert.That(turns.Now.RemainingUntil(new BattleTime(60)), Is.EqualTo(new BattleTime(47)));
                Assert.That(turns.Now.RemainingUntil(new BattleTime(12)), Is.EqualTo(BattleTime.Zero));
            }
        }

        [TestCase(3, false, 0, 13)]
        [TestCase(3, true, 0, 16)]
        [TestCase(3, false, 1, 14)]
        [TestCase(3, true, 1, 17)]
        [TestCase(3, false, 2, 19)]
        [TestCase(5, false, 0, 15)]
        [TestCase(5, true, 0, 18)]
        [TestCase(5, false, 1, 14)]
        [TestCase(5, true, 1, 17)]
        [TestCase(5, false, 2, 19)]
        public void Decision171ChargesExchangeOnceAndWaitOnlyWithoutAnAction(int waiting, bool exchange,
            int actions, int readyAt)
        {
            var turns = KnightAtTen(waiting);
            if (exchange)
            {
                var proposed = turns.PreviewExchange();
                turns.RecordExchange();
                Assert.That(turns.PreviewEnd(), Is.EqualTo(proposed));
                Assert.That(turns.ActionsRemaining, Is.EqualTo(2));
                Assert.That(turns.TurnCost, Is.EqualTo(new BattleTime(3)));
                Assert.Throws<InvalidOperationException>(() => turns.RecordExchange());
                Assert.Throws<InvalidOperationException>(() => turns.PreviewExchange());
            }
            if (actions > 0) turns.RecordAction(Cost(4));
            var preview = actions == 2 ? turns.PreviewAction(Cost(5)) : turns.PreviewEnd();
            if (actions == 2) turns.RecordAction(Cost(5));
            else turns.EndTurn();
            MatchesPreview(turns, preview);
            Assert.That(turns.Order.Single(t => t.CombatantId == "knight").ReadyAt, Is.EqualTo(new BattleTime(readyAt)));
        }

        [Test]
        public void OnlyCardCostsScaleWithSpeedAndExchangeResetsWithTheTurn()
        {
            var turns = Duel(speed: 125, waiting: 5, exchange: 2, limit: 1);
            Start(turns, "hero", 0);
            turns.RecordExchange();
            turns.EndTurn();
            Start(turns, "enemy", 0);
            turns.RecordAction(Cost(10));
            Assert.That(turns.ActiveId, Is.Null);
            Start(turns, "hero", 7);
            turns.RecordExchange();
            var preview = turns.PreviewAction(Cost(10));
            turns.RecordAction(Cost(10));
            MatchesPreview(turns, preview);
            Assert.That(turns.Order[0].ReadyAt, Is.EqualTo(new BattleTime(10)));
            Assert.That(turns.Order[1].ReadyAt, Is.EqualTo(new BattleTime(17)));
        }

        [Test]
        public void CurrentCardLevelAndOnlyTheConfiguredUnitsSpeedAffectTime()
        {
            var data = CatalogFixture.Json();
            data["heroes"][0]["speed"] = 125;
            var (catalog, _) = CatalogFixture.Read(data);
            var hero = catalog.Units["aldric"];
            var blade = catalog.Units["blade"];
            var turns = new TurnQueue(Deploy(hero.Id, "bandit"),
                new[] { new TurnParticipant(hero.Id, hero.Speed) }, new[] { new TurnParticipant("bandit", blade.Speed) });
            var card = catalog.Cards["brace"];
            Start(turns, hero.Id, 0);
            var baseCost = turns.PreviewAction(card.AtLevel(1)).Single(t => t.IsPreview);
            var upgraded = turns.PreviewAction(card.AtLevel(3));
            Assert.That(baseCost.ReadyAt, Is.EqualTo(new BattleTime(12, 5)));
            Assert.That(upgraded.Single(t => t.IsPreview).ReadyAt, Is.EqualTo(new BattleTime(8, 5)));
            turns.RecordAction(card.AtLevel(3));
            turns.EndTurn();
            MatchesPreview(turns, upgraded);
            Play(turns, "bandit", 0, 10);
            Assert.That(turns.Order[1].ReadyAt, Is.EqualTo(new BattleTime(10)));
        }

        [Test]
        public void ThirdsAddAcrossActionsAndTurnsAndTieByRegistration()
        {
            var turns = Duel(speed: 300);
            Start(turns, "hero", 0);
            turns.RecordAction(Cost(1));
            turns.RecordAction(Cost(1));
            Play(turns, "enemy", 0, 1);
            Assert.That(turns.TryStartNext(), Is.True);
            Assert.That(turns.Now, Is.EqualTo(new BattleTime(2, 3)));
            Assert.That(turns.Order[1].Remaining, Is.EqualTo(new BattleTime(1, 3)));
            var preview = turns.PreviewAction(Cost(1));
            turns.RecordAction(Cost(1));
            turns.EndTurn();
            MatchesPreview(turns, preview);
            Start(turns, "enemy", 1);
        }

        [Test]
        public void NearlyIdenticalTimesStillBeatEarlierRegistration()
        {
            // The first actor spends just over 100. Rounding either to double would produce a tie.
            var turns = new TurnQueue(Deploy(),
                new[] { new TurnParticipant("hero", int.MaxValue - 2) },
                new[] { new TurnParticipant("enemy", int.MaxValue - 1) });
            Play(turns, "hero", 0, int.MaxValue - 1);
            Play(turns, "enemy", 0, int.MaxValue);
            Assert.That(turns.TryStartNext(), Is.True);
            Assert.That(turns.ActiveId, Is.EqualTo("enemy"));
            Assert.That(turns.Order[1].Remaining,
                Is.EqualTo(new BattleTime(100, (long)(int.MaxValue - 2) * (int.MaxValue - 1))));
        }

        [Test]
        public void RegistrationCannotWrapOrPartiallyCommitTheLastAction()
        {
            var turns = Duel();
            // Reach the boundary without a production setter or simulating 2^63 turns.
            var field = typeof(TurnQueue).GetField("lastRegistration", BindingFlags.Instance | BindingFlags.NonPublic);
            field.SetValue(turns, long.MaxValue - 1);
            Play(turns, "hero", 0, 3);
            Assert.That(turns.Order[1].RegistrationOrder, Is.EqualTo(long.MaxValue));
            Start(turns, "enemy", 0);
            turns.RecordAction(Cost(4));
            var before = turns.Order;
            Assert.Throws<OverflowException>(() => turns.PreviewAction(Cost(5)));
            Assert.Throws<OverflowException>(() => turns.RecordAction(Cost(5)));
            Assert.Throws<OverflowException>(() => turns.EndTurn());
            Assert.That(turns.Order, Is.EqualTo(before));
            Assert.That(turns.ActionsRemaining, Is.EqualTo(1));
            Assert.That(turns.TurnCost, Is.EqualTo(new BattleTime(4)));
            Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
        }

        [Test]
        public void RemovedActiveAndPendingTurnsNeverReturnAndEmptySelectionIsSafe()
        {
            var turns = Duel();
            Play(turns, "hero", 0, 6);
            Start(turns, "enemy", 0);
            turns.RecordAction(Cost(2));
            Assert.That(turns.Remove("missing"), Is.False);
            Assert.That(turns.Remove("enemy"), Is.True);
            Assert.That(turns.Remove("enemy"), Is.False);
            Assert.That(turns.ActiveId, Is.Null);
            Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
            Assert.Throws<InvalidOperationException>(() => turns.EndTurn());
            Play(turns, "hero", 6, 4);
            Assert.That(turns.Order.Single().RegistrationOrder, Is.EqualTo(4));
            Assert.That(turns.Remove("hero"), Is.True);
            Assert.That(turns.Order, Is.Empty);
            Assert.That(turns.TryStartNext(), Is.False);
            Assert.That(turns.Now, Is.EqualTo(new BattleTime(6)));
            Assert.Throws<InvalidOperationException>(() => turns.PreviewEnd());
            Assert.Throws<InvalidOperationException>(() => turns.RecordExchange());
        }

        [Test]
        public void InvalidOperationsAndPendingRemovalLeaveActiveProgressIntact()
        {
            var turns = Duel();
            Assert.Throws<InvalidOperationException>(() => turns.PreviewAction(Cost(1)));
            Assert.Throws<InvalidOperationException>(() => turns.RecordAction(Cost(1)));
            Start(turns, "hero", 0);
            turns.RecordAction(Cost(3));
            Assert.Throws<ArgumentOutOfRangeException>(() => turns.RecordAction(default));
            Assert.Throws<ArgumentOutOfRangeException>(() => turns.PreviewAction(Cost(-1)));
            Assert.That(turns.Remove("enemy"), Is.True);
            Assert.That(turns.ActionsRemaining, Is.EqualTo(1));
            Assert.That(turns.TryStartNext(), Is.False);
            turns.EndTurn();
            Assert.That(turns.Order.Single().RegistrationOrder, Is.EqualTo(3));
            Start(turns, "hero", 3);
        }

        [Test, Category("Randomness")]
        public void ReplacingAndCancellingPreviewsLeavesCardsClockRegistrationAndRandomnessAlone()
        {
            var random = BattleRandom.FromSeed(42);
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var hero = HeroCards.Deal(catalog, team.Decks, team.Inventory, random)["aldric"];
            var hand = hero.Hand.ToArray();
            var draw = hero.DrawPile.ToArray();
            var state = random.Capture().Serialize();
            var turns = new TurnQueue(Deploy("aldric"), Roster("aldric"), Roster("enemy"));
            Start(turns, "aldric", 0);
            var before = turns.Order;
            var expected = before.ToArray();
            var selected = hand[0].Definition.AtLevel(hand[0].Copy.Level);
            var original = turns.PreviewAction(selected);
            Assert.Throws<NotSupportedException>(() => ((IList<TurnEntry>)original).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<TurnEntry>)before).Clear());
            for (int i = 0; i < 100; i++)
            {
                var card = hand[i % hand.Length];
                turns.PreviewAction(card.Definition.AtLevel(card.Copy.Level));
                turns.PreviewExchange();
                turns.PreviewEnd();
                Assert.That(turns.Order, Is.EqualTo(expected));
                Assert.That(turns.PreviewAction(selected), Is.EqualTo(original));
            }
            Assert.That(turns.Now, Is.EqualTo(BattleTime.Zero));
            Assert.That(turns.ActionsRemaining, Is.EqualTo(2));
            Assert.That(turns.TurnCost, Is.EqualTo(BattleTime.Zero));
            Assert.That(hero.Hand, Is.EqualTo(hand));
            Assert.That(hero.DrawPile, Is.EqualTo(draw));
            Assert.That(hero.Graveyard, Is.Empty);
            Assert.That(hero.Exhausted, Is.Empty);
            Assert.That(hero.ExchangeUsed, Is.False);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(state));
            turns.RecordAction(selected);
            turns.EndTurn();
            MatchesPreview(turns, original);
            Assert.That(turns.Order.Last().RegistrationOrder, Is.EqualTo(3));
            Assert.That(before, Is.EqualTo(expected));
        }

        [Test]
        public void ReplayWithExtraPreviewsPreservesEveryRegistrationAndTime()
        {
            var normal = Duel(speed: 173);
            var replay = Duel(speed: 173);
            for (int i = 0; i < 128; i++)
            {
                foreach (var turns in new[] { normal, replay })
                {
                    Assert.That(turns.TryStartNext(), Is.True);
                    if (turns == replay)
                    {
                        turns.PreviewEnd();
                        turns.PreviewAction(Cost(int.MaxValue));
                    }
                    if (turns.ActiveId == "hero" && i % 7 == 0) turns.RecordExchange();
                    if (i % 5 != 0) turns.RecordAction(Cost(i % 11 + 1));
                    if (turns == replay) turns.PreviewEnd();
                    turns.EndTurn();
                }
                Assert.That(replay.Order, Is.EqualTo(normal.Order));
                Assert.That(replay.Now, Is.EqualTo(normal.Now));
                Assert.That(replay.Order.Max(t => t.RegistrationOrder), Is.EqualTo(i + 3));
            }
        }
    }
}

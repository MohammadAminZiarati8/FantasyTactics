using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.Rules.Tests
{
    [Category("Cards"), Category("Randomness")]
    public sealed class CardCyclingTests
    {
        private BattleCatalog catalog;
        private StarterTeam team;
        private BattleRandom random;

        [OneTimeSetUp]
        public void ReadContent() => (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());

        [SetUp]
        public void ResetSeed() => random = BattleRandom.FromSeed(42);

        private IReadOnlyDictionary<string, HeroCards> Deal(BattleCatalog rules = null) =>
            HeroCards.Deal(rules ?? catalog, team.Decks, team.Inventory, random);

        private static string Ids(IEnumerable<BattleCard> cards) =>
            string.Join(" ", cards.Select(c => c.Copy.CopyId));

        private static string State(HeroCards hero) =>
            $"hand [{Ids(hero.Hand)}] draw [{Ids(hero.DrawPile.Reverse())}] " +
            $"grave [{Ids(hero.Graveyard)}] exhaust [{Ids(hero.Exhausted)}] exchanged {hero.ExchangeUsed}";

        private static void Counts(HeroCards hero, int hand, int draw, int graveyard, int exhausted = 0) =>
            Assert.That((hero.Hand.Count, hero.DrawPile.Count, hero.Graveyard.Count, hero.Exhausted.Count),
                Is.EqualTo((hand, draw, graveyard, exhausted)), State(hero));

        private static void SpendTwo(HeroCards hero)
        {
            Assert.That(hero.TryConsume(hero.Hand[0].InstanceId, CardUse.NormalMove), Is.True);
            Assert.That(hero.TryConsume(hero.Hand[0].InstanceId), Is.True);
        }

        [Test]
        public void DealFollowsTeamOrderAndOnlyUsesTheShuffleStream()
        {
            var heroes = Deal();
            // PCG reference, seed 42, sequence 54. First four of each shuffled deck are dealt.
            var expected = new[]
            {
                "a04 a05 a11 a08 a12 a03 a06 a01 a07 a09 a10 a02",
                "l02 l09 l08 l04 l11 l01 l10 l07 l03 l05 l12 l06",
                "t02 t05 t12 t08 t07 t03 t01 t10 t11 t04 t06 t09"
            };
            for (int i = 0; i < team.Decks.Count; i++)
            {
                var hero = heroes[team.Decks[i].HeroId];
                Counts(hero, 4, 8, 0);
                Assert.That(hero.HandSize, Is.EqualTo(4));
                Assert.That(hero.ExchangeUsed, Is.False);
                Assert.That(Ids(hero.Hand.Concat(hero.DrawPile.Reverse())), Is.EqualTo(expected[i]));
            }
            Assert.That(random.Capture().Serialize(), Is.EqualTo(
                "1:1:1:000000000000002a:2b421fd940840365:c8faef12c5590254:799ed76d5e8400b0"));
        }

        [Test]
        public void FourthTurnRecyclesImmediatelyAndFifthSpendsStayOutOfTheDrawPile()
        {
            var heroes = Deal();
            var hero = heroes["aldric"];
            var lyra = State(heroes["lyra"]);
            var thorgar = State(heroes["thorgar"]);
            var afterDeal = random.Capture().Serialize();
            TestContext.WriteLine($"Seed 42, aldric, draw order first to last. Start {State(hero)}");
            for (int turn = 1; turn <= 5; turn++)
            {
                var spent = hero.Hand.Take(2).ToArray();
                var kept = hero.Hand.Skip(2).ToArray();
                var next = hero.DrawPile.Reverse().Take(2).ToArray();
                SpendTwo(hero);
                Assert.That(hero.Hand, Is.EqualTo(kept));
                Assert.That(hero.Graveyard.TakeLast(2), Is.EqualTo(spent));
                TestContext.WriteLine($"Turn {turn} spent {State(hero)}");
                if (turn == 1) Counts(hero, 2, 8, 2);
                hero.EndTurn();
                TestContext.WriteLine($"Turn {turn} end   {State(hero)}");
                Assert.That(hero.Hand, Is.EqualTo(kept.Concat(next)));
                if (turn < 4)
                {
                    Counts(hero, 4, 8 - 2 * turn, 2 * turn);
                    Assert.That(random.Capture().Serialize(), Is.EqualTo(afterDeal));
                }
                if (turn == 4)
                {
                    Counts(hero, 4, 8, 0);
                    Assert.That(Ids(hero.DrawPile.Reverse()), Is.EqualTo("a05 a06 a03 a01 a08 a12 a04 a11"));
                    Assert.That(random.Capture().Serialize(), Is.EqualTo(
                        "1:1:1:000000000000002a:1495d8e383c09cd0:c8faef12c5590254:799ed76d5e8400b0"));
                }
                if (turn == 5)
                {
                    Counts(hero, 4, 6, 2);
                    Assert.That(hero.Graveyard, Is.EqualTo(spent));
                    Assert.That(hero.DrawPile.Concat(hero.Hand).Intersect(spent), Is.Empty);
                }
                Assert.That(State(heroes["lyra"]), Is.EqualTo(lyra));
                Assert.That(State(heroes["thorgar"]), Is.EqualTo(thorgar));
            }
        }

        [Test]
        public void RefillCrossesTheLastDrawAndKeepsBothOriginalCards()
        {
            var hero = Deal()["aldric"];
            for (int i = 0; i < 3; i++)
            {
                SpendTwo(hero);
                hero.EndTurn();
            }
            Assert.That(hero.TryConsume(hero.Hand[0].InstanceId, CardUse.NormalMove), Is.True);
            hero.EndTurn();
            SpendTwo(hero);
            Counts(hero, 2, 1, 9);
            var kept = hero.Hand.ToArray();
            var last = hero.DrawPile.Single();
            var recycled = hero.Graveyard.ToArray();
            hero.EndTurn();
            Counts(hero, 4, 8, 0);
            Assert.That(hero.Hand.Take(3), Is.EqualTo(kept.Append(last)));
            Assert.That(hero.DrawPile.Append(hero.Hand[3]), Is.EquivalentTo(recycled));
            Assert.That(Ids(hero.Hand), Is.EqualTo("a09 a10 a02 a08"));
            Assert.That(Ids(hero.DrawPile.Reverse()), Is.EqualTo("a06 a12 a04 a01 a11 a05 a07 a03"));
        }

        [Test]
        public void NormalMoveLeavesAVacancyUntilTurnEndAndAnIdleTurnChangesNothing()
        {
            var hero = Deal()["aldric"];
            var hand = hero.Hand.ToArray();
            var top = hero.DrawPile.Last();
            Assert.That(hero.TryConsume(hand[1].InstanceId, CardUse.NormalMove), Is.True);
            Counts(hero, 3, 8, 1);
            Assert.That(hero.Graveyard.Single(), Is.SameAs(hand[1]));
            hero.EndTurn();
            Counts(hero, 4, 7, 1);
            Assert.That(hero.Hand, Is.EqualTo(new[] { hand[0], hand[2], hand[3], top }));
            string before = State(hero);
            string rng = random.Capture().Serialize();
            hero.EndTurn();
            Assert.That(State(hero), Is.EqualTo(before));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(rng));
        }

        [Test]
        public void MoveThenAttackSelectsFromTheRemainingHandAndLeavesBothAlliesUntouched()
        {
            var heroes = Deal();
            var hero = heroes["aldric"];
            string lyra = State(heroes["lyra"]);
            string thorgar = State(heroes["thorgar"]);
            var hand = hero.Hand.ToArray();
            Assert.That(hero.TryConsume(hand[1].InstanceId, CardUse.NormalMove), Is.True);
            Assert.That(hero.Hand, Is.EqualTo(new[] { hand[0], hand[2], hand[3] }));
            Assert.That(hand[0].Definition.Effect, Is.EqualTo(CardEffect.Melee));
            Assert.That(hero.TryConsume(hand[0].InstanceId), Is.True);
            Assert.That(hero.Graveyard, Is.EqualTo(new[] { hand[1], hand[0] }));
            Counts(hero, 2, 8, 2);
            hero.EndTurn();
            Counts(hero, 4, 6, 2);
            Assert.That(State(heroes["lyra"]), Is.EqualTo(lyra));
            Assert.That(State(heroes["thorgar"]), Is.EqualTo(thorgar));
        }

        [Test]
        public void ExchangeAfterMovingReplacesOnlyTheSelectedSlotAndTheNewCardCanBeSpent()
        {
            var hero = Deal()["aldric"];
            var hand = hero.Hand.ToArray();
            var replacement = hero.DrawPile.Last();
            var next = hero.DrawPile.Reverse().Skip(1).Take(2).ToArray();
            Assert.That(hero.TryConsume(hand[0].InstanceId, CardUse.NormalMove), Is.True);
            Assert.That(hero.TryExchange(hand[2].InstanceId), Is.True);
            Counts(hero, 3, 7, 2);
            Assert.That(hero.Hand, Is.EqualTo(new[] { hand[1], replacement, hand[3] }));
            Assert.That(hero.ExchangeUsed, Is.True);
            Assert.That(hero.TryConsume(replacement.InstanceId), Is.True);
            Counts(hero, 2, 7, 3);
            Assert.That(hero.Graveyard, Is.EqualTo(new[] { hand[0], hand[2], replacement }));
            hero.EndTurn();
            Counts(hero, 4, 5, 3);
            Assert.That(hero.Hand, Is.EqualTo(new[] { hand[1], hand[3], next[0], next[1] }));
            Assert.That(hero.ExchangeUsed, Is.False);
            Assert.That(hero.TryExchange(hand[1].InstanceId), Is.True);
        }

        [Test]
        public void SecondExchangeCannotTriggerReshuffleUntilThisHeroEndsTheTurn()
        {
            var heroes = Deal();
            var hero = heroes["aldric"];
            for (int i = 0; i < 3; i++)
            {
                SpendTwo(hero);
                hero.EndTurn();
            }
            Assert.That(hero.TryExchange(hero.Hand[0].InstanceId), Is.True);
            Counts(hero, 4, 1, 7);
            var before = State(hero);
            var rng = random.Capture().Serialize();
            var lyra = heroes["lyra"];
            Assert.That(lyra.TryExchange(lyra.Hand[0].InstanceId), Is.True);
            lyra.EndTurn();
            Assert.That(hero.TryExchange(hero.Hand[1].InstanceId), Is.False);
            Assert.That(State(hero), Is.EqualTo(before));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(rng));

            hero.EndTurn();
            var last = hero.DrawPile.Single();
            var exchanged = hero.Hand[1];
            Assert.That(hero.TryExchange(exchanged.InstanceId), Is.True);
            Counts(hero, 4, 8, 0);
            Assert.That(hero.Hand[1], Is.SameAs(last));
            Assert.That(hero.DrawPile, Does.Contain(exchanged));
            Assert.That(random.Capture().Serialize(), Is.Not.EqualTo(rng));
        }

        [Test]
        public void InvalidUsesAndCopiesOutsideThisHandAreRejectedBeforeAnyMutation()
        {
            var heroes = Deal();
            var hero = heroes["aldric"];
            var used = hero.Hand[0];
            Assert.That(hero.TryConsume(used.InstanceId), Is.True);
            var before = State(hero);
            var rng = random.Capture().Serialize();
            foreach (int id in new[] { -1, 0, int.MaxValue, used.InstanceId,
                hero.DrawPile.Last().InstanceId, heroes["lyra"].Hand[0].InstanceId })
            {
                Assert.That(hero.TryConsume(id), Is.False);
                Assert.That(hero.TryExchange(id), Is.False);
            }
            Assert.That(hero.TryConsume(hero.Hand[0].InstanceId, (CardUse)99), Is.False);
            Assert.That(State(hero), Is.EqualTo(before));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(rng));
            Assert.That(hero.TryExchange(hero.Hand[0].InstanceId), Is.True);
        }

        [Test]
        public void ConfigurableHandSizeAlsoWorksWithEditedDecks()
        {
            var edited = new BattleCatalog(catalog.Cards.Values, catalog.Units.Values, deckSize: 10);
            var decks = team.Decks.Select(d => new HeroDeck(d.HeroId, d.Cards.Take(10))).ToArray();
            foreach (var hero in HeroCards.Deal(edited, decks, team.Inventory, random, handSize: 5).Values)
            {
                Counts(hero, 5, 5, 0);
                SpendTwo(hero);
                hero.EndTurn();
                Counts(hero, 5, 3, 2);
            }
            var largerHands = HeroCards.Deal(catalog, team.Decks, team.Inventory, random, handSize: 5);
            foreach (var hero in largerHands.Values)
                Counts(hero, 5, 7, 0);
        }

        [Test]
        public void InvalidTeamAndHandSizeFailBeforeTheFirstShuffle()
        {
            var before = random.Capture().Serialize();
            foreach (int size in new[] { -1, 0, 13 })
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    HeroCards.Deal(catalog, team.Decks, team.Inventory, random, size));
            Assert.Throws<ArgumentException>(() =>
                HeroCards.Deal(catalog, team.Decks, team.Inventory.Where(c => c.CopyId != "t12"), random));
            Assert.Throws<ArgumentNullException>(() => HeroCards.Deal(catalog, team.Decks, team.Inventory, null));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(before));
        }

        private static BattleCatalog WithExhaust(params string[] baseIds)
        {
            var json = CatalogFixture.Json();
            foreach (var card in json["cards"])
                if ((string)card["access"] != "Enemy" &&
                    (baseIds.Length == 0 || baseIds.Contains((string)card["id"])))
                    card["afterUse"] = "Exhaust";
            return CatalogFixture.Read(json).Catalog;
        }

        [Test]
        public void ExhaustIsPerCopyAndLastsOnlyForThisBattle()
        {
            var rules = WithExhaust("sword_cut");
            var deck = team.Decks[0].Cards.ToArray();
            var inventory = team.Inventory.ToArray();
            var first = Deal(rules)["aldric"];
            var sword = first.Hand.Single(c => c.Copy.BaseId == "sword_cut");
            Assert.That(first.TryConsume(sword.InstanceId), Is.True);
            Assert.That(first.TryConsume(first.Hand[0].InstanceId), Is.True);
            first.EndTurn();
            Counts(first, 4, 6, 1, 1);
            var other = first.Hand.Single(c => c.Copy.BaseId == sword.Copy.BaseId);
            Assert.That(other.Copy.CopyId, Is.Not.EqualTo(sword.Copy.CopyId));
            Assert.That(first.TryConsume(sword.InstanceId), Is.False);
            Assert.That(first.TryExchange(sword.InstanceId), Is.False);
            Assert.That(first.TryConsume(other.InstanceId), Is.True);
            first.EndTurn();
            for (int i = 0; i < 10; i++)
            {
                SpendTwo(first);
                first.EndTurn();
                Assert.That(first.Exhausted, Is.EqualTo(new[] { sword, other }));
                Assert.That(first.Hand.Concat(first.DrawPile).Concat(first.Graveyard)
                    .Any(c => c.Copy.BaseId == sword.Copy.BaseId), Is.False);
            }
            Assert.That(team.Decks[0].Cards, Is.EqualTo(deck));
            Assert.That(team.Inventory, Is.EqualTo(inventory));
            var fresh = Deal(rules)["aldric"];
            Counts(fresh, 4, 8, 0);
            Assert.That(fresh.Hand.Concat(fresh.DrawPile).Select(c => c.Copy), Is.EquivalentTo(deck));
        }

        [Test]
        public void TwoLevelsInTheSameHandKeepTheirOwnCopyAndBattleIdentity()
        {
            var upgraded = new CardCopy("spare", "brace", 2);
            var original = team.Decks[0].Cards[0];
            var edited = new HeroDeck("aldric", team.Decks[0].Cards.Take(11).Append(upgraded));
            var hero = HeroCards.Deal(WithExhaust("brace"), new[] { edited }, team.Inventory.Append(upgraded),
                random, handSize: 12)["aldric"];
            var first = hero.Hand.Single(c => c.Copy == original);
            var second = hero.Hand.Single(c => c.Copy == upgraded);
            Assert.That(first.Definition, Is.SameAs(second.Definition));
            Assert.That(first.InstanceId, Is.Not.EqualTo(second.InstanceId));
            Assert.That(hero.TryConsume(second.InstanceId), Is.True);
            Assert.That(hero.Exhausted.Single().Copy, Is.SameAs(upgraded));
            Assert.That(hero.TryConsume(first.InstanceId, CardUse.NormalMove), Is.True);
            hero.EndTurn();
            Counts(hero, 11, 0, 0, 1);
            Assert.That(hero.Hand.Last(), Is.SameAs(first));
        }

        [Test]
        public void MovementAndExchangeAlwaysDiscardEvenIfTheAbilityExhausts()
        {
            var hero = Deal(WithExhaust())["aldric"];
            var hand = hero.Hand.ToArray();
            Assert.That(hero.TryConsume(hand[0].InstanceId, CardUse.NormalMove), Is.True);
            Assert.That(hero.TryExchange(hand[1].InstanceId), Is.True);
            Assert.That(hero.Graveyard, Is.EqualTo(hand.Take(2)));
            Assert.That(hero.Exhausted, Is.Empty);
        }

        [Test]
        public void DepletedPilesStopRefillAndCannotExchangeACardForItself()
        {
            var hero = Deal(WithExhaust())["lyra"];
            var rng = random.Capture().Serialize();
            for (int i = 0; i < 8; i++)
            {
                Assert.That(hero.TryConsume(hero.Hand[0].InstanceId), Is.True);
                hero.EndTurn();
            }
            Counts(hero, 4, 0, 0, 8);
            var before = State(hero);
            Assert.That(hero.TryExchange(hero.Hand[0].InstanceId), Is.False);
            Assert.That(State(hero), Is.EqualTo(before));
            foreach (var card in hero.Hand.ToArray())
            {
                Assert.That(hero.TryConsume(card.InstanceId), Is.True);
                hero.EndTurn();
            }
            hero.EndTurn();
            Counts(hero, 0, 0, 0, 12);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(rng));
        }

        [Test]
        public void EmptyDrawCanRecycleALaterDiscardAndSingletonsUseNoRandomness()
        {
            var hero = HeroCards.Deal(catalog, team.Decks, team.Inventory, random, handSize: 12)["aldric"];
            var rng = random.Capture().Serialize();
            var first = hero.Hand[0];
            var second = hero.Hand[1];
            Assert.That(hero.TryConsume(first.InstanceId), Is.True);
            Counts(hero, 11, 0, 1);
            Assert.That(hero.TryExchange(second.InstanceId), Is.True);
            Counts(hero, 11, 1, 0);
            Assert.That(hero.Hand[0], Is.SameAs(first));
            Assert.That(hero.DrawPile.Single(), Is.SameAs(second));
            hero.EndTurn();
            Counts(hero, 12, 0, 0);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(rng));
        }

        private void AssertConserved(IReadOnlyDictionary<string, HeroCards> dealt)
        {
            var ids = new HashSet<int>();
            foreach (var deck in team.Decks)
            {
                var hero = dealt[deck.HeroId];
                var cards = hero.Hand.Concat(hero.DrawPile).Concat(hero.Graveyard).Concat(hero.Exhausted).ToArray();
                Assert.That(cards.Select(c => c.Copy), Is.EquivalentTo(deck.Cards));
                foreach (var card in cards)
                {
                    Assert.That(ids.Add(card.InstanceId), Is.True, card.Copy.CopyId);
                    Assert.That(card.Definition.Id, Is.EqualTo(card.Copy.BaseId));
                }
            }
            Assert.That(ids.Count, Is.EqualTo(36));
        }

        [Test]
        public void InterleavedTurnsReplayEveryPileAndConserveAllThirtySixCopiesAtEveryStep()
        {
            var rules = WithExhaust("brace", "guard", "bolt", "quick_shot");
            var otherRandom = BattleRandom.Restore(BattleRandomState.Deserialize(random.Capture().Serialize()));
            var original = Deal(rules);
            var replay = HeroCards.Deal(rules, team.Decks, team.Inventory.Reverse(), otherRandom);
            for (int turn = 0; turn < 48; turn++)
            {
                string id = team.Decks[turn % 3].HeroId;
                var hero = original[id];
                var copy = replay[id];
                void Check()
                {
                    AssertConserved(original);
                    Assert.That(State(copy), Is.EqualTo(State(hero)));
                    Assert.That(otherRandom.Capture().Serialize(), Is.EqualTo(random.Capture().Serialize()));
                }
                Check();
                int play = hero.Hand[0].InstanceId;
                Assert.That(hero.TryConsume(play), Is.True);
                Assert.That(copy.TryConsume(play), Is.True);
                Check();
                if (turn % 2 == 0)
                {
                    int exchange = hero.Hand[1].InstanceId;
                    Assert.That(hero.TryExchange(exchange), Is.True);
                    Assert.That(copy.TryExchange(exchange), Is.True);
                    Check();
                }
                int move = hero.Hand[2].InstanceId;
                Assert.That(hero.TryConsume(move, CardUse.NormalMove), Is.True);
                Assert.That(copy.TryConsume(move, CardUse.NormalMove), Is.True);
                Check();
                hero.EndTurn();
                copy.EndTurn();
                Check();
            }
        }
    }
}

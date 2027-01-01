using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Game.Rules.Tests
{
    [Category("Cards")]
    public sealed class CardsTests
    {
        private BattleCatalog catalog;
        private StarterTeam team;

        [OneTimeSetUp]
        public void ReadContent()
        {
            (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
        }

        [Test]
        public void ThreeIndependentDecksUseAllThirtySixCopiesOnce()
        {
            Assert.That(team.Decks.Select(d => d.HeroId), Is.EqualTo(new[] { "aldric", "lyra", "thorgar" }));
            var slots = team.Decks.SelectMany(d => d.Cards).ToArray();
            Assert.That(slots.Length, Is.EqualTo(36));
            Assert.That(slots.Select(c => c.CopyId).Distinct().Count(), Is.EqualTo(36));
            Assert.That(slots.Select(c => c.CopyId), Is.EquivalentTo(team.Inventory.Select(c => c.CopyId)));
            Assert.That(slots.All(c => c.Level == 1), Is.True);
            Assert.That(team.Inventory.Count(c => c.BaseId == team.SharedUniversalId), Is.EqualTo(3));

            foreach (var deck in team.Decks)
            {
                var definitions = deck.Cards.Select(c => catalog.Cards[c.BaseId]).ToArray();
                var groups = definitions.GroupBy(c => c.Id).ToArray();
                TestContext.WriteLine(deck.HeroId + " " + string.Join(", ", groups.Select(g =>
                    $"{g.Key} x{g.Count()} {g.First().Access} {g.First().Rarity}")));
                Assert.That(definitions.Count(c => c.Id == team.SharedUniversalId), Is.EqualTo(1));
                Assert.That(groups.Length, Is.EqualTo(8));
                int[] Counts(CardAccess access) =>
                    groups.Where(g => g.First().Access == access).Select(g => g.Count()).ToArray();
                Assert.That(Counts(CardAccess.Universal), Is.EquivalentTo(new[] { 1, 1 }));
                Assert.That(Counts(CardAccess.Class), Is.EquivalentTo(new[] { 2, 2, 2, 1 }));
                Assert.That(Counts(CardAccess.Unique), Is.EquivalentTo(new[] { 2, 1 }));
                Assert.That(definitions.Count(c => c.Rarity == CardRarity.Common), Is.EqualTo(6));
                Assert.That(definitions.Count(c => c.Rarity == CardRarity.Uncommon), Is.EqualTo(5));
                var rare = definitions.Single(c => c.Rarity == CardRarity.Rare);
                Assert.That(rare.Access, Is.EqualTo(CardAccess.Unique));
                Assert.That(rare.Requirement, Is.EqualTo(deck.HeroId));
            }
        }

        [Test, Category("Board"), Category("Combat")]
        public void M1UnitsHaveFullVitalsAndIndependentMovementAndCardCosts()
        {
            Assert.That(catalog.Units.Keys, Is.EquivalentTo(new[] { "aldric", "lyra", "thorgar", "blade", "bow" }));
            foreach (var unit in catalog.Units.Values)
            {
                Assert.That(unit.Speed, Is.EqualTo(100));
                Assert.That(unit.Facing, Is.EqualTo(unit.Team == Team.Player ? Facing.North : Facing.South));
                Assert.That(unit.Vitals.IsAlive, Is.True);
                Assert.That(unit.Vitals.Hp, Is.EqualTo(unit.Vitals.MaxHp));
                Assert.That(unit.Vitals.ShieldLimit, Is.EqualTo(unit.Vitals.MaxHp / 2));
                Assert.That(unit.MovementRange, Is.EqualTo(3));
            }
            foreach (var deck in team.Decks)
            foreach (var copy in deck.Cards)
            {
                var card = catalog.Cards[copy.BaseId];
                var hero = catalog.Units[deck.HeroId];
                var move = card.NormalMoveFor(hero, copy.Level);
                Assert.That(move.TimeCost, Is.EqualTo(card.AtLevel(copy.Level).TimeCost));
                Assert.That(move.MovementRange, Is.EqualTo(hero.MovementRange));
                Assert.That(card.Cooldown, Is.Zero);
            }
        }

        [Category("Targeting")]
        [TestCase("aldric", CardEffect.Melee)]
        [TestCase("lyra", CardEffect.Ranged)]
        [TestCase("thorgar", CardEffect.Ranged)]
        public void EachHeroHasDirectAttacksAndShields(string id, CardEffect attack)
        {
            var deck = team.Decks.Single(d => d.HeroId == id);
            var cards = deck.Cards.Select(c => catalog.Cards[c.BaseId]);
            var effects = cards.Select(c => (c.Effect, c.FacingAfterUse)).ToArray();
            Assert.That(effects, Has.Member((attack, FacingBehavior.FaceTarget)));
            Assert.That(effects, Has.Member((CardEffect.Shield, FacingBehavior.Preserve)));
        }

        [TestCase("blade", CardEffect.Melee)]
        [TestCase("bow", CardEffect.Ranged)]
        public void FixedListsIncludeOneBasicMoveAndARepeatableAttack(string id, CardEffect attack)
        {
            var enemy = catalog.Units[id];
            var cards = enemy.FixedCards.Select(key => catalog.Cards[key]).ToArray();
            var basic = cards.Single(c => c.Effect == CardEffect.Move);
            Assert.That(basic.Id, Is.EqualTo(enemy.BasicMoveId));
            Assert.That(basic.Cooldown, Is.Zero);
            Assert.That(basic.NormalMoveFor(enemy, 1).MovementRange, Is.EqualTo(enemy.MovementRange));
            var hit = cards.First(c => c.Effect == attack && c.Cooldown == 0);
            Assert.That(hit.AtLevel(1).Amount, Is.Positive);
            Assert.Throws<ArgumentException>(() => hit.NormalMoveFor(enemy, 1));
            Assert.Throws<ArgumentException>(() => basic.NormalMoveFor(catalog.Units["aldric"], 1));
        }

        [Test]
        public void RemovingAnOptionalAttackOnlyChangesThatEnemyList()
        {
            var json = CatalogFixture.Json();
            json["enemies"][1]["fixedCards"].Single(id => (string)id == "heavy_arrow").Remove();
            json["enemies"][1]["keyCards"].Parent.Remove();
            var edited = CatalogFixture.Read(json).Catalog;
            Assert.That(edited.Cards["heavy_arrow"].Allows(edited.Units["bow"]), Is.False);
            Assert.That(edited.Units["blade"].FixedCards, Is.EqualTo(catalog.Units["blade"].FixedCards));
            Assert.That(catalog.Cards["heavy_arrow"].Allows(catalog.Units["bow"]), Is.True);
        }

        [Test, Category("Combat")]
        public void TuningChangesOnlyTheConfiguredUnitCardAndLevel()
        {
            var json = CatalogFixture.Json();
            json["heroes"][1]["movementRange"] = 4;
            json["heroes"][1]["shieldPercent"] = 100;
            var shot = json["cards"].Single(c => (string)c["id"] == "quick_shot");
            shot["levels"][1]["timeCost"] = 2;
            shot["minRange"] = 2;
            shot["maxRange"] = 7;
            shot["requiresLineOfSight"] = false;
            var changed = CatalogFixture.Read(json).Catalog;
            var lyra = changed.Units["lyra"];
            var card = changed.Cards["quick_shot"];
            Assert.That(card.NormalMoveFor(lyra, 2), Is.EqualTo((2, 4)));
            Assert.That(card.AtLevel(2).TimeCost, Is.EqualTo(2));
            Assert.That(card.AtLevel(1).TimeCost, Is.EqualTo(catalog.Cards[card.Id].AtLevel(1).TimeCost));
            Assert.That((card.MinRange, card.MaxRange, card.RequiresLineOfSight), Is.EqualTo((2, 7, false)));
            Assert.That(lyra.Vitals.ShieldLimit, Is.EqualTo(lyra.Vitals.MaxHp));
            Assert.That(changed.Units["aldric"].MovementRange, Is.EqualTo(3));
        }

        [Test]
        public void OnlyActiveDecksConsumeStockAndAnExtraLevelTwoCannotCoverLevelOne()
        {
            var missing = team.Decks.Last().Cards.Single(c => c.BaseId == team.SharedUniversalId);
            var inventory = team.Inventory.Where(c => c.CopyId != missing.CopyId)
                .Append(new CardCopy(missing.CopyId, missing.BaseId, 2)).ToArray();
            catalog.ValidateActiveTeam(team.Decks.Take(2), inventory);
            var error = Assert.Throws<ArgumentException>(() => catalog.ValidateActiveTeam(team.Decks, inventory));
            Assert.That(error.Message, Does.Contain(missing.BaseId).And.Contain("level 1")
                .And.Contain("need 3").And.Contain("own 2").And.Contain("thorgar"));
        }

        [Test]
        public void EmptyInventoryStillReportsTheMissingLevelAndUsers()
        {
            var error = Assert.Throws<ArgumentException>(() =>
                catalog.ValidateActiveTeam(team.Decks, Array.Empty<CardCopy>()));
            Assert.That(error.Message, Does.Contain("level 1").And.Contain("own 0")
                .And.Contain("aldric").And.Contain("lyra").And.Contain("thorgar"));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ARealCopyCannotFillTwoSlotsEvenWithSpareStock(int deckIndex)
        {
            var decks = team.Decks.ToArray();
            var slots = decks[deckIndex].Cards.ToArray();
            slots[deckIndex == 0 ? 1 : 0] = decks[0].Cards[0];
            decks[deckIndex] = new HeroDeck(decks[deckIndex].HeroId, slots);
            var spare = new CardCopy("unused", team.SharedUniversalId, 1);
            var error = Assert.Throws<ArgumentException>(() =>
                catalog.ValidateActiveTeam(decks, team.Inventory.Append(spare)));
            Assert.That(error.Message, Does.Contain("reused"));
        }

        [Test]
        public void RejectsDuplicateInventoryIdsForgedReferencesAndRepeatedHeroes()
        {
            var original = team.Decks[0];
            var first = original.Cards[0];
            Assert.Throws<ArgumentException>(() =>
                catalog.ValidateActiveTeam(team.Decks, team.Inventory.Append(first)));
            var wrongId = new CardCopy("missing", first.BaseId, first.Level);
            var forged = new HeroDeck(original.HeroId, original.Cards.Skip(1).Append(wrongId));
            Assert.Throws<ArgumentException>(() => catalog.ValidateActiveTeam(new[] { forged }, team.Inventory));
            Assert.Throws<ArgumentException>(() =>
                catalog.ValidateActiveTeam(new[] { original, original }, team.Inventory));
        }

        [Test]
        public void EligibilityUsesTagsForClassAndStableHeroIdForUniqueCards()
        {
            var cards = team.Decks[0].Cards.Select(c => catalog.Cards[c.BaseId]);
            var other = catalog.Units["lyra"];
            Assert.That(cards.First(c => c.Access == CardAccess.Universal).Allows(other), Is.True);
            foreach (var access in new[] { CardAccess.Class, CardAccess.Unique })
            {
                var card = cards.First(c => c.Access == access);
                Assert.That(card.Allows(other), Is.False);
                var deck = new HeroDeck(other.Id, team.Decks[1].Cards.Skip(1)
                    .Append(team.Decks[0].Cards.First(c => c.BaseId == card.Id)));
                Assert.Throws<ArgumentException>(() => catalog.ValidateActiveTeam(new[] { deck }, team.Inventory));
            }
            var json = CatalogFixture.Json();
            ((JArray)json["heroes"][1]["tags"]).Add("Knight");
            var knight = CatalogFixture.Read(json).Catalog.Units["lyra"];
            Assert.That(cards.First(c => c.Access == CardAccess.Class).Allows(knight), Is.True);
            Assert.That(cards.First(c => c.Access == CardAccess.Unique).Allows(knight), Is.False);
        }

        [Test]
        public void EditedDeckCanChangeCompositionButLevelsShareOneBaseLimit()
        {
            var deck = team.Decks[0];
            var second = new CardCopy("spare2", team.SharedUniversalId, 2);
            var third = new CardCopy("spare3", team.SharedUniversalId, 3);
            var owned = team.Inventory.Concat(new[] { second, third }).ToArray();
            var edited = new HeroDeck(deck.HeroId, deck.Cards.Take(11).Append(second));
            catalog.ValidateActiveTeam(new[] { edited }, owned);
            var over = new HeroDeck(deck.HeroId, deck.Cards.Take(10).Append(second).Append(third));
            Assert.Throws<ArgumentException>(() => catalog.ValidateActiveTeam(new[] { over }, owned));
        }

        [Test]
        public void AFullEditedTeamCanBreakTheStarterPatternWithoutBreakingDeckRules()
        {
            var original = team.Decks[0];
            var single = original.Cards.Single(c => catalog.Cards[c.BaseId].Rarity == CardRarity.Rare);
            var replacement = new CardCopy("new", original.Cards[1].BaseId, 1);
            var decks = team.Decks.ToArray();
            decks[0] = new HeroDeck(original.HeroId, original.Cards.Where(c => c != single).Append(replacement));
            var owned = team.Inventory.Where(c => c.CopyId != single.CopyId).Append(replacement);
            catalog.ValidateActiveTeam(decks, owned);
            Assert.Throws<ArgumentException>(() => new StarterTeam(catalog, team.SharedUniversalId, decks, owned));
        }

        [Test]
        public void DeckSizeAndPerCardLimitsAreIndependentSettings()
        {
            var smaller = new BattleCatalog(catalog.Cards.Values, catalog.Units.Values, deckSize: 10);
            var decks = team.Decks.Select(d => new HeroDeck(d.HeroId, d.Cards.Take(10)));
            smaller.ValidateActiveTeam(decks, team.Inventory);
            Assert.Throws<ArgumentException>(() => smaller.ValidateActiveTeam(team.Decks, team.Inventory));

            var json = CatalogFixture.Json();
            json["cards"].Single(c => (string)c["id"] == team.SharedUniversalId)["copyLimit"] = 1;
            var limited = CatalogFixture.Read(json).Catalog;
            var spare = new CardCopy("extra", team.SharedUniversalId, 1);
            var edited = new HeroDeck("aldric", team.Decks[0].Cards.Take(11).Append(spare));
            var owned = team.Inventory.Append(spare);
            catalog.ValidateActiveTeam(new[] { edited }, owned);
            Assert.Throws<ArgumentException>(() => limited.ValidateActiveTeam(new[] { edited }, owned));
        }

        [TestCase(0)]
        [TestCase(11)]
        [TestCase(13)]
        public void RejectsWrongDeckSize(int count)
        {
            var deck = team.Decks[0];
            var slots = deck.Cards.Append(team.Decks[1].Cards[1]).Take(count);
            Assert.Throws<ArgumentException>(() =>
                catalog.ValidateActiveTeam(new[] { new HeroDeck(deck.HeroId, slots) }, team.Inventory));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(4)]
        public void RejectsInvalidLevelsEvenOnSpareCopies(int level)
        {
            Assert.Catch<ArgumentException>(() => catalog.ValidateActiveTeam(team.Decks,
                team.Inventory.Append(new CardCopy("spare", team.SharedUniversalId, level))));
        }

        [Test]
        public void AfterUseDefaultsToGraveyardAndRejectsUnknownDestinations()
        {
            Assert.That(catalog.Cards["brace"].AfterUse, Is.EqualTo(CardDisposition.Graveyard));
            var json = CatalogFixture.Json();
            json["cards"][0]["afterUse"] = "Discard";
            Assert.Throws<ArgumentException>(() => CatalogFixture.Read(json));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CardDefinition("bad", CardAccess.Universal,
                null, CardRarity.Common, CardEffect.Shield, 0, 0, false, new[] { new CardLevel(3, 10) },
                afterUse: (CardDisposition)999));
        }

        [Test]
        public void RejectsUnknownEffectOnAnUpgradeAndOnTypedDefinitions()
        {
            var json = CatalogFixture.Json();
            json["cards"][0]["levels"][2]["effect"] = "Heal";
            Assert.Throws<ArgumentException>(() => CatalogFixture.Read(json));
            Assert.Throws<ArgumentException>(() => new CardDefinition("bad", CardAccess.Universal, null,
                CardRarity.Common, (CardEffect)999, 1, 2, true, new[] { new CardLevel(3, 10) }));
        }

        [TestCase("version", "2")]
        [TestCase("heroes[0].starterDeck[0]", "'unowned'")]
        [TestCase("heroes[1].starterDeck[0]", "'a01'")]
        [TestCase("heroes[1].tags[0]", "'Missing'")]
        [TestCase("heroes[1].id", "'aldric'")]
        [TestCase("heroes[0].speed", "0")]
        [TestCase("heroes[2].movementRange", "-1")]
        [TestCase("enemies[1].facing", "'Unknown'")]
        [TestCase("enemies[1].fixedCards[1]", "'unknown'")]
        [TestCase("enemies[1].keyCards[0]", "'bandit_cut'")]
        [TestCase("enemies[1].keyCards[0]", "'bow_step'")]
        [TestCase("enemies[0].fixedCards[0]", "'brace'")]
        [TestCase("enemies[0].basicMoveId", "'bandit_cut'")]
        [TestCase("enemies[1].basicMoveId", "'blade_step'")]
        [TestCase("inventory.a01.baseId", "'missing'")]
        [TestCase("inventory.a01.baseId", "'bandit_cut'")]
        [TestCase("inventory.a01.level", "2")]
        [TestCase("inventory.a01.level", "0")]
        [TestCase("inventory.a01.level", "4")]
        [TestCase("inventory.a01.baseId", "'sling'")]
        [TestCase("sharedUniversalId", "'guard'")]
        [TestCase("cards[0].id", "'short_blade'")]
        [TestCase("cards[0].effect", "'Heal'")]
        [TestCase("cards[0].effect", "'Unknown'")]
        [TestCase("cards[0].effect", "'1'")]
        [TestCase("cards[0].access", "'Unknown'")]
        [TestCase("cards[0].rarity", "'Uncommon'")]
        [TestCase("cards[0].levels", "[]")]
        [TestCase("cards[0].levels[0].timeCost", "0")]
        [TestCase("cards[0].levels[2].amount", "-1")]
        [TestCase("cards[0].requiresLineOfSight", "'false'")]
        [TestCase("cards[0].minRange", "-1")]
        [TestCase("cards[1].requiresLineOfSight", "false")]
        [TestCase("cards[2].maxRange", "0")]
        public void RejectsInvalidCatalogValues(string path, string replacement)
        {
            var json = CatalogFixture.Json();
            json.SelectToken(path, true).Replace(JToken.Parse(replacement));
            Assert.Catch<ArgumentException>(() => CatalogFixture.Read(json), path);
        }

        [TestCase("heroes[0].hp")]
        [TestCase("heroes[1].starterDeck")]
        [TestCase("heroes[2].shieldPercent")]
        [TestCase("enemies[0].fixedCards")]
        [TestCase("enemies[0].basicMoveId")]
        [TestCase("inventory.a01")]
        [TestCase("cards[0].effect")]
        [TestCase("cards[0].rarity")]
        [TestCase("cards[0].levels[0].timeCost")]
        [TestCase("cards[0].maxRange")]
        [TestCase("cards[0].requiresLineOfSight")]
        public void RejectsIncompleteCatalog(string path)
        {
            var json = CatalogFixture.Json();
            json.SelectToken(path, true).Parent.Remove();
            Assert.Catch<ArgumentException>(() => CatalogFixture.Read(json), path);
        }

        [TestCase("bow_step", 1)]
        [TestCase("bandit_arrow", 5)]
        [TestCase("bandit_cut", -1)]
        [TestCase("brace", 1)]
        public void RejectsInvalidCooldownsOrLossOfRepeatableAttack(string id, int cooldown)
        {
            var json = CatalogFixture.Json();
            json["cards"].Single(c => (string)c["id"] == id)["cooldown"] = cooldown;
            Assert.Throws<ArgumentException>(() => CatalogFixture.Read(json));
        }

        [Test]
        public void RareCannotBeMovedToTheClassSingleEvenWithUnchangedTotals()
        {
            var json = CatalogFixture.Json();
            json["cards"].Single(c => (string)c["id"] == "golden_aegis")["rarity"] = "Uncommon";
            json["cards"].Single(c => (string)c["id"] == "cover")["rarity"] = "Rare";
            Assert.Throws<ArgumentException>(() => CatalogFixture.Read(json));
        }
    }
}

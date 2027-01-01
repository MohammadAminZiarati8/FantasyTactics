using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    // CopyId is the inventory identity, independent of deck position or a future battle instance.
    public sealed class CardCopy
    {
        public string CopyId { get; }
        public string BaseId { get; }
        public int Level { get; }

        public CardCopy(string copyId, string baseId, int level)
        {
            CopyId = BattleCatalog.Identifier(copyId);
            BaseId = BattleCatalog.Identifier(baseId);
            if (level < 1) throw new ArgumentOutOfRangeException(nameof(level));
            Level = level;
        }
    }

    public sealed class HeroDeck
    {
        public string HeroId { get; }
        public IReadOnlyList<CardCopy> Cards { get; }

        public HeroDeck(string heroId, IEnumerable<CardCopy> cards)
        {
            HeroId = BattleCatalog.Identifier(heroId);
            Cards = Array.AsReadOnly(cards?.ToArray() ?? throw new ArgumentNullException(nameof(cards)));
        }
    }

    // GDD 271–275 constrain the starting grant only. Edited decks use ValidateActiveTeam directly.
    public sealed class StarterTeam
    {
        public string SharedUniversalId { get; }
        public IReadOnlyList<HeroDeck> Decks { get; }
        public IReadOnlyList<CardCopy> Inventory { get; }

        public StarterTeam(BattleCatalog catalog, string sharedUniversalId, IEnumerable<HeroDeck> decks,
            IEnumerable<CardCopy> inventory)
        {
            SharedUniversalId = BattleCatalog.Identifier(sharedUniversalId);
            Decks = Array.AsReadOnly(decks?.ToArray() ?? throw new ArgumentNullException(nameof(decks)));
            Inventory = Array.AsReadOnly(inventory?.ToArray() ?? throw new ArgumentNullException(nameof(inventory)));
            catalog.ValidateActiveTeam(Decks, Inventory);
            if (Decks.Count != catalog.Units.Values.Count(u => u.Team == Team.Player) ||
                Inventory.Count != Decks.Sum(d => d.Cards.Count) || Inventory.Any(c => c.Level != 1))
                throw new ArgumentException("Expected one starter deck per hero and exactly its level-one copies.");
            if (!catalog.Cards.TryGetValue(sharedUniversalId, out var shared) || shared.Access != CardAccess.Universal)
                throw new ArgumentException($"Missing shared universal card '{sharedUniversalId}'.");

            foreach (var deck in Decks)
            {
                var cards = deck.Cards.Select(c => catalog.Cards[c.BaseId]).ToArray();
                var groups = cards.GroupBy(c => c.Id).ToArray();
                int Count(CardAccess access, int copies) =>
                    groups.Count(g => g.First().Access == access && g.Count() == copies);
                if (groups.Length != 8 || Count(CardAccess.Universal, 1) != 2 ||
                    Count(CardAccess.Class, 2) != 3 || Count(CardAccess.Class, 1) != 1 ||
                    Count(CardAccess.Unique, 2) != 1 || Count(CardAccess.Unique, 1) != 1 ||
                    !cards.Contains(shared))
                    throw new ArgumentException($"Invalid starter composition for '{deck.HeroId}'.");
                if (cards.Count(c => c.Rarity == CardRarity.Common) != 6 ||
                    cards.Count(c => c.Rarity == CardRarity.Uncommon) != 5 ||
                    cards.Count(c => c.Rarity == CardRarity.Rare && c.Access == CardAccess.Unique) != 1)
                    throw new ArgumentException($"Invalid starter rarities for '{deck.HeroId}'.");
            }
        }
    }
}

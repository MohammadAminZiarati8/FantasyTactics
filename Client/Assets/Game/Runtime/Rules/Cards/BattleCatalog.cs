using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Game.Rules
{
    public sealed class BattleCatalog
    {
        public IReadOnlyDictionary<string, CardDefinition> Cards { get; }
        public IReadOnlyDictionary<string, UnitDefinition> Units { get; }
        public int DeckSize { get; }
        public int CopyLimit { get; }

        public BattleCatalog(IEnumerable<CardDefinition> cards, IEnumerable<UnitDefinition> units,
            int deckSize = 12, int copyLimit = 2)
        {
            if (deckSize <= 0) throw new ArgumentOutOfRangeException(nameof(deckSize));
            if (copyLimit <= 0) throw new ArgumentOutOfRangeException(nameof(copyLimit));
            DeckSize = deckSize;
            CopyLimit = copyLimit;
            Cards = Index(cards, c => c.Id);
            Units = Index(units, u => u.Id);
            if (Cards.Count == 0 || Units.Count == 0)
                throw new ArgumentException("Battle definitions require cards and units.");
            foreach (var card in Cards.Values)
                if (card.Access != CardAccess.Enemy && !Units.Values.Any(card.Allows))
                    throw new ArgumentException($"No eligible unit for '{card.Id}'.");
            foreach (var enemy in Units.Values.Where(u => u.Team == Team.Enemy))
            {
                bool repeatableAttack = false;
                foreach (string id in enemy.FixedCards)
                {
                    if (!Cards.TryGetValue(id, out var card) || !card.Allows(enemy))
                        throw new ArgumentException($"Invalid fixed card '{id}' for '{enemy.Id}'.");
                    if ((card.Effect == CardEffect.Move) != (id == enemy.BasicMoveId))
                        throw new ArgumentException($"Invalid basic move '{id}' for '{enemy.Id}'.");
                    if (card.Cooldown == 0 && (card.Effect == CardEffect.Melee || card.Effect == CardEffect.Ranged))
                        repeatableAttack = true;
                }
                if (!repeatableAttack) throw new ArgumentException($"No repeatable attack for '{enemy.Id}'.");
            }
        }

        internal static string Identifier(string id) =>
            !string.IsNullOrEmpty(id) && !id.Any(char.IsWhiteSpace)
                ? id : throw new ArgumentException($"Invalid identifier '{id}'.");

        private static IReadOnlyDictionary<string, T> Index<T>(IEnumerable<T> items, Func<T, string> key)
            where T : class
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            var index = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (item == null) throw new ArgumentException($"Missing {typeof(T).Name}.");
                if (!index.TryAdd(key(item), item))
                    throw new ArgumentException($"Duplicate {typeof(T).Name} '{key(item)}'.");
            }
            return new ReadOnlyDictionary<string, T>(index);
        }

        private CardDefinition PlayerCard(CardCopy copy)
        {
            if (copy == null || !Cards.TryGetValue(copy.BaseId, out var card) || card.Access == CardAccess.Enemy)
                throw new ArgumentException($"Missing or invalid player card '{copy?.BaseId}'.");
            card.AtLevel(copy.Level);
            return card;
        }

        // Only selected heroes participate. Saved decks outside this list reserve no inventory.
        public void ValidateActiveTeam(IEnumerable<HeroDeck> activeDecks, IEnumerable<CardCopy> inventory)
        {
            var decks = activeDecks?.ToArray() ?? throw new ArgumentNullException(nameof(activeDecks));
            var owned = Index(inventory, c => c.CopyId);
            foreach (var copy in owned.Values) PlayerCard(copy);

            var heroes = new HashSet<string>();
            if (decks.Length == 0) throw new ArgumentException("Select at least one hero.");
            foreach (var deck in decks)
            {
                if (deck == null || !Units.TryGetValue(deck.HeroId, out var hero) || hero.Team != Team.Player ||
                    !heroes.Add(hero.Id))
                    throw new ArgumentException($"Missing, unknown or repeated hero '{deck?.HeroId}'.");
                if (deck.Cards.Count != DeckSize)
                    throw new ArgumentException($"'{hero.Id}' needs {DeckSize} cards.");
                var counts = new Dictionary<string, int>();
                foreach (var copy in deck.Cards)
                {
                    var card = PlayerCard(copy);
                    if (!card.Allows(hero))
                        throw new ArgumentException($"'{hero.Id}' cannot use '{card.Id}'.");
                    counts.TryGetValue(card.Id, out int count);
                    if (count >= (card.CopyLimit ?? CopyLimit))
                        throw new ArgumentException($"Too many copies of '{card.Id}' for '{hero.Id}'.");
                    counts[card.Id] = count + 1;
                }
            }

            // Count stock by level across the team, then check the exact copies assigned to the slots.
            var stock = owned.Values.ToLookup(c => (c.BaseId, c.Level));
            var slots = decks.SelectMany(d => d.Cards, (d, c) => (d.HeroId, Copy: c));
            var used = new HashSet<string>();
            foreach (var group in slots.GroupBy(s => (s.Copy.BaseId, s.Copy.Level)))
            {
                int available = stock[group.Key].Count();
                if (group.Count() > available)
                {
                    var users = string.Join(", ", group.Select(s => s.HeroId).Distinct());
                    throw new ArgumentException($"'{group.Key.BaseId}' level {group.Key.Level}: " +
                        $"need {group.Count()}, own {available} for {users}.");
                }
                foreach (var slot in group)
                {
                    string id = slot.Copy.CopyId;
                    if (!used.Add(id) || !owned.TryGetValue(id, out var copy) ||
                        copy.BaseId != slot.Copy.BaseId || copy.Level != slot.Copy.Level)
                        throw new ArgumentException($"Unowned, mismatched or reused copy '{id}'.");
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Game.Rules
{
    public enum CardUse { Ability, NormalMove }

    public sealed class BattleCard
    {
        public int InstanceId { get; }
        public CardCopy Copy { get; }
        public CardDefinition Definition { get; }

        internal BattleCard(int instanceId, CardCopy copy, CardDefinition definition)
        {
            InstanceId = instanceId;
            Copy = copy;
            Definition = definition;
        }
    }

    // Only the read-only lists escape a committed battle revision.
    public sealed class CardZones
    {
        public int HandSize { get; }
        public IReadOnlyList<BattleCard> Hand { get; }
        public IReadOnlyList<BattleCard> DrawPile { get; }
        public IReadOnlyList<BattleCard> Graveyard { get; }
        public IReadOnlyList<BattleCard> Exhausted { get; }

        internal CardZones(HeroCards cards)
        {
            HandSize = cards.HandSize;
            Hand = cards.Hand;
            DrawPile = cards.DrawPile;
            Graveyard = cards.Graveyard;
            Exhausted = cards.Exhausted;
        }

        internal CardZones(int capacity, BattleCard[] hand, BattleCard[] draw, BattleCard[] graveyard,
            BattleCard[] exhausted)
        {
            HandSize = capacity;
            Hand = Array.AsReadOnly(hand);
            DrawPile = Array.AsReadOnly(draw);
            Graveyard = Array.AsReadOnly(graveyard);
            Exhausted = Array.AsReadOnly(exhausted);
        }
    }

    public enum CardTransferKind { Discard, Exhaust, Replacement, Refill, Reshuffle }

    // The draw order remains private. Report transfers where they happen, including mid-exchange recycling.
    public readonly struct CardTransfer
    {
        public CardTransferKind Kind { get; }
        public BattleCard Card { get; }
        public int Slot { get; }
        public int Count { get; }

        internal CardTransfer(CardTransferKind kind, BattleCard card = null, int slot = -1, int count = 1)
        {
            Kind = kind;
            Card = card;
            Slot = slot;
            Count = count;
        }
    }

    public sealed class HeroCards
    {
        private readonly BattleRandomStream shuffle;
        private readonly List<CardTransfer> transfers;
        private readonly List<BattleCard> hand = new();
        private readonly List<BattleCard> drawPile = new();
        private readonly List<BattleCard> graveyard = new();
        private readonly List<BattleCard> exhausted = new();

        public int HandSize { get; }
        public bool ExchangeUsed { get; private set; }
        public IReadOnlyList<BattleCard> Hand { get; }
        public IReadOnlyList<BattleCard> DrawPile { get; } // The last element is drawn first.
        public IReadOnlyList<BattleCard> Graveyard { get; }
        public IReadOnlyList<BattleCard> Exhausted { get; }

        public static IReadOnlyDictionary<string, HeroCards> Deal(BattleCatalog catalog,
            IReadOnlyList<HeroDeck> activeDecks, IEnumerable<CardCopy> inventory, BattleRandom random,
            int handSize = 4)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (random == null) throw new ArgumentNullException(nameof(random));
            if (handSize <= 0 || handSize > catalog.DeckSize)
                throw new ArgumentOutOfRangeException(nameof(handSize));
            var decks = activeDecks?.ToArray() ?? throw new ArgumentNullException(nameof(activeDecks));
            catalog.ValidateActiveTeam(decks, inventory);

            // Replay uses roster and saved slot order for both instance IDs and the initial shuffles.
            var heroes = new Dictionary<string, HeroCards>(StringComparer.Ordinal);
            int nextId = 1;
            foreach (var deck in decks)
            {
                var hero = new HeroCards(handSize, random.Shuffle);
                foreach (var copy in deck.Cards)
                    hero.drawPile.Add(new BattleCard(nextId++, copy, catalog.Cards[copy.BaseId]));
                hero.ShuffleDrawPile();
                hero.Refill();
                heroes.Add(deck.HeroId, hero);
            }
            return new ReadOnlyDictionary<string, HeroCards>(heroes);
        }

        private HeroCards(int handSize, BattleRandomStream shuffle)
        {
            HandSize = handSize;
            this.shuffle = shuffle;
            Hand = hand.AsReadOnly();
            DrawPile = drawPile.AsReadOnly();
            Graveyard = graveyard.AsReadOnly();
            Exhausted = exhausted.AsReadOnly();
        }

        internal HeroCards(CardZones source, BattleRandomStream shuffle, List<CardTransfer> transfers = null)
            : this(source.HandSize, shuffle)
        {
            this.transfers = transfers;
            hand.AddRange(source.Hand);
            drawPile.AddRange(source.DrawPile);
            graveyard.AddRange(source.Graveyard);
            exhausted.AddRange(source.Exhausted);
        }

        // On a private copy of the initial deal only. Reassemble the shuffled stack with its top last.
        internal void ArrangeOpening(CardCopy move, CardCopy attack)
        {
            for (int i = hand.Count - 1; i >= 0; i--) drawPile.Add(hand[i]);
            hand.Clear();
            void Reserve(CardCopy copy)
            {
                int slot = drawPile.FindIndex(c => c.Copy.CopyId == copy.CopyId);
                hand.Add(drawPile[slot]);
                drawPile.RemoveAt(slot);
            }
            Reserve(move);
            Reserve(attack);
            Refill();
        }

        public bool TryConsume(int instanceId, CardUse use = CardUse.Ability)
        {
            if (use != CardUse.Ability && use != CardUse.NormalMove) return false;
            int slot = hand.FindIndex(c => c.InstanceId == instanceId);
            if (slot < 0) return false;

            var card = hand[slot];
            hand.RemoveAt(slot);
            bool exhaust = use == CardUse.Ability && card.Definition.AfterUse == CardDisposition.Exhaust;
            (exhaust ? exhausted : graveyard).Add(card);
            transfers?.Add(new CardTransfer(exhaust ? CardTransferKind.Exhaust : CardTransferKind.Discard, card, slot));
            return true;
        }

        public bool TryExchange(int instanceId)
        {
            if (ExchangeUsed) return false;
            int slot = hand.FindIndex(c => c.InstanceId == instanceId);
            if (slot < 0 || drawPile.Count + graveyard.Count == 0) return false;
            Replace(new[] { hand[slot] });
            ExchangeUsed = true;
            return true;
        }

        // The standalone API above enforces its original limit. Battle commands use TurnQueue's
        // budget and validate the entire selection and replacement supply before touching a pile.
        internal void Replace(IReadOnlyList<BattleCard> selected)
        {
            EnsureDrawPile();
            var slots = selected.Select(card => hand.IndexOf(card)).ToArray();
            for (int i = 0; i < selected.Count; i++)
            {
                // Discard just before the last draw. No selected card can replace another,
                // and drawing the final card still recycles the whole discard pile immediately.
                if (i == selected.Count - 1)
                {
                    graveyard.AddRange(selected);
                    if (transfers != null)
                        for (int j = 0; j < selected.Count; j++)
                            transfers.Add(new CardTransfer(CardTransferKind.Discard, selected[j], slots[j]));
                }
                int slot = slots[i];
                hand[slot] = Draw(CardTransferKind.Replacement, slot);
            }
        }

        public void EndTurn()
        {
            Refill();
            ExchangeUsed = false;
        }

        private void Refill()
        {
            while (hand.Count < HandSize && EnsureDrawPile())
                hand.Add(Draw(CardTransferKind.Refill, hand.Count));
        }

        private BattleCard Draw(CardTransferKind kind, int slot)
        {
            int top = drawPile.Count - 1;
            var card = drawPile[top];
            drawPile.RemoveAt(top);
            transfers?.Add(new CardTransfer(kind, card, slot));
            EnsureDrawPile(); // Recycle even when this draw fills the last vacancy.
            return card;
        }

        private bool EnsureDrawPile()
        {
            if (drawPile.Count == 0 && graveyard.Count > 0)
            {
                transfers?.Add(new CardTransfer(CardTransferKind.Reshuffle, count: graveyard.Count));
                drawPile.AddRange(graveyard);
                graveyard.Clear();
                ShuffleDrawPile();
            }
            return drawPile.Count > 0;
        }

        private void ShuffleDrawPile()
        {
            for (int i = drawPile.Count - 1; i > 0; i--)
            {
                int j = shuffle.NextIndex(i + 1);
                (drawPile[i], drawPile[j]) = (drawPile[j], drawPile[i]);
            }
        }
    }
}

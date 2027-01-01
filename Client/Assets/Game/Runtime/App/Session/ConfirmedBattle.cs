using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Game.Adapters")]
[assembly: InternalsVisibleTo("Game.App.Tests")]

namespace Game.App
{
    // These are inputs from an already accepted start, never inferred from gameplay.
    public sealed class BattleSettings
    {
        internal Rules.TurnRules Turns { get; }
        internal Rules.MovementRules Movement { get; }
        internal Rules.TargetingRules Targeting { get; }
        public int HandSize { get; }

        public BattleSettings(int handSize = 4, int actionLimit = 2, int waitingCost = 3,
            bool confirmWait = true, int enemyWaitingCap = 3, int exchangeCost = 3, int exchangeActions = 0,
            int maxExchanges = 1, int maxCardsPerExchange = 1, int directions = 4, bool passAllies = true,
            bool passEnemies = false, IReadOnlyDictionary<string, (bool? Allies, bool? Enemies)> traversal = null,
            MeleePattern meleePattern = MeleePattern.Adjacent, RangeMetric rangeMetric = RangeMetric.Euclidean,
            int minRange = 1, bool combatantsBlockSight = false, bool includeRearDiagonals = true, int rearArcDegrees = 90)
        {
            HandSize = handSize;
            Turns = new Rules.TurnRules(actionLimit, waitingCost, confirmWait, enemyWaitingCap,
                exchangeCost, exchangeActions, maxExchanges, maxCardsPerExchange);
            Movement = new Rules.MovementRules(directions, passAllies, passEnemies, traversal);
            Targeting = new Rules.TargetingRules((Rules.MeleePattern)meleePattern, (Rules.RangeMetric)rangeMetric,
                minRange, combatantsBlockSight, includeRearDiagonals, rearArcDegrees);
        }
    }

    public sealed class SavedHero
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public CellPosition Position { get; }
        public Facing Facing { get; }
        public IReadOnlyList<string> Deck { get; }

        public SavedHero(string id, string definitionId, CellPosition position, Facing facing, IEnumerable<string> deck)
        {
            Id = id;
            DefinitionId = definitionId;
            Position = position;
            Facing = facing;
            Deck = Array.AsReadOnly(deck.ToArray());
        }
    }

    public readonly struct OwnedCard
    {
        public string CopyId { get; }
        public string BaseId { get; }
        public int Level { get; }

        public OwnedCard(string copyId, string baseId, int level)
        {
            CopyId = copyId;
            BaseId = baseId;
            Level = level;
        }
    }

    public sealed class ConfirmedBattle
    {
        public string BattleId { get; }
        public string MissionId => Deployment.Id;
        public string LeaderId { get; }
        public BattlefieldView Deployment { get; }
        public IReadOnlyList<SavedHero> TeamOrder { get; }
        public IReadOnlyList<OwnedCard> Inventory { get; }
        public ulong Seed { get; }
        public bool FirstConfirmedM1Start { get; }
        public int CatalogVersion { get; }
        public int? TutorialVersion => tutorial?.Version;
        public BattleSettings Settings { get; }
        private readonly Rules.BattleCatalog catalog;
        private readonly Rules.TutorialConfig tutorial;

        internal ConfirmedBattle(string battleId, string leaderId, BattlefieldDefinition field,
            IEnumerable<SavedHero> heroes, IEnumerable<OwnedCard> inventory, ulong seed, bool firstConfirmedM1Start,
            BattleSettings settings, int catalogVersion, Rules.BattleCatalog catalog, Rules.TutorialConfig tutorial)
        {
            BattleId = battleId;
            LeaderId = leaderId ?? throw new ArgumentNullException(nameof(leaderId));
            Deployment = BattlefieldReader.Convert(field);
            TeamOrder = Array.AsReadOnly(heroes.ToArray());
            Inventory = Array.AsReadOnly(inventory.ToArray());
            Seed = seed;
            FirstConfirmedM1Start = firstConfirmedM1Start;
            Settings = settings ?? new BattleSettings();
            CatalogVersion = catalogVersion;
            this.catalog = catalog;
            this.tutorial = tutorial;
        }

        internal Rules.BattleState Initialize()
        {
            var copies = Inventory.ToDictionary(c => c.CopyId, c => new Rules.CardCopy(c.CopyId, c.BaseId, c.Level));
            Rules.CardCopy Resolve(string id) => copies.TryGetValue(id, out var copy)
                ? copy : throw new ArgumentException($"Missing inventory copy '{id}'.");
            var decks = TeamOrder.Select(h => new Rules.HeroDeck(h.DefinitionId, h.Deck.Select(Resolve))).ToArray();
            return new Rules.BattleState(BattleId, Deployment.Setup, catalog, decks, copies.Values,
                Rules.BattleRandom.FromSeed(Seed).Capture(), Settings.Turns, Settings.Movement, Settings.HandSize,
                Settings.Targeting, LeaderId, new Rules.TutorialStart(MissionId, FirstConfirmedM1Start, tutorial));
        }
    }
}

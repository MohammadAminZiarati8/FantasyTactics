using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Game.Adapters")]
[assembly: InternalsVisibleTo("Game.App.Tests")]

namespace Game.App
{
    // These are inputs from an already accepted start, never inferred from gameplay.
    public sealed class BattleSettings
    {
        public int Version { get; }
        internal Rules.TurnRules Turns { get; }
        internal Rules.MovementRules Movement { get; }
        internal Rules.TargetingRules Targeting { get; }
        public int HandSize { get; }

        public BattleSettings(int handSize = 4, int actionLimit = 2, int waitingCost = 3,
            bool confirmWait = true, int enemyWaitingCap = 3, int exchangeCost = 3, int exchangeActions = 0,
            int maxExchanges = 1, int maxCardsPerExchange = 1, int directions = 4, bool passAllies = true,
            bool passEnemies = false, IReadOnlyDictionary<string, (bool? Allies, bool? Enemies)> traversal = null,
            MeleePattern meleePattern = MeleePattern.Adjacent, RangeMetric rangeMetric = RangeMetric.Euclidean,
            int minRange = 1, bool combatantsBlockSight = false, bool includeRearDiagonals = true, int rearArcDegrees = 90,
            int version = 1)
        {
            if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
            Version = version;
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
        public BattleStartRequest Request { get; }
        public string RequestId => Request.RequestId;
        public string AccountId => Request.AccountId;
        public string BattleId { get; }
        public DateTimeOffset StartedUtc { get; }
        public string GameDayId { get; }
        public string MissionId => Request.MissionId;
        public string LeaderId => Request.LeaderId;
        public BattlefieldView Deployment { get; }
        public IReadOnlyList<SavedHero> TeamOrder => Request.TeamOrder;
        public IReadOnlyList<OwnedCard> Inventory { get; }
        public ulong Seed { get; }
        public int RandomAlgorithmVersion { get; } = Rules.BattleRandom.AlgorithmVersion;
        public int SeedDerivationVersion { get; } = Rules.BattleRandom.SeedDerivationVersion;
        public bool FirstConfirmedM1Start { get; }
        public int CatalogVersion { get; }
        public int? TutorialVersion => tutorial?.Version;
        public BattleSettings Settings { get; }
        internal Rules.BattleCatalog Catalog => catalog;
        internal Rules.TutorialConfig Tutorial => tutorial;
        internal Rules.EnemySelectionRules Selection { get; }
        public string Objective { get; }
        public string Difficulty { get; }
        public bool FixedDeployment { get; }
        private readonly Rules.BattleCatalog catalog;
        private readonly Rules.TutorialConfig tutorial;

        internal ConfirmedBattle(string battleId, BattleStartRequest request, DateTimeOffset started,
            BattlefieldView field, IEnumerable<OwnedCard> inventory, ulong seed, bool firstConfirmedM1Start,
            BattleSettings settings, int catalogVersion, Rules.BattleCatalog catalog, Rules.TutorialConfig tutorial,
            string objective = "EliminateEnemies", string difficulty = "Easy", bool fixedDeployment = false,
            Rules.EnemySelectionRules selection = null)
        {
            Objective = objective;
            Difficulty = difficulty;
            FixedDeployment = fixedDeployment;
            Selection = selection ?? Rules.EnemySelectionRules.Default;
            Request = request;
            BattleId = battleId;
            StartedUtc = started.ToUniversalTime();
            GameDayId = StartedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Deployment = field;
            Inventory = Array.AsReadOnly(inventory.ToArray());
            Seed = seed;
            FirstConfirmedM1Start = firstConfirmedM1Start;
            Settings = settings ?? new BattleSettings();
            CatalogVersion = catalogVersion;
            this.catalog = catalog;
            this.tutorial = tutorial;
        }

        internal bool SameRegistration(ConfirmedBattle other) => other != null &&
            BattleId == other.BattleId && Request.Matches(other.Request) &&
            StartedUtc == other.StartedUtc && GameDayId == other.GameDayId && Seed == other.Seed &&
            FirstConfirmedM1Start == other.FirstConfirmedM1Start &&
            Deployment.LayoutId == other.Deployment.LayoutId && Deployment.ContentVersion == other.Deployment.ContentVersion &&
            Settings.Version == other.Settings.Version && CatalogVersion == other.CatalogVersion &&
            TutorialVersion == other.TutorialVersion && RandomAlgorithmVersion == other.RandomAlgorithmVersion &&
            SeedDerivationVersion == other.SeedDerivationVersion && Objective == other.Objective &&
            Difficulty == other.Difficulty && FixedDeployment == other.FixedDeployment &&
            Selection.Version == other.Selection.Version && Inventory.SequenceEqual(other.Inventory);

        internal static (Rules.HeroDeck[] Decks, IEnumerable<Rules.CardCopy> Copies) ResolveTeam(
            BattleStartRequest request, IEnumerable<OwnedCard> inventory)
        {
            var copies = inventory.ToDictionary(c => c.CopyId, c => new Rules.CardCopy(c.CopyId, c.BaseId, c.Level));
            Rules.CardCopy Resolve(string id) => copies.TryGetValue(id, out var copy)
                ? copy : throw new ArgumentException($"Missing inventory copy '{id}'.");
            var decks = request.TeamOrder.Select(h => new Rules.HeroDeck(h.DefinitionId, h.Deck.Select(Resolve))).ToArray();
            return (decks, copies.Values);
        }

        internal Rules.BattleState Initialize()
        {
            var (decks, copies) = ResolveTeam(Request, Inventory);
            return new Rules.BattleState(BattleId, Deployment.Setup, catalog, decks, copies,
                Rules.BattleRandom.FromSeed(Seed, RandomAlgorithmVersion, SeedDerivationVersion).Capture(),
                Settings.Turns, Settings.Movement, Settings.HandSize,
                Settings.Targeting, LeaderId, new Rules.TutorialStart(MissionId, FirstConfirmedM1Start, tutorial), Selection);
        }
    }
}

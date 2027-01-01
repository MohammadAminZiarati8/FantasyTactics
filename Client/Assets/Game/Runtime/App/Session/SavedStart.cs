using System;
using System.Linq;
using Game.Rules;
using static Game.App.BattleSave;

namespace Game.App
{
    // Independent of the installed content. References here are immutable definitions and value types.
    internal sealed class SavedStart
    {
        public BattleStartRequest Request;
        public string BattleId, GameDayId, Objective, Difficulty;
        public DateTimeOffset StartedUtc;
        public bool FirstConfirmedM1Start, FixedDeployment;
        public BattlefieldDefinition Deployment;
        public OwnedCard[] Inventory;
        public ulong Seed;
        public int SeedDerivationVersion, CatalogVersion, DeckSize, CopyLimit;
        public SavedSettings Settings;
        public SavedCard[] Cards;
        public SavedUnit[] Units;
        public TutorialConfig Tutorial;

        internal static SavedStart Capture(ConfirmedBattle start)
        {
            var field = start.Deployment;
            var catalog = start.Catalog;
            return new SavedStart
            {
                Request = start.Request, BattleId = start.BattleId, StartedUtc = start.StartedUtc,
                GameDayId = start.GameDayId, Objective = start.Objective, Difficulty = start.Difficulty,
                FirstConfirmedM1Start = start.FirstConfirmedM1Start, FixedDeployment = start.FixedDeployment,
                Deployment = new BattlefieldDefinition(field.Id, field.LayoutId, field.ContentVersion,
                    field.Columns, field.Rows, field.Terrain.OrderBy(t => t.Position.Y).ThenBy(t => t.Position.X).ToArray(),
                    field.Participants),
                Inventory = start.Inventory.ToArray(), Seed = start.Seed,
                SeedDerivationVersion = start.SeedDerivationVersion, CatalogVersion = start.CatalogVersion,
                DeckSize = catalog.DeckSize, CopyLimit = catalog.CopyLimit,
                Cards = catalog.Cards.Values.OrderBy(c => c.Id, StringComparer.Ordinal).Select(SavedCard.Capture).ToArray(),
                Units = catalog.Units.Values.OrderBy(u => u.Id, StringComparer.Ordinal).Select(SavedUnit.Capture).ToArray(),
                Settings = SavedSettings.Capture(start.Settings, start.Selection), Tutorial = start.Tutorial
            };
        }

        internal ConfirmedBattle Restore()
        {
            Require(Request != null && !string.IsNullOrWhiteSpace(Request.AccountId) &&
                !string.IsNullOrWhiteSpace(Request.RequestId) && Deployment != null &&
                Request.MissionId == Deployment.Id && StartedUtc.Offset == TimeSpan.Zero &&
                (!FirstConfirmedM1Start || Request.MissionId == "m1"), "Invalid start identity.");
            Require(Objective == "EliminateEnemies" && Difficulty is "Easy" or "Medium" or "Hard" &&
                Deployment.Columns <= 26, "Invalid campaign settings.");
            var field = BattlefieldReader.Convert(Deployment);
            var catalog = new BattleCatalog(Cards.Select(c => c.Restore()), Units.Select(u => u.Restore()),
                DeckSize, CopyLimit);
            var (decks, copies) = ConfirmedBattle.ResolveTeam(Request, Inventory);
            catalog.ValidateActiveTeam(decks, copies);
            var team = Request.TeamOrder.ToDictionary(h => h.Id);
            Require(team.Count == Deployment.Combatants.Count(c => c.Team == Team.Player) &&
                team.ContainsKey(Request.LeaderId), "Invalid deployed team or leader.");
            foreach (var actor in Deployment.Combatants)
            {
                var unit = catalog.Units[actor.DefinitionId];
                Require((Team)unit.Team == actor.Team && actor.Hp == unit.Vitals.Hp &&
                    actor.MaxHp == unit.Vitals.MaxHp && actor.Shield == unit.Vitals.Shield &&
                    actor.ShieldLimit == unit.Vitals.ShieldLimit && field.CellAt(actor.Position).TerrainId != "fire",
                    "Deployment does not match unit definition.");
                if (actor.Team == Team.Player)
                {
                    var hero = team[actor.Id];
                    Require(hero.DefinitionId == actor.DefinitionId && hero.Position.Equals(actor.Position) &&
                        hero.Facing == actor.Facing, "Deployment does not match saved team.");
                }
                else Require(actor.Facing == (Facing)unit.Facing, "Enemy start facing mismatch.");
            }
            if (Tutorial != null)
            {
                Require(Tutorial.MissionId == Request.MissionId && Tutorial.Candidates.Count > 0,
                    "Invalid tutorial configuration.");
                foreach (var choice in Tutorial.Candidates)
                    Require((choice.HeroId == null || catalog.Units[choice.HeroId].Team == Rules.Team.Player) &&
                        catalog.Cards[choice.MoveCardId].Access != CardAccess.Enemy &&
                        catalog.Cards[choice.AttackCardId].Access != CardAccess.Enemy &&
                        field.Setup.Find(choice.TargetId)?.Team == Rules.Team.Enemy, "Invalid tutorial reference.");
            }
            Require(Settings != null && Settings.HandSize > 0 && Settings.HandSize <= DeckSize &&
                Settings.Traversal.All(t => field.Setup.Find(t.ActorId) != null),
                "Invalid hand size or traversal reference.");
            var result = new ConfirmedBattle(BattleId, Request, StartedUtc, field, Inventory, Seed,
                FirstConfirmedM1Start, Settings.Restore(), CatalogVersion, catalog, Tutorial,
                Objective, Difficulty, FixedDeployment, Settings.Selection());
            Require(GameDayId == result.GameDayId, "Game day does not match the confirmed UTC start.");
            return result;
        }
    }

    internal sealed class SavedSettings
    {
        public int Version, HandSize, ActionLimit, WaitingCost, EnemyWaitingCap, ExchangeCost, ExchangeActions,
            MaxExchanges, MaxCardsPerExchange, Directions, MinRange, RearArcDegrees, SelectionVersion;
        public bool ConfirmWait, PassAllies, PassEnemies, CombatantsBlockSight, IncludeRearDiagonals;
        public MeleePattern MeleePattern;
        public RangeMetric RangeMetric;
        public Ratio ChoiceWindow, MinWeight, MaxWeight;
        public Permission[] Traversal;

        internal sealed class Permission
        {
            public string ActorId;
            public bool? Allies, Enemies;
        }

        internal static SavedSettings Capture(BattleSettings settings, EnemySelectionRules selection)
        {
            var t = settings.Turns;
            var m = settings.Movement;
            var a = settings.Targeting;
            return new SavedSettings
            {
                Version = settings.Version, HandSize = settings.HandSize, ActionLimit = t.ActionLimit,
                WaitingCost = (int)t.WaitingCost.Numerator, ConfirmWait = t.ConfirmWait,
                EnemyWaitingCap = (int)t.EnemyWaitingCap.Numerator, ExchangeCost = (int)t.ExchangeCost.Numerator,
                ExchangeActions = t.ExchangeActions, MaxExchanges = t.MaxExchanges, MaxCardsPerExchange = t.MaxCardsPerExchange,
                Directions = m.Directions, PassAllies = m.PassAllies, PassEnemies = m.PassEnemies,
                Traversal = m.Traversal.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new Permission
                    { ActorId = p.Key, Allies = p.Value.Allies, Enemies = p.Value.Enemies }).ToArray(),
                MeleePattern = (MeleePattern)a.MeleePattern, RangeMetric = (RangeMetric)a.RangeMetric, MinRange = a.MinRange,
                CombatantsBlockSight = a.CombatantsBlockSight, IncludeRearDiagonals = a.IncludeRearDiagonals,
                RearArcDegrees = a.RearArcDegrees, SelectionVersion = selection.Version,
                ChoiceWindow = selection.ChoiceWindow, MinWeight = selection.MinWeight, MaxWeight = selection.MaxWeight
            };
        }

        internal EnemySelectionRules Selection() =>
            new(new EnemySelectionOverrides(ChoiceWindow, MinWeight, MaxWeight), version: SelectionVersion);

        internal BattleSettings Restore() => new(HandSize, ActionLimit, WaitingCost, ConfirmWait, EnemyWaitingCap,
            ExchangeCost, ExchangeActions, MaxExchanges, MaxCardsPerExchange, Directions, PassAllies, PassEnemies,
            Traversal.ToDictionary(p => p.ActorId, p => (p.Allies, p.Enemies)), MeleePattern, RangeMetric, MinRange,
            CombatantsBlockSight, IncludeRearDiagonals, RearArcDegrees, Version);
    }

    internal sealed class SavedCard
    {
        public string Id, Requirement;
        public CardAccess Access;
        public Rules.CardRarity? Rarity;
        public Rules.CardEffect Effect;
        public int? MinRange, CopyLimit;
        public int MaxRange, Cooldown;
        public bool RequiresLineOfSight;
        public CardLevel[] Levels;
        public CardDisposition AfterUse;
        public Rules.MeleePattern? MeleePattern;
        public Rules.RangeMetric? RangeMetric;
        public FacingBehavior FacingAfterUse;

        internal static SavedCard Capture(CardDefinition c) => new()
        {
            Id = c.Id, Requirement = c.Requirement, Access = c.Access, Rarity = c.Rarity, Effect = c.Effect,
            MinRange = c.MinRange, MaxRange = c.MaxRange, RequiresLineOfSight = c.RequiresLineOfSight,
            Levels = Enumerable.Range(1, c.MaxLevel).Select(c.AtLevel).ToArray(), Cooldown = c.Cooldown,
            CopyLimit = c.CopyLimit, AfterUse = c.AfterUse, MeleePattern = c.MeleePattern,
            RangeMetric = c.RangeMetric, FacingAfterUse = c.FacingAfterUse
        };

        internal CardDefinition Restore() => new(Id, Access, Requirement, Rarity, Effect, MinRange, MaxRange,
            RequiresLineOfSight, Levels, Cooldown, CopyLimit, AfterUse, MeleePattern, RangeMetric,
            Effect == Rules.CardEffect.Move ? null : FacingAfterUse);
    }

    internal sealed class SavedUnit
    {
        public string Id, BasicMoveId;
        public Team Team;
        public Facing Facing;
        public int Hp, Speed, MovementRange, ShieldPercent;
        public string[] Tags, FixedCards, KeyCards;
        public EnemyScoringRules Scoring;
        public Reach[] PublicAttacks;

        internal sealed class Reach
        {
            public bool IsMelee, RequiresLineOfSight;
            public Rules.MeleePattern? Pattern;
            public int MinRange, MaxRange;
            public Rules.RangeMetric? Metric;

            internal PublicAttackProfile Restore() => IsMelee ? new PublicAttackProfile(Pattern) :
                new PublicAttackProfile(MinRange, MaxRange, RequiresLineOfSight, Metric);
        }

        internal static SavedUnit Capture(UnitDefinition u) => new()
        {
            Id = u.Id, BasicMoveId = u.BasicMoveId, Team = (Team)u.Team, Facing = (Facing)u.Facing,
            Hp = u.Vitals.MaxHp, Speed = u.Speed, MovementRange = u.MovementRange, ShieldPercent = u.ShieldPercent,
            Tags = u.Tags.ToArray(), FixedCards = u.FixedCards.ToArray(), KeyCards = u.KeyCards.ToArray(),
            Scoring = u.Scoring, PublicAttacks = u.PublicAttacks.Select(a => new Reach
            {
                IsMelee = a.IsMelee, Pattern = a.Pattern, MinRange = a.MinRange, MaxRange = a.MaxRange,
                RequiresLineOfSight = a.RequiresLineOfSight, Metric = a.Metric
            }).ToArray()
        };

        internal UnitDefinition Restore() => new(Id, (Rules.Team)Team, (Rules.Facing)Facing, Hp, Speed,
            MovementRange, ShieldPercent, Tags, FixedCards, BasicMoveId, PublicAttacks.Select(a => a.Restore()),
            Scoring, KeyCards);
    }
}

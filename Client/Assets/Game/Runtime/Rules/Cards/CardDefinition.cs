using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    public enum CardAccess { Universal, Class, Unique, Enemy }
    public enum CardRarity { Common, Uncommon, Rare, Epic, Legendary }
    public enum CardEffect { Melee, Ranged, Shield, Move }
    public enum CardDisposition { Graveyard, Exhaust }
    public enum MeleePattern { Adjacent, Orthogonal, StraightTwo }
    public enum RangeMetric { Euclidean, Manhattan, Chebyshev }
    public enum FacingBehavior { Preserve, FaceTarget }
    public enum AttackSide { Front, Flank, Rear }

    public sealed class DirectionalEffect
    {
        public AttackSide Side { get; }
        public int? Amount { get; }
        public bool BypassShield { get; }

        public DirectionalEffect(AttackSide side, int? amount = null, bool bypassShield = false)
        {
            if (!Enum.IsDefined(typeof(AttackSide), side)) throw new ArgumentOutOfRangeException(nameof(side));
            if (amount <= 0 || (!amount.HasValue && !bypassShield))
                throw new ArgumentException("A directional effect needs a positive amount or shield bypass.");
            Side = side;
            Amount = amount;
            BypassShield = bypassShield;
        }
    }

    public readonly struct CardLevel
    {
        public int TimeCost { get; }
        public int Amount { get; }
        public DirectionalEffect Directional { get; }

        public CardLevel(int timeCost, int amount, DirectionalEffect directional = null)
        {
            TimeCost = timeCost;
            Amount = amount;
            Directional = directional;
        }
    }

    public sealed class CardDefinition
    {
        private readonly CardLevel[] levels;

        public string Id { get; }
        public CardAccess Access { get; }
        public string Requirement { get; }
        public CardRarity? Rarity { get; }
        public int? CopyLimit { get; }
        public int MaxLevel => levels.Length;
        public CardEffect Effect { get; }
        public int? MinRange { get; }
        public int MaxRange { get; }
        public MeleePattern? MeleePattern { get; }
        public RangeMetric? RangeMetric { get; }
        public FacingBehavior FacingAfterUse { get; }
        public bool RequiresLineOfSight { get; }
        public int Cooldown { get; }
        public CardDisposition AfterUse { get; }

        public CardDefinition(string id, CardAccess access, string requirement, CardRarity? rarity,
            CardEffect effect, int? minRange, int maxRange, bool requiresLineOfSight,
            IEnumerable<CardLevel> levels, int cooldown = 0, int? copyLimit = null,
            CardDisposition afterUse = CardDisposition.Graveyard, MeleePattern? meleePattern = null,
            RangeMetric? rangeMetric = null, FacingBehavior? facingAfterUse = null)
        {
            Id = BattleCatalog.Identifier(id);
            bool playerCard = access != CardAccess.Enemy;
            if (!Enum.IsDefined(typeof(CardAccess), access) || rarity.HasValue != playerCard ||
                (rarity.HasValue && !Enum.IsDefined(typeof(CardRarity), rarity.Value)))
                throw new ArgumentException($"Invalid access or rarity for '{id}'.");
            if (access == CardAccess.Class || access == CardAccess.Unique)
                Requirement = BattleCatalog.Identifier(requirement);
            else if (requirement != null)
                throw new ArgumentException($"Unexpected access requirement for '{id}'.");
            if (copyLimit <= 0 || cooldown < 0 || (playerCard && cooldown != 0))
                throw new ArgumentException($"Invalid copy limit or cooldown for '{id}'.");
            if (!Enum.IsDefined(typeof(CardDisposition), afterUse))
                throw new ArgumentOutOfRangeException(nameof(afterUse));
            if (meleePattern.HasValue && (effect != CardEffect.Melee ||
                !Enum.IsDefined(typeof(MeleePattern), meleePattern.Value)))
                throw new ArgumentException($"Invalid melee pattern for '{id}'.");
            if (rangeMetric.HasValue && (effect != CardEffect.Ranged ||
                !Enum.IsDefined(typeof(RangeMetric), rangeMetric.Value)))
                throw new ArgumentException($"Invalid range metric for '{id}'.");
            if (facingAfterUse.HasValue && (effect == CardEffect.Move ||
                !Enum.IsDefined(typeof(FacingBehavior), facingAfterUse.Value)))
                throw new ArgumentException($"Invalid facing behavior for '{id}'.");

            // Only primary effects have targeting data. A move takes its range from the user.
            bool attack = effect == CardEffect.Melee || effect == CardEffect.Ranged;
            bool validTarget = effect switch
            {
                CardEffect.Melee => minRange == 1 && requiresLineOfSight &&
                    maxRange == (meleePattern == Rules.MeleePattern.StraightTwo ? 2 : 1),
                CardEffect.Ranged => (minRange ?? 1) >= 1 && maxRange >= (minRange ?? 1),
                CardEffect.Shield => minRange >= 0 && maxRange >= minRange,
                CardEffect.Move => access == CardAccess.Enemy && cooldown == 0 &&
                    minRange == 0 && maxRange == 0 && !requiresLineOfSight,
                _ => throw new ArgumentException($"Unknown effect for '{id}'.")
            };
            if (!validTarget) throw new ArgumentException($"Invalid {effect} parameters for '{id}'.");
            this.levels = levels?.ToArray() ?? throw new ArgumentNullException(nameof(levels));
            if (this.levels.Length == 0 || this.levels.Any(l => l.TimeCost <= 0 ||
                (effect == CardEffect.Move ? l.Amount != 0 : l.Amount <= 0) || (!attack && l.Directional != null)))
                throw new ArgumentException($"Missing or invalid levels for '{id}'.");

            Access = access;
            Rarity = rarity;
            CopyLimit = copyLimit;
            Effect = effect;
            MinRange = minRange;
            MaxRange = maxRange;
            MeleePattern = meleePattern;
            RangeMetric = rangeMetric;
            FacingAfterUse = facingAfterUse ?? (attack ? FacingBehavior.FaceTarget : FacingBehavior.Preserve);
            RequiresLineOfSight = requiresLineOfSight;
            Cooldown = cooldown;
            AfterUse = afterUse;
        }

        public CardLevel AtLevel(int level) => level >= 1 && level <= MaxLevel
            ? levels[level - 1] : throw new ArgumentOutOfRangeException(nameof(level), level, $"Invalid level for '{Id}'.");

        public bool Allows(UnitDefinition unit) => unit.Team == Team.Enemy
            ? Access == CardAccess.Enemy && unit.FixedCards.Contains(Id)
            : Access switch
            {
                CardAccess.Universal => true,
                CardAccess.Class => unit.Tags.Contains(Requirement),
                CardAccess.Unique => unit.Id == Requirement,
                _ => false
            };

        // A separate use of the same card. No primary target or effect is involved.
        public (int TimeCost, int MovementRange) NormalMoveFor(UnitDefinition unit, int level)
        {
            if (!Allows(unit) || (unit.Team == Team.Enemy && (Id != unit.BasicMoveId || Effect != CardEffect.Move)))
                throw new ArgumentException($"'{unit.Id}' cannot move with '{Id}'.");
            return (AtLevel(level).TimeCost, unit.MovementRange);
        }
    }
}

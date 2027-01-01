using System;

namespace Game.Rules
{
    // Public reach only. No card identity, ownership, price or damage enters a threat estimate.
    public sealed class PublicAttackProfile
    {
        public bool IsMelee { get; }
        public MeleePattern? Pattern { get; }
        public int MinRange { get; }
        public int MaxRange { get; }
        public bool RequiresLineOfSight { get; }
        public RangeMetric? Metric { get; }

        public PublicAttackProfile(MeleePattern? pattern = null)
        {
            if (pattern.HasValue && !Enum.IsDefined(typeof(MeleePattern), pattern.Value))
                throw new ArgumentOutOfRangeException(nameof(pattern));
            IsMelee = true;
            Pattern = pattern;
            RequiresLineOfSight = true;
        }

        public PublicAttackProfile(int minRange, int maxRange, bool requiresLineOfSight = true,
            RangeMetric? metric = null)
        {
            if (minRange < 1 || minRange > maxRange) throw new ArgumentOutOfRangeException(nameof(minRange));
            if (metric.HasValue && !Enum.IsDefined(typeof(RangeMetric), metric.Value))
                throw new ArgumentOutOfRangeException(nameof(metric));
            MinRange = minRange;
            MaxRange = maxRange;
            RequiresLineOfSight = requiresLineOfSight;
            Metric = metric;
        }

        internal bool Reaches(BattleSetup setup, TargetingRules rules, Combatant hero, Cell from, Cell to) =>
            TargetingRules.CheckRange(from, to, IsMelee ? Pattern ?? rules.MeleePattern : null,
                MinRange, MaxRange, Metric ?? rules.RangeMetric) == TargetRejection.None &&
            (!RequiresLineOfSight || rules.HasLineOfSight(setup, hero, from, to));
    }
}

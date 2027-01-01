using System;

namespace Game.Rules
{
    // Null means inherit. A zero window explicitly restricts the draw to the best scores.
    public sealed class EnemySelectionOverrides
    {
        public static EnemySelectionOverrides Easy { get; } = new(choiceWindow: new Ratio(15, 100));

        public Ratio? ChoiceWindow { get; }
        public Ratio? MinWeight { get; }
        public Ratio? MaxWeight { get; }

        public EnemySelectionOverrides(Ratio? choiceWindow = null, Ratio? minWeight = null, Ratio? maxWeight = null)
        {
            if (choiceWindow?.CompareTo(1) > 0) throw new ArgumentOutOfRangeException(nameof(choiceWindow));
            if (minWeight?.IsZero == true) throw new ArgumentOutOfRangeException(nameof(minWeight));
            if (maxWeight?.IsZero == true) throw new ArgumentOutOfRangeException(nameof(maxWeight));
            ChoiceWindow = choiceWindow;
            MinWeight = minWeight;
            MaxWeight = maxWeight;
        }
    }

    // Resolve the explicit layers once per configuration, independently of the scoring coefficients.
    public sealed class EnemySelectionRules
    {
        public static EnemySelectionRules Default { get; } = new();

        public int Version { get; }
        public Ratio ChoiceWindow { get; } = new(1, 10);
        public Ratio MinWeight { get; } = 1;
        public Ratio MaxWeight { get; } = 10;

        public EnemySelectionRules(EnemySelectionOverrides battle = null, EnemySelectionOverrides difficulty = null,
            EnemySelectionOverrides role = null, EnemySelectionOverrides enemyType = null,
            EnemySelectionOverrides unit = null, EnemySelectionOverrides phase = null, int version = 1)
        {
            if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
            Version = version;
            foreach (var layer in new[] { battle, difficulty, role, enemyType, unit, phase })
            {
                if (layer == null) continue;
                ChoiceWindow = layer.ChoiceWindow ?? ChoiceWindow;
                MinWeight = layer.MinWeight ?? MinWeight;
                MaxWeight = layer.MaxWeight ?? MaxWeight;
            }
            if (MaxWeight.CompareTo(MinWeight) <= 0)
                throw new ArgumentException("Maximum selection weight must exceed the minimum.");
        }

        internal Ratio Weight(Ratio score, Ratio lower, Ratio top) => top.Equals(lower)
            ? MaxWeight
            : MinWeight + (MaxWeight - MinWeight) * (score - lower) / (top - lower);
    }
}

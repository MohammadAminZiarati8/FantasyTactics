using System;
using System.Numerics;

namespace Game.Rules
{
    // Exact, nonnegative battle time. BigInteger also protects intermediate cross products.
    public readonly struct BattleTime : IComparable<BattleTime>, IEquatable<BattleTime>
    {
        public const int BaseSpeed = 100;
        public static BattleTime Zero => default;

        internal Ratio Value { get; }
        public BigInteger Numerator => Value.Numerator;
        public BigInteger Denominator => Value.Denominator;

        public BattleTime(long units) : this(units, 1) { }

        public BattleTime(BigInteger numerator, BigInteger denominator) : this(new Ratio(numerator, denominator)) { }

        private BattleTime(Ratio value) => Value = value;

        public static BattleTime EffectiveCost(int cardCost, int speed = BaseSpeed)
        {
            if (cardCost <= 0) throw new ArgumentOutOfRangeException(nameof(cardCost));
            if (speed <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
            return new BattleTime((BigInteger)cardCost * BaseSpeed, speed);
        }

        public static BattleTime operator +(BattleTime a, BattleTime b) => new(a.Value + b.Value);
        public static BattleTime operator -(BattleTime a, BattleTime b) => new(a.Value - b.Value);

        public BattleTime RemainingUntil(BattleTime target) => CompareTo(target) < 0 ? target - this : Zero;

        public int CompareTo(BattleTime other) => Value.CompareTo(other.Value);
        public bool Equals(BattleTime other) => Value.Equals(other.Value);
        public override bool Equals(object obj) => obj is BattleTime other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Value.ToString();
    }
}

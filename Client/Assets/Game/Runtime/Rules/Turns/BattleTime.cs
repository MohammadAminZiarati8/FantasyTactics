using System;
using System.Globalization;
using System.Numerics;

namespace Game.Rules
{
    // Exact, nonnegative battle time. BigInteger also protects intermediate cross products.
    public readonly struct BattleTime : IComparable<BattleTime>, IEquatable<BattleTime>
    {
        public const int BaseSpeed = 100;
        public static BattleTime Zero => default;

        private readonly BigInteger denominator;
        public BigInteger Numerator { get; }
        // Keep default(BattleTime) equivalent to 0/1.
        public BigInteger Denominator => denominator.IsZero ? BigInteger.One : denominator;

        public BattleTime(long units) : this(units, 1) { }

        public BattleTime(BigInteger numerator, BigInteger denominator)
        {
            if (numerator.Sign < 0) throw new ArgumentOutOfRangeException(nameof(numerator));
            if (denominator.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(denominator));
            var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            Numerator = numerator / divisor;
            this.denominator = denominator / divisor;
        }

        public static BattleTime EffectiveCost(int cardCost, int speed = BaseSpeed)
        {
            if (cardCost <= 0) throw new ArgumentOutOfRangeException(nameof(cardCost));
            if (speed <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
            return new BattleTime((BigInteger)cardCost * BaseSpeed, speed);
        }

        public static BattleTime operator +(BattleTime a, BattleTime b) =>
            new(a.Numerator * b.Denominator + b.Numerator * a.Denominator, a.Denominator * b.Denominator);

        public static BattleTime operator -(BattleTime a, BattleTime b) =>
            new(a.Numerator * b.Denominator - b.Numerator * a.Denominator, a.Denominator * b.Denominator);

        public BattleTime RemainingUntil(BattleTime target) => CompareTo(target) < 0 ? target - this : Zero;

        public int CompareTo(BattleTime other) =>
            (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);

        public bool Equals(BattleTime other) => Numerator == other.Numerator && Denominator == other.Denominator;
        public override bool Equals(object obj) => obj is BattleTime other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);
        public override string ToString() => Denominator.IsOne
            ? Numerator.ToString(CultureInfo.InvariantCulture)
            : FormattableString.Invariant($"{Numerator}/{Denominator}");
    }
}

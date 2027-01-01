using System;
using System.Globalization;
using System.Numerics;

namespace Game.Rules
{
    // Exact, nonnegative values for time, weights and scores. The default value represents 0/1.
    public readonly struct Ratio : IComparable<Ratio>, IEquatable<Ratio>
    {
        private readonly BigInteger denominator;
        public BigInteger Numerator { get; }
        public BigInteger Denominator => denominator.IsZero ? BigInteger.One : denominator;
        public bool IsZero => Numerator.IsZero;

        public Ratio(BigInteger numerator, BigInteger denominator)
        {
            if (numerator.Sign < 0) throw new ArgumentOutOfRangeException(nameof(numerator));
            if (denominator.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(denominator));
            var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            Numerator = numerator / divisor;
            this.denominator = denominator / divisor;
        }

        public static implicit operator Ratio(int value) => new(value, 1);

        public static Ratio operator +(Ratio a, Ratio b) =>
            new(a.Numerator * b.Denominator + b.Numerator * a.Denominator, a.Denominator * b.Denominator);

        public static Ratio operator -(Ratio a, Ratio b) =>
            new(a.Numerator * b.Denominator - b.Numerator * a.Denominator, a.Denominator * b.Denominator);

        public static Ratio operator *(Ratio a, Ratio b) =>
            new(a.Numerator * b.Numerator, a.Denominator * b.Denominator);

        public static Ratio operator /(Ratio a, Ratio b) =>
            b.IsZero ? throw new DivideByZeroException() :
                new(a.Numerator * b.Denominator, a.Denominator * b.Numerator);

        public Ratio CappedAt(Ratio limit) => CompareTo(limit) > 0 ? limit : this;

        public int CompareTo(Ratio other) =>
            (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);

        public bool Equals(Ratio other) => Numerator == other.Numerator && Denominator == other.Denominator;
        public override bool Equals(object obj) => obj is Ratio other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);
        public override string ToString() => Denominator.IsOne
            ? Numerator.ToString(CultureInfo.InvariantCulture)
            : FormattableString.Invariant($"{Numerator}/{Denominator}");
    }
}

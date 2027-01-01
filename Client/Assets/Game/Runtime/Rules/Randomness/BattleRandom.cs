using System;
using System.Numerics;

namespace Game.Rules
{
    // One working copy per attempt. Only capture a new committed state on success.
    public sealed class BattleRandom
    {
        public const int AlgorithmVersion = 1;
        public const int SeedDerivationVersion = 1;

        // PCG sequence selectors are permanent protocol values, independent of call order.
        private const ulong ShuffleIncrement = (54UL << 1) | 1;
        private const ulong EffectsIncrement = (55UL << 1) | 1;
        private const ulong AiIncrement = (56UL << 1) | 1;

        private readonly ulong seed;
        public BattleRandomStream Shuffle { get; }
        public BattleRandomStream Effects { get; }
        public BattleRandomStream Ai { get; }

        private BattleRandom(ulong seed, ulong shuffle, ulong effects, ulong ai)
        {
            this.seed = seed;
            Shuffle = new BattleRandomStream(shuffle, ShuffleIncrement);
            Effects = new BattleRandomStream(effects, EffectsIncrement);
            Ai = new BattleRandomStream(ai, AiIncrement);
        }

        public static BattleRandom FromSeed(ulong seed, int algorithmVersion = AlgorithmVersion,
            int seedDerivationVersion = SeedDerivationVersion)
        {
            RequireVersions(algorithmVersion, seedDerivationVersion);
            return new BattleRandom(seed,
                BattleRandomStream.InitialState(seed, ShuffleIncrement),
                BattleRandomStream.InitialState(seed, EffectsIncrement),
                BattleRandomStream.InitialState(seed, AiIncrement));
        }

        internal static void RequireVersions(int algorithmVersion, int seedDerivationVersion)
        {
            if (algorithmVersion != AlgorithmVersion)
                throw new NotSupportedException($"Unsupported battle RNG algorithm version {algorithmVersion}.");
            if (seedDerivationVersion != SeedDerivationVersion)
                throw new NotSupportedException($"Unsupported battle seed derivation version {seedDerivationVersion}.");
        }

        public BattleRandomState Capture() => new(seed, Shuffle.State, Effects.State, Ai.State);

        public static BattleRandom Restore(BattleRandomState snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            return new BattleRandom(snapshot.Seed, snapshot.Shuffle, snapshot.Effects, snapshot.Ai);
        }
    }

    // PCG XSH-RR 64/32 (setseq). See Docs/Battle-Randomness-FA.md for the replay contract.
    public sealed class BattleRandomStream
    {
        private readonly ulong increment;
        internal ulong State { get; private set; }

        internal BattleRandomStream(ulong state, ulong increment)
        {
            State = state;
            this.increment = increment;
        }

        private static ulong Advance(ulong state, ulong increment) =>
            unchecked(state * 6364136223846793005UL + increment);

        // The reference initializer steps from zero to increment, adds the seed, then steps again.
        internal static ulong InitialState(ulong seed, ulong increment) =>
            Advance(unchecked(increment + seed), increment);

        public uint NextUInt32()
        {
            ulong previous = State;
            State = Advance(previous, increment);
            uint word = unchecked((uint)((previous ^ (previous >> 18)) >> 27));
            int rotation = (int)(previous >> 59);
            return (word >> rotation) | (word << ((32 - rotation) & 31));
        }

        // Uniform in [0, exclusiveMax). The accepted interval has a multiple of exclusiveMax words.
        public uint NextBelow(uint exclusiveMax)
        {
            if (exclusiveMax == 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMax));
            if (exclusiveMax == 1) return 0;

            uint threshold = (uint)((1UL << 32) % exclusiveMax);
            uint word;
            do word = NextUInt32();
            while (word < threshold);
            return word % exclusiveMax;
        }

        // Exact rational weights can require more than one PCG word. Extend the same
        // rejection rule to the smallest whole number of words, most significant first.
        public BigInteger NextBelow(BigInteger exclusiveMax)
        {
            if (exclusiveMax.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMax));
            if (exclusiveMax <= uint.MaxValue) return NextBelow((uint)exclusiveMax);

            int words = ((exclusiveMax - 1).GetByteCount(isUnsigned: true) + 3) / 4;
            var threshold = (BigInteger.One << checked(32 * words)) % exclusiveMax;
            BigInteger sample;
            do
            {
                sample = BigInteger.Zero;
                for (int i = 0; i < words; i++) sample = (sample << 32) | NextUInt32();
            }
            while (sample < threshold);
            return sample % exclusiveMax;
        }

        public int NextIndex(int optionCount)
        {
            if (optionCount <= 0) throw new ArgumentOutOfRangeException(nameof(optionCount));
            return (int)NextBelow((uint)optionCount);
        }
    }
}

using System;
using System.Globalization;

namespace Game.Rules
{
    // Immutable snapshot. Only the canonical string crosses the transfer boundary.
    public sealed class BattleRandomState
    {
        public const int FormatVersion = 1;
        internal ulong Seed { get; }
        internal ulong Shuffle { get; }
        internal ulong Effects { get; }
        internal ulong Ai { get; }

        internal BattleRandomState(ulong seed, ulong shuffle, ulong effects, ulong ai)
        {
            Seed = seed;
            Shuffle = shuffle;
            Effects = effects;
            Ai = ai;
        }

        public string Serialize() => FormattableString.Invariant(
            $"{FormatVersion}:{BattleRandom.AlgorithmVersion}:{BattleRandom.SeedDerivationVersion}:{Seed:x16}:{Shuffle:x16}:{Effects:x16}:{Ai:x16}");

        public static BattleRandomState Deserialize(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            // Three nonnegative Int32 versions, four UInt64 words and six separators.
            if (text.Length > 3 * 10 + 4 * 16 + 6) throw new FormatException("Battle RNG state is too long.");
            string[] fields = text.Split(':');
            if (fields.Length != 7) throw new FormatException("Expected seven battle RNG fields.");

            int format = ReadVersion(fields[0]);
            if (format != FormatVersion)
                throw new NotSupportedException($"Unsupported battle RNG state format {format}.");
            BattleRandom.RequireVersions(ReadVersion(fields[1]), ReadVersion(fields[2]));
            return new BattleRandomState(ReadWord(fields[3]), ReadWord(fields[4]),
                ReadWord(fields[5]), ReadWord(fields[6]));
        }

        private static int ReadVersion(string field)
        {
            if (!int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out int version)
                || field != version.ToString(CultureInfo.InvariantCulture))
                throw new FormatException("Expected a canonical nonnegative integer version.");
            return version;
        }

        private static ulong ReadWord(string field)
        {
            if (field.Length != 16
                || !ulong.TryParse(field, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong word)
                || field != word.ToString("x16", CultureInfo.InvariantCulture))
                throw new FormatException("Expected exactly 16 lowercase hexadecimal digits.");
            return word;
        }
    }
}

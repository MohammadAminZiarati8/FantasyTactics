using System;
using System.Numerics;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Game.Rules.Tests
{
    [Category("Randomness")]
    public sealed class RandomnessTests
    {
        private const string Initial =
            "1:1:1:000000000000002a:185706b82c2e03f8:c8faef12c5590254:799ed76d5e8400b0";
        private const string AfterThree =
            "1:1:1:000000000000002a:f7079824c154bf23:c8faef12c5590254:799ed76d5e8400b0";

        // pcg32-demo round 1, plus pcg-c-basic bc39cd7 with initseq 55 and 56.
        [Test]
        public void VersionOneMatchesIndependentPcg32Vectors()
        {
            var random = BattleRandom.FromSeed(42, algorithmVersion: 1, seedDerivationVersion: 1);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(Initial));
            Assert.That(Draw(random.Shuffle, 6), Is.EqualTo(new uint[] {
                0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b, 0xcbed606e }));
            Assert.That(Draw(random.Effects, 6), Is.EqualTo(new uint[] {
                0xadd2c78f, 0x335de4ab, 0xb53e3abc, 0x6763a1bb, 0x7eca047b, 0xc466f69f }));
            Assert.That(Draw(random.Ai, 6), Is.EqualTo(new uint[] {
                0x42ba67b2, 0x360e3996, 0xcb013682, 0xd8a2c048, 0x21c80d81, 0xdf1999d3 }));
        }

        [Test]
        public void SeedExtremesUseAllBitsAndWrapModuloTwoToThe64()
        {
            var zero = BattleRandom.FromSeed(0);
            Assert.That(zero.Capture().Serialize(), Is.EqualTo(
                "1:1:1:0000000000000000:9ae4f7499ba72696:4b88dfa434d224f2:fc2cc7fecdfd234e"));
            var max = BattleRandom.FromSeed(ulong.MaxValue);
            Assert.That(max.Capture().Serialize(), Is.EqualTo(
                "1:1:1:ffffffffffffffff:4293031c4f11a769:f336eb76e83ca5c5:a3dad3d18167a421"));
            Assert.That(Draw(max.Shuffle, 3), Is.EqualTo(new uint[] { 0x11526277, 0xe6d82672, 0xaf1798ba }));
            Assert.That(BattleRandom.FromSeed(1UL << 63).Capture().Serialize(), Is.EqualTo(
                "1:1:1:8000000000000000:1ae4f7499ba72696:cb88dfa434d224f2:7c2cc7fecdfd234e"));
        }

        [Test]
        public void InterleavedDrawsMatchThreeIsolatedSequences()
        {
            const ulong seed = 0x0020000000000001;
            var mixed = BattleRandom.FromSeed(seed);
            var shuffle = BattleRandom.FromSeed(seed).Shuffle;
            var effects = BattleRandom.FromSeed(seed).Effects;
            var ai = BattleRandom.FromSeed(seed).Ai;
            for (int i = 1; i <= 128; i++)
            {
                Assert.That(mixed.Ai.NextBelow(0x80000001), Is.EqualTo(ai.NextBelow(0x80000001)));
                if (i % 3 == 0)
                    Assert.That(mixed.Shuffle.NextIndex(i), Is.EqualTo(shuffle.NextIndex(i)));
                Assert.That(mixed.Effects.NextUInt32(), Is.EqualTo(effects.NextUInt32()));
                Assert.That(mixed.Ai.NextIndex(i), Is.EqualTo(ai.NextIndex(i)));
            }
        }

        [Test]
        public void PublishedSequenceContinuesFromTheDocumentedSnapshot()
        {
            var random = BattleRandom.FromSeed(42);
            Draw(random.Shuffle, 3);
            var snapshot = random.Capture();
            Assert.That(snapshot.Serialize(), Is.EqualTo(AfterThree));
            var restored = BattleRandom.Restore(BattleRandomState.Deserialize(AfterThree));
            Assert.That(Draw(restored.Shuffle, 3), Is.EqualTo(new uint[] { 0x83d2f293, 0xbfa4784b, 0xcbed606e }));
            Assert.That(restored.Effects.NextUInt32(), Is.EqualTo(0xadd2c78fu));
            Assert.That(restored.Ai.NextUInt32(), Is.EqualTo(0x42ba67b2u));
            Assert.That(snapshot.Serialize(), Is.EqualTo(AfterThree));
        }

        [Test]
        public void SameSeedAndRestorationAtEveryStepMatchUninterruptedPlay()
        {
            var continuous = BattleRandom.FromSeed(ulong.MaxValue);
            var resumed = BattleRandom.FromSeed(ulong.MaxValue);
            for (int i = 1; i <= 64; i++)
            {
                Assert.That(resumed.Shuffle.NextIndex(i), Is.EqualTo(continuous.Shuffle.NextIndex(i)));
                Assert.That(resumed.Effects.NextBelow(0x80000001), Is.EqualTo(continuous.Effects.NextBelow(0x80000001)));
                Assert.That(resumed.Ai.NextUInt32(), Is.EqualTo(continuous.Ai.NextUInt32()));
                var text = resumed.Capture().Serialize();
                resumed = BattleRandom.Restore(BattleRandomState.Deserialize(text));
                Assert.That(resumed.Capture().Serialize(), Is.EqualTo(continuous.Capture().Serialize()));
            }
        }

        [Test]
        public void AdjacentLargeIntegersSurviveJsonStringTransfer()
        {
            const string text = "1:1:1:ffffffffffffffff:0020000000000000:0020000000000001:8000000000000001";
            string json = JsonConvert.SerializeObject(BattleRandomState.Deserialize(text).Serialize());
            var state = BattleRandomState.Deserialize(JsonConvert.DeserializeObject<string>(json));
            Assert.That(BattleRandom.Restore(state).Capture().Serialize(), Is.EqualTo(text));
        }

        [Test]
        public void RejectionAdvancesOnlyTheRequestedStreamThroughAllFiveRejectedWords()
        {
            var random = BattleRandom.FromSeed(2);
            var control = BattleRandom.FromSeed(2);
            Assert.That(Draw(control.Shuffle, 6), Is.EqualTo(new uint[] {
                0x60388cd4, 0x604a7911, 0x14d3bf54, 0x2414217b, 0x6b355884, 0xfad023bc }));
            Assert.That(random.Shuffle.NextBelow(0x80000001), Is.EqualTo(0x7ad023bbu));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(control.Capture().Serialize()));
        }

        // For six choices the threshold is four. Exercise both sides, including equality.
        [TestCase("0000000018000000", 3, "cb0a6f9773a72696")]
        [TestCase("0000000020000000", 4, "a992afe5a000006d")]
        [TestCase("0000000000000000", 5, "0b98f44445d432cb")]
        public void RejectionStartsAtZeroAndAcceptsTheThreshold(string before, int expected, string after)
        {
            var random = WithShuffleState(before);
            Assert.That(random.Shuffle.NextIndex(6), Is.EqualTo(expected));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(Initial.Replace("185706b82c2e03f8", after)));
        }

        [Test]
        public void ExtremeStatesAndRotationCountsMatchTheCReference()
        {
            var random = WithShuffleState("ffffffffffffffff");
            Assert.That(random.Shuffle.NextUInt32(), Is.EqualTo(0xfff00001u));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(Initial.Replace("185706b82c2e03f8", "a7ae0bd2b36a8140")));
            Assert.That(WithShuffleState("0000000000000000").Shuffle.NextUInt32(), Is.Zero);
        }

        [Test]
        public void UpperBoundsAreExclusiveIncludingUnsignedAndSignedMaxima()
        {
            Assert.That(BattleRandom.FromSeed(42).Shuffle.NextBelow(uint.MaxValue), Is.EqualTo(0xa15c02b7u));
            Assert.That(BattleRandom.FromSeed(42).Shuffle.NextIndex(int.MaxValue), Is.EqualTo(0x215c02b8));
            Assert.That(BattleRandom.FromSeed(42).Shuffle.NextBelow(0x80000000), Is.EqualTo(0x215c02b7u));
            Assert.That(WithShuffleState("0000000000000000").Shuffle.NextBelow(2), Is.Zero);
            Assert.That(BattleRandom.FromSeed(42).Shuffle.NextIndex(2), Is.EqualTo(1));
        }

        [Test]
        public void WideBoundsUseWholeWordsInOrderAndRejectIncompleteIntervals()
        {
            var random = BattleRandom.FromSeed(42);
            var control = BattleRandom.FromSeed(42);
            Assert.Throws<ArgumentOutOfRangeException>(() => random.Ai.NextBelow(BigInteger.Zero));
            Assert.Throws<ArgumentOutOfRangeException>(() => random.Ai.NextBelow(BigInteger.MinusOne));
            Assert.That(random.Ai.NextBelow(BigInteger.One), Is.EqualTo(BigInteger.Zero));
            Assert.That(random.Capture().Serialize(), Is.EqualTo(Initial));

            // The first 64-bit pair is below 2^63 - 1. The second is accepted.
            Assert.That(random.Ai.NextBelow((BigInteger.One << 63) + 1),
                Is.EqualTo(new BigInteger(0x4b013682d8a2c047UL)));
            Draw(control.Ai, 4);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(control.Capture().Serialize()));
            Assert.That(random.Ai.NextBelow(BigInteger.One << 32), Is.EqualTo(new BigInteger(0x21c80d81u)));
            Assert.That(random.Ai.NextBelow(new BigInteger(113)), Is.EqualTo(new BigInteger(0xdf1999d3u % 113)));
            Draw(control.Ai, 2);
            Assert.That(random.Capture().Serialize(), Is.EqualTo(control.Capture().Serialize()));
        }

        [Test]
        public void InvalidBoundsAndSingleOptionsDoNotAdvanceAnyStream()
        {
            var random = BattleRandom.FromSeed(42);
            foreach (var stream in new[] { random.Shuffle, random.Effects, random.Ai })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.NextBelow(0));
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.NextIndex(0));
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.NextIndex(-1));
                Assert.Throws<ArgumentOutOfRangeException>(() => stream.NextIndex(int.MinValue));
                Assert.That(stream.NextBelow(1), Is.Zero);
                Assert.That(stream.NextIndex(1), Is.Zero);
            }
            Assert.That(random.Capture().Serialize(), Is.EqualTo(Initial));
        }

        [Test, Category("Board"), Category("Movement")]
        public void RepeatedPathAndSightPreviewsAndStateReportsLeaveTheNextDrawIntact()
        {
            var random = BattleRandom.FromSeed(42);
            var field = new Battlefield(8, 8, Array.Empty<Cell>(), Array.Empty<Cell>());
            var destination = new Cell(3, 4);
            for (int i = 0; i < 3; i++)
            {
                var moves = new Movement(field, new Cell(3, 6), 2, _ => Occupant.Empty);
                Assert.That(moves.PathTo(destination), Is.EqualTo(new[] { new Cell(3, 5), destination }));
                Assert.That(field.HasLineOfSight(destination, new Cell(3, 3)), Is.True);
                Assert.That(random.Capture().Serialize(), Is.EqualTo(Initial));
            }
            Assert.That(random.Shuffle.NextUInt32(), Is.EqualTo(0xa15c02b7u));
        }

        [Test]
        public void DiscardAndRetryStartAtTheCommittedSnapshotAndCommitIsDetached()
        {
            var committed = BattleRandom.FromSeed(42).Capture();
            var failed = BattleRandom.Restore(committed);
            uint draw = failed.Ai.NextBelow(0x80000001);
            failed.Effects.NextUInt32();
            failed.Shuffle.NextIndex(12);
            Assert.That(committed.Serialize(), Is.EqualTo(Initial));

            var retry = BattleRandom.Restore(committed);
            Assert.That(retry.Ai.NextBelow(0x80000001), Is.EqualTo(draw));
            committed = retry.Capture();
            retry.Shuffle.NextUInt32();
            var next = BattleRandom.Restore(committed);
            Assert.That(next.Shuffle.NextUInt32(), Is.EqualTo(0xa15c02b7u));
            Assert.That(next.Effects.NextUInt32(), Is.EqualTo(0xadd2c78fu));
            Assert.That(next.Ai.NextUInt32(), Is.EqualTo(0xd8a2c048u));
        }

        [Test]
        public void UnknownVersionsCannotStartOrRestoreSilently()
        {
            Assert.Throws<NotSupportedException>(() => BattleRandom.FromSeed(42, algorithmVersion: 2));
            Assert.Throws<NotSupportedException>(() => BattleRandom.FromSeed(42, seedDerivationVersion: 0));
            foreach (string prefix in new[] { "2:1:1", "1:2:1", "1:1:2", "1:1:0", "12:1:1" })
                Assert.Throws<NotSupportedException>(() => BattleRandomState.Deserialize(prefix + Initial.Substring(5)));
        }

        [Test]
        public void MalformedStatesAreRejectedWithoutNormalization()
        {
            Assert.Throws<ArgumentNullException>(() => BattleRandom.Restore(null));
            Assert.Throws<ArgumentNullException>(() => BattleRandomState.Deserialize(null));
            foreach (string text in new[] {
                "", "1:1:1", Initial + ":", Initial + "\n", " " + Initial, "0" + Initial,
                new string('1', 101), "+1" + Initial.Substring(1), "2147483648" + Initial.Substring(1),
                Initial.Substring(0, Initial.Length - 1), Initial.Replace("1:1:1:", "1::1:"),
                Initial.Replace("002a:", "02a:"), Initial.Replace("002a:", "0002a:"),
                Initial.Replace("1857", "0x57"), Initial.Replace("c8fa", "-8fa"),
                Initial.Replace("799e", "۷99e"), Initial.Replace("03f8", "03f\0"),
                Initial.Replace("002a", "002A"), Initial.Replace("00b0", "00g0") })
                Assert.Throws<FormatException>(() => BattleRandomState.Deserialize(text), text);
        }

        private static BattleRandom WithShuffleState(string word) =>
            BattleRandom.Restore(BattleRandomState.Deserialize(Initial.Replace("185706b82c2e03f8", word)));

        private static uint[] Draw(BattleRandomStream stream, int count)
        {
            var values = new uint[count];
            for (int i = 0; i < count; i++) values[i] = stream.NextUInt32();
            return values;
        }
    }
}

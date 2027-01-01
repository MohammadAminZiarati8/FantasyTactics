using System.Collections.Generic;
using Game.View;
using NUnit.Framework;
using UnityEngine;

namespace Game.BattleInput.Tests
{
    [Category("BattleInput")]
    public sealed class GestureTests
    {
        private BattleGestures gestures;
        private List<Vector2> taps, holds, pans;
        private List<float> zooms;
        private readonly Vector2 origin = new(100, 100);

        [SetUp]
        public void SetUp()
        {
            taps = new();
            holds = new();
            pans = new();
            zooms = new();
            gestures = new BattleGestures(10, .5f);
            gestures.Tap += taps.Add;
            gestures.Hold += holds.Add;
            gestures.Pan += (from, to) => pans.Add(to - from);
            gestures.Zoom += (_, scale) => zooms.Add(scale);
        }

        [TestCase(-1)]
        [TestCase(7)]
        public void ShortContactEmitsExactlyOnceAtRelease(int id)
        {
            gestures.Begin(id, origin, 1, false);
            gestures.Move(id, origin + Vector2.left, false);
            Assert.That(taps, Is.Empty);
            gestures.End(id, origin + Vector2.right, 1.1, false);
            gestures.End(id, origin, 1.2, false);
            Assert.That(taps, Is.EqualTo(new[] { origin + Vector2.right }));
            Assert.That(holds, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HoldIsExclusiveEvenWhenReleasePrecedesNextUpdate(bool update)
        {
            gestures.Begin(1, origin, 1, false);
            if (update)
            {
                gestures.Tick(1.5);
                gestures.Tick(1.6);
                Assert.That(holds, Has.Count.EqualTo(1));
            }
            gestures.End(1, origin, 1.7, false);
            Assert.That(holds, Is.EqualTo(new[] { origin }));
            Assert.That(taps, Is.Empty);
        }

        [Test]
        public void CrossingThresholdIsStickyEvenOnReturnOrWhenOnlyReleaseMoved()
        {
            gestures.Begin(1, origin, 0, false);
            gestures.Move(1, origin * 2, false);
            gestures.Move(1, origin, false);
            gestures.Tick(1);
            gestures.End(1, origin, 2, false);
            gestures.Begin(1, origin, 3, false);
            gestures.End(1, origin * 2, 3.2, false);
            Assert.That(pans, Is.EqualTo(new[] { origin, -origin, origin }));
            Assert.That(taps, Is.Empty);
            Assert.That(holds, Is.Empty);
        }

        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        public void UiOwnsContactEvenWhenReleasedElsewhere(bool down, bool move, bool up)
        {
            gestures.Begin(1, origin, 0, down);
            gestures.Move(1, origin, move);
            gestures.End(1, down ? origin * 2 : origin, .1, up);
            Assert.That(taps, Is.Empty);
            Assert.That(pans, Is.Empty);
            Assert.That(holds, Is.Empty);
        }

        [TestCase(1, 2)]
        [TestCase(2, 1)]
        public void PinchUsesDistanceAndWaitsForEveryFingerToLift(int first, int last)
        {
            gestures.Begin(1, origin, 0, false);
            gestures.Begin(2, origin + Vector2.right * 20, .1, false);
            gestures.Move(2, origin + Vector2.up * 40, false);
            gestures.Move(2, origin + Vector2.left * 20, false);
            gestures.End(first, first == 1 ? origin : origin + Vector2.left * 20, .2, false);
            gestures.Move(last, origin * 3, false);
            gestures.Tick(1);
            gestures.End(last, origin, 1.1, false);
            Assert.That(zooms, Is.EqualTo(new[] { 2f, .5f }));
            Assert.That(pans, Is.Empty);
            Assert.That(holds, Is.Empty);
            Assert.That(taps, Is.Empty);
            Assert.That(gestures.IsBusy, Is.False);
            gestures.Begin(2, origin, 2, false);
            gestures.End(2, origin, 2.1, false);
            Assert.That(taps, Has.Count.EqualTo(1));
        }

        [Test]
        public void UiSecondFingerAndExtraFingersCannotStartNewGestures()
        {
            gestures.Begin(1, origin, 0, false);
            gestures.Begin(2, origin * 2, .1, true);
            gestures.Move(1, origin * 3, false);
            gestures.Begin(3, origin, .2, false);
            gestures.End(2, origin, .3, false);
            gestures.Move(3, origin * 2, false);
            gestures.End(1, origin, .4, false);
            gestures.End(3, origin, .5, false);
            Assert.That(zooms, Is.Empty);
            Assert.That(pans, Is.Empty);
            Assert.That(taps, Is.Empty);
        }

        [Test]
        public void InterruptedContactAndLateReleaseAreIgnored()
        {
            gestures.Begin(-1, origin, 0, false);
            gestures.Suppress();
            gestures.End(-1, origin, .1, false);
            gestures.Begin(1, origin, 1, false);
            gestures.Reset();
            gestures.End(1, origin, 1.1, false);
            Assert.That(taps, Is.Empty);
            Assert.That(gestures.IsBusy, Is.False);
        }

        [Test]
        public void ResizeSuppressesOldContactsAndAppliesNewDragThreshold()
        {
            gestures.Begin(1, origin, 0, false);
            gestures.SetDragThreshold(20);
            gestures.Begin(2, origin, .1, false);
            gestures.End(1, origin, .2, false);
            gestures.End(2, origin, .3, false);
            Assert.That(taps, Is.Empty);
            gestures.Begin(1, origin, .4, false);
            gestures.End(1, origin + Vector2.left * 15, .5, false);
            Assert.That(taps, Has.Count.EqualTo(1));
            Assert.That(pans, Is.Empty);
        }

        [Test]
        public void SequentialSamplesOfSymmetricPinchKeepTheOriginalMidpoint()
        {
            var anchors = new List<Vector2>();
            gestures.Zoom += (anchor, _) => anchors.Add(anchor);
            gestures.Begin(1, origin + Vector2.left * 25, 0, false);
            gestures.Begin(2, origin + Vector2.right * 25, .1, false);
            gestures.Move(1, origin + Vector2.left * 50, false);
            gestures.Move(2, origin + Vector2.right * 50, false);
            Assert.That(anchors, Is.EqualTo(new[] { origin, origin }));
            Assert.That(zooms[0] * zooms[1], Is.EqualTo(2).Within(.0001f));
        }
    }
}

using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    internal static class TestCells
    {
        internal static Cell At(string label) => new Cell(label[0] - 'A', int.Parse(label.Substring(1)) - 1);
    }

    [Category("Board")]
    public sealed class BoardTests
    {
        [Category("Movement")]
        [TestCase(Occupant.Ally, true, false, true)]
        [TestCase(Occupant.Ally, false, false, false)]
        [TestCase(Occupant.Enemy, true, false, false)]
        [TestCase(Occupant.Enemy, false, true, true)]
        public void TraversalIsIndependentOfStopping(Occupant blocker, bool allies, bool enemies, bool passes)
        {
            var board = new Battlefield(3, 1, Array.Empty<Cell>(), Array.Empty<Cell>());
            Occupant Occupancy(Cell c) => c.X == 1 ? blocker : Occupant.Empty;
            var moves = new Movement(board, At("A1"), 2, Occupancy, allies, enemies);
            Assert.That(moves.CanStop(At("B1")), Is.False);
            Assert.That(moves.CanStop(At("C1")), Is.EqualTo(passes));
            Assert.That(new Movement(board, At("A1"), 1, Occupancy, allies, enemies)
                .CanStop(At("C1")), Is.False);
        }

        [Category("Movement")]
        [TestCase(8, 8)]
        [TestCase(10, 10)]
        [TestCase(12, 9)]
        public void OpenGridUsesCardinalStepsWithStableTies(int columns, int rows)
        {
            var board = new Battlefield(columns, rows, Array.Empty<Cell>(), Array.Empty<Cell>());
            var moves = new Movement(board, At("B2"), 2, _ => Occupant.Empty);
            Assert.That(moves.PathTo(At("C1")), Is.EqualTo(new[] { At("B1"), At("C1") }));
            Assert.That(moves.PathTo(At("D1")), Is.Empty);
            Assert.That(moves.CanStop(new Cell(-1, 1)), Is.False);
            Assert.That(board.InMeleeReach(At("B2"), At("C1")), Is.True);
            Assert.That(board.Walkable(new Cell(columns - 1, rows - 1)), Is.True);
            Assert.That(board.Walkable(new Cell(columns, rows - 1)), Is.False);
        }

        [Test]
        public void OneOpenSideAllowsDiagonalSightAndMelee()
        {
            var sides = new[] { At("B1"), At("A2") };
            var closed = new Battlefield(3, 3, sides, sides);
            var open = new Battlefield(3, 3, sides, sides.Take(1));
            Assert.That(closed.InMeleeReach(At("A1"), At("B2")), Is.False);
            Assert.That(open.InMeleeReach(At("A1"), At("B2")), Is.True);
            Assert.That(closed.HasLineOfSight(At("C3"), At("A1")), Is.False);
            Assert.That(open.HasLineOfSight(At("C3"), At("A1")), Is.True);
        }
    }
}

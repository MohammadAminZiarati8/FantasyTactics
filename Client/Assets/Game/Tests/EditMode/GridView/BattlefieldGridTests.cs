using System;
using Game.App;
using Game.View;
using NUnit.Framework;
using UnityEngine;

namespace Game.GridView.Tests
{
    [Category("GridView")]
    public sealed class BattlefieldGridTests
    {
        private Transform root;

        [SetUp]
        public void SetUp() => root = new GameObject("Grid fixture").transform;

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(root.gameObject);

        [Test]
        public void CornersAndCentreAreRelativeToTheRootWithNorthAtPositiveZ()
        {
            var grid = new BattlefieldGrid(root, 10, 8, 2);
            Assert.That(grid.CellToWorld(new(0, 0)), Is.EqualTo(new Vector3(-9, 0, 7)));
            Assert.That(grid.CellToWorld(new(9, 0)), Is.EqualTo(new Vector3(9, 0, 7)));
            Assert.That(grid.CellToWorld(new(0, 7)), Is.EqualTo(new Vector3(-9, 0, -7)));
            Assert.That(grid.CellToWorld(new(9, 7)), Is.EqualTo(new Vector3(9, 0, -7)));
            Assert.That(grid.CellToWorld(new(4, 3)), Is.EqualTo(new Vector3(-1, 0, 1)));
            Assert.That(grid.CellToWorld(new(5, 4)), Is.EqualTo(new Vector3(1, 0, -1)));
        }

        [TestCase(8, 8, 1f)]
        [TestCase(10, 10, 0.1f)]
        [TestCase(10, 8, 2.5f)]
        [TestCase(11, 9, 0.7f)]
        [TestCase(1, 1, 3f)]
        public void EveryCentreRoundTripsEvenAfterTransformAndElevation(int columns, int rows, float size)
        {
            var grid = new BattlefieldGrid(root, columns, rows, size);
            Check();
            root.position = new Vector3(-20, 2, -15);
            Check();
            root.rotation = Quaternion.Euler(12, 73, 4);
            root.localScale = new Vector3(1.5f, 2, 0.75f);
            Check();

            void Check()
            {
                for (int y = 0; y < rows; y++)
                for (int x = 0; x < columns; x++)
                {
                    var cell = new CellPosition(x, y);
                    var centre = grid.CellToWorld(cell);
                    Assert.That(grid.TryWorldToCell(centre, out var actual), Is.True);
                    Assert.That(actual, Is.EqualTo(cell));
                    var high = grid.CellToWorld(cell, 2);
                    Assert.That(Vector3.Distance(high, centre + root.TransformVector(Vector3.up * 2)), Is.LessThan(1e-5f));
                    Assert.That(grid.TryWorldToCell(high, out actual), Is.True);
                    Assert.That(actual, Is.EqualTo(cell));
                }
            }
        }

        [TestCase(8, 8, 1f)]
        [TestCase(11, 9, .3f)]
        [TestCase(10, 8, 1.7f)]
        public void EdgesBelongToTheirEastAndSouthNeighboursWithoutClamping(int columns, int rows, float size)
        {
            var grid = new BattlefieldGrid(root, columns, rows, size);
            const float delta = 0.00001f;
            for (int x = 0; x <= columns; x++)
            {
                float edge = (x - columns * .5f) * size;
                Check(edge - delta, 0, x - 1, rows / 2);
                Check(edge, 0, x, rows / 2);
                Check(edge + delta, 0, x, rows / 2);
            }
            for (int y = 0; y <= rows; y++)
            {
                float edge = (rows * .5f - y) * size;
                Check(0, edge + delta, columns / 2, y - 1);
                Check(0, edge, columns / 2, y);
                Check(0, edge - delta, columns / 2, y);
            }

            void Check(float x, float z, int column, int row)
            {
                bool inside = grid.TryWorldToCell(new Vector3(x, 7, z), out var cell);
                string point = $"World ({x:R}, {z:R})";
                Assert.That(inside, Is.EqualTo(column >= 0 && column < columns && row >= 0 && row < rows), point);
                if (inside) Assert.That((cell.X, cell.Y), Is.EqualTo((column, row)), point);
            }
        }

        [TestCase(0)]
        [TestCase(37)]
        [TestCase(90)]
        public void TranslatedEdgesMatchTheTransformedGrid(float angle)
        {
            root.position = new Vector3(-12.4f, 4, 17.6f);
            root.rotation = Quaternion.Euler(0, angle, 0);
            var grid = new BattlefieldGrid(root, 10, 8, .3f);
            for (int i = 0; i <= 8; ++i)
            {
                var edge = root.TransformPoint(new Vector3((i - 5) * .3f, 0, (4 - i) * .3f));
                Assert.That(grid.TryWorldToCell(edge, out var cell), Is.EqualTo(i < 8), $"Edge {i}");
                if (i < 8) Assert.That((cell.X, cell.Y), Is.EqualTo((i, i)), $"Edge {i}");
            }
            Assert.That(grid.TryWorldToCell(root.TransformPoint(new Vector3(-1.50001f, 0, 0)), out _), Is.False);
            Assert.That(grid.TryWorldToCell(root.TransformPoint(new Vector3(1.49999f, 0, 0)), out _), Is.True);
            for (int x = 0; x <= 10; ++x)
            for (int y = 0; y < 8; ++y)
            {
                var middle = root.TransformPoint(new Vector3((x - 5) * .3f, 0, (3.5f - y) * .3f));
                Assert.That(grid.TryWorldToCell(middle, out var cell), Is.EqualTo(x < 10));
                if (x < 10) Assert.That((cell.X, cell.Y), Is.EqualTo((x, y)));
            }
        }

        [Test]
        public void InvalidCoordinatesDoNotBecomeCells()
        {
            var grid = new BattlefieldGrid(root, 8, 10, 1);
            foreach (var cell in new[] { new CellPosition(-1, 0), new(0, -1), new(8, 0), new(0, 10) })
                Assert.Throws<ArgumentOutOfRangeException>(() => grid.CellToWorld(cell));
            Assert.That(grid.TryWorldToCell(new Vector3(float.NaN, 0, 0), out _), Is.False);
            Assert.That(grid.TryWorldToCell(new Vector3(0, 0, float.PositiveInfinity), out _), Is.False);
        }

        [Test]
        public void RequiresValidGeometry()
        {
            foreach (float size in new[] { 0, -1, float.NaN, float.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => new BattlefieldGrid(root, 8, 8, size));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattlefieldGrid(root, 0, 8, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattlefieldGrid(root, 8, -1, 1));
            Assert.Throws<ArgumentNullException>(() => new BattlefieldGrid(null, 8, 8, 1));
            root.localScale = Vector3.zero;
            Assert.Throws<ArgumentException>(() => new BattlefieldGrid(root, 8, 8, 1));
        }
    }
}

using System;
using Game.App;
using UnityEngine;

namespace Game.View
{
    // Local origin is the centre of the board. A1 is north-west (-X, +Z).
    public sealed class BattlefieldGrid
    {
        private readonly Transform root;
        internal Transform Root => root;
        public int Columns { get; }
        public int Rows { get; }
        public float CellSize { get; }

        public BattlefieldGrid(Transform root, int columns, int rows, float cellSize)
        {
            if (!root) throw new ArgumentNullException(nameof(root));
            if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));
            if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));
            if (!(cellSize > 0) || float.IsInfinity(cellSize))
                throw new ArgumentOutOfRangeException(nameof(cellSize), "Cell size must be finite and positive.");
            if (root.localToWorldMatrix.determinant == 0)
                throw new ArgumentException("Battlefield root must have an invertible transform.", nameof(root));
            this.root = root;
            Columns = columns;
            Rows = rows;
            CellSize = cellSize;
        }

        public Vector3 CellToWorld(CellPosition cell, float height = 0) =>
            root.TransformPoint(LocalCentre(cell, height));

        internal Vector3 LocalCentre(CellPosition cell, float height = 0)
        {
            if (cell.X < 0 || cell.X >= Columns || cell.Y < 0 || cell.Y >= Rows)
                throw new ArgumentOutOfRangeException(nameof(cell));
            return new Vector3((cell.X - (Columns - 1) * .5f) * CellSize, height,
                ((Rows - 1) * .5f - cell.Y) * CellSize);
        }

        public bool TryWorldToCell(Vector3 world, out CellPosition cell)
        {
            cell = default;
            var local = root.InverseTransformPoint(world);
            double column = Math.Round((double)local.x / CellSize + Columns * .5);
            double row = Math.Round(-(double)local.z / CellSize + Rows * .5);
            if (!(column >= 0 && column <= Columns && row >= 0 && row <= Rows)) return false;

            // Subtract the nearest grid intersection in world space so translation
            // doesn't shift an exactly representable boundary to the previous cell.
            int x = (int)column, y = (int)row;
            var corner = root.TransformPoint(new Vector3((x - Columns * .5f) * CellSize, local.y,
                (Rows * .5f - y) * CellSize));
            var inverse = root.worldToLocalMatrix;
            var delta = inverse.MultiplyVector(world - corner);
            // North/west inclusive, south/east exclusive.
            if (delta.x < -Roundoff(inverse.GetRow(0), world)) --x;
            if (delta.z > Roundoff(inverse.GetRow(2), world)) --y;
            if (x < 0 || x >= Columns || y < 0 || y >= Rows) return false;
            cell = new CellPosition(x, y);
            return true;
        }

        // Axis-aligned comparisons are exact. A rotated edge mixes rounded components
        // in two transforms, so scale their precision by the coordinates involved.
        private float Roundoff(Vector3 axis, Vector3 world)
        {
            if ((axis.x == 0 && axis.y == 0) || (axis.x == 0 && axis.z == 0) || (axis.y == 0 && axis.z == 0))
                return 0;
            var relative = world - root.position;
            if (axis.y == 0) relative.y = world.y = 0;
            const float precision = 1.1920929e-7f;
            float scale = Mathf.Max(world.magnitude, relative.magnitude) * axis.magnitude;
            return 2 * precision * Mathf.Max(CellSize, scale);
        }
    }
}

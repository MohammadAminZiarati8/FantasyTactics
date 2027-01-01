using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    // Zero-based column and row. Rows grow southwards, as in Campaign-Fields.json.
    public readonly struct Cell : IEquatable<Cell>
    {
        public readonly int X, Y;
        public Cell(int x, int y) { X = x; Y = y; }
        public bool Equals(Cell other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is Cell other && Equals(other);
        public override int GetHashCode() => unchecked(X * 397 ^ Y);
        public override string ToString() => $"({X},{Y})";
    }

    public enum Occupant { Empty, Ally, Enemy }

    public sealed class Battlefield
    {
        private readonly HashSet<Cell> impassable;
        private readonly HashSet<Cell> opaque;
        public int Columns { get; }
        public int Rows { get; }

        public Battlefield(int columns, int rows, IEnumerable<Cell> impassable, IEnumerable<Cell> opaque)
        {
            if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));
            if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));
            Columns = columns;
            Rows = rows;
            this.impassable = new HashSet<Cell>(impassable);
            this.opaque = new HashSet<Cell>(opaque);
            if (!this.impassable.All(Contains) || !this.opaque.All(Contains))
                throw new ArgumentException("Terrain is outside the battlefield.");
        }

        public bool Contains(Cell cell) =>
            cell.X >= 0 && cell.X < Columns && cell.Y >= 0 && cell.Y < Rows;
        public bool Walkable(Cell cell) => Contains(cell) && !impassable.Contains(cell);

        public bool HasLineOfSight(Cell from, Cell to) => HasLineOfSight(from, to, null);

        // Compare the next two grid boundary crossings as fractions without floating point.
        // A ray touching just a corner is blocked only if both side cells obstruct it.
        internal bool HasLineOfSight(Cell from, Cell to, Func<Cell, bool> occupied)
        {
            if (!Contains(from) || !Contains(to)) return false;
            bool Blocks(Cell cell) => opaque.Contains(cell) || (occupied != null && occupied(cell));
            if (opaque.Count == 0 && occupied == null) return true;
            int dx = Math.Abs(to.X - from.X), dy = Math.Abs(to.Y - from.Y);
            int sx = Math.Sign(to.X - from.X), sy = Math.Sign(to.Y - from.Y);
            int x = from.X, y = from.Y;
            while (x != to.X || y != to.Y)
            {
                long crossX = (2L * Math.Abs(x - from.X) + 1) * dy;
                long crossY = (2L * Math.Abs(y - from.Y) + 1) * dx;
                if (crossX == crossY && Blocks(new Cell(x + sx, y))
                    && Blocks(new Cell(x, y + sy))) return false;
                if (crossX <= crossY) x += sx;
                if (crossY <= crossX) y += sy;
                if ((x != to.X || y != to.Y) && Blocks(new Cell(x, y))) return false;
            }
            return true;
        }

        internal static bool Adjacent(Cell from, Cell to) => !from.Equals(to) &&
            Math.Abs((long)to.X - from.X) <= 1 && Math.Abs((long)to.Y - from.Y) <= 1;

        public bool InMeleeReach(Cell from, Cell to) => Adjacent(from, to) && HasLineOfSight(from, to);
    }

}

using System;
using System.Collections.Generic;

namespace Game.Rules
{
    // One search for all highlights, AI candidates and the path used by a confirmed move.
    public sealed class Movement
    {
        // Stable tie order across runtimes. The order of hash table iteration is irrelevant.
        private static readonly Cell[] Steps = {
            new Cell(0, -1), new Cell(1, 0), new Cell(0, 1), new Cell(-1, 0)
        };
        private readonly Dictionary<Cell, Cell> parent = new Dictionary<Cell, Cell>();
        private readonly Dictionary<Cell, int> stops = new Dictionary<Cell, int>();

        public Movement(Battlefield field, Cell origin, int range, Func<Cell, Occupant> occupant,
            bool passAllies = true, bool passEnemies = false)
        {
            if (!field.Walkable(origin)) throw new ArgumentOutOfRangeException(nameof(origin));
            if (range < 0) throw new ArgumentOutOfRangeException(nameof(range));
            if (occupant == null) throw new ArgumentNullException(nameof(occupant));
            var queue = new Queue<(Cell cell, int distance)>();
            parent.Add(origin, origin);
            queue.Enqueue((origin, 0));
            while (queue.Count > 0)
            {
                var (cell, distance) = queue.Dequeue();
                if (distance == range) continue;
                foreach (var step in Steps)
                {
                    var next = new Cell(cell.X + step.X, cell.Y + step.Y);
                    if (!field.Walkable(next) || parent.ContainsKey(next)) continue;
                    var unit = occupant(next);
                    if ((unit == Occupant.Ally && !passAllies) ||
                        (unit == Occupant.Enemy && !passEnemies)) continue;
                    parent.Add(next, cell);
                    if (unit == Occupant.Empty) stops.Add(next, distance + 1);
                    queue.Enqueue((next, distance + 1));
                }
            }
        }

        public bool CanStop(Cell target) => stops.ContainsKey(target);

        // Excludes the origin. No action may stop on a unit, including an ally.
        public Cell[] PathTo(Cell target)
        {
            if (!stops.TryGetValue(target, out int distance)) return Array.Empty<Cell>();
            var path = new Cell[distance];
            for (int i = distance - 1; i >= 0; --i)
            {
                path[i] = target;
                target = parent[target];
            }
            return path;
        }
    }
}

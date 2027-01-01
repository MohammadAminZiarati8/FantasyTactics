using System;
using System.Collections.Generic;

namespace Game.Rules
{
    // One search for all highlights, AI candidates and the path used by a confirmed move.
    public sealed class Movement
    {
        // Stable tie order across runtimes. The order of hash table iteration is irrelevant.
        private static readonly Cell[] Steps = {
            new Cell(0, -1), new Cell(1, 0), new Cell(0, 1), new Cell(-1, 0),
            new Cell(1, -1), new Cell(1, 1), new Cell(-1, 1), new Cell(-1, -1)
        };
        private readonly Dictionary<Cell, Cell> parent = new Dictionary<Cell, Cell>();
        private readonly Dictionary<Cell, int> stops = new Dictionary<Cell, int>();
        public IReadOnlyList<Cell> Destinations { get; }

        public Movement(Battlefield field, Cell origin, int range, Func<Cell, Occupant> occupant,
            bool passAllies = true, bool passEnemies = false, int directions = 4)
            : this(field, new[] { origin }, range, occupant, passAllies, passEnemies, directions) { }

        // The same undirected step rules also measure distance back to a set of legal positions.
        internal Movement(Battlefield field, IEnumerable<Cell> origins, int range, Func<Cell, Occupant> occupant,
            bool passAllies, bool passEnemies, int directions)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (directions != 4 && directions != 8) throw new ArgumentOutOfRangeException(nameof(directions));
            if (range < 0) throw new ArgumentOutOfRangeException(nameof(range));
            if (occupant == null) throw new ArgumentNullException(nameof(occupant));
            bool CanPass(Occupant unit) => unit switch
            {
                Occupant.Empty => true,
                Occupant.Ally => passAllies,
                Occupant.Enemy => passEnemies,
                _ => false
            };
            bool Open(Cell cell) => field.Walkable(cell) && CanPass(occupant(cell));
            var destinations = new List<Cell>();
            var queue = new Queue<(Cell cell, int distance)>();
            foreach (var origin in origins)
            {
                if (!field.Walkable(origin)) throw new ArgumentOutOfRangeException(nameof(origins));
                if (parent.TryAdd(origin, origin)) queue.Enqueue((origin, 0));
            }
            while (queue.Count > 0)
            {
                var (cell, distance) = queue.Dequeue();
                if (distance == range) continue;
                for (int i = 0; i < directions; i++)
                {
                    var step = Steps[i];
                    var next = new Cell(cell.X + step.X, cell.Y + step.Y);
                    if (parent.ContainsKey(next) || !field.Walkable(next)) continue;
                    var unit = occupant(next);
                    if (!CanPass(unit)) continue;
                    // A diagonal cannot squeeze between two blocked side cells.
                    if (i >= 4 && !Open(new Cell(next.X, cell.Y)) && !Open(new Cell(cell.X, next.Y)))
                        continue;
                    parent.Add(next, cell);
                    if (unit == Occupant.Empty)
                    {
                        stops.Add(next, distance + 1);
                        destinations.Add(next);
                    }
                    queue.Enqueue((next, distance + 1));
                }
            }
            Destinations = destinations.AsReadOnly();
        }

        public bool CanStop(Cell target) => stops.ContainsKey(target);

        internal int? DistanceTo(Cell cell) => stops.TryGetValue(cell, out var distance) ? distance :
            parent.TryGetValue(cell, out var first) && first.Equals(cell) ? 0 : null;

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

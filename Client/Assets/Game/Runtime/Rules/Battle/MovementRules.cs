using System;
using System.Collections.Generic;

namespace Game.Rules
{
    public sealed class MovementRules
    {
        private readonly Dictionary<string, (bool? Allies, bool? Enemies)> overrides = new(StringComparer.Ordinal);

        public int Directions { get; }
        public bool PassAllies { get; }
        public bool PassEnemies { get; }

        internal IEnumerable<KeyValuePair<string, (bool? Allies, bool? Enemies)>> Traversal => overrides;

        public MovementRules(int directions = 4, bool passAllies = true, bool passEnemies = false,
            IReadOnlyDictionary<string, (bool? Allies, bool? Enemies)> traversal = null)
        {
            if (directions != 4 && directions != 8) throw new ArgumentOutOfRangeException(nameof(directions));
            Directions = directions;
            PassAllies = passAllies;
            PassEnemies = passEnemies;
            if (traversal != null)
                foreach (var pair in traversal)
                    overrides.Add(BattleCatalog.Identifier(pair.Key), pair.Value);
        }

        public Movement Search(BattleSetup setup, string actorId, int range) =>
            Search(setup, setup.Find(actorId) ?? throw new ArgumentException("Unknown actor.", nameof(actorId)), range);

        internal Movement Search(BattleSetup setup, Combatant actor, int range)
            => Search(setup, actor, range, new[] { actor.Position });

        internal Movement Search(BattleSetup setup, Combatant actor, int range, IEnumerable<Cell> origins)
        {
            overrides.TryGetValue(actor.Id, out var permissions);
            return new Movement(setup.Field, origins, range,
                cell => cell.Equals(actor.Position) ? Occupant.Empty : setup.OccupantAt(cell, actor.Team),
                permissions.Allies ?? PassAllies, permissions.Enemies ?? PassEnemies, Directions);
        }

        internal CommandRejection CheckDestination(BattleSetup setup, Combatant actor, int range,
            Movement search, Cell destination)
        {
            if (destination.Equals(actor.Position)) return CommandRejection.Origin;
            if (!setup.Field.Contains(destination)) return CommandRejection.OutsideField;
            if (!setup.Field.Walkable(destination)) return CommandRejection.Impassable;
            if (setup.OccupantAt(destination, actor.Team) != Occupant.Empty) return CommandRejection.Occupied;
            if (search.CanStop(destination)) return CommandRejection.None;

            // Distinguish an impossible distance on open ground from a blocked route within the budget.
            long dx = Math.Abs((long)destination.X - actor.Position.X);
            long dy = Math.Abs((long)destination.Y - actor.Position.Y);
            return (Directions == 4 ? dx + dy : Math.Max(dx, dy)) > range
                ? CommandRejection.OutOfRange : CommandRejection.Unreachable;
        }
    }
}

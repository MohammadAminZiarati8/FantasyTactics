using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    // One Rules search per selection. Changing the proposed stop only traces that path and sight.
    public sealed class MovementQuery
    {
        private readonly Rules.BattleSetup setup;
        private readonly Rules.Combatant actor;
        private readonly Rules.Movement movement;

        public IReadOnlyList<CellPosition> Destinations { get; }

        internal MovementQuery(Rules.BattleSetup setup, string id, int range, Rules.MovementRules rules)
        {
            this.setup = setup;
            movement = rules == null ? setup.MovementFor(id, range) : rules.Search(setup, id, range);
            actor = setup.Combatants.Single(c => c.Id == id);
            var stops = new List<CellPosition>();
            for (int y = 0; y < setup.Field.Rows; y++)
            for (int x = 0; x < setup.Field.Columns; x++)
                if (movement.CanStop(new Rules.Cell(x, y))) stops.Add(new CellPosition(x, y));
            Destinations = stops.AsReadOnly();
        }

        public bool TryPreview(CellPosition destination, out MovementPreview preview)
        {
            preview = null;
            var target = destination.ToCell();
            var steps = movement.PathTo(target);
            if (steps.Length == 0) return false;

            var path = new CellPosition[steps.Length + 1];
            path[0] = new CellPosition(actor.Position.X, actor.Position.Y);
            for (int i = 0; i < steps.Length; i++)
                path[i + 1] = new CellPosition(steps[i].X, steps[i].Y);

            var sight = new List<EnemySight>();
            foreach (var other in setup.Combatants)
                if (other.Team != actor.Team)
                    sight.Add(new EnemySight(other.Id, setup.Field.HasLineOfSight(target, other.Position)));
            preview = new MovementPreview(Array.AsReadOnly(path), sight.AsReadOnly());
            return true;
        }
    }

    public sealed class MovementPreview
    {
        // Includes the actor's current cell, then every step through to the proposed stop.
        public IReadOnlyList<CellPosition> Path { get; }
        public IReadOnlyList<EnemySight> Sight { get; }

        internal MovementPreview(IReadOnlyList<CellPosition> path, IReadOnlyList<EnemySight> sight)
        {
            Path = path;
            Sight = sight;
        }
    }

    public readonly struct EnemySight
    {
        public string Id { get; }
        public bool Visible { get; }

        internal EnemySight(string id, bool visible)
        {
            Id = id;
            Visible = visible;
        }
    }
}

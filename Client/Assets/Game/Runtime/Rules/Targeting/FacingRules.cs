using System;

namespace Game.Rules
{
    public static class FacingRules
    {
        public static Facing Towards(Cell origin, Cell target, Facing current)
        {
            if (!Enum.IsDefined(typeof(Facing), current)) throw new ArgumentOutOfRangeException(nameof(current));
            if (origin.Equals(target)) return current;
            long dx = (long)target.X - origin.X, dy = (long)target.Y - origin.Y;
            var horizontal = dx > 0 ? Facing.East : Facing.West;
            var vertical = dy > 0 ? Facing.South : Facing.North;
            if (Math.Abs(dx) > Math.Abs(dy)) return horizontal;
            if (Math.Abs(dy) > Math.Abs(dx)) return vertical;
            // On a diagonal stay on the current axis if already facing the target, otherwise turn 90 degrees.
            if (current == horizontal || current == vertical) return current;
            return current == Facing.North || current == Facing.South ? horizontal : vertical;
        }

        public static Facing AfterUse(Combatant actor, Cell target, CardDefinition card)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (card == null) throw new ArgumentNullException(nameof(card));
            if (card.Effect == CardEffect.Move) throw new ArgumentException("Use SuggestAfterMove for movement.");
            return card.FacingAfterUse == FacingBehavior.Preserve
                ? actor.Facing : Towards(actor.Position, target, actor.Facing);
        }

        public static Facing SuggestAfterMove(BattleSetup setup, TurnQueue turns, string actorId, Cell destination)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (turns == null) throw new ArgumentNullException(nameof(turns));
            var actor = setup.Find(actorId) ?? throw new ArgumentException("Unknown actor.", nameof(actorId));
            if (!setup.Field.Walkable(destination) || (!destination.Equals(actor.Position) &&
                setup.OccupantAt(destination, actor.Team) != Occupant.Empty))
                throw new ArgumentException("Invalid destination.", nameof(destination));

            Combatant nearest = null;
            long best = long.MaxValue;
            bool registered = false;
            // Order is already sorted by exact ReadyAt and then RegistrationOrder. Keep the first distance tie.
            foreach (var turn in turns.Order)
            {
                var unit = setup.Find(turn.CombatantId);
                if (unit == actor) registered = true;
                if (unit == null || unit.Team == actor.Team || !unit.Vitals.IsAlive) continue;
                long distance = TargetingRules.SquaredDistance(destination, unit.Position);
                if (distance >= best) continue;
                nearest = unit;
                best = distance;
            }
            if (!registered) throw new ArgumentException("Actor has no registered turn.", nameof(actorId));
            return nearest == null ? actor.Facing : Towards(destination, nearest.Position, actor.Facing);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    public enum Team { Player, Enemy }
    public enum Facing { North, East, South, West }

    public sealed class Combatant
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public Team Team { get; }
        public Cell Position { get; }
        public Facing Facing { get; }
        public Vitals Vitals { get; }

        public Combatant(string id, Team team, Cell position, Facing facing, Vitals vitals, string definitionId = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A combatant ID is required.", nameof(id));
            if (!Enum.IsDefined(typeof(Team), team)) throw new ArgumentOutOfRangeException(nameof(team));
            if (!Enum.IsDefined(typeof(Facing), facing)) throw new ArgumentOutOfRangeException(nameof(facing));
            Id = id;
            // Multiple enemy instances can share the same catalog definition.
            if (definitionId != null && (definitionId.Length == 0 || definitionId.Any(char.IsWhiteSpace)))
                throw new ArgumentException("Invalid unit definition ID.", nameof(definitionId));
            DefinitionId = definitionId ?? id;
            Team = team;
            Position = position;
            Facing = facing;
            Vitals = vitals ?? throw new ArgumentNullException(nameof(vitals));
        }
    }

    public sealed class BattleSetup
    {
        private readonly Dictionary<string, Combatant> byId = new(StringComparer.Ordinal);
        private readonly Dictionary<Cell, Team> teamByCell = new();

        public Battlefield Field { get; }
        // Participants keep their last position and vitals. Only living combatants occupy cells.
        public IReadOnlyList<Combatant> Participants { get; }
        public IReadOnlyList<Combatant> Combatants { get; }

        public BattleSetup(Battlefield field, IReadOnlyList<Combatant> combatants)
            : this(field, combatants?.ToArray(), deploying: true) { }

        internal BattleSetup(Battlefield field, Combatant[] combatants, bool deploying)
        {
            Field = field ?? throw new ArgumentNullException(nameof(field));
            if (combatants == null) throw new ArgumentNullException(nameof(combatants));

            // Only the input roster defines order. The indexes are for lookup only.
            Participants = Array.AsReadOnly(combatants);
            foreach (var unit in Participants)
            {
                if (unit == null) throw new ArgumentException("Missing combatant.", nameof(combatants));
                if (!unit.Vitals.IsAlive)
                {
                    if (!deploying) continue;
                    throw new ArgumentException($"Cannot deploy defeated combatant '{unit.Id}'.", nameof(combatants));
                }
                if (!field.Walkable(unit.Position))
                    throw new ArgumentException($"Invalid start {unit.Position} for '{unit.Id}'.", nameof(combatants));
                if (!byId.TryAdd(unit.Id, unit))
                    throw new ArgumentException($"Duplicate combatant ID '{unit.Id}'.", nameof(combatants));
                if (!teamByCell.TryAdd(unit.Position, unit.Team))
                    throw new ArgumentException($"Starting cell {unit.Position} is occupied.", nameof(combatants));
            }
            Combatants = byId.Count == Participants.Count ? Participants :
                Array.AsReadOnly(Participants.Where(c => c.Vitals.IsAlive).ToArray());
            if (deploying && (!Combatants.Any(c => c.Team == Team.Player) || !Combatants.Any(c => c.Team == Team.Enemy)))
                throw new ArgumentException("Both teams need a combatant.", nameof(combatants));
        }

        public Combatant Find(string id) => id != null && byId.TryGetValue(id, out var unit) ? unit : null;

        // The roster and its order never change. Self-targeting updates both fields on the same instance.
        internal BattleSetup Update(Combatant actor, Cell position, Facing facing,
            Combatant target = null, Vitals after = null)
        {
            var roster = Participants.ToArray();
            for (int i = 0; i < roster.Length; i++)
            {
                var unit = roster[i];
                if (unit != actor && unit != target) continue;
                roster[i] = new Combatant(unit.Id, unit.Team, unit == actor ? position : unit.Position,
                    unit == actor ? facing : unit.Facing, unit == target ? after : unit.Vitals, unit.DefinitionId);
            }
            return new BattleSetup(Field, roster, deploying: false);
        }

        public Occupant OccupantAt(Cell cell, Team observer)
        {
            if (observer != Team.Player && observer != Team.Enemy)
                throw new ArgumentOutOfRangeException(nameof(observer));
            if (!teamByCell.TryGetValue(cell, out var team)) return Occupant.Empty;
            return team == observer ? Occupant.Ally : Occupant.Enemy;
        }

        public Movement MovementFor(string combatantId, int range)
        {
            var unit = byId[combatantId];
            return new Movement(Field, unit.Position, range, cell => OccupantAt(cell, unit.Team));
        }
    }
}

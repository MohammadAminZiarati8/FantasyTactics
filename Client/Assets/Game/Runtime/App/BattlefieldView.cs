using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public readonly struct CellView
    {
        public CellPosition Position { get; }
        public string TerrainId { get; }
        public bool Walkable { get; }
        public bool Transparent { get; }
        public CombatantStart Occupant { get; }

        internal CellView(CellPosition position, TerrainTile terrain, bool walkable, CombatantStart occupant)
        {
            Position = position;
            TerrainId = terrain?.Id;
            Walkable = walkable;
            Transparent = terrain?.Transparent ?? true;
            Occupant = occupant;
        }
    }

    public sealed class BattlefieldView
    {
        internal Rules.BattleSetup Setup { get; }
        internal IEnumerable<TerrainTile> Terrain => terrain.Values;
        private readonly Rules.MovementRules movement;
        private readonly IReadOnlyDictionary<Rules.Cell, TerrainTile> terrain;
        private readonly Dictionary<Rules.Cell, CombatantStart> occupants = new();

        public string Id { get; }
        public string LayoutId { get; }
        public int ContentVersion { get; }
        public int Columns => Setup.Field.Columns;
        public int Rows => Setup.Field.Rows;
        public IReadOnlyList<CombatantStart> Combatants { get; }

        internal BattlefieldView(BattlefieldDefinition definition, Rules.BattleSetup setup,
            IReadOnlyDictionary<Rules.Cell, TerrainTile> terrain)
        {
            Setup = setup;
            this.terrain = terrain;
            Id = definition.Id;
            LayoutId = definition.LayoutId;
            ContentVersion = definition.ContentVersion;

            // BattleSetup validates and preserves input order. Reuse the immutable App values.
            Participants = Combatants = definition.Combatants;
            for (int i = 0; i < setup.Combatants.Count; i++)
                occupants.Add(setup.Combatants[i].Position, Combatants[i]);
        }

        public IReadOnlyList<CombatantStart> Participants { get; }

        internal BattlefieldView(BattlefieldView initial, Rules.BattleState state)
        {
            Setup = state.Setup;
            movement = state.MovementRules;
            terrain = initial.terrain;
            Id = initial.Id;
            LayoutId = initial.LayoutId;
            ContentVersion = initial.ContentVersion;
            Participants = Array.AsReadOnly(Setup.Participants.Select(c => new CombatantStart(
                c.Id, (Team)c.Team, CellPosition.From(c.Position), (Facing)c.Facing,
                c.Vitals.MaxHp, c.Vitals.Hp, c.Vitals.Shield, c.Vitals.ShieldLimit, c.DefinitionId)).ToArray());
            Combatants = Array.AsReadOnly(Participants.Where(c => c.IsAlive).ToArray());
            foreach (var actor in Combatants) occupants.Add(actor.Position.ToCell(), actor);
        }

        public MovementQuery MovementFor(string combatantId, int range) => new(Setup, combatantId, range, movement);

        public CellView CellAt(CellPosition position)
        {
            var cell = position.ToCell();
            if (!Setup.Field.Contains(cell)) throw new ArgumentOutOfRangeException(nameof(position));
            terrain.TryGetValue(cell, out var tile);
            occupants.TryGetValue(cell, out var occupant);
            return new CellView(position, tile, Setup.Field.Walkable(cell), occupant);
        }
    }
}

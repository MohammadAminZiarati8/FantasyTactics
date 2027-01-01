using System;
using System.Collections.Generic;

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
        private readonly Rules.BattleSetup setup;
        private readonly IReadOnlyDictionary<Rules.Cell, TerrainTile> terrain;
        private readonly Dictionary<Rules.Cell, CombatantStart> occupants = new();

        public string Id { get; }
        public string LayoutId { get; }
        public int ContentVersion { get; }
        public int Columns => setup.Field.Columns;
        public int Rows => setup.Field.Rows;
        public IReadOnlyList<CombatantStart> Combatants { get; }

        internal BattlefieldView(BattlefieldDefinition definition, Rules.BattleSetup setup,
            IReadOnlyDictionary<Rules.Cell, TerrainTile> terrain)
        {
            this.setup = setup;
            this.terrain = terrain;
            Id = definition.Id;
            LayoutId = definition.LayoutId;
            ContentVersion = definition.ContentVersion;

            // BattleSetup validates and preserves input order. Reuse the immutable App values.
            Combatants = definition.Combatants;
            for (int i = 0; i < setup.Combatants.Count; i++)
                occupants.Add(setup.Combatants[i].Position, Combatants[i]);
        }

        public MovementQuery MovementFor(string combatantId, int range) => new(setup, combatantId, range);

        public CellView CellAt(CellPosition position)
        {
            var cell = position.ToCell();
            if (!setup.Field.Contains(cell)) throw new ArgumentOutOfRangeException(nameof(position));
            terrain.TryGetValue(cell, out var tile);
            occupants.TryGetValue(cell, out var occupant);
            return new CellView(position, tile, setup.Field.Walkable(cell), occupant);
        }
    }
}

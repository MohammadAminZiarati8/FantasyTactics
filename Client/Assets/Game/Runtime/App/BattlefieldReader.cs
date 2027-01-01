using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public sealed class BattlefieldReader
    {
        private readonly IBattlefieldSource source;

        public BattlefieldReader(IBattlefieldSource source) =>
            this.source = source ?? throw new ArgumentNullException(nameof(source));

        public BattlefieldView Read(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A battlefield ID is required.", nameof(id));
            var definition = source.Read(id);
            if (definition == null || definition.Id != id)
                throw new InvalidOperationException($"The source did not return battlefield '{id}'.");

            return Convert(definition);
        }

        internal static BattlefieldView Convert(BattlefieldDefinition definition)
        {
            var terrain = new Dictionary<Rules.Cell, TerrainTile>();
            var impassable = new List<Rules.Cell>();
            var opaque = new List<Rules.Cell>();
            foreach (var tile in definition.Terrain)
            {
                if (tile == null) throw new ArgumentException("Missing terrain tile.");
                var cell = tile.Position.ToCell();
                if (!terrain.TryAdd(cell, tile)) throw new ArgumentException($"Duplicate terrain at {cell}.");
                if (!tile.Walkable) impassable.Add(cell);
                if (!tile.Transparent) opaque.Add(cell);
            }

            var field = new Rules.Battlefield(definition.Columns, definition.Rows, impassable, opaque);
            // Walkable, transparent tiles are absent from both sets checked by Battlefield.
            if (!terrain.Keys.All(field.Contains)) throw new ArgumentException("Terrain is outside the battlefield.");
            var setup = new Rules.BattleSetup(field, definition.Combatants.Select(ToCombatant).ToArray());
            return new BattlefieldView(definition, setup, terrain);
        }

        private static Rules.Combatant ToCombatant(CombatantStart start)
        {
            if (start == null) throw new ArgumentException("Missing combatant.");
            var team = start.Team switch
            {
                Team.Player => Rules.Team.Player,
                Team.Enemy => Rules.Team.Enemy,
                _ => throw new ArgumentOutOfRangeException(nameof(start.Team))
            };
            var facing = start.Facing switch
            {
                Facing.North => Rules.Facing.North,
                Facing.East => Rules.Facing.East,
                Facing.South => Rules.Facing.South,
                Facing.West => Rules.Facing.West,
                _ => throw new ArgumentOutOfRangeException(nameof(start.Facing))
            };
            var vitals = new Rules.Vitals(start.MaxHp, start.Hp, start.Shield, start.ShieldLimit);
            return new Rules.Combatant(start.Id, team, start.Position.ToCell(), facing, vitals, start.DefinitionId);
        }
    }
}

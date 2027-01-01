using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public interface IBattlefieldSource
    {
        BattlefieldDefinition Read(string id);
    }

    // Zero-based column and row, with rows increasing southwards.
    public readonly struct CellPosition
    {
        public int X { get; }
        public int Y { get; }

        public CellPosition(int x, int y) { X = x; Y = y; }

        internal static CellPosition From(Rules.Cell cell) => new(cell.X, cell.Y);
        public override string ToString() => $"{(char)('A' + X)}{Y + 1}";

        internal Rules.Cell ToCell() => new(X, Y);
    }

    public sealed class TerrainTile
    {
        public CellPosition Position { get; }
        public string Id { get; }
        public bool Walkable { get; }
        public bool Transparent { get; }

        public TerrainTile(CellPosition position, string id, bool walkable, bool transparent)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A terrain ID is required.", nameof(id));
            Position = position;
            Id = id;
            Walkable = walkable;
            Transparent = transparent;
        }
    }

    public enum Team { Player, Enemy }
    public enum Facing { North, East, South, West }

    public sealed class CombatantStart
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public bool IsAlive => Hp > 0;
        public Team Team { get; }
        public CellPosition Position { get; }
        public Facing Facing { get; }
        public int MaxHp { get; }
        public int Hp { get; }
        public int Shield { get; }
        public int ShieldLimit { get; }

        public CombatantStart(string id, Team team, CellPosition position, Facing facing,
            int maxHp, int hp, int shield, int shieldLimit, string definitionId = null)
        {
            Id = id;
            DefinitionId = definitionId ?? id;
            Team = team;
            Position = position;
            Facing = facing;
            MaxHp = maxHp;
            Hp = hp;
            Shield = shield;
            ShieldLimit = shieldLimit;
        }
    }

    public sealed class BattlefieldDefinition
    {
        public string Id { get; }
        public string LayoutId { get; }
        public int ContentVersion { get; }
        public int Columns { get; }
        public int Rows { get; }
        public IReadOnlyList<TerrainTile> Terrain { get; }
        public IReadOnlyList<CombatantStart> Combatants { get; }

        public BattlefieldDefinition(string id, string layoutId, int contentVersion, int columns, int rows,
            IReadOnlyList<TerrainTile> terrain, IReadOnlyList<CombatantStart> combatants)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A battlefield ID is required.", nameof(id));
            if (string.IsNullOrWhiteSpace(layoutId)) throw new ArgumentException("A layout ID is required.", nameof(layoutId));
            if (contentVersion <= 0) throw new ArgumentOutOfRangeException(nameof(contentVersion));
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (combatants == null) throw new ArgumentNullException(nameof(combatants));
            Id = id;
            LayoutId = layoutId;
            ContentVersion = contentVersion;
            Columns = columns;
            Rows = rows;
            Terrain = Array.AsReadOnly(terrain.ToArray());
            Combatants = Array.AsReadOnly(combatants.ToArray());
        }
    }
}

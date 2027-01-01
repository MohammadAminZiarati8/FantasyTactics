using System.Collections.Generic;
using Game.App;

namespace Game.Adapters
{
    public enum MissionObjective { EliminateEnemies, EliminateTarget, Survive }
    public enum MissionDifficulty { Easy, Medium, Hard }

    public readonly struct EnemySpawn
    {
        public string Id { get; }
        public string Role { get; }
        public string Unit { get; }
        public CellPosition Position { get; }

        internal EnemySpawn(string id, string role, string unit, CellPosition position)
        {
            Id = id;
            Role = role;
            Unit = unit;
            Position = position;
        }
    }

    public sealed class CampaignField
    {
        public string Id { get; }
        public string LayoutId { get; }
        public string Region { get; }
        public MissionObjective Objective { get; }
        public MissionDifficulty Difficulty { get; }
        public string TargetId { get; }
        public int? SurvivalUntil { get; }
        public int Columns { get; }
        public int Rows { get; }
        public IReadOnlyList<CellPosition> Starts { get; }
        public bool FixedDeployment { get; }
        public IReadOnlyList<WaveInspection> RevealedWaves { get; }
        public IReadOnlyList<EnemySpawn> Initial { get; }
        public IReadOnlyList<TerrainTile> Terrain { get; }

        internal CampaignField(string id, string layoutId, string region, MissionObjective objective,
            MissionDifficulty difficulty, string targetId, int? survivalUntil, int columns, int rows,
            List<CellPosition> starts, List<EnemySpawn> initial, List<TerrainTile> terrain,
            bool fixedDeployment, List<WaveInspection> revealedWaves)
        {
            Id = id;
            LayoutId = layoutId;
            Region = region;
            Objective = objective;
            Difficulty = difficulty;
            TargetId = targetId;
            SurvivalUntil = survivalUntil;
            Columns = columns;
            Rows = rows;
            Starts = starts.AsReadOnly();
            FixedDeployment = fixedDeployment;
            RevealedWaves = revealedWaves.AsReadOnly();
            Initial = initial.AsReadOnly();
            Terrain = terrain.AsReadOnly();
        }
    }
}

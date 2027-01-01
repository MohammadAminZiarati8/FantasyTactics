using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    // A planning edit produces a new value. No battle, clock, hand or random stream exists here.
    public sealed class DeploymentPlan
    {
        public string MissionId { get; }
        public bool FixedDeployment { get; }
        public DeploymentInspection Inspection { get; }
        public string LeaderId { get; }
        public IReadOnlyList<SavedHero> TeamOrder { get; }

        internal DeploymentPlan(string missionId, bool fixedDeployment, DeploymentInspection inspection,
            string leaderId, IEnumerable<SavedHero> heroes)
        {
            MissionId = missionId;
            FixedDeployment = fixedDeployment;
            Inspection = inspection;
            TeamOrder = Array.AsReadOnly(heroes.ToArray());
            LeaderId = Hero(leaderId).Id;
        }

        private SavedHero Hero(string id) => TeamOrder.FirstOrDefault(h => h.Id == id)
            ?? throw new ArgumentException($"Unknown hero '{id}'.");

        public DeploymentPlan WithLeader(string id) => new(MissionId, FixedDeployment, Inspection, id, TeamOrder);

        public DeploymentPlan Reorder(params string[] ids)
        {
            if (ids == null || ids.Length != TeamOrder.Count || ids.Distinct().Count() != ids.Length)
                throw new ArgumentException("Specify each team member exactly once.", nameof(ids));
            return new DeploymentPlan(MissionId, FixedDeployment, Inspection, LeaderId, ids.Select(Hero));
        }

        public DeploymentPlan Swap(string firstId, string secondId)
        {
            if (FixedDeployment) throw new InvalidOperationException("This mission has a fixed deployment.");
            var first = Hero(firstId);
            var second = Hero(secondId);
            SavedHero Place(SavedHero hero) => hero == first || hero == second
                ? new SavedHero(hero.Id, hero.DefinitionId, hero == first ? second.Position : first.Position,
                    hero.Facing, hero.Deck)
                : hero;
            return new DeploymentPlan(MissionId, false, Inspection, LeaderId, TeamOrder.Select(Place));
        }

        public BattleStartRequest Request(string accountId, string requestId) =>
            new(accountId, requestId, MissionId, LeaderId, TeamOrder);
    }

    // Only the mission's public information. BattlefieldView and CardView also expose range queries.
    public sealed class DeploymentInspection
    {
        public int Columns { get; }
        public int Rows { get; }
        public IReadOnlyList<TerrainTile> Terrain { get; }
        public IReadOnlyList<CellPosition> Starts { get; }
        public IReadOnlyList<EnemyInspection> Enemies { get; }
        public IReadOnlyList<WaveInspection> Waves { get; }

        internal DeploymentInspection(int columns, int rows, IReadOnlyList<TerrainTile> terrain,
            IReadOnlyList<CellPosition> starts, IEnumerable<EnemyInspection> enemies, IReadOnlyList<WaveInspection> waves)
        {
            Columns = columns;
            Rows = rows;
            Terrain = terrain;
            Starts = starts;
            Enemies = Array.AsReadOnly(enemies.ToArray());
            Waves = waves;
        }
    }

    public sealed class EnemyInspection
    {
        public string Id { get; }
        public string Role { get; }
        public string DefinitionId { get; }
        public CellPosition Position { get; }
        public int Hp { get; }
        public int Shield { get; }
        public IReadOnlyList<string> Abilities { get; }

        internal EnemyInspection(string id, string role, CellPosition position, Rules.UnitDefinition unit)
        {
            Id = id;
            Role = role;
            DefinitionId = unit.Id;
            Position = position;
            Hp = unit.Vitals.Hp;
            Shield = unit.Vitals.Shield;
            Abilities = Array.AsReadOnly(unit.FixedCards.Where(c => c != unit.BasicMoveId).ToArray());
        }
    }

    public sealed class WaveInspection
    {
        public int? Time { get; }
        public int? Count { get; }
        public IReadOnlyList<string> Units { get; }
        public IReadOnlyList<CellPosition> Cells { get; }

        internal WaveInspection(int? time, int? count, IEnumerable<string> units, IEnumerable<CellPosition> cells)
        {
            Time = time;
            Count = count;
            Units = Array.AsReadOnly(units.Distinct().ToArray());
            Cells = Array.AsReadOnly(cells.ToArray());
        }
    }
}

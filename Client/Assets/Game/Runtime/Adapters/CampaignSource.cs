using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;

namespace Game.Adapters
{
    // Supplied by the caller. Campaign layouts have no facing or vitals.
    public readonly struct InitialStats
    {
        private readonly Facing facing;
        private readonly int maxHp, hp, shield, shieldLimit;

        public InitialStats(Facing facing, int maxHp, int hp, int shield, int shieldLimit)
        {
            this.facing = facing;
            this.maxHp = maxHp;
            this.hp = hp;
            this.shield = shield;
            this.shieldLimit = shieldLimit;
        }

        internal CombatantStart At(string id, Team team, CellPosition position, string definitionId = null) =>
            new(id, team, position, facing, maxHp, hp, shield, shieldLimit, definitionId);
    }

    public sealed class CampaignSource : IBattlefieldSource
    {
        private readonly CampaignContent campaign;
        private readonly (string Id, InitialStats Stats)[] players;
        private readonly Func<EnemySpawn, InitialStats> enemyStats;

        public CampaignSource(CampaignContent campaign, IReadOnlyList<(string Id, InitialStats Stats)> players,
            Func<EnemySpawn, InitialStats> enemyStats)
        {
            this.campaign = campaign ?? throw new ArgumentNullException(nameof(campaign));
            this.players = players?.ToArray() ?? throw new ArgumentNullException(nameof(players));
            this.enemyStats = enemyStats ?? throw new ArgumentNullException(nameof(enemyStats));
        }

        public BattlefieldDefinition Read(string id)
        {
            var field = campaign.Field(id);
            if (players.Length != field.Starts.Count)
                throw new ArgumentException($"Battlefield '{id}' has {field.Starts.Count} starts for {players.Length} players.");

            var combatants = new List<CombatantStart>();
            for (int i = 0; i < players.Length; ++i)
                combatants.Add(players[i].Stats.At(players[i].Id, Team.Player, field.Starts[i]));
            foreach (var enemy in field.Initial)
                combatants.Add(enemyStats(enemy).At(enemy.Id, Team.Enemy, enemy.Position, enemy.Unit));

            return new BattlefieldDefinition(field.Id, field.LayoutId, campaign.Version,
                field.Columns, field.Rows, field.Terrain, combatants);
        }
    }
}

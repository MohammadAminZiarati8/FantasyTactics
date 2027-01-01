using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Game.Adapters;
using Game.App;

namespace Game.Bootstrap
{
    public static class CampaignBootstrap
    {
        public static async Task<BattlefieldReader> LoadAsync(
            IReadOnlyList<(string Id, InitialStats Stats)> players, Func<EnemySpawn, InitialStats> enemyStats)
        {
            var campaign = await CampaignFiles.LoadAsync();
            return new BattlefieldReader(new CampaignSource(campaign, players, enemyStats));
        }
    }
}

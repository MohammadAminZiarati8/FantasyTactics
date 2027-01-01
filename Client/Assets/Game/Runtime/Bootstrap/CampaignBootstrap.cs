using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Game.Adapters;
using Game.App;

namespace Game.Bootstrap
{
    public static class CampaignBootstrap
    {
        public static async Task<(StoreStatus Status, BattleSession Session)> StartAsync(
            IBattleStore store, Func<BattleContent, ConfirmedBattle> confirmed)
        {
            if (confirmed == null) throw new ArgumentNullException(nameof(confirmed));
            var content = await CampaignFiles.LoadBattleAsync();
            return BattleSession.Create(store, confirmed(content));
        }

        public static async Task<BattlefieldReader> LoadAsync(
            IReadOnlyList<(string Id, InitialStats Stats)> players, Func<EnemySpawn, InitialStats> enemyStats)
        {
            var campaign = await CampaignFiles.LoadAsync();
            return new BattlefieldReader(new CampaignSource(campaign, players, enemyStats));
        }
    }
}

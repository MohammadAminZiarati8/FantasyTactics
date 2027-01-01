using System;
using System.Threading.Tasks;
using Game.Adapters;
using Game.App;
using Game.View;
using UnityEngine;

namespace Game.Bootstrap
{
    public sealed class BattleScene : MonoBehaviour
    {
        [SerializeField] private string battlefieldId;
        [SerializeField] private BattlefieldPresenter battlefield;
        [SerializeField] private Camera battleCamera;
        private int request;

        public string BattlefieldId => battlefieldId;

        private async void Start()
        {
            try
            {
                await InitializeAsync(battlefieldId);
            }
            catch (Exception error)
            {
                if (this) Debug.LogError($"Cannot start battlefield '{battlefieldId}'. {error}", this);
            }
        }

        // Called on Unity's main thread. Only the latest request may populate this scene.
        public async Task InitializeAsync(string id)
        {
            int current = ++request;
            if (!battlefield || !battleCamera)
                throw new InvalidOperationException("Assign the battlefield presenter and battle camera in BattleScene.");
            battlefield.Clear();
            var reader = await PreviewRoster.LoadAsync();
            if (!this || current != request) return;
            if (!battlefield || !battleCamera)
                throw new InvalidOperationException("Battlefield presenter or camera was removed while loading.");
            battlefield.Show(reader.Read(id), battleCamera);
        }
    }

    // Temporary inputs for CampaignSource. Starts and enemy IDs still come from the campaign.
    internal static class PreviewRoster
    {
        public static Task<BattlefieldReader> LoadAsync()
        {
            var player = new InitialStats(Facing.North, 1, 1, 0, 0);
            return CampaignBootstrap.LoadAsync(
                new[] { ("aldric", player), ("lyra", player), ("thorgar", player) },
                _ => new InitialStats(Facing.South, 1, 1, 0, 0));
        }
    }
}

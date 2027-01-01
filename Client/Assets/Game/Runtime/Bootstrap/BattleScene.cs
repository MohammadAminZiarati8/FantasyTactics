using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Game.Adapters;
using Game.App;
using Game.View;
using UnityEngine;

namespace Game.Bootstrap
{
    [RequireComponent(typeof(BattleInput))]
    public sealed class BattleScene : MonoBehaviour
    {
        [SerializeField] private string battlefieldId;
        [SerializeField] private BattlefieldPresenter battlefield;
        [SerializeField] private Camera battleCamera;
        [SerializeField] private PreviewRoster preview = new();
        private int request;

        public string BattlefieldId => battlefieldId;

        private void Awake() => GetComponent<BattleInput>().Connect(battlefield,
            Debug.isDebugBuild ? PreviewRoster.MovementRange : 0);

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
            var (field, models) = await preview.LoadAsync(id);
            if (!this || current != request) return;
            if (!battlefield || !battleCamera)
                throw new InvalidOperationException("Battlefield presenter or camera was removed while loading.");
            battlefield.Show(field, battleCamera, models, PreviewRoster.ActiveId);
        }
    }

    // Temporary inputs for CampaignSource. Starts and enemy IDs still come from the campaign.
    [Serializable]
    internal sealed class PreviewRoster
    {
        public const string ActiveId = "aldric";
        public const int MovementRange = 2;
        [SerializeField] private Mesh aldric, lyra, thorgar;
        [SerializeField] private Mesh bandit, archer;

        public async Task<(BattlefieldView, Dictionary<string, Mesh>)> LoadAsync(string id)
        {
            var models = new Dictionary<string, Mesh>(StringComparer.Ordinal);
            var player = new InitialStats(Facing.North, 1, 1, 0, 0);
            (string, InitialStats) Player(string instanceId, Mesh model)
            {
                models.Add(instanceId, model);
                return (instanceId, player);
            }

            var reader = await CampaignBootstrap.LoadAsync(
                new[] { Player("aldric", aldric), Player("lyra", lyra), Player("thorgar", thorgar) },
                enemy =>
                {
                    // The preview reuses the melee placeholder for other non-bow roles.
                    if (!models.TryAdd(enemy.Id, enemy.Role == "bow" ? archer : bandit))
                        throw new InvalidOperationException($"Duplicate preview ID '{enemy.Id}' in '{id}'.");
                    return new InitialStats(Facing.South, 1, 1, 0, 0);
                });
            return (reader.Read(id), models);
        }
    }
}

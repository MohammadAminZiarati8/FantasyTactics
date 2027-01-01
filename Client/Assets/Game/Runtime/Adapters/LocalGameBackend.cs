using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Game.App;

namespace Game.Adapters
{
    // One instance represents the in-memory service across starts, disconnections and retries.
    public sealed partial class LocalGameBackend : IGameBackend
    {
        public const string TestAccountId = "local-test-account";
        private BattleContent content;
        private readonly Func<DateTimeOffset> clock;
        private readonly Func<ulong> seed;
        private readonly BattleSettings settings;
        private readonly OwnedCard[] inventory;
        private readonly Dictionary<string, ConfirmedBattle> starts = new(StringComparer.Ordinal);
        private readonly HashSet<string> startedM1 = new(StringComparer.Ordinal);
        private volatile bool connected = true;
        private bool loseResponse;

        public LocalGameBackend(BattleContent content, Func<DateTimeOffset> clock = null, Func<ulong> seed = null,
            BattleSettings settings = null, IEnumerable<OwnedCard> inventory = null)
        {
            this.content = content ?? throw new ArgumentNullException(nameof(content));
            this.clock = clock ?? (() => DateTimeOffset.UtcNow);
            this.seed = seed ?? NewSeed;
            this.settings = settings ?? new BattleSettings();
            this.inventory = (inventory ?? content.StarterInventory).ToArray();
        }

        private static ulong NewSeed()
        {
            var bytes = new byte[sizeof(ulong)];
            RandomNumberGenerator.Fill(bytes);
            return BitConverter.ToUInt64(bytes, 0);
        }

        public bool Connected
        {
            get => connected;
            set
            {
                if (value == connected) return;
                connected = value;
                if (value) Available?.Invoke();
            }
        }

        public event Action Available;

        internal void ReplaceContent(BattleContent updated)
        {
            lock (starts) content = updated ?? throw new ArgumentNullException(nameof(updated));
        }

        public void LoseNextResponse()
        {
            lock (starts) loseResponse = true;
        }

        internal ConfirmedBattle Registered(string requestId)
        {
            lock (starts) return starts.TryGetValue(requestId, out var receipt) ? receipt : null;
        }

        public (StartStatus Status, ConfirmedBattle Confirmation) ConfirmStart(BattleStartRequest request)
        {
            lock (starts)
            {
                if (!connected) return (StartStatus.Disconnected, null);
                if (request == null || string.IsNullOrWhiteSpace(request.RequestId))
                    return (StartStatus.InvalidRequest, null);

                // Compare the entire original intent before consulting current settings, time or account history.
                var receipt = Registered(request.RequestId);
                if (receipt != null)
                {
                    if (!receipt.Request.Matches(request)) return (StartStatus.Conflict, null);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(request.AccountId)) return (StartStatus.InvalidRequest, null);
                    BattlefieldView field;
                    try { field = content.ValidateStart(request, inventory, settings); }
                    catch (Exception e) when (e is ArgumentException || e is KeyNotFoundException ||
                        e is InvalidDataException || e is NotSupportedException)
                    {
                        return (StartStatus.InvalidRequest, null);
                    }

                    bool firstM1 = request.MissionId == "m1" && !startedM1.Contains(request.AccountId);
                    receipt = content.BindConfirmed(Guid.NewGuid().ToString("N"), request, clock(),
                        field, inventory, seed(), firstM1, settings);
                    if (!connected) return (StartStatus.Disconnected, null);
                    starts.Add(request.RequestId, receipt);
                    if (firstM1) startedM1.Add(request.AccountId);
                }

                if (!loseResponse) return (StartStatus.Confirmed, receipt);
                loseResponse = false;
                return (StartStatus.ResponseLost, null);
            }
        }
    }
}

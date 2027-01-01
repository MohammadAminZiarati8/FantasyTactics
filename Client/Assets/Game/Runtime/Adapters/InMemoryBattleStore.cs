using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;

namespace Game.Adapters
{
    public sealed class InMemoryBattleStore : IBattleStore
    {
        private readonly Dictionary<string, StoredBattle> battles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PendingBattleResult> detached = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BattleReceipt> receipts = new(StringComparer.Ordinal);
        private bool failNextWrite;

        public IBattleResultEncoder ResultEncoder => BattleResultJson.Instance;

        public PendingBattleResult PendingFor(string accountId)
        {
            lock (battles)
                return battles.Values.Where(b => b.Status == SettlementStatus.PendingResult)
                    .Select(b => b.PendingResult).Concat(detached.Values)
                    .Concat(battles.Values.Select(b => b.IndependentResult))
                    .FirstOrDefault(p => p != null && p.AccountId == accountId);
        }

        public BattleReceipt ReceiptFor(string battleId)
        {
            lock (battles)
                return battles.TryGetValue(battleId, out var battle) ? battle.Receipt :
                    receipts.TryGetValue(battleId, out var receipt) ? receipt :
                    battles.Values.FirstOrDefault(b => b.PreviousReceipt?.BattleId == battleId)?.PreviousReceipt;
        }

        public StoreStatus CommitReceipt(PendingBattleResult expected, BattleReceipt receipt)
        {
            lock (battles)
            {
                if (expected == null || !expected.Accepts(receipt)) return StoreStatus.Conflict;
                string id = expected.BattleId;
                if (battles.TryGetValue(id, out var current))
                {
                    if (current.Status != SettlementStatus.PendingResult || !expected.SameAs(current.PendingResult))
                        return StoreStatus.Conflict;
                    return Commit(id, current.Revision, new StoredBattle(current, receipt));
                }
                var holder = battles.Values.FirstOrDefault(b => expected.SameAs(b.IndependentResult));
                if (holder != null) return Commit(holder.BattleId, holder.Revision, new StoredBattle(holder, receipt));
                if (!detached.TryGetValue(id, out var pending) || !expected.SameAs(pending)) return StoreStatus.Conflict;
                if (WriteFails()) return StoreStatus.WriteFailed;
                receipts.Add(id, receipt);
                detached.Remove(id);
                return StoreStatus.Success;
            }
        }

        public void FailNextWrite()
        {
            lock (battles) failNextWrite = true;
        }

        public StoreStatus Read(string battleId, out StoredBattle latest)
        {
            lock (battles)
                return battles.TryGetValue(battleId, out latest) ? StoreStatus.Success : StoreStatus.Missing;
        }

        public StoreStatus Create(StoredBattle initial)
        {
            lock (battles)
            {
                if (initial.Revision != 0 || initial.Status != SettlementStatus.Active || Known(initial.BattleId) ||
                    PendingFor(initial.Start.AccountId) != null) return StoreStatus.Conflict;
                return Write(initial);
            }
        }

        // Import a validated checkpoint as a fresh lineage. Never overwrite another revision.
        public StoreStatus Import(BattleSaveRead read)
        {
            lock (battles)
            {
                var battle = read?.Battle;
                if (battle == null)
                {
                    // The independently parsed result remains deliverable even without a playable body.
                    var results = new[] { read?.PendingResult, read?.PreviousResult }.Where(p => p != null).ToArray();
                    if (results.Length == 0 || results.Any(p => Known(p.BattleId)) ||
                        results.Select(p => p.BattleId).Distinct().Count() != results.Length) return StoreStatus.Conflict;
                    if (WriteFails()) return StoreStatus.WriteFailed;
                    foreach (var result in results) detached.Add(result.BattleId, result);
                    return StoreStatus.Success;
                }
                var otherId = battle.IndependentResult?.BattleId ?? battle.PreviousReceipt?.BattleId;
                if (Known(battle.BattleId) || (otherId != null && Known(otherId))) return StoreStatus.Conflict;
                return Write(battle);
            }
        }

        public StoreStatus Commit(string battleId, long expectedRevision, StoredBattle successor)
        {
            lock (battles)
            {
                if (!battles.TryGetValue(battleId, out var current)) return StoreStatus.Missing;
                if (current.Revision != expectedRevision || !successor.Succeeds(current)) return StoreStatus.Conflict;
                return Write(successor);
            }
        }

        private bool Known(string id) => battles.ContainsKey(id) || detached.ContainsKey(id) || receipts.ContainsKey(id) ||
            battles.Values.Any(b => b.IndependentResult?.BattleId == id || b.PreviousReceipt?.BattleId == id);

        private bool WriteFails()
        {
            if (!failNextWrite) return false;
            failNextWrite = false;
            return true;
        }

        private StoreStatus Write(StoredBattle value)
        {
            if (WriteFails()) return StoreStatus.WriteFailed;
            battles[value.BattleId] = value;
            return StoreStatus.Success;
        }
    }
}

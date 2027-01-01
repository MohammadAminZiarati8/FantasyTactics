using System;
using System.Collections.Generic;
using Game.App;

namespace Game.Adapters
{
    public sealed class InMemoryBattleStore : IBattleStore
    {
        private readonly Dictionary<string, StoredBattle> battles = new(StringComparer.Ordinal);
        private bool failNextWrite;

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
                if (initial.Revision != 0 || battles.ContainsKey(initial.BattleId)) return StoreStatus.Conflict;
                return Write(initial);
            }
        }

        // Import a validated checkpoint as a fresh lineage. Never overwrite another revision.
        public StoreStatus Import(BattleSaveRead read)
        {
            lock (battles)
            {
                var battle = read?.Battle;
                if (battle == null || battles.ContainsKey(battle.BattleId)) return StoreStatus.Conflict;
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

        private StoreStatus Write(StoredBattle value)
        {
            if (failNextWrite)
            {
                failNextWrite = false;
                return StoreStatus.WriteFailed;
            }
            battles[value.BattleId] = value;
            return StoreStatus.Success;
        }
    }
}

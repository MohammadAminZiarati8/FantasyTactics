namespace Game.App
{
    public enum StoreStatus { Success, Missing, Conflict, WriteFailed }

    // Opaque immutable value. An adapter may keep it, but cannot advance a battle through the public API.
    public sealed class StoredBattle
    {
        public string BattleId => State.Id;
        public long Revision => State.Revision;
        internal Rules.BattleState State { get; }
        internal ConfirmedBattle Start { get; }
        internal BattleSnapshot Snapshot { get; }
        private readonly object predecessor;
        private readonly object token = new();

        internal StoredBattle(ConfirmedBattle start, Rules.BattleState state, StoredBattle previous = null)
        {
            Start = start;
            State = state;
            predecessor = previous?.token;
            Snapshot = new BattleSnapshot(start, state, previous?.Snapshot.Opening);
        }

        // Bind to this exact branch without retaining a chain of old states.
        public bool Succeeds(StoredBattle previous) => previous != null && predecessor == previous.token &&
            BattleId == previous.BattleId && previous.Revision < long.MaxValue && Revision == previous.Revision + 1;
    }

    public interface IBattleStore
    {
        StoreStatus Create(StoredBattle initial);
        StoreStatus Read(string battleId, out StoredBattle latest);
        StoreStatus Commit(string battleId, long expectedRevision, StoredBattle successor);
    }
}

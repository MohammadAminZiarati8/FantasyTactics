using System;

namespace Game.App
{
    public enum BattleConclusion { Victory, Defeat, Abandoned, Rejected }
    public enum SettlementStatus { Active, PendingResult, Settled, Rejected }
    public enum ResultStatus { Disconnected, Timeout, TemporaryError, ResponseLost, InvalidIdentity, Conflict, Definitive }
    public enum ResultRejection { None, Malformed, StartMismatch, InvalidCommand, ReplayMismatch }

    // One result slot per confirmed battle. The deterministic key also survives a failed final write
    // and migration of a completed schema 2 checkpoint that has no operation ID yet.
    public sealed class BattleResultSubmission
    {
        public const int CurrentVersion = 1;
        public int Version => CurrentVersion;
        public string OperationId { get; }
        public BattleConclusion Conclusion { get; }
        public ConfirmedBattle Start => Battle.Start;
        public BattleSnapshot FinalState => Battle.Snapshot;
        internal StoredBattle Battle { get; }

        internal static string OperationFor(string battleId) => "result-" + battleId;

        internal BattleResultSubmission(StoredBattle battle)
        {
            Battle = battle;
            OperationId = OperationFor(battle.BattleId);
            Conclusion = battle.State.Outcome switch
            {
                Rules.BattleOutcome.Victory => BattleConclusion.Victory,
                Rules.BattleOutcome.Defeat => BattleConclusion.Defeat,
                // Only the explicit abandon path may close an ongoing battle.
                Rules.BattleOutcome.Ongoing => BattleConclusion.Abandoned,
                _ => throw new ArgumentOutOfRangeException(nameof(battle))
            };
        }

        internal PendingBattleResult Prepare(IBattleResultEncoder encoder) =>
            new(Start.AccountId, Start.BattleId, OperationId, encoder.Encode(this), Start.GameDayId, Conclusion);
    }

    public interface IBattleResultEncoder
    {
        string Encode(BattleResultSubmission submission);
    }

    public sealed class BattleReceipt
    {
        public const int CurrentVersion = 1;
        public int Version { get; }
        public string ReceiptId { get; }
        public string AccountId { get; }
        public string BattleId { get; }
        public string OperationId { get; }
        public string GameDayId { get; }
        public BattleConclusion Decision { get; }
        public ResultRejection Reason { get; }
        public bool CountsAsDefeat => Decision == BattleConclusion.Defeat;

        public BattleReceipt(int version, string receiptId, string accountId, string battleId, string operationId,
            string gameDayId, BattleConclusion decision, ResultRejection reason)
        {
            Version = version;
            ReceiptId = receiptId;
            AccountId = accountId;
            BattleId = battleId;
            OperationId = operationId;
            GameDayId = gameDayId;
            Decision = decision;
            Reason = reason;
        }

        internal bool IsValid =>
            Version == CurrentVersion && !string.IsNullOrWhiteSpace(ReceiptId) &&
            !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(BattleId) &&
            !string.IsNullOrWhiteSpace(GameDayId) && OperationId == BattleResultSubmission.OperationFor(BattleId) &&
            Enum.IsDefined(typeof(BattleConclusion), Decision) && Enum.IsDefined(typeof(ResultRejection), Reason) &&
            (Decision == BattleConclusion.Rejected) == (Reason != ResultRejection.None);

        internal bool Matches(string account, string battle, string operation, string day, BattleConclusion? conclusion) =>
            IsValid && AccountId == account && BattleId == battle && OperationId == operation && GameDayId == day &&
            (Decision == BattleConclusion.Rejected || Decision == conclusion);
    }

    // The host creates this on application restore, even when no battle can be resumed.
    // Available signals connectivity or service recovery. Retry also supports a host retry timer.
    public sealed class BattleResultSync : IDisposable
    {
        private readonly IBattleStore store;
        private readonly IGameBackend backend;
        private readonly string accountId;
        private readonly object gate = new();
        private bool stopped;
        public ResultStatus? LastResponse { get; private set; }
        public StoreStatus? LastWrite { get; private set; }

        public BattleResultSync(IBattleStore store, IGameBackend backend, string accountId)
        {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.accountId = accountId ?? throw new ArgumentNullException(nameof(accountId));
            backend.Available += Retry;
            Retry();
        }

        public void Retry()
        {
            lock (gate)
            {
                if (stopped) return;
                while (store.PendingFor(accountId) is PendingBattleResult pending)
                {
                    LastWrite = null;
                    BattleReceipt receipt;
                    try { (LastResponse, receipt) = backend.SubmitResult(pending); }
                    catch (TimeoutException) { LastResponse = ResultStatus.Timeout; return; }
                    catch (OperationCanceledException) { LastResponse = ResultStatus.TemporaryError; return; }
                    if (LastResponse != ResultStatus.Definitive || !pending.Accepts(receipt)) return;
                    LastWrite = store.CommitReceipt(pending, receipt);
                    if (LastWrite != StoreStatus.Success) return;
                }
                Dispose();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                stopped = true;
                backend.Available -= Retry;
            }
        }
    }

    public readonly struct BattleAccess
    {
        public bool CanStartBattle { get; }
        public bool CanPerformEconomicOperations => CanStartBattle;

        public BattleAccess(IBattleStore store, string accountId) =>
            CanStartBattle = store.PendingFor(accountId) == null;
    }
}

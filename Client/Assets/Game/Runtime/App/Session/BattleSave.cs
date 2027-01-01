using System;
using System.Linq;

namespace Game.App
{
    public enum SaveCompatibility { Compatible, Migratable, Corrupted, Incompatible }
    public enum IncompatibleChoice { Abandon, RestartMission }

    // A decision for a future coordinator. Retiring the old ID and confirming a fresh start
    // are separate operations. Neither choice authorizes settlement of the retired attempt.
    public sealed class IncompatibleResolution
    {
        public string RetiredBattleId { get; }
        public string AccountId { get; }
        public string RestartMissionId { get; }
        public bool ConsumesAttempt => false;
        public bool CountsAsDefeat => false;
        public bool GrantsRewards => false;
        public bool PreservesAccountProgress => true;

        internal IncompatibleResolution(string account, string battle, string mission)
        {
            AccountId = account;
            RetiredBattleId = battle;
            RestartMissionId = mission;
        }
    }

    // Independent transport envelope. Its payload belongs to the result protocol, never to the battle reader.
    public sealed class PendingBattleResult
    {
        public string AccountId { get; }
        public string BattleId { get; }
        public string OperationId { get; }
        public string Payload { get; }
        public string GameDayId { get; }
        public BattleConclusion? Conclusion { get; }

        public PendingBattleResult(string accountId, string battleId, string operationId, string payload,
            string gameDayId = null, BattleConclusion? conclusion = null)
        {
            if (new[] { accountId, battleId, operationId, payload }.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Incomplete pending result.");
            AccountId = accountId;
            BattleId = battleId;
            OperationId = operationId;
            Payload = payload;
            GameDayId = gameDayId;
            Conclusion = conclusion;
        }

        internal bool SameAs(PendingBattleResult other) => other != null && AccountId == other.AccountId &&
            BattleId == other.BattleId && OperationId == other.OperationId && GameDayId == other.GameDayId &&
            Conclusion == other.Conclusion && Payload == other.Payload;

        internal bool Accepts(BattleReceipt receipt) => receipt != null &&
            receipt.Matches(AccountId, BattleId, OperationId, GameDayId, Conclusion);
    }

    public sealed class BattleSaveRead
    {
        public SaveCompatibility Compatibility { get; }
        public string Reason { get; }
        public StoredBattle Battle { get; }
        public PendingBattleResult PendingResult { get; }
        public PendingBattleResult PreviousResult { get; }
        public byte[] MigratedBytes { get; }
        public bool CanResume => Battle?.Status == SettlementStatus.Active;
        public string BattleId { get; }
        public string AccountId { get; }
        public string MissionId { get; }
        private readonly bool completed;
        public bool CanResolve => Compatibility == SaveCompatibility.Incompatible && !completed &&
            !string.IsNullOrWhiteSpace(MissionId) && !string.IsNullOrWhiteSpace(BattleId) &&
            !string.IsNullOrWhiteSpace(AccountId) && PendingResult?.BattleId != BattleId;

        internal BattleSaveRead(SaveCompatibility compatibility, string reason, PendingBattleResult pending,
            StoredBattle battle = null, byte[] migrated = null, string accountId = null, string battleId = null,
            string missionId = null, bool completed = false, PendingBattleResult previousResult = null)
        {
            Compatibility = compatibility;
            Reason = reason;
            PendingResult = pending;
            Battle = battle;
            PreviousResult = battle?.PreviousResult ?? previousResult;
            MigratedBytes = migrated;
            AccountId = battle?.Start.AccountId ?? accountId;
            BattleId = battle?.BattleId ?? battleId;
            MissionId = battle?.Start.MissionId ?? missionId;
            this.completed = completed;
        }

        public IncompatibleResolution Resolve(IncompatibleChoice choice)
        {
            if (!CanResolve) throw new InvalidOperationException("No incompatible attempt to retire.");
            return choice switch
            {
                IncompatibleChoice.Abandon => new(AccountId, BattleId, null),
                IncompatibleChoice.RestartMission => new(AccountId, BattleId, MissionId),
                _ => throw new ArgumentOutOfRangeException(nameof(choice))
            };
        }
    }

    public interface IBattleSaveCodec
    {
        byte[] Serialize(StoredBattle battle, PendingBattleResult pending = null);
        BattleSaveRead Deserialize(byte[] bytes);
    }

    // Only the adapter and the validator see the transport objects. Never publish an unchecked DTO.
    internal sealed class BattleSave
    {
        internal const int CurrentSchema = 3, CurrentRules = 1, CurrentAi = 1;
        public int SaveSchema, RulesVersion, ContentVersion, AiVersion, RngVersion, ApiVersion;
        public SavedStart Start;
        public SavedState State;
        public PendingBattleResult PendingResult;
        public PendingBattleResult PreviousResult;
        public BattleReceipt PreviousReceipt;
        public BattleConclusion? Completion;
        public BattleReceipt Receipt;

        internal static BattleSave Capture(StoredBattle battle, PendingBattleResult pending) => new()
        {
            SaveSchema = CurrentSchema, RulesVersion = CurrentRules, AiVersion = CurrentAi,
            ContentVersion = battle.Start.Deployment.ContentVersion, RngVersion = battle.Start.RandomAlgorithmVersion,
            ApiVersion = battle.Start.Request.Version, Start = SavedStart.Capture(battle.Start),
            State = SavedState.Capture(battle), PendingResult = pending, Receipt = battle.Receipt,
            PreviousResult = battle.PreviousResult, PreviousReceipt = battle.PreviousReceipt,
            Completion = battle.Status == SettlementStatus.Active ? null : new BattleResultSubmission(battle).Conclusion
        };

        internal StoredBattle Restore()
        {
            Require(Start != null && State != null, "Missing battle start or state.");
            var start = Start.Restore();
            Require(ContentVersion == start.Deployment.ContentVersion && ApiVersion == start.Request.Version &&
                RngVersion == start.RandomAlgorithmVersion, "Inconsistent battle versions.");
            var stored = State.Restore(start, PendingResult, Receipt, PreviousResult, PreviousReceipt);
            if (PreviousReceipt != null)
                Require(stored.IndependentResult == null && PreviousReceipt.BattleId != start.BattleId &&
                    PreviousReceipt.IsValid, "Invalid independent receipt.");
            if (Completion == null)
            {
                Require(stored.State.Outcome == Rules.BattleOutcome.Ongoing && stored.Status == SettlementStatus.Active &&
                    PreviousResult == null, "Missing or inconsistent battle completion.");
                return stored;
            }
            var submission = new BattleResultSubmission(stored);
            Require(Completion == submission.Conclusion && PreviousResult?.BattleId != start.BattleId,
                "Result conflicts with the final state.");
            if (Receipt == null)
                Require(PendingResult?.BattleId == start.BattleId && PendingResult.AccountId == start.AccountId &&
                    PendingResult.GameDayId == start.GameDayId && PendingResult.Conclusion == Completion,
                    "Missing or inconsistent pending result.");
            else
                Require(PendingResult == null && Receipt.Matches(start.AccountId, start.BattleId,
                    submission.OperationId, start.GameDayId, Completion), "Inconsistent battle receipt.");
            return stored;
        }

        internal static void Require(bool valid, string message)
        {
            if (!valid) throw new ArgumentException(message);
        }
    }
}

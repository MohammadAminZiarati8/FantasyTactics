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

        public PendingBattleResult(string accountId, string battleId, string operationId, string payload)
        {
            if (new[] { accountId, battleId, operationId, payload }.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Incomplete pending result.");
            AccountId = accountId;
            BattleId = battleId;
            OperationId = operationId;
            Payload = payload;
        }
    }

    public sealed class BattleSaveRead
    {
        public SaveCompatibility Compatibility { get; }
        public string Reason { get; }
        public StoredBattle Battle { get; }
        public PendingBattleResult PendingResult { get; }
        public byte[] MigratedBytes { get; }
        public bool CanResume => Battle?.State.Outcome == Rules.BattleOutcome.Ongoing;
        public string BattleId { get; }
        public string AccountId { get; }
        public string MissionId { get; }
        public bool CanResolve => Compatibility == SaveCompatibility.Incompatible &&
            !string.IsNullOrWhiteSpace(MissionId) && !string.IsNullOrWhiteSpace(BattleId) &&
            !string.IsNullOrWhiteSpace(AccountId) && PendingResult?.BattleId != BattleId;

        internal BattleSaveRead(SaveCompatibility compatibility, string reason, PendingBattleResult pending,
            StoredBattle battle = null, byte[] migrated = null, string accountId = null, string battleId = null,
            string missionId = null)
        {
            Compatibility = compatibility;
            Reason = reason;
            PendingResult = pending;
            Battle = battle;
            MigratedBytes = migrated;
            AccountId = battle?.Start.AccountId ?? accountId;
            BattleId = battle?.BattleId ?? battleId;
            MissionId = battle?.Start.MissionId ?? missionId;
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
        internal const int CurrentSchema = 2, CurrentRules = 1, CurrentAi = 1;
        public int SaveSchema, RulesVersion, ContentVersion, AiVersion, RngVersion, ApiVersion;
        public SavedStart Start;
        public SavedState State;
        public PendingBattleResult PendingResult;

        internal static BattleSave Capture(StoredBattle battle, PendingBattleResult pending) => new()
        {
            SaveSchema = CurrentSchema, RulesVersion = CurrentRules, AiVersion = CurrentAi,
            ContentVersion = battle.Start.Deployment.ContentVersion, RngVersion = battle.Start.RandomAlgorithmVersion,
            ApiVersion = battle.Start.Request.Version, Start = SavedStart.Capture(battle.Start),
            State = SavedState.Capture(battle), PendingResult = pending
        };

        internal StoredBattle Restore()
        {
            Require(Start != null && State != null, "Missing battle start or state.");
            var start = Start.Restore();
            Require(ContentVersion == start.Deployment.ContentVersion && ApiVersion == start.Request.Version &&
                RngVersion == start.RandomAlgorithmVersion, "Inconsistent battle versions.");
            var stored = State.Restore(start, PendingResult);
            if (PendingResult?.BattleId == start.BattleId)
                Require(PendingResult.AccountId == start.AccountId && stored.State.Phase == Rules.BattlePhase.Completed,
                    "Pending result conflicts with the battle.");
            return stored;
        }

        internal static void Require(bool valid, string message)
        {
            if (!valid) throw new ArgumentException(message);
        }
    }
}

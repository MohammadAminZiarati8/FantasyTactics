using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using Newtonsoft.Json;

namespace Game.Adapters
{
    // A diagnostic contribution, never an account balance or a mission update.
    public sealed class ExperimentalBattleEffect
    {
        public string GameDayId { get; }
        public int Victories { get; }
        public long PlayerCardPlays { get; }
        public int DefeatedEnemies { get; }

        internal ExperimentalBattleEffect(BattleResultSubmission replay)
            : this(replay.Start.GameDayId, replay.Conclusion == BattleConclusion.Victory ? 1 : 0,
                replay.FinalState.PlayerCardPlays, replay.FinalState.DefeatedEnemies) { }

        [JsonConstructor]
        private ExperimentalBattleEffect(string gameDayId, int victories, long playerCardPlays, int defeatedEnemies)
        {
            GameDayId = gameDayId;
            Victories = victories;
            PlayerCardPlays = playerCardPlays;
            DefeatedEnemies = defeatedEnemies;
        }
    }

    public sealed class LocalBattleDecision
    {
        [JsonProperty] internal PendingBattleResult Submission { get; }
        public BattleReceipt Receipt { get; }
        public ExperimentalBattleEffect ExperimentalEffect { get; }

        [JsonConstructor]
        private LocalBattleDecision(PendingBattleResult submission, BattleReceipt receipt,
            ExperimentalBattleEffect experimentalEffect)
        {
            Submission = submission;
            Receipt = receipt;
            ExperimentalEffect = experimentalEffect;
        }

        internal LocalBattleDecision(ConfirmedBattle start, PendingBattleResult submission,
            BattleResultSubmission replay, ResultRejection reason)
        {
            Submission = submission;
            Receipt = new BattleReceipt(BattleReceipt.CurrentVersion, "receipt-" + start.BattleId,
                start.AccountId, start.BattleId, submission.OperationId, start.GameDayId,
                replay?.Conclusion ?? BattleConclusion.Rejected, reason);
            if (replay?.Conclusion is BattleConclusion.Victory or BattleConclusion.Defeat)
                ExperimentalEffect = new ExperimentalBattleEffect(replay);
        }
    }

    public sealed partial class LocalGameBackend
    {
        // A single publication under the start-registration lock records the receipt and
        // either its experimental contribution or its rejection reason. No separate counters.
        private readonly Dictionary<string, LocalBattleDecision> decisions = new(StringComparer.Ordinal);

        public IReadOnlyList<LocalBattleDecision> Decisions
        {
            get { lock (starts) return decisions.Values.ToArray(); }
        }

        public (ResultStatus Status, BattleReceipt Receipt) SubmitResult(PendingBattleResult submission)
        {
            lock (starts)
            {
                if (!connected) return (ResultStatus.Disconnected, null);
                if (submission == null) return (ResultStatus.InvalidIdentity, null);
                var start = starts.Values.FirstOrDefault(s => s.BattleId == submission.BattleId);
                // Unbound traffic must never retire another player's valid battle.
                if (start == null || start.AccountId != submission.AccountId)
                    return (ResultStatus.InvalidIdentity, null);

                if (decisions.TryGetValue(start.BattleId, out var decision))
                {
                    if (!decision.Submission.SameAs(submission)) return (ResultStatus.Conflict, null);
                }
                else
                {
                    if (submission.OperationId != BattleResultSubmission.OperationFor(start.BattleId))
                        return (ResultStatus.InvalidIdentity, null);
                    var reason = BattleResultJson.Validate(start, submission, out var replay);
                    decision = new LocalBattleDecision(start, submission, replay, reason);
                    decisions.Add(start.BattleId, decision);
                }

                if (!loseResponse) return (ResultStatus.Definitive, decision.Receipt);
                loseResponse = false;
                return (ResultStatus.ResponseLost, null);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public enum StartStatus { Unconfirmed, Confirmed, Disconnected, ResponseLost, InvalidRequest, Conflict, PendingResult }

    public interface IGameBackend
    {
        (StartStatus Status, ConfirmedBattle Confirmation) ConfirmStart(BattleStartRequest request);
        // Transport adapters translate network failures to non-definitive statuses.
        (ResultStatus Status, BattleReceipt Receipt) SubmitResult(PendingBattleResult submission);
        event Action Available;
    }

    // Retain the same request for retries. Only the server supplies levels, settings, time, seed and history.
    public sealed class BattleStartRequest
    {
        public const int CurrentVersion = 1;
        public int Version => CurrentVersion;
        public string AccountId { get; }
        public string RequestId { get; }
        public string MissionId { get; }
        public string LeaderId { get; }
        public IReadOnlyList<SavedHero> TeamOrder { get; }

        public BattleStartRequest(string accountId, string requestId, string missionId, string leaderId,
            IEnumerable<SavedHero> teamOrder)
        {
            AccountId = accountId;
            RequestId = requestId;
            MissionId = missionId;
            LeaderId = leaderId;
            TeamOrder = Array.AsReadOnly(teamOrder?.ToArray() ?? throw new ArgumentNullException(nameof(teamOrder)));
        }

        internal bool Matches(BattleStartRequest other)
        {
            if (other == null || Version != other.Version || AccountId != other.AccountId ||
                RequestId != other.RequestId || MissionId != other.MissionId || LeaderId != other.LeaderId ||
                TeamOrder.Count != other.TeamOrder.Count) return false;

            for (int i = 0; i < TeamOrder.Count; i++)
            {
                var a = TeamOrder[i];
                var b = other.TeamOrder[i];
                if (a == null || b == null || a.Id != b.Id || a.DefinitionId != b.DefinitionId ||
                    !a.Position.Equals(b.Position) || a.Facing != b.Facing || !a.Deck.SequenceEqual(b.Deck))
                    return false;
            }
            return true;
        }
    }
}

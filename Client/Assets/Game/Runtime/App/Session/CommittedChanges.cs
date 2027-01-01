using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public enum ChangeKind
    {
        Consumed, Exchanged, Discarded, Exhausted, Replaced, Refilled, Reshuffled,
        Vacated, Moved, Occupied, Rotated, FacingConfirmed, Damaged, ShieldChanged,
        Defeated, Removed, CostPaid, PerformanceChanged, TurnCompleted, Registered,
        TurnStarted, BattleCompleted
    }

    // The change set supplies the common action (path, costs and effects) and before/after views.
    public sealed class BattleChange
    {
        public ChangeKind Kind { get; }
        public string ParticipantId { get; }
        public CardView Card { get; }
        public int? HandSlot { get; }
        public int Count { get; }
        public CellPosition? Cell { get; }
        public EffectView Effect { get; }
        public TurnView Turn { get; }

        internal BattleChange(ChangeKind kind, string participantId, CardView card = null, int? slot = null,
            int count = 1, CellPosition? cell = null, EffectView effect = null, TurnView turn = null)
        {
            Kind = kind;
            ParticipantId = participantId;
            Card = card;
            HandSlot = slot;
            Count = count;
            Cell = cell;
            Effect = effect;
            Turn = turn;
        }
    }

    public sealed class CommittedChanges
    {
        public string BattleId => After.BattleId;
        public long Revision => After.Revision;
        public string ActorId => Before.ActiveId;
        public string ActiveAfter => After.ActiveId;
        public BattleSnapshot Before { get; }
        public BattleSnapshot After { get; }
        public ActionPreview Action { get; }
        public IReadOnlyList<BattleChange> Ordered { get; }

        internal CommittedChanges(StoredBattle before, StoredBattle after, Rules.BattleResult result)
        {
            Before = before.Snapshot;
            After = after.Snapshot;
            Action = new ActionPreview(before.State, result.Preview);
            var changes = new List<BattleChange>();
            var kind = Action.Request.Action;
            void Actor(ChangeKind change) => changes.Add(new BattleChange(change, ActorId));

            void Transfer(Rules.CardTransfer transfer)
            {
                var change = transfer.Kind switch
                {
                    Rules.CardTransferKind.Discard => ChangeKind.Discarded,
                    Rules.CardTransferKind.Exhaust => ChangeKind.Exhausted,
                    Rules.CardTransferKind.Replacement => ChangeKind.Replaced,
                    Rules.CardTransferKind.Refill => ChangeKind.Refilled,
                    _ => ChangeKind.Reshuffled
                };
                changes.Add(new BattleChange(change, ActorId,
                    transfer.Card == null ? null : new CardView(before.State, ActorId, transfer.Card),
                    transfer.Slot < 0 ? null : transfer.Slot, transfer.Count));
            }

            // Consumption precedes action resolution. End-of-turn draws follow the paid action.
            int index = 0;
            if (kind == BattleAction.Exchange)
            {
                Actor(ChangeKind.Exchanged);
                while (index < result.Transfers.Count && result.Transfers[index].Kind != Rules.CardTransferKind.Refill)
                    Transfer(result.Transfers[index++]);
            }
            else if (kind == BattleAction.Move || kind == BattleAction.PlayCard)
            {
                changes.Add(new BattleChange(ChangeKind.Consumed, ActorId, Action.Cards[0]));
                Transfer(result.Transfers[index++]);
            }

            if (Action.Destination.HasValue)
            {
                changes.Add(new BattleChange(ChangeKind.Vacated, ActorId, cell: Action.Origin));
                Actor(ChangeKind.Moved);
                changes.Add(new BattleChange(ChangeKind.Occupied, ActorId, cell: Action.Destination));
            }
            if (before.State.Active.Facing != after.State.Setup.Find(ActorId).Facing) Actor(ChangeKind.Rotated);
            if (kind == BattleAction.ConfirmFacing) Actor(ChangeKind.FacingConfirmed);
            foreach (var effect in Action.Effects)
            {
                void Target(ChangeKind change) => changes.Add(new BattleChange(change, effect.TargetId,
                    cell: effect.TargetPosition, effect: effect));
                if (effect.ShieldAfter != effect.ShieldBefore) Target(ChangeKind.ShieldChanged);
                if (effect.HpDamage > 0) Target(ChangeKind.Damaged);
                if (effect.Removed)
                {
                    Target(ChangeKind.Defeated);
                    Target(ChangeKind.Removed);
                    Target(ChangeKind.Vacated);
                }
            }

            if (Action.TimeCost.Numerator > 0 || Action.ActionsRemaining != Before.ActionsRemaining)
                Actor(ChangeKind.CostPaid);
            if (Before.PlayerCardPlays != After.PlayerCardPlays || Before.DefeatedEnemies != After.DefeatedEnemies)
                Actor(ChangeKind.PerformanceChanged);
            if (After.Outcome != BattleOutcome.Ongoing) Actor(ChangeKind.BattleCompleted);
            else if (Action.CompletesTurn)
            {
                Actor(ChangeKind.TurnCompleted);
                while (index < result.Transfers.Count) Transfer(result.Transfers[index++]);
                changes.Add(new BattleChange(ChangeKind.Registered, ActorId,
                    turn: After.Order.Single(t => t.ActorId == ActorId)));
                changes.Add(new BattleChange(ChangeKind.TurnStarted, ActiveAfter, turn: After.Order[0]));
            }
            Ordered = changes.AsReadOnly();
        }
    }
}

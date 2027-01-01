using System;
using System.Linq;
using Game.Rules;

namespace Game.App
{
    // One entry per accepted revision, with no reference to a previous board or a preview.
    internal sealed class BattleReport
    {
        public long Revision;
        public string ActorId, FixedCardId, TargetId;
        public BattleAction Action;
        public int[] Instances;
        public Cell? Destination;
        public Rules.Facing? Direction;
        public Rules.Facing FacingAfter;
        public BattleTime Time, Cost;
        public bool CompletesTurn;
        public int? HpAfter, ShieldAfter;
        public Transfer[] Transfers;

        internal sealed class Transfer
        {
            public CardTransferKind Kind;
            public int? Instance;
            public int Slot, Count;
        }

        internal static BattleReport Capture(BattleTime now, BattleResult result)
        {
            var action = result.Preview;
            var command = action.Command;
            var actor = command.Identity.ActorId;
            var effect = result.Effects.SingleOrDefault();
            return new BattleReport
            {
                Revision = result.State.Revision, Time = now, ActorId = actor, Action = (BattleAction)command.Kind,
                Instances = command.InstanceIds.ToArray(), FixedCardId = command.FixedCardId,
                TargetId = command.TargetId, Destination = command.Destination, Direction = command.Direction,
                FacingAfter = result.State.Setup.Find(actor).Facing, Cost = action.TimeCost,
                CompletesTurn = action.CompletesTurn, HpAfter = effect?.After.Hp, ShieldAfter = effect?.After.Shield,
                Transfers = result.Transfers.Select(t => new Transfer
                {
                    Kind = t.Kind, Instance = t.Card?.InstanceId, Slot = t.Slot, Count = t.Count
                }).ToArray()
            };
        }
    }

    // Only the step boundary is recorded. Showing or enforcing a guide remains a presentation decision.
    public enum TutorialStep { Free, Move, Facing, Attack, Finished }

    // Reserved for independently committed identifiers and progress that have no mechanics yet.
    internal sealed class BattleProgress
    {
        public string[] PendingOperationIds = Array.Empty<string>();
        public string[] SeenTopicIds = Array.Empty<string>();
        public bool? ShowTips = null;
        public string ObjectiveTargetId = null;
        public int? SurvivalUntil = null;
        public Equipment[] EquipmentSlots = Array.Empty<Equipment>();
        public Boss[] BossPhases = Array.Empty<Boss>();

        internal sealed class Equipment
        {
            public string ActorId, SlotId, CopyId;
            public int Durability;
        }

        internal sealed class Boss
        {
            public string ActorId;
            public int Phase;
        }
    }
}

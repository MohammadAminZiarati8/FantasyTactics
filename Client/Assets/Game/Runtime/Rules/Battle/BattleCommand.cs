using System;
using System.Collections.Generic;

namespace Game.Rules
{
    public enum BattlePhase { AwaitingCommand, AwaitingFacing, Completed }
    public enum CommandKind { Move, BasicMove, ConfirmFacing, Exchange, Wait, EndTurn, PlayCard, EnemyCard, ForcedWait }
    public enum CommandRejection
    {
        None, InvalidCommand, WrongBattle, StaleRevision, WrongActor, WrongTeam, CounterExhausted,
        AwaitingFacing, NoPendingFacing, InvalidFacing, InsufficientActions,
        InvalidCardCount, InvalidCard, DuplicateCard, CardNotInHand, WrongOwner, NotBasicMove,
        Origin, OutsideField, Occupied, Impassable, OutOfRange, Unreachable,
        ExchangeLimit, NoReplacement, WaitRequired, AlreadyActed, ConfirmationRequired, InactivePreview,
        TargetingFailed, BattleCompleted, CardOnCooldown, ActionsAvailable
    }

    // One command may commit at a given revision, even when the next turn belongs to the same actor.
    public readonly struct CommandIdentity
    {
        public string BattleId { get; }
        public string ActorId { get; }
        public long Revision { get; }

        public CommandIdentity(string battleId, string actorId, long revision)
        {
            BattleId = battleId;
            ActorId = actorId;
            Revision = revision;
        }
    }

    public sealed class BattleCommand
    {
        public CommandIdentity Identity { get; }
        public CommandKind Kind { get; }
        public IReadOnlyList<int> InstanceIds { get; }
        public string FixedCardId { get; }
        public string BasicMoveId => Kind == CommandKind.BasicMove ? FixedCardId : null;
        public string TargetId { get; }
        public Cell? Destination { get; }
        public Facing? Direction { get; }

        private BattleCommand(CommandIdentity identity, CommandKind kind, int[] ids = null,
            string fixedCardId = null, Cell? destination = null, Facing? direction = null, string targetId = null)
        {
            Identity = identity;
            Kind = kind;
            InstanceIds = Array.AsReadOnly(ids == null ? Array.Empty<int>() : (int[])ids.Clone());
            FixedCardId = fixedCardId;
            TargetId = targetId;
            Destination = destination;
            Direction = direction;
        }

        public static BattleCommand Move(CommandIdentity identity, int instanceId, Cell destination) =>
            new(identity, CommandKind.Move, new[] { instanceId }, destination: destination);

        public static BattleCommand BasicMove(CommandIdentity identity, string cardId, Cell destination) =>
            new(identity, CommandKind.BasicMove, fixedCardId: cardId, destination: destination);

        public static BattleCommand PlayCard(CommandIdentity identity, int instanceId, string targetId) =>
            new(identity, CommandKind.PlayCard, new[] { instanceId }, targetId: targetId);

        public static BattleCommand EnemyCard(CommandIdentity identity, string cardId, string targetId) =>
            new(identity, CommandKind.EnemyCard, fixedCardId: cardId, targetId: targetId);

        public static BattleCommand ConfirmFacing(CommandIdentity identity, Facing? direction = null) =>
            new(identity, CommandKind.ConfirmFacing, direction: direction);

        public static BattleCommand Exchange(CommandIdentity identity, params int[] instanceIds) =>
            new(identity, CommandKind.Exchange, instanceIds);

        public static BattleCommand Wait(CommandIdentity identity) => new(identity, CommandKind.Wait);
        public static BattleCommand ForcedWait(CommandIdentity identity) => new(identity, CommandKind.ForcedWait);
        public static BattleCommand EndTurn(CommandIdentity identity) => new(identity, CommandKind.EndTurn);
    }

    public sealed class BattlePreview
    {
        public BattleCommand Command { get; }
        public CommandRejection Rejection { get; }
        public bool IsValid => Rejection == CommandRejection.None;
        public TargetRejection TargetRejection { get; }
        public IReadOnlyList<BattleCard> Cards { get; }
        public IReadOnlyList<ResolvedEffect> Effects { get; }
        public BattleOutcome Outcome { get; }
        internal BattleSetup ProjectedSetup { get; }
        public Cell Origin { get; }
        public Cell? Destination => Command?.Destination;
        public IReadOnlyList<Cell> Destinations { get; }
        public IReadOnlyList<Cell> Path { get; }
        public Facing? SuggestedFacing { get; }
        public BattleTime TimeCost { get; }
        public int ActionsRemaining { get; }
        public bool CompletesTurn { get; }
        public IReadOnlyList<TurnEntry> Order { get; }
        public TurnEntry NextTurn => QueuePosition == 0 ? default : Order[QueuePosition];
        // One-based position after the current turn leaves the queue. Index zero is still active here.
        public int QueuePosition { get; }

        internal BattlePreview(BattleCommand command, Cell origin, int actionsRemaining,
            CommandRejection rejection = CommandRejection.None, IReadOnlyList<BattleCard> cards = null,
            IReadOnlyList<Cell> destinations = null, IReadOnlyList<Cell> path = null, Facing? suggestion = null,
            BattleTime cost = default, bool completesTurn = false, IReadOnlyList<TurnEntry> order = null,
            TargetRejection targetRejection = TargetRejection.None, IReadOnlyList<ResolvedEffect> effects = null,
            BattleOutcome outcome = BattleOutcome.Ongoing, BattleSetup projectedSetup = null)
        {
            Command = command;
            Rejection = rejection;
            TargetRejection = targetRejection;
            Effects = effects ?? Array.Empty<ResolvedEffect>();
            Outcome = outcome;
            ProjectedSetup = projectedSetup;
            Cards = cards ?? Array.Empty<BattleCard>();
            Origin = origin;
            Destinations = destinations ?? Array.Empty<Cell>();
            Path = path ?? Array.Empty<Cell>();
            SuggestedFacing = suggestion;
            TimeCost = cost;
            ActionsRemaining = actionsRemaining;
            CompletesTurn = completesTurn;
            Order = order ?? Array.Empty<TurnEntry>();
            for (int i = 0; i < Order.Count; i++)
                if (Order[i].IsPreview) QueuePosition = i;
        }
    }

    public sealed class BattleResult
    {
        public BattleState State { get; }
        public BattlePreview Preview { get; }
        public CommandRejection Rejection => Preview.Rejection;
        public bool Applied => Preview.IsValid;
        public IReadOnlyList<ResolvedEffect> Effects => Preview.Effects;
        public BattleOutcome Outcome => State.Outcome;
        public BattlePerformance Performance => State.Performance;

        public IReadOnlyList<CardTransfer> Transfers { get; }

        internal BattleResult(BattleState state, BattlePreview preview, IReadOnlyList<CardTransfer> transfers = null)
        {
            State = state;
            Preview = preview;
            Transfers = transfers ?? Array.Empty<CardTransfer>();
        }
    }
}

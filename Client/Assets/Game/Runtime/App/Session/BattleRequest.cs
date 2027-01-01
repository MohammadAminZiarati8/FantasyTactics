using System.Collections.Generic;

namespace Game.App
{
    public enum BattleAction { Move, BasicMove, ConfirmFacing, Exchange, Wait, EndTurn, PlayCard, EnemyCard, ForcedWait }
    public enum Rejection
    {
        None, InvalidCommand, WrongBattle, StaleRevision, WrongActor, WrongTeam, CounterExhausted,
        AwaitingFacing, NoPendingFacing, InvalidFacing, InsufficientActions,
        InvalidCardCount, InvalidCard, DuplicateCard, CardNotInHand, WrongOwner, NotBasicMove,
        Origin, OutsideField, Occupied, Impassable, OutOfRange, Unreachable,
        ExchangeLimit, NoReplacement, WaitRequired, AlreadyActed, ConfirmationRequired, InactivePreview,
        TargetingFailed, BattleCompleted, CardOnCooldown, ActionsAvailable
    }

    public enum TargetRejection
    {
        None, UnknownActor, UnknownTarget, InvalidUnit, UnknownCard, CardNotAllowed, InvalidLevel,
        UnsupportedEffect, WrongTeam, OutsideField, InvalidRange, TooClose, OutOfRange, BlockedSight
    }

    public readonly struct BattleKey
    {
        public string BattleId { get; }
        public string ActorId { get; }
        public long Revision { get; }

        public BattleKey(string battleId, string actorId, long revision)
        {
            BattleId = battleId;
            ActorId = actorId;
            Revision = revision;
        }

        private Rules.CommandIdentity Identity => new(BattleId, ActorId, Revision);
        public BattleRequest Move(int instance, CellPosition to) =>
            new(Rules.BattleCommand.Move(Identity, instance, to.ToCell()));
        public BattleRequest PlayCard(int instance, string target) => new(Rules.BattleCommand.PlayCard(Identity, instance, target));
        public BattleRequest BasicMove(string card, CellPosition to) => new(Rules.BattleCommand.BasicMove(Identity, card, to.ToCell()));
        public BattleRequest EnemyCard(string card, string target) => new(Rules.BattleCommand.EnemyCard(Identity, card, target));
        public BattleRequest ConfirmFacing(Facing? direction = null) =>
            new(Rules.BattleCommand.ConfirmFacing(Identity, (Rules.Facing?)direction));
        public BattleRequest Exchange(params int[] instances) => new(Rules.BattleCommand.Exchange(Identity, instances));
        public BattleRequest Wait() => new(Rules.BattleCommand.Wait(Identity));
        public BattleRequest ForcedWait() => new(Rules.BattleCommand.ForcedWait(Identity));
        public BattleRequest EndTurn() => new(Rules.BattleCommand.EndTurn(Identity));
    }

    public sealed class BattleRequest
    {
        internal Rules.BattleCommand Command { get; }
        public BattleKey Key { get; }
        public BattleAction Action => (BattleAction)Command.Kind;
        public IReadOnlyList<int> InstanceIds => Command.InstanceIds;
        public string FixedCardId => Command.FixedCardId;
        public string TargetId => Command.TargetId;
        public CellPosition? Destination => Command.Destination is Rules.Cell cell ? CellPosition.From(cell) : null;
        public Facing? Direction => (Facing?)Command.Direction;

        internal BattleRequest(Rules.BattleCommand command)
        {
            Command = command;
            var key = command.Identity;
            Key = new(key.BattleId, key.ActorId, key.Revision);
        }
    }
}

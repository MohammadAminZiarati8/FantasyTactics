using System;
using System.Collections.Generic;

namespace Game.Rules
{
    // Selection is transient. AI and other readers can query State.Preview without replacing it.
    public sealed class Battle
    {
        private BattlePreview selection;
        public BattleState State { get; private set; }

        public Battle(BattleState state) => State = state ?? throw new ArgumentNullException(nameof(state));

        public BattlePreview Select(BattleCommand command) => selection = State.Preview(command);
        public void Cancel() => selection = null;

        public BattleResult Confirm(BattlePreview preview)
        {
            if (preview == null || preview != selection)
                return new BattleResult(State, State.Reject(preview?.Command, CommandRejection.InactivePreview));
            return Commit(preview);
        }

        public BattleResult Execute(BattleCommand command)
        {
            var plan = State.Preview(command);
            if (plan.IsValid && command.Kind == CommandKind.Wait && State.Rules.ConfirmWait)
                return new BattleResult(State, State.Reject(command, CommandRejection.ConfirmationRequired));
            return Commit(plan);
        }

        private BattleResult Commit(BattlePreview plan)
        {
            if (plan.IsValid)
            {
                var transfers = new List<CardTransfer>();
                State = new BattleState(State, plan, transfers);
                Cancel();
                return new BattleResult(State, plan, transfers.AsReadOnly());
            }
            return new BattleResult(State, plan);
        }
    }
}

using Game.Rules;

namespace Game.App
{
    // Rebuild every reported fact from the registered start. The adapter compares the
    // complete projection (including transfers, RNG streams and final state) to the wire input.
    internal static class BattleReplay
    {
        internal static BattleResultSubmission Run(ConfirmedBattle registration, BattleReport[] reports)
        {
            var trial = new Battle(registration.Initialize());
            var history = new BattleReport[reports.Length];
            var step = trial.State.Opening.Found ? TutorialStep.Move : TutorialStep.Free;
            for (int i = 0; i < reports.Length; i++)
            {
                var before = trial.State;
                var r = reports[i];
                if (r?.Instances == null || r.Revision != i + 1 || r.ActorId != before.Active?.Id ||
                    before.Outcome != Rules.BattleOutcome.Ongoing) return null;
                var key = before.Current;
                var command = r.Action switch
                {
                    BattleAction.Move when r.Instances.Length == 1 && r.Destination.HasValue =>
                        BattleCommand.Move(key, r.Instances[0], r.Destination.Value),
                    BattleAction.BasicMove when r.Destination.HasValue && r.FixedCardId != null =>
                        BattleCommand.BasicMove(key, r.FixedCardId, r.Destination.Value),
                    BattleAction.PlayCard when r.Instances.Length == 1 && r.TargetId != null =>
                        BattleCommand.PlayCard(key, r.Instances[0], r.TargetId),
                    BattleAction.EnemyCard when r.FixedCardId != null && r.TargetId != null =>
                        BattleCommand.EnemyCard(key, r.FixedCardId, r.TargetId),
                    BattleAction.ConfirmFacing => BattleCommand.ConfirmFacing(key, r.Direction),
                    BattleAction.Exchange => BattleCommand.Exchange(key, r.Instances),
                    BattleAction.Wait => BattleCommand.Wait(key),
                    BattleAction.EndTurn => BattleCommand.EndTurn(key),
                    BattleAction.ForcedWait => BattleCommand.ForcedWait(key),
                    _ => null
                };
                if (command == null) return null;
                var result = trial.Confirm(trial.Select(command));
                if (!result.Applied) return null;
                history[i] = BattleReport.Capture(before.Now, result);
                step = StoredBattle.StepAfter(step, before.Opening, history[i]);
            }
            return new BattleResultSubmission(new StoredBattle(registration, trial.State, history, step: step));
        }
    }
}

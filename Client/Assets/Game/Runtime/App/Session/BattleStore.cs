namespace Game.App
{
    public enum StoreStatus { Success, Missing, Conflict, WriteFailed }

    // Opaque immutable value. An adapter may keep it, but cannot advance a battle through the public API.
    public sealed class StoredBattle
    {
        public string BattleId => State.Id;
        public long Revision => State.Revision;
        internal Rules.BattleState State { get; }
        internal ConfirmedBattle Start { get; }
        internal BattleSnapshot Snapshot { get; }
        private readonly ReportNode lastReport;
        internal PendingBattleResult PendingResult { get; }
        internal BattleProgress Progress { get; }
        public TutorialStep Step { get; }
        private readonly object predecessor;
        private readonly object token = new();

        internal StoredBattle(ConfirmedBattle start, Rules.BattleState state, BattleReport[] reports = null,
            BattleProgress progress = null, TutorialStep? step = null, PendingBattleResult pending = null)
        {
            Start = start;
            State = state;
            if (reports != null)
                foreach (var report in reports) lastReport = new ReportNode(report, lastReport);
            PendingResult = pending;
            Progress = progress ?? new BattleProgress();
            Step = step ?? (state.Opening.Found ? TutorialStep.Move : TutorialStep.Free);
            Snapshot = new BattleSnapshot(start, state, null);
        }

        internal StoredBattle(StoredBattle previous, Rules.BattleResult result)
        {
            Start = previous.Start;
            State = result.State;
            predecessor = previous.token;
            Progress = previous.Progress;
            PendingResult = previous.PendingResult;
            var report = BattleReport.Capture(previous.State.Now, result);
            lastReport = new ReportNode(report, previous.lastReport);
            Step = StepAfter(previous.Step, State.Opening, report);
            Snapshot = new BattleSnapshot(Start, State, previous.Snapshot.Opening);
        }

        // Constant-time append on commit. Only saving needs a flat chronological list.
        private sealed class ReportNode
        {
            public readonly BattleReport Report;
            public readonly ReportNode Previous;

            public ReportNode(BattleReport report, ReportNode previous)
            {
                Report = report;
                Previous = previous;
            }
        }

        internal BattleReport[] Reports()
        {
            var reports = new BattleReport[Revision];
            for (var node = lastReport; node != null; node = node.Previous)
                reports[node.Report.Revision - 1] = node.Report;
            return reports;
        }

        internal static TutorialStep StepAfter(TutorialStep step, Rules.TutorialOpening opening, BattleReport command)
        {
            if (step is TutorialStep.Free or TutorialStep.Finished) return step;
            if (command.ActorId != opening.Identity.ActorId || command.CompletesTurn) return TutorialStep.Finished;
            return command.Action switch
            {
                BattleAction.Exchange when System.Array.IndexOf(command.Instances, opening.AttackCard.InstanceId) < 0 &&
                    (step != TutorialStep.Move || System.Array.IndexOf(command.Instances, opening.MovementCard.InstanceId) < 0)
                    => step,
                BattleAction.Move when step == TutorialStep.Move && command.Instances[0] == opening.MovementCard.InstanceId &&
                    command.Destination.Equals(opening.Candidate.Destination) => TutorialStep.Facing,
                BattleAction.ConfirmFacing when step == TutorialStep.Facing => TutorialStep.Attack,
                _ => TutorialStep.Finished
            };
        }

        // Bind to this exact branch without retaining a chain of old states.
        public bool Succeeds(StoredBattle previous) => previous != null && predecessor == previous.token &&
            BattleId == previous.BattleId && previous.Revision < long.MaxValue && Revision == previous.Revision + 1;
    }

    public interface IBattleStore
    {
        StoreStatus Create(StoredBattle initial);
        StoreStatus Read(string battleId, out StoredBattle latest);
        StoreStatus Commit(string battleId, long expectedRevision, StoredBattle successor);
    }
}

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
        public BattleSnapshot Snapshot { get; }
        private readonly ReportNode lastReport;
        public PendingBattleResult PendingResult { get; }
        // P29 permitted an independent envelope for a different battle in the same file.
        internal PendingBattleResult PreviousResult { get; }
        internal PendingBattleResult IndependentResult => Status == SettlementStatus.Active ? PendingResult : PreviousResult;
        public BattleReceipt PreviousReceipt { get; }
        public BattleReceipt Receipt { get; }
        public SettlementStatus Status => Receipt != null
            ? Receipt.Decision == BattleConclusion.Rejected ? SettlementStatus.Rejected : SettlementStatus.Settled
            : PendingResult?.BattleId == BattleId ? SettlementStatus.PendingResult : SettlementStatus.Active;
        internal BattleProgress Progress { get; }
        public TutorialStep Step { get; }
        private readonly object predecessor;
        private readonly object token = new();

        internal StoredBattle(ConfirmedBattle start, Rules.BattleState state, BattleReport[] reports = null,
            BattleProgress progress = null, TutorialStep? step = null, PendingBattleResult pending = null,
            BattleReceipt receipt = null, PendingBattleResult previousResult = null, BattleReceipt previousReceipt = null)
        {
            Start = start;
            State = state;
            if (reports != null)
                foreach (var report in reports) lastReport = new ReportNode(report, lastReport);
            PendingResult = pending;
            PreviousResult = previousResult;
            PreviousReceipt = previousReceipt;
            Receipt = receipt;
            Progress = progress ?? new BattleProgress();
            Step = step ?? (state.Opening.Found ? TutorialStep.Move : TutorialStep.Free);
            Snapshot = new BattleSnapshot(start, state, null);
        }

        internal StoredBattle(StoredBattle previous, Rules.BattleResult result, IBattleResultEncoder encoder)
        {
            Start = previous.Start;
            State = result.State;
            predecessor = previous.token;
            Progress = previous.Progress;
            PendingResult = previous.PendingResult;
            PreviousReceipt = previous.PreviousReceipt;
            var report = BattleReport.Capture(previous.State.Now, result);
            lastReport = new ReportNode(report, previous.lastReport);
            Step = StepAfter(previous.Step, State.Opening, report);
            Snapshot = new BattleSnapshot(Start, State, previous.Snapshot.Opening);
            if (State.Outcome != Rules.BattleOutcome.Ongoing)
            {
                PreviousResult = previous.PendingResult;
                PendingResult = new BattleResultSubmission(this).Prepare(encoder);
            }
        }

        // Abandonment and receipt writes change the application lifecycle only. They never
        // synthesize a Rules revision or an extra entry in the command report.
        private StoredBattle(StoredBattle previous)
        {
            Start = previous.Start;
            State = previous.State;
            predecessor = previous.token;
            lastReport = previous.lastReport;
            Progress = previous.Progress;
            Step = previous.Step;
            Snapshot = previous.Snapshot;
            PreviousReceipt = previous.PreviousReceipt;
        }

        internal StoredBattle(StoredBattle previous, IBattleResultEncoder encoder) : this(previous)
        {
            PreviousResult = previous.PendingResult;
            PendingResult = new BattleResultSubmission(this).Prepare(encoder);
        }

        internal StoredBattle(StoredBattle previous, BattleReceipt receipt) : this(previous)
        {
            if (previous.IndependentResult?.Accepts(receipt) == true)
            {
                PreviousReceipt = receipt;
                Receipt = previous.Receipt;
                PendingResult = previous.Status == SettlementStatus.Active ? null : previous.PendingResult;
                return;
            }
            if (previous.Status != SettlementStatus.PendingResult || !previous.PendingResult.Accepts(receipt))
                throw new System.ArgumentException("Receipt does not settle this battle.");
            Receipt = receipt;
            PreviousResult = previous.PreviousResult;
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
        public bool Succeeds(StoredBattle previous)
        {
            if (previous == null || predecessor != previous.token || BattleId != previous.BattleId) return false;
            if (State == previous.State)
                return (previous.Status == SettlementStatus.Active && Status == SettlementStatus.PendingResult) ||
                    (previous.Status == SettlementStatus.PendingResult && Receipt != null) ||
                    previous.IndependentResult?.Accepts(PreviousReceipt) == true;
            return previous.Status == SettlementStatus.Active && previous.Revision < long.MaxValue &&
                Revision == previous.Revision + 1;
        }
    }

    public interface IBattleStore
    {
        IBattleResultEncoder ResultEncoder { get; }
        PendingBattleResult PendingFor(string accountId);
        // Compare the entire pending envelope and replace it with its receipt in one write.
        StoreStatus CommitReceipt(PendingBattleResult expected, BattleReceipt receipt);
        StoreStatus Create(StoredBattle initial);
        StoreStatus Read(string battleId, out StoredBattle latest);
        StoreStatus Commit(string battleId, long expectedRevision, StoredBattle successor);
    }
}

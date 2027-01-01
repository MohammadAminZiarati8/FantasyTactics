using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public sealed class Submission
    {
        public bool Applied => Changes != null;
        public CommittedChanges Changes { get; }
        public Rejection Rejection { get; }
        public TargetRejection TargetRejection { get; }
        public StoreStatus? Storage { get; }

        internal Submission(Rejection rejection, TargetRejection target = TargetRejection.None)
        {
            Rejection = rejection;
            TargetRejection = target;
        }

        internal Submission(StoreStatus status, CommittedChanges changes = null)
        {
            Storage = status;
            Changes = changes;
        }
    }

    public sealed class BattleSession
    {
        private readonly IBattleStore store;
        private readonly object writer = new();
        private volatile StoredBattle committed;
        private ActionPreview selection;
        private StoreStatus? unavailable;

        public BattleSnapshot Current => committed.Snapshot;
        public ConfirmedBattle Confirmation => committed.Start;
        public TutorialStep Step => committed.Step;
        public ActionPreview Selection { get { lock (writer) return selection; } }

        private BattleSession(IBattleStore store, StoredBattle value)
        {
            this.store = store;
            committed = value;
        }

        // Confirmation and local creation can fail independently. Only a stored revision is playable.
        public static (StartStatus Status, ConfirmedBattle Confirmation, StoreStatus? Storage, BattleSession Session)
            Start(IBattleStore store, IGameBackend backend, BattleStartRequest request)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (backend == null) throw new ArgumentNullException(nameof(backend));
            var (status, receipt) = backend.ConfirmStart(request);
            if (status != StartStatus.Confirmed) return (status, null, null, null);
            if (receipt == null || !receipt.Request.Matches(request))
                return (StartStatus.Unconfirmed, null, null, null);

            var opened = Create(store, receipt);
            if (opened.Status == StoreStatus.Conflict)
            {
                // A concurrent retry may have stored revision zero or already played further.
                var existing = Resume(store, receipt.BattleId);
                if (receipt.SameRegistration(existing.Session?.Confirmation)) opened = existing;
            }
            return (status, receipt, opened.Status, opened.Session);
        }

        public static (StoreStatus Status, BattleSession Session) Create(IBattleStore store, ConfirmedBattle start)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (start == null) throw new ArgumentNullException(nameof(start));
            var status = store.Read(start.BattleId, out _);
            if (status != StoreStatus.Missing)
                return (status == StoreStatus.Success ? StoreStatus.Conflict : status, null);

            var initial = new StoredBattle(start, start.Initialize());
            status = store.Create(initial);
            return (status, status == StoreStatus.Success ? new BattleSession(store, initial) : null);
        }

        public static (StoreStatus Status, BattleSession Session) Resume(IBattleStore store, string battleId)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            var status = store.Read(battleId, out var value);
            if (status != StoreStatus.Success) return (status, null);
            if (value?.BattleId != battleId) return (StoreStatus.Conflict, null);
            return (StoreStatus.Success, new BattleSession(store, value));
        }

        public ActionPreview Preview(BattleRequest request)
        {
            var state = committed.State;
            return new ActionPreview(state, state.Preview(request?.Command));
        }

        public IReadOnlyList<ActionPreview> LegalEnemyActions()
        {
            var state = committed.State;
            return Array.AsReadOnly(state.LegalEnemyActions().Select(p => new ActionPreview(state, p)).ToArray());
        }

        public ActionPreview Select(BattleRequest request)
        {
            lock (writer)
            {
                var preview = Preview(request);
                selection = preview.IsValid && !unavailable.HasValue ? preview : null;
                return preview;
            }
        }

        public void Cancel()
        {
            lock (writer) selection = null;
        }

        public Submission Confirm(ActionPreview preview)
        {
            lock (writer)
            {
                if (preview == null || selection != preview) return new Submission(Rejection.InactivePreview);
                return Submit(preview.Request, confirmed: true);
            }
        }

        public Submission Execute(BattleRequest request)
        {
            lock (writer) return Submit(request, confirmed: false);
        }

        private Submission Submit(BattleRequest request, bool confirmed)
        {
            if (unavailable.HasValue) return new Submission(unavailable.Value);
            var before = committed;
            var trial = new Rules.Battle(before.State);
            var command = request?.Command;
            // Revalidate even the selected action. Rules.Execute enforces the configured Wait policy.
            if (!confirmed && (request?.Action == BattleAction.Move || request?.Action == BattleAction.PlayCard))
            {
                var check = before.State.Preview(command);
                return check.IsValid ? new Submission(Rejection.ConfirmationRequired) :
                    new Submission((Rejection)check.Rejection, (TargetRejection)check.TargetRejection);
            }

            var result = confirmed ? trial.Confirm(trial.Select(command)) : trial.Execute(command);
            if (!result.Applied)
                return new Submission((Rejection)result.Rejection, (TargetRejection)result.Preview.TargetRejection);

            var next = new StoredBattle(before, result);
            var changes = new CommittedChanges(before, next, result);
            var status = store.Commit(before.BattleId, before.Revision, next);
            if (status == StoreStatus.WriteFailed) return new Submission(status); // Same selection can retry.
            selection = null;
            if (status != StoreStatus.Success)
            {
                unavailable = status; // A lost revision requires an explicit resume.
                return new Submission(status);
            }
            committed = next;
            return new Submission(status, changes);
        }
    }
}

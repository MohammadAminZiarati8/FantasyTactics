using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    // Id belongs to the deployed instance, even when several enemies share a unit definition.
    public readonly struct TurnParticipant
    {
        public string Id { get; }
        public int Speed { get; }

        public TurnParticipant(string id, int speed = BattleTime.BaseSpeed)
        {
            Id = BattleCatalog.Identifier(id);
            if (speed <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
            Speed = speed;
        }
    }

    public readonly struct TurnEntry
    {
        public string CombatantId { get; }
        public BattleTime ReadyAt { get; }
        public long RegistrationOrder { get; }
        public BattleTime Remaining { get; }
        public bool IsActive { get; }
        public bool IsPreview { get; }

        internal TurnEntry(string id, (BattleTime ReadyAt, long RegistrationOrder) key, BattleTime now,
            bool active, bool preview)
        {
            CombatantId = id;
            ReadyAt = key.ReadyAt;
            RegistrationOrder = key.RegistrationOrder;
            Remaining = now.RemainingUntil(ReadyAt);
            IsActive = active;
            IsPreview = preview;
        }
    }

    public sealed class TurnQueue
    {
        // The active turn stays first until it ends or is removed. Tuple comparison gives FIFO ties.
        private readonly SortedList<(BattleTime ReadyAt, long RegistrationOrder), TurnParticipant> turns = new();
        private readonly BattleTime waitingCost;
        private readonly BattleTime exchangeCost;
        private readonly int actionLimit;
        private long lastRegistration;
        private bool HasActed => ActionsRemaining < actionLimit;

        public BattleTime Now { get; private set; }
        public string ActiveId { get; private set; }
        public BattleTime TurnCost { get; private set; }
        public int ActionsRemaining { get; private set; }
        public bool ExchangeUsed { get; private set; }
        public IReadOnlyList<TurnEntry> Order => Snapshot(turns);

        public TurnQueue(BattleSetup setup, IReadOnlyList<TurnParticipant> heroes,
            IReadOnlyList<TurnParticipant> enemies, int waitingCost = 3, int exchangeCost = 3, int actionLimit = 2)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (heroes == null) throw new ArgumentNullException(nameof(heroes));
            if (enemies == null) throw new ArgumentNullException(nameof(enemies));
            if (waitingCost <= 0) throw new ArgumentOutOfRangeException(nameof(waitingCost));
            if (exchangeCost < 0) throw new ArgumentOutOfRangeException(nameof(exchangeCost));
            if (actionLimit <= 0) throw new ArgumentOutOfRangeException(nameof(actionLimit));
            this.waitingCost = new BattleTime(waitingCost);
            this.exchangeCost = new BattleTime(exchangeCost);
            this.actionLimit = actionLimit;

            var deployed = setup.Combatants.ToDictionary(c => c.Id, c => c.Team, StringComparer.Ordinal);
            var registered = new HashSet<string>(StringComparer.Ordinal);
            void Register(TurnParticipant unit, Team team)
            {
                if (unit.Id == null || !deployed.TryGetValue(unit.Id, out var actual) || actual != team)
                    throw new ArgumentException($"Unknown {team} combatant '{unit.Id}'.");
                if (!registered.Add(unit.Id))
                    throw new ArgumentException($"Duplicate combatant '{unit.Id}'.");
                turns.Add((BattleTime.Zero, checked(++lastRegistration)), unit);
            }

            for (int i = 0; i < heroes.Count || i < enemies.Count; i++)
            {
                if (i < heroes.Count) Register(heroes[i], Team.Player);
                if (i < enemies.Count) Register(enemies[i], Team.Enemy);
            }
            foreach (var unit in setup.Combatants)
                if (!registered.Contains(unit.Id))
                    throw new ArgumentException($"Missing combatant '{unit.Id}'.");
        }

        public bool TryStartNext()
        {
            if (ActiveId != null || turns.Count == 0) return false;
            Now = turns.Keys[0].ReadyAt;
            ActiveId = turns.Values[0].Id;
            ActionsRemaining = actionLimit;
            return true;
        }

        public bool Remove(string combatantId)
        {
            for (int i = 0; i < turns.Count; i++)
            {
                if (turns.Values[i].Id != combatantId) continue;
                turns.RemoveAt(i);
                if (i == 0) ClearActiveTurn();
                return true;
            }
            return false;
        }

        private void ClearActiveTurn()
        {
            ActiveId = null;
            ActionsRemaining = 0;
            TurnCost = BattleTime.Zero;
            ExchangeUsed = false;
        }

        private void RequireActive()
        {
            if (ActiveId == null) throw new InvalidOperationException("No active turn.");
        }

        private BattleTime AfterAction(CardLevel card)
        {
            RequireActive();
            return TurnCost + BattleTime.EffectiveCost(card.TimeCost, turns.Values[0].Speed);
        }

        private BattleTime AfterExchange()
        {
            RequireActive();
            if (ExchangeUsed) throw new InvalidOperationException("Already exchanged this turn.");
            return TurnCost + exchangeCost;
        }

        public void RecordAction(CardLevel card)
        {
            var cost = AfterAction(card);
            if (ActionsRemaining == 1)
            {
                Finish(cost, acted: true);
                return;
            }
            TurnCost = cost;
            ActionsRemaining--;
        }

        public void RecordExchange()
        {
            TurnCost = AfterExchange();
            ExchangeUsed = true;
        }

        public void EndTurn() => Finish(TurnCost, HasActed);

        public IReadOnlyList<TurnEntry> PreviewAction(CardLevel card) => Preview(AfterAction(card), acted: true);
        public IReadOnlyList<TurnEntry> PreviewExchange() => Preview(AfterExchange(), HasActed);
        public IReadOnlyList<TurnEntry> PreviewEnd() => Preview(TurnCost, HasActed);

        // Only a real finish commits the new registration. A preview keeps the current turn visible.
        private long Schedule(SortedList<(BattleTime ReadyAt, long RegistrationOrder), TurnParticipant> order,
            BattleTime cost, bool acted)
        {
            RequireActive();
            if (!acted) cost += waitingCost;
            long registration = checked(lastRegistration + 1);
            order.Add((Now + cost, registration), turns.Values[0]);
            return registration;
        }

        private void Finish(BattleTime cost, bool acted)
        {
            lastRegistration = Schedule(turns, cost, acted);
            turns.RemoveAt(0);
            ClearActiveTurn();
        }

        private IReadOnlyList<TurnEntry> Preview(BattleTime cost, bool acted)
        {
            var copy = new SortedList<(BattleTime, long), TurnParticipant>(turns);
            Schedule(copy, cost, acted);
            return Snapshot(copy);
        }

        private IReadOnlyList<TurnEntry> Snapshot(
            SortedList<(BattleTime ReadyAt, long RegistrationOrder), TurnParticipant> order)
        {
            var entries = new TurnEntry[order.Count];
            for (int i = 0; i < order.Count; i++)
            {
                var key = order.Keys[i];
                entries[i] = new TurnEntry(order.Values[i].Id, key, Now,
                    active: i == 0 && ActiveId != null, preview: key.RegistrationOrder > lastRegistration);
            }
            return Array.AsReadOnly(entries);
        }
    }
}

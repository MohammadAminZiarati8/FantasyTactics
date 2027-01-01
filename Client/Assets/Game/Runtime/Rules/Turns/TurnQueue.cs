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
        private long lastRegistration;
        public TurnRules Rules { get; }
        public bool HasActed => ActiveId != null && ActionsRemaining < Rules.ActionLimit;
        internal bool CanRegister => lastRegistration < long.MaxValue;
        internal long LastRegistration => lastRegistration;

        public BattleTime Now { get; private set; }
        public string ActiveId { get; private set; }
        public BattleTime TurnCost { get; private set; }
        public int ActionsRemaining { get; private set; }
        public int ExchangesUsed { get; private set; }
        public bool ExchangeUsed => ExchangesUsed > 0;
        public bool ExchangeLimitReached => ExchangesUsed >= Rules.MaxExchanges;
        public IReadOnlyList<TurnEntry> Order => Snapshot(turns);

        public TurnQueue(BattleSetup setup, IReadOnlyList<TurnParticipant> heroes,
            IReadOnlyList<TurnParticipant> enemies, int waitingCost = 3, int exchangeCost = 3, int actionLimit = 2)
            : this(setup, heroes, enemies, new TurnRules(actionLimit, waitingCost, exchangeCost: exchangeCost)) { }

        public TurnQueue(BattleSetup setup, IReadOnlyList<TurnParticipant> heroes,
            IReadOnlyList<TurnParticipant> enemies, TurnRules rules)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (heroes == null) throw new ArgumentNullException(nameof(heroes));
            if (enemies == null) throw new ArgumentNullException(nameof(enemies));
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));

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

        // The last registration can belong to a unit that has since been defeated.
        internal TurnQueue(TurnRules rules, BattleTime now, BattleTime cost, int actions, int exchanges,
            long last, IEnumerable<(TurnParticipant Unit, BattleTime ReadyAt, long Registration)> entries)
        {
            Rules = rules;
            Now = now;
            TurnCost = cost;
            ActionsRemaining = actions;
            ExchangesUsed = exchanges;
            lastRegistration = last;
            var registrations = new HashSet<long>();
            foreach (var entry in entries)
            {
                if (entry.Registration < 1 || entry.Registration > last || !registrations.Add(entry.Registration))
                    throw new ArgumentException("Invalid turn registration.");
                turns.Add((entry.ReadyAt, entry.Registration), entry.Unit);
                if (turns.Values[turns.Count - 1].Id != entry.Unit.Id)
                    throw new ArgumentException("Unordered turns.");
            }
            if (turns.Count > 0) ActiveId = turns.Values[0].Id;
        }

        internal TurnQueue(TurnQueue source)
        {
            Rules = source.Rules;
            turns = new(source.turns);
            lastRegistration = source.lastRegistration;
            Now = source.Now;
            ActiveId = source.ActiveId;
            ActionsRemaining = source.ActionsRemaining;
            ExchangesUsed = source.ExchangesUsed;
            TurnCost = source.TurnCost;
        }

        public bool TryStartNext()
        {
            if (ActiveId != null || turns.Count == 0) return false;
            Now = turns.Keys[0].ReadyAt;
            ActiveId = turns.Values[0].Id;
            ActionsRemaining = Rules.ActionLimit;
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
            ExchangesUsed = 0;
        }

        // A terminal action still costs time, but no turn will follow it.
        internal void FinishBattle()
        {
            turns.Clear();
            ActiveId = null;
            ActionsRemaining = 0;
        }

        private void RequireActive()
        {
            if (ActiveId == null) throw new InvalidOperationException("No active turn.");
        }

        internal BattleTime ActionCost(int timeCost)
        {
            RequireActive();
            if (ActionsRemaining == 0) throw new InvalidOperationException("No remaining actions.");
            return BattleTime.EffectiveCost(timeCost, turns.Values[0].Speed);
        }

        private BattleTime AfterExchange()
        {
            RequireActive();
            if (ExchangeLimitReached) throw new InvalidOperationException("Exchange limit reached.");
            if (ActionsRemaining == 0 || ActionsRemaining < Rules.ExchangeActions)
                throw new InvalidOperationException("Insufficient actions.");
            return TurnCost + Rules.ExchangeCost;
        }

        public void RecordAction(CardLevel card) => RecordActionCost(ActionCost(card.TimeCost), deferEnd: false);

        // Movement has already been paid for when facing is requested, even on the last action.
        internal void RecordActionCost(BattleTime cost, bool deferEnd)
        {
            if (ActionsRemaining == 1 && !deferEnd)
            {
                Finish(TurnCost + cost, acted: true);
                return;
            }
            TurnCost += cost;
            ActionsRemaining--;
        }

        public void RecordExchange()
        {
            var cost = AfterExchange();
            if (ActionsRemaining == Rules.ExchangeActions)
            {
                Finish(cost, acted: true);
                return;
            }
            TurnCost = cost;
            ActionsRemaining -= Rules.ExchangeActions;
            ExchangesUsed++;
        }

        public void EndTurn() => Finish(TurnCost, HasActed);

        public IReadOnlyList<TurnEntry> PreviewAction(CardLevel card) => PreviewActionCost(ActionCost(card.TimeCost));
        internal IReadOnlyList<TurnEntry> PreviewActionCost(BattleTime cost) => Preview(TurnCost + cost, acted: true);
        public IReadOnlyList<TurnEntry> PreviewExchange() => Preview(AfterExchange(), HasActed || Rules.ExchangeActions > 0);
        public IReadOnlyList<TurnEntry> PreviewEnd() => Preview(TurnCost, HasActed);

        private BattleTime ForcedEndCost(IEnumerable<BattleTime> cooldownEnds) =>
            HasActed ? TurnCost : TurnCost + Rules.ForcedWaitCost(Now, cooldownEnds);

        public IReadOnlyList<TurnEntry> PreviewForcedEnd(IEnumerable<BattleTime> cooldownEnds) =>
            Preview(ForcedEndCost(cooldownEnds), acted: true);

        public void EndForcedTurn(IEnumerable<BattleTime> cooldownEnds) =>
            Finish(ForcedEndCost(cooldownEnds), acted: true);

        // Only a real finish commits the new registration. A preview keeps the current turn visible.
        private long Schedule(SortedList<(BattleTime ReadyAt, long RegistrationOrder), TurnParticipant> order,
            BattleTime cost, bool acted)
        {
            RequireActive();
            if (!acted) cost += Rules.WaitingCost;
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

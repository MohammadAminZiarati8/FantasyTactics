using System;
using System.Collections.Generic;
using System.Linq;
using Game.Rules;
using static Game.App.BattleSave;

namespace Game.App
{
    // Cross-check facts already present in the reports. Never issue commands or simulate a deal.
    internal static class ReportValidation
    {
        internal static void Check(ConfirmedBattle start, BattleState state, BattleReport[] reports,
            IReadOnlyDictionary<int, BattleCard> instances, TutorialStep step)
        {
            var field = start.Deployment.Setup;
            var heroes = start.TeamOrder.Select(h => h.Id).ToArray();
            var enemies = field.Participants.Where(c => c.Team == Rules.Team.Enemy).Select(c => c.Id).ToArray();
            var registration = new Dictionary<string, (long Number, BattleTime Ready)>();
            long last = 0;
            for (int i = 0; i < Math.Max(heroes.Length, enemies.Length); i++)
            {
                if (i < heroes.Length) registration.Add(heroes[i], (++last, default));
                if (i < enemies.Length) registration.Add(enemies[i], (++last, default));
            }
            var opening = state.Opening;
            if (opening.Found)
            {
                foreach (var turn in opening.Movement.Order.Concat(opening.Attack.Order).Where(t => !t.IsPreview))
                    Require(registration[turn.CombatantId].Number == turn.RegistrationOrder,
                        "Historical priority does not match the confirmed team order.");
            }
            var expectedStep = opening.Found ? TutorialStep.Move : TutorialStep.Free;
            var rules = state.Rules;
            int actions = rules.ActionLimit, exchanges = 0;
            var cost = BattleTime.Zero;
            var now = BattleTime.Zero;
            bool pending = false;
            string active = heroes[0];
            long plays = 0;
            var readyAt = new Dictionary<(string, string), BattleTime>();
            var targets = new Dictionary<string, BattleReport>();
            var latest = new Dictionary<string, BattleReport>();
            var positions = field.Participants.ToDictionary(a => a.Id, a => a.Position);
            var origins = new Dictionary<string, Cell>();
            var decks = start.TeamOrder.ToDictionary(h => h.Id, h => h.Deck);
            var defeated = new HashSet<string>();
            for (int i = 0; i < reports.Length; i++)
            {
                var r = reports[i];
                var actor = field.Find(r.ActorId);
                Require(actor != null && r.Instances != null && r.Transfers != null &&
                    !defeated.Contains(r.ActorId) && r.Revision == i + 1 &&
                    (active == null || active == r.ActorId) &&
                    r.Time.Equals(registration[r.ActorId].Ready) && r.Time.CompareTo(now) >= 0 &&
                    pending == (r.Action == BattleAction.ConfirmFacing), "Invalid command report order.");
                active = r.ActorId;
                now = r.Time;
                latest[active] = r;
                var definition = start.Catalog.Units[actor.DefinitionId];
                bool player = actor.Team == Rules.Team.Player;
                bool move = r.Action is BattleAction.Move or BattleAction.BasicMove;
                bool ability = r.Action is BattleAction.PlayCard or BattleAction.EnemyCard;
                bool exchange = r.Action == BattleAction.Exchange;
                bool fixedCard = r.Action is BattleAction.BasicMove or BattleAction.EnemyCard;
                bool heroCard = r.Action is BattleAction.Move or BattleAction.PlayCard;
                Require((!fixedCard || !player) && (!(heroCard || exchange) || player) &&
                    r.Destination.HasValue == move && (r.TargetId != null) == ability &&
                    r.HpAfter.HasValue == ability && r.ShieldAfter.HasValue == ability &&
                    (r.FixedCardId != null) == fixedCard && (!r.Direction.HasValue || pending) &&
                    (exchange ? r.Instances.Length > 0 && r.Instances.Length <= rules.MaxCardsPerExchange :
                        r.Instances.Length == (heroCard ? 1 : 0)) &&
                    r.Instances.Distinct().Count() == r.Instances.Length, "Inconsistent command data.");
                if (player) CheckTransfers(r, decks[active], instances, start.Settings.HandSize);
                else Require(r.Transfers.Length == 0, "Fixed enemy cards cannot change zones.");
                if (move)
                {
                    Require(field.Field.Walkable(r.Destination.Value) &&
                        !positions[active].Equals(r.Destination.Value), "Invalid reported destination.");
                    if (!player) origins[active] = positions[active];
                    positions[active] = r.Destination.Value;
                }
                if (ability)
                {
                    var target = field.Find(r.TargetId);
                    Require(target != null && !defeated.Contains(r.TargetId) &&
                        r.HpAfter >= 0 && r.HpAfter <= target.Vitals.MaxHp &&
                        r.ShieldAfter >= 0 && r.ShieldAfter <= target.Vitals.ShieldLimit, "Invalid effect report.");
                    targets[r.TargetId] = r;
                    if (r.HpAfter == 0) defeated.Add(r.TargetId);
                }
                if (heroCard || fixedCard)
                {
                    CardLevel level;
                    if (fixedCard)
                    {
                        Require(definition.FixedCards.Contains(r.FixedCardId) && move == (r.FixedCardId == definition.BasicMoveId),
                            "Unknown fixed card.");
                        var card = start.Catalog.Cards[r.FixedCardId];
                        level = card.AtLevel(1);
                        readyAt.TryGetValue((active, card.Id), out var ready);
                        Require(ready.CompareTo(now) <= 0, "Card use before readiness.");
                        readyAt[(active, card.Id)] = now + new BattleTime(card.Cooldown);
                    }
                    else
                    {
                        var instance = instances[r.Instances[0]];
                        level = instance.Definition.AtLevel(instance.Copy.Level);
                        plays++;
                    }
                    Require(r.Cost.Equals(BattleTime.EffectiveCost(level.TimeCost, definition.Speed)), "Wrong action cost.");
                    actions--;
                }
                else if (exchange)
                {
                    exchanges++;
                    Require(r.Cost.Equals(rules.ExchangeCost) && exchanges <= rules.MaxExchanges, "Invalid exchange.");
                    actions -= rules.ExchangeActions;
                }
                else if (r.Action == BattleAction.Wait)
                    Require(player && actions == rules.ActionLimit && r.Cost.Equals(rules.WaitingCost), "Invalid wait.");
                else if (r.Action == BattleAction.ForcedWait)
                    Require(!player && actions == rules.ActionLimit && r.Cost.CompareTo(default) > 0 &&
                        r.Cost.CompareTo(rules.EnemyWaitingCap) <= 0, "Invalid forced wait.");
                else Require(r.Cost.Equals(default) && actions < rules.ActionLimit, "Invalid end or facing cost.");

                bool terminal = i == reports.Length - 1 && state.Outcome != Rules.BattleOutcome.Ongoing;
                pending = move;
                cost += r.Cost;
                Require(actions >= 0 && (!terminal || ability) && r.CompletesTurn == (!move &&
                    (terminal || actions == 0 || r.Action is BattleAction.EndTurn or BattleAction.Wait or BattleAction.ForcedWait)),
                    "Incorrect turn boundary.");
                if (terminal) actions = 0;
                else if (r.CompletesTurn)
                {
                    registration[active] = (++last, now + cost);
                    active = null;
                    actions = rules.ActionLimit;
                    exchanges = 0;
                    cost = default;
                }
                expectedStep = StoredBattle.StepAfter(expectedStep, opening, r);
            }

            Require(step == expectedStep && state.NextRegistration == (ulong)last + 1 &&
                state.Order.All(t => registration[t.CombatantId].Equals((t.RegistrationOrder, t.ReadyAt))) &&
                state.Now.CompareTo(now) >= 0 && (active == null || state.Now.Equals(now)) &&
                (active == null || state.Active == null || state.Active.Id == active) &&
                state.TurnCost.Equals(cost) && state.ExchangesUsed == exchanges && state.ActionsRemaining == actions &&
                pending == state.PendingFacing.HasValue && state.Performance.PlayerCardPlays == plays,
                "Turn, tutorial or performance counters disagree with the committed reports.");

            foreach (var actor in state.Setup.Participants)
            {
                var id = actor.Id;
                var initial = field.Find(id);
                targets.TryGetValue(id, out var hit);
                latest.TryGetValue(id, out var action);
                Require(actor.Position.Equals(positions[id]) && actor.Facing == (action?.FacingAfter ?? initial.Facing) &&
                    actor.Vitals.Hp == (hit?.HpAfter ?? initial.Vitals.Hp) &&
                    actor.Vitals.Shield == (hit?.ShieldAfter ?? initial.Vitals.Shield), "Participant disagrees with reports.");
                var history = state.MovementHistory(id);
                Require(Nullable.Equals(history.LastOrigin, origins.TryGetValue(id, out var cell) ? cell : (Cell?)null) &&
                    (!history.RetreatedThisTurn || state.Active == actor), "Enemy origin or retreat mismatch.");
                foreach (var card in start.Catalog.Units[actor.DefinitionId].FixedCards)
                {
                    readyAt.TryGetValue((id, card), out var ready);
                    Require(state.CardReadyAt(id, card).Equals(ready), "Cooldown disagrees with last use.");
                }
            }
            CheckZones(state, reports);
            if (opening.Found && step is TutorialStep.Move or TutorialStep.Facing or TutorialStep.Attack)
            {
                var hand = state.Heroes[heroes[0]].Hand;
                Require(state.Active?.Id == heroes[0] && hand.Contains(opening.AttackCard) &&
                    (step != TutorialStep.Move || hand.Contains(opening.MovementCard)), "Missing tutorial card.");
            }
        }

        private static void CheckTransfers(BattleReport report, IReadOnlyList<string> deck,
            IReadOnlyDictionary<int, BattleCard> instances, int capacity)
        {
            bool Owns(int id) => deck.Contains(instances[id].Copy.CopyId);
            Require(report.Instances.All(Owns) && report.Transfers.All(t => t.Count > 0 &&
                (t.Kind == CardTransferKind.Reshuffle ? !t.Instance.HasValue && t.Slot == -1 :
                t.Count == 1 && t.Instance.HasValue && Owns(t.Instance.Value) && t.Slot >= 0 && t.Slot < capacity)),
                "Invalid card report.");
            var consumed = report.Transfers.Where(t => t.Kind is CardTransferKind.Discard or CardTransferKind.Exhaust);
            Require(consumed.Select(t => t.Instance.Value).SequenceEqual(report.Instances) &&
                report.Transfers.Count(t => t.Kind == CardTransferKind.Replacement) ==
                    (report.Action == BattleAction.Exchange ? report.Instances.Length : 0), "Incomplete card transfer.");
        }

        private static void CheckZones(BattleState state, BattleReport[] reports)
        {
            var transfers = reports.ToLookup(r => r.ActorId);
            foreach (var hero in state.Heroes)
            {
                var zones = hero.Value;
                var events = transfers[hero.Key].SelectMany(r => r.Transfers).ToArray();
                var exhausted = events.Where(t => t.Kind == CardTransferKind.Exhaust);
                var discards = events.Reverse().TakeWhile(t => t.Kind != CardTransferKind.Reshuffle)
                    .Where(t => t.Kind == CardTransferKind.Discard).Reverse();
                int hand = zones.HandSize + events.Count(t => t.Kind == CardTransferKind.Refill) -
                    transfers[hero.Key].Count(r => r.Action is BattleAction.Move or BattleAction.PlayCard);
                Require(zones.Hand.Count == hand &&
                    zones.Exhausted.Select(c => c.InstanceId).SequenceEqual(exhausted.Select(t => t.Instance.Value)) &&
                    zones.Graveyard.Select(c => c.InstanceId).SequenceEqual(discards.Select(t => t.Instance.Value)),
                    "Card zones disagree with committed transfers.");
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Game.Rules
{
    // One immutable, already-dealt revision. Only a successful command creates a successor.
    public sealed partial class BattleState
    {
        private readonly TurnQueue turns;
        private readonly Dictionary<(string Actor, string Card), BattleTime> readyAt;

        public string Id { get; }
        public long Revision { get; }
        public CommandIdentity Current => new(Id, turns.ActiveId, Revision);
        public BattleSetup Setup { get; }
        public BattleCatalog Catalog { get; }
        public BattleRandomState Random { get; }
        public IReadOnlyDictionary<string, CardZones> Heroes { get; }
        public Combatant Active => Setup.Find(turns.ActiveId);
        public TurnRules Rules => turns.Rules;
        public MovementRules MovementRules { get; }
        public TargetingRules TargetingRules { get; }
        private readonly EnemySelectionRules selectionRules;
        public string LeaderId { get; }
        public TutorialOpening Opening { get; }
        public BattlePerformance Performance { get; }
        public BattleOutcome Outcome => Performance.Outcome;
        public BattleTime Now => turns.Now;
        public BattleTime TurnCost => turns.TurnCost;
        public int ActionsRemaining => turns.ActionsRemaining;
        public int ExchangesUsed => turns.ExchangesUsed;
        public IReadOnlyList<TurnEntry> Order => turns.Order;
        public Facing? PendingFacing { get; }
        public BattlePhase Phase => Outcome != BattleOutcome.Ongoing ? BattlePhase.Completed :
            PendingFacing.HasValue ? BattlePhase.AwaitingFacing : BattlePhase.AwaitingCommand;

        // Absolute battle time, keyed by deployment rather than the shared unit definition.
        public BattleTime CardReadyAt(string actorId, string cardId) =>
            readyAt.TryGetValue((actorId, cardId), out var time) ? time : BattleTime.Zero;

        private bool OnCooldown(Combatant actor, string cardId) => CardReadyAt(actor.Id, cardId).CompareTo(Now) > 0;

        public BattleState(string id, BattleSetup setup, BattleCatalog catalog, IReadOnlyList<HeroDeck> decks,
            IEnumerable<CardCopy> inventory, BattleRandomState random, TurnRules rules = null,
            MovementRules movement = null, int handSize = 4, TargetingRules targeting = null, string leaderId = null,
            TutorialStart tutorial = null, EnemySelectionRules selection = null)
        {
            Id = BattleCatalog.Identifier(id);
            Setup = setup ?? throw new ArgumentNullException(nameof(setup));
            if (setup.Combatants.Count != setup.Participants.Count)
                throw new ArgumentException("Cannot deploy defeated participants.", nameof(setup));
            if (leaderId != null && setup.Find(leaderId)?.Team != Team.Player)
                throw new ArgumentException("Leader must be a deployed hero.", nameof(leaderId));
            LeaderId = leaderId;
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            readyAt = new();
            movementHistory = new(StringComparer.Ordinal);
            MovementRules = movement ?? new MovementRules();
            TargetingRules = targeting ?? new TargetingRules();
            selectionRules = selection ?? EnemySelectionRules.Default;
            var team = decks?.ToArray() ?? throw new ArgumentNullException(nameof(decks));
            var trial = BattleRandom.Restore(random);
            var dealt = HeroCards.Deal(catalog, team, inventory, trial, handSize);

            // Team order defines the heroes' first registrations, deployment order defines the enemies'.
            var players = new Dictionary<string, TurnParticipant>(StringComparer.Ordinal);
            var enemies = new List<TurnParticipant>();
            foreach (var actor in setup.Combatants)
            {
                if (!catalog.Units.TryGetValue(actor.DefinitionId, out var unit) || actor.Team != unit.Team)
                    throw new ArgumentException($"Missing or incompatible definition for '{actor.Id}'.");
                var participant = new TurnParticipant(actor.Id, unit.Speed);
                if (actor.Team == Team.Enemy) enemies.Add(participant);
                else if (!dealt.ContainsKey(unit.Id) || !players.TryAdd(unit.Id, participant))
                    throw new ArgumentException($"Expected one deployed hero per deck for '{unit.Id}'.");
            }
            if (players.Count != team.Length) throw new ArgumentException("Undeployed hero deck.", nameof(decks));
            turns = new TurnQueue(setup, team.Select(d => players[d.HeroId]).ToArray(), enemies, rules ?? new TurnRules());
            turns.TryStartNext();
            Heroes = new ReadOnlyDictionary<string, CardZones>(dealt.ToDictionary(
                pair => players[pair.Key].Id, pair => new CardZones(pair.Value), StringComparer.Ordinal));
            Random = trial.Capture();
            Opening = TutorialOpening.Select(this, team[0], tutorial, out var selected);
            Heroes = selected.Heroes;
        }

        internal BattlePreview Reject(BattleCommand command, CommandRejection reason) =>
            new(command, Active?.Position ?? default, ActionsRemaining, reason, outcome: Outcome);

        public BattlePreview Preview(BattleCommand command) => Preview(command, null);

        private BattlePreview Preview(BattleCommand command, Movement basicMoves)
        {
            if (Phase == BattlePhase.Completed) return Reject(command, CommandRejection.BattleCompleted);
            if (command == null) return Reject(null, CommandRejection.InvalidCommand);
            var key = command.Identity;
            if (key.BattleId != Id) return Reject(command, CommandRejection.WrongBattle);
            if (key.Revision != Revision) return Reject(command, CommandRejection.StaleRevision);
            var actor = Active;
            if (actor == null || key.ActorId != actor.Id) return Reject(command, CommandRejection.WrongActor);
            if (PendingFacing.HasValue && command.Kind != CommandKind.ConfirmFacing)
                return Reject(command, CommandRejection.AwaitingFacing);
            if (Revision == long.MaxValue || !turns.CanRegister)
                return Reject(command, CommandRejection.CounterExhausted);

            switch (command.Kind)
            {
                case CommandKind.ConfirmFacing:
                    if (!PendingFacing.HasValue) return Reject(command, CommandRejection.NoPendingFacing);
                    if (actor.Team == Team.Enemy && command.Direction.HasValue && command.Direction != PendingFacing)
                        return Reject(command, CommandRejection.InvalidFacing);
                    if (command.Direction.HasValue && !Enum.IsDefined(typeof(Facing), command.Direction.Value))
                        return Reject(command, CommandRejection.InvalidFacing);
                    return new BattlePreview(command, actor.Position, ActionsRemaining, suggestion: PendingFacing,
                        completesTurn: ActionsRemaining == 0, order: turns.PreviewEnd());

                case CommandKind.EndTurn:
                    if (!turns.HasActed) return Reject(command, CommandRejection.WaitRequired);
                    return new BattlePreview(command, actor.Position, ActionsRemaining, completesTurn: true,
                        order: turns.PreviewEnd(), projectedSetup: Setup);

                case CommandKind.Wait:
                    if (actor.Team != Team.Player) return Reject(command, CommandRejection.WrongTeam);
                    if (turns.HasActed) return Reject(command, CommandRejection.AlreadyActed);
                    return new BattlePreview(command, actor.Position, ActionsRemaining, cost: Rules.WaitingCost,
                        completesTurn: true, order: turns.PreviewEnd());

                case CommandKind.ForcedWait:
                    return PreviewForcedWait(command, actor);

                case CommandKind.BasicMove:
                    if (actor.Team != Team.Enemy) return Reject(command, CommandRejection.WrongTeam);
                    var unit = Catalog.Units[actor.DefinitionId];
                    if (command.BasicMoveId != unit.BasicMoveId) return Reject(command, CommandRejection.NotBasicMove);
                    return PreviewMove(command, actor, Catalog.Cards[unit.BasicMoveId].NormalMoveFor(unit, 1),
                        null, basicMoves);

                case CommandKind.EnemyCard:
                    if (actor.Team != Team.Enemy) return Reject(command, CommandRejection.WrongTeam);
                    if (OnCooldown(actor, command.FixedCardId))
                        return Reject(command, CommandRejection.CardOnCooldown);
                    return PreviewAbility(command, actor, null);

                case CommandKind.Move:
                case CommandKind.Exchange:
                case CommandKind.PlayCard:
                    return PreviewPlayerCards(command, actor);

                default:
                    return Reject(command, CommandRejection.InvalidCommand);
            }
        }

        private BattlePreview PreviewPlayerCards(BattleCommand command, Combatant actor)
        {
            if (actor.Team != Team.Player) return Reject(command, CommandRejection.WrongTeam);
            var zones = Heroes[actor.Id];
            var ids = command.InstanceIds;
            if (command.Kind == CommandKind.Exchange &&
                (ids.Count == 0 || ids.Count > Rules.MaxCardsPerExchange || ids.Count > zones.Hand.Count))
                return Reject(command, CommandRejection.InvalidCardCount);

            var selected = new List<BattleCard>();
            foreach (int id in ids)
            {
                if (id <= 0) return Reject(command, CommandRejection.InvalidCard);
                var card = zones.Hand.FirstOrDefault(c => c.InstanceId == id);
                if (card == null)
                {
                    bool other = Heroes.Any(p => p.Key != actor.Id && p.Value.Hand.Any(c => c.InstanceId == id));
                    return Reject(command, other ? CommandRejection.WrongOwner : CommandRejection.CardNotInHand);
                }
                if (selected.Contains(card)) return Reject(command, CommandRejection.DuplicateCard);
                selected.Add(card);
            }

            if (command.Kind == CommandKind.PlayCard) return PreviewAbility(command, actor, selected.AsReadOnly());
            if (command.Kind == CommandKind.Move)
            {
                var card = selected[0];
                var unit = Catalog.Units[actor.DefinitionId];
                return PreviewMove(command, actor, card.Definition.NormalMoveFor(unit, card.Copy.Level), selected.AsReadOnly());
            }

            if (turns.ExchangeLimitReached) return Reject(command, CommandRejection.ExchangeLimit);
            if (ActionsRemaining < Rules.ExchangeActions) return Reject(command, CommandRejection.InsufficientActions);
            if (zones.DrawPile.Count + zones.Graveyard.Count < ids.Count)
                return Reject(command, CommandRejection.NoReplacement);
            int remaining = ActionsRemaining - Rules.ExchangeActions;
            return new BattlePreview(command, actor.Position, remaining, cards: selected.AsReadOnly(),
                cost: Rules.ExchangeCost, completesTurn: remaining == 0, order: turns.PreviewExchange());
        }

        private BattlePreview PreviewAbility(BattleCommand command, Combatant actor, IReadOnlyList<BattleCard> cards)
        {
            if (ActionsRemaining == 0) return Reject(command, CommandRejection.InsufficientActions);
            var instance = cards?[0];
            // Version 1 fixed lists contain definition IDs only. Heroes use their exact owned level.
            string id = instance?.Copy.BaseId ?? command.FixedCardId;
            int level = instance?.Copy.Level ?? 1;
            var target = new TargetingQuery(Setup, Catalog, TargetingRules)
                .Evaluate(actor.Id, id, level, command.TargetId);
            if (!target.IsValid)
                return new BattlePreview(command, actor.Position, ActionsRemaining, CommandRejection.TargetingFailed,
                    cards, targetRejection: target.Rejection);

            var card = Catalog.Cards[id];
            var before = target.Target.Vitals;
            var after = card.Effect == CardEffect.Shield
                ? before.GrantShield(target.Amount) : before.TakeDamage(target.Amount, target.BypassShield);
            var projected = Setup.Update(actor, actor.Position, target.FacingAfterUse.Value, target.Target, after);
            var outcome = Elimination.Evaluate(projected);
            var effect = new ResolvedEffect(0, actor, card, instance, level, target, after, outcome);
            var cost = turns.ActionCost(card.AtLevel(level).TimeCost);
            bool terminal = outcome != BattleOutcome.Ongoing;
            int remaining = terminal ? 0 : ActionsRemaining - 1;
            var order = terminal ? Array.Empty<TurnEntry>() : turns.PreviewActionCost(cost);
            if (effect.Removed && !terminal)
                order = Array.AsReadOnly(order.Where(t => t.CombatantId != effect.TargetId).ToArray());
            return new BattlePreview(command, actor.Position, remaining, cards: cards, suggestion: effect.FacingAfter,
                cost: cost, completesTurn: remaining == 0, order: order, effects: Array.AsReadOnly(new[] { effect }),
                outcome: outcome, projectedSetup: projected);
        }

        private BattlePreview PreviewMove(BattleCommand command, Combatant actor,
            (int TimeCost, int MovementRange) move, IReadOnlyList<BattleCard> cards, Movement search = null)
        {
            if (ActionsRemaining == 0) return Reject(command, CommandRejection.InsufficientActions);
            // A move must also leave room for its mandatory confirmation.
            if (Revision == long.MaxValue - 1) return Reject(command, CommandRejection.CounterExhausted);
            var destination = command.Destination.Value;
            search ??= MovementRules.Search(Setup, actor, move.MovementRange);
            var reason = MovementRules.CheckDestination(Setup, actor, move.MovementRange, search, destination);
            if (reason != CommandRejection.None)
                return new BattlePreview(command, actor.Position, ActionsRemaining, reason, cards, search.Destinations);

            var path = search.PathTo(destination).Prepend(actor.Position).ToArray();
            var direction = FacingRules.SuggestAfterMove(Setup, turns, actor.Id, destination);
            var cost = turns.ActionCost(move.TimeCost);
            return new BattlePreview(command, actor.Position, ActionsRemaining - 1, cards: cards,
                destinations: search.Destinations, path: Array.AsReadOnly(path), suggestion: direction,
                cost: cost, order: turns.PreviewActionCost(cost),
                projectedSetup: Setup.Update(actor, destination, direction));
        }

        private BattleState(BattleState source)
        {
            Id = source.Id;
            Catalog = source.Catalog;
            MovementRules = source.MovementRules;
            TargetingRules = source.TargetingRules;
            selectionRules = source.selectionRules;
            LeaderId = source.LeaderId;
            Opening = source.Opening;
            turns = new TurnQueue(source.turns);
            readyAt = source.readyAt;
            movementHistory = source.movementHistory;
        }

        private static IReadOnlyDictionary<string, CardZones> WithCards(BattleState source, HeroCards cards)
        {
            var heroes = new Dictionary<string, CardZones>(source.Heroes, StringComparer.Ordinal);
            heroes[source.Active.Id] = new CardZones(cards);
            return new ReadOnlyDictionary<string, CardZones>(heroes);
        }

        // A candidate starts from the same validated, already shuffled revision zero.
        internal BattleState(BattleState initial, CardCopy move, CardCopy attack) : this(initial)
        {
            Setup = initial.Setup;
            Random = initial.Random;
            var cards = new HeroCards(initial.Heroes[initial.Active.Id], BattleRandom.Restore(Random).Shuffle);
            cards.ArrangeOpening(move, attack);
            Heroes = WithCards(initial, cards);
        }

        internal BattleState(BattleState source, BattlePreview plan, List<CardTransfer> transfers) : this(source)
        {
            Revision = checked(source.Revision + 1);
            Setup = plan.ProjectedSetup ?? source.Setup;
            var actor = source.Active;
            var kind = plan.Command.Kind;
            bool playerPlay = kind == CommandKind.Move || kind == CommandKind.PlayCard;
            bool terminal = plan.Outcome != BattleOutcome.Ongoing;
            bool refill = !terminal && plan.CompletesTurn && kind != CommandKind.Wait;
            bool changeCards = actor.Team == Team.Player && (playerPlay || kind == CommandKind.Exchange || refill);
            var trial = changeCards ? BattleRandom.Restore(source.Random) : null;
            var cards = changeCards ? new HeroCards(source.Heroes[actor.Id], trial.Shuffle, transfers) : null;

            if (playerPlay && !cards.TryConsume(plan.Cards[0].InstanceId,
                kind == CommandKind.Move ? CardUse.NormalMove : CardUse.Ability))
                throw new InvalidOperationException("Validated card missing.");

            switch (kind)
            {
                case CommandKind.PlayCard:
                case CommandKind.EnemyCard:
                    foreach (var effect in plan.Effects)
                        if (effect.Removed) turns.Remove(effect.TargetId);
                    turns.RecordActionCost(plan.TimeCost, deferEnd: true);
                    break;
                case CommandKind.Move:
                case CommandKind.BasicMove:
                    turns.RecordActionCost(plan.TimeCost, deferEnd: true);
                    PendingFacing = plan.SuggestedFacing;
                    break;
                case CommandKind.ConfirmFacing:
                    var direction = plan.Command.Direction ?? source.PendingFacing.Value;
                    if (actor.Facing != direction) Setup = Setup.Update(actor, actor.Position, direction);
                    break;
                case CommandKind.Exchange:
                    cards.Replace(plan.Cards);
                    turns.RecordExchange();
                    break;
            }

            // Share unchanged revisions. Record successful fixed-card uses before the queue can advance.
            if (plan.Command.FixedCardId is string cardId)
                readyAt = new(source.readyAt)
                {
                    [(actor.Id, cardId)] = source.Now + new BattleTime(Catalog.Cards[cardId].Cooldown)
                };

            if (actor.Team == Team.Enemy && (kind == CommandKind.BasicMove || plan.CompletesTurn))
                movementHistory = new(source.movementHistory) { [actor.Id] = source.HistoryAfter(plan) };

            Performance = new BattlePerformance(source.Performance.PlayerCardPlays + (playerPlay ? 1 : 0),
                Setup, plan.Outcome);
            if (terminal) turns.FinishBattle();
            else if (plan.CompletesTurn)
            {
                if (refill) cards?.EndTurn();
                if (kind == CommandKind.ForcedWait) turns.EndForcedTurn(CooldownEnds(actor));
                // A last-action exchange already registered the next turn after replacing its cards.
                else if (turns.ActiveId != null) turns.EndTurn();
                turns.TryStartNext();
            }

            Heroes = cards == null ? source.Heroes : WithCards(source, cards);
            Random = trial?.Capture() ?? source.Random;
        }
    }
}

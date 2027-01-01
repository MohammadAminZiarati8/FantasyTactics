using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Game.Rules
{
    // One immutable, already-dealt revision. Only a successful command creates a successor.
    public sealed class BattleState
    {
        private readonly TurnQueue turns;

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
        public BattleTime Now => turns.Now;
        public BattleTime TurnCost => turns.TurnCost;
        public int ActionsRemaining => turns.ActionsRemaining;
        public int ExchangesUsed => turns.ExchangesUsed;
        public IReadOnlyList<TurnEntry> Order => turns.Order;
        public Facing? PendingFacing { get; }
        public BattlePhase Phase => PendingFacing.HasValue ? BattlePhase.AwaitingFacing : BattlePhase.AwaitingCommand;

        public BattleState(string id, BattleSetup setup, BattleCatalog catalog, IReadOnlyList<HeroDeck> decks,
            IEnumerable<CardCopy> inventory, BattleRandomState random, TurnRules rules = null,
            MovementRules movement = null, int handSize = 4)
        {
            Id = BattleCatalog.Identifier(id);
            Setup = setup ?? throw new ArgumentNullException(nameof(setup));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            MovementRules = movement ?? new MovementRules();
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
        }

        internal BattlePreview Reject(BattleCommand command, CommandRejection reason) =>
            new(command, Active.Position, ActionsRemaining, reason);

        public BattlePreview Preview(BattleCommand command)
        {
            if (command == null) return Reject(null, CommandRejection.InvalidCommand);
            var key = command.Identity;
            if (key.BattleId != Id) return Reject(command, CommandRejection.WrongBattle);
            if (key.Revision != Revision) return Reject(command, CommandRejection.StaleRevision);
            if (key.ActorId != turns.ActiveId) return Reject(command, CommandRejection.WrongActor);
            if (PendingFacing.HasValue && command.Kind != CommandKind.ConfirmFacing)
                return Reject(command, CommandRejection.AwaitingFacing);
            if (Revision == long.MaxValue || !turns.CanRegister)
                return Reject(command, CommandRejection.CounterExhausted);

            var actor = Active;
            switch (command.Kind)
            {
                case CommandKind.ConfirmFacing:
                    if (!PendingFacing.HasValue) return Reject(command, CommandRejection.NoPendingFacing);
                    if (command.Direction.HasValue && !Enum.IsDefined(typeof(Facing), command.Direction.Value))
                        return Reject(command, CommandRejection.InvalidFacing);
                    return new BattlePreview(command, actor.Position, ActionsRemaining, suggestion: PendingFacing,
                        completesTurn: ActionsRemaining == 0, order: turns.PreviewEnd());

                case CommandKind.EndTurn:
                    if (!turns.HasActed) return Reject(command, CommandRejection.WaitRequired);
                    return new BattlePreview(command, actor.Position, ActionsRemaining, completesTurn: true,
                        order: turns.PreviewEnd());

                case CommandKind.Wait:
                    if (actor.Team != Team.Player) return Reject(command, CommandRejection.WrongTeam);
                    if (turns.HasActed) return Reject(command, CommandRejection.AlreadyActed);
                    return new BattlePreview(command, actor.Position, ActionsRemaining, cost: Rules.WaitingCost,
                        completesTurn: true, order: turns.PreviewEnd());

                case CommandKind.Move:
                case CommandKind.BasicMove:
                case CommandKind.Exchange:
                    return PreviewCards(command, actor);

                default:
                    return Reject(command, CommandRejection.InvalidCommand);
            }
        }

        private BattlePreview PreviewCards(BattleCommand command, Combatant actor)
        {
            var unit = Catalog.Units[actor.DefinitionId];
            if (command.Kind == CommandKind.BasicMove)
            {
                if (actor.Team != Team.Enemy) return Reject(command, CommandRejection.WrongTeam);
                if (command.BasicMoveId != unit.BasicMoveId) return Reject(command, CommandRejection.NotBasicMove);
                return PreviewMove(command, actor, Catalog.Cards[unit.BasicMoveId].NormalMoveFor(unit, 1), null);
            }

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

            if (command.Kind == CommandKind.Move)
            {
                var card = selected[0];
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

        private BattlePreview PreviewMove(BattleCommand command, Combatant actor,
            (int TimeCost, int MovementRange) move, IReadOnlyList<BattleCard> cards)
        {
            if (ActionsRemaining == 0) return Reject(command, CommandRejection.InsufficientActions);
            // A move must also leave room for its mandatory confirmation.
            if (Revision == long.MaxValue - 1) return Reject(command, CommandRejection.CounterExhausted);
            var destination = command.Destination.Value;
            var search = MovementRules.Search(Setup, actor, move.MovementRange);
            var reason = MovementRules.CheckDestination(Setup, actor, move.MovementRange, search, destination);
            if (reason != CommandRejection.None)
                return new BattlePreview(command, actor.Position, ActionsRemaining, reason, cards, search.Destinations);

            var path = search.PathTo(destination).Prepend(actor.Position).ToArray();
            var direction = FacingRules.SuggestAfterMove(Setup, turns, actor.Id, destination);
            var cost = turns.ActionCost(move.TimeCost);
            return new BattlePreview(command, actor.Position, ActionsRemaining - 1, cards: cards,
                destinations: search.Destinations, path: Array.AsReadOnly(path), suggestion: direction,
                cost: cost, order: turns.PreviewActionCost(cost));
        }

        private BattleSetup Place(Combatant actor, Cell cell, Facing facing)
        {
            var updated = new Combatant(actor.Id, actor.Team, cell, facing, actor.Vitals, actor.DefinitionId);
            return new BattleSetup(Setup.Field, Setup.Combatants.Select(c => c == actor ? updated : c).ToArray());
        }

        internal BattleState(BattleState source, BattlePreview plan)
        {
            Id = source.Id;
            Revision = checked(source.Revision + 1);
            Catalog = source.Catalog;
            Setup = source.Setup;
            MovementRules = source.MovementRules;
            turns = new TurnQueue(source.turns);
            var actor = source.Active;
            var kind = plan.Command.Kind;
            bool refill = plan.CompletesTurn && kind != CommandKind.Wait;
            bool changeCards = actor.Team == Team.Player &&
                (kind == CommandKind.Move || kind == CommandKind.Exchange || refill);
            var trial = changeCards ? BattleRandom.Restore(source.Random) : null;
            var cards = changeCards ? new HeroCards(source.Heroes[actor.Id], trial.Shuffle) : null;

            switch (kind)
            {
                case CommandKind.Move:
                case CommandKind.BasicMove:
                    if (cards != null && !cards.TryConsume(plan.Cards[0].InstanceId, CardUse.NormalMove))
                        throw new InvalidOperationException("Validated movement card missing.");
                    turns.RecordActionCost(plan.TimeCost, deferEnd: true);
                    PendingFacing = plan.SuggestedFacing;
                    Setup = source.Place(actor, plan.Destination.Value, PendingFacing.Value);
                    break;
                case CommandKind.ConfirmFacing:
                    var direction = plan.Command.Direction ?? source.PendingFacing.Value;
                    if (actor.Facing != direction) Setup = source.Place(actor, actor.Position, direction);
                    break;
                case CommandKind.Exchange:
                    cards.Replace(plan.Cards);
                    turns.RecordExchange();
                    break;
            }

            if (plan.CompletesTurn)
            {
                if (refill) cards?.EndTurn();
                // A last-action exchange already registered the next turn after replacing its cards.
                if (turns.ActiveId != null) turns.EndTurn();
                turns.TryStartNext();
            }

            Heroes = source.Heroes;
            if (cards != null)
            {
                var heroes = new Dictionary<string, CardZones>(source.Heroes, StringComparer.Ordinal);
                heroes[actor.Id] = new CardZones(cards);
                Heroes = new ReadOnlyDictionary<string, CardZones>(heroes);
            }
            Random = trial?.Capture() ?? source.Random;
        }
    }
}

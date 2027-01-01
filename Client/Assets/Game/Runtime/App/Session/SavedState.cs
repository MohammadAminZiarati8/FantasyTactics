using System;
using System.Collections.Generic;
using System.Linq;
using Game.Rules;
using static Game.App.BattleSave;

namespace Game.App
{
    internal sealed class SavedState
    {
        public long Revision, PlayerCardPlays;
        public BattlePhase Phase;
        public BattleOutcome Outcome;
        public string ActiveId, Random;
        public BattleTime Now, TurnCost;
        public int ActionsRemaining, ExchangesUsed, DefeatedEnemies;
        public Facing? PendingFacing;
        public ulong NextRegistration;
        public SavedTurn[] Order;
        public SavedActor[] Participants;
        public SavedZones[] Heroes;
        public SavedOpening Opening;
        public TutorialStep Step;
        public BattleProgress Progress;
        public BattleReport[] Reports;

        internal static SavedState Capture(StoredBattle value)
        {
            var s = value.State;
            return new SavedState
            {
                Revision = s.Revision, Phase = (BattlePhase)s.Phase, Outcome = (BattleOutcome)s.Outcome,
                ActiveId = s.Active?.Id, PendingFacing = (Facing?)s.PendingFacing, Now = s.Now,
                TurnCost = s.TurnCost, ActionsRemaining = s.ActionsRemaining, ExchangesUsed = s.ExchangesUsed,
                NextRegistration = s.NextRegistration, Order = s.Order.Select(SavedTurn.Capture).ToArray(),
                PlayerCardPlays = s.Performance.PlayerCardPlays, DefeatedEnemies = s.Performance.DefeatedEnemies,
                Random = s.Random.Serialize(), Participants = s.Setup.Participants.Select(c => SavedActor.Capture(c, s)).ToArray(),
                Heroes = value.Start.TeamOrder.Select(h => SavedZones.Capture(h.Id, s.Heroes[h.Id])).ToArray(),
                Opening = SavedOpening.Capture(s.Opening), Step = value.Step, Progress = value.Progress,
                Reports = value.Reports()
            };
        }

        internal StoredBattle Restore(ConfirmedBattle start, PendingBattleResult pending,
            BattleReceipt receipt, PendingBattleResult previous, BattleReceipt previousReceipt = null)
        {
            var random = BattleRandomState.Deserialize(Random);
            Require(random.Seed == start.Seed, "RNG seed does not match the confirmed seed.");
            Require(Reports != null && Reports.LongLength == Revision && NextRegistration > 0 && Opening != null,
                "Missing opening, invalid revision or registration.");
            var field = start.Deployment.Setup;
            var cooldowns = new Dictionary<(string, string), BattleTime>();
            var history = new Dictionary<string, EnemyMovementHistory>(StringComparer.Ordinal);
            Require(Participants.Select(a => a.Id).SequenceEqual(field.Participants.Select(p => p.Id)),
                "Missing, reordered or unknown participant.");
            var actors = Participants.Select(a => a.Restore(start, cooldowns, history)).ToArray();
            var setup = new BattleSetup(field.Field, actors, deploying: false);

            var settings = start.Settings;
            var catalog = start.Catalog;
            var queue = new TurnQueue(settings.Turns, Now, TurnCost, ActionsRemaining, ExchangesUsed,
                checked((long)(NextRegistration - 1)), Order.Select(t =>
                {
                    var actor = setup.Find(t.ActorId) ?? throw new ArgumentException("Turn for unknown or defeated unit.");
                    return (new TurnParticipant(actor.Id, catalog.Units[actor.DefinitionId].Speed), t.ReadyAt, t.Registration);
                }));

            // P11 assigns instance numbers in team/slot order. Resolve each copy once, without dealing.
            var (decks, _) = ConfirmedBattle.ResolveTeam(start.Request, start.Inventory);
            var instances = decks.SelectMany(d => d.Cards).Select((c, i) => new BattleCard(i + 1, c, catalog.Cards[c.BaseId]))
                .ToDictionary(c => c.InstanceId);
            Require(Heroes.Select(h => h.ActorId).SequenceEqual(start.TeamOrder.Select(h => h.Id)),
                "Hero zones do not match team order.");
            var zones = Heroes.ToDictionary(h => h.ActorId,
                h => h.Restore(start.TeamOrder.Single(a => a.Id == h.ActorId), settings.HandSize, instances));
            var opening = Opening.Restore(start, instances);
            var state = new BattleState(start.BattleId, Revision, setup, catalog, start.LeaderId, settings.Movement,
                settings.Targeting, queue, (Rules.Facing?)PendingFacing, zones, random, opening, cooldowns, history,
                PlayerCardPlays, start.Selection);

            Require((BattlePhase)state.Phase == Phase && (BattleOutcome)state.Outcome == Outcome &&
                state.Active?.Id == ActiveId && state.Performance.DefeatedEnemies == DefeatedEnemies,
                "Inconsistent battle phase, outcome, active unit or performance.");
            ValidateProgress(field);
            ReportValidation.Check(start, state, Reports, instances, Step);
            return new StoredBattle(start, state, Reports, Progress, Step, pending, receipt, previous, previousReceipt);
        }

        private void ValidateProgress(BattleSetup field)
        {
            static bool Unique(string[] ids) => !ids.Any(string.IsNullOrWhiteSpace) && ids.Distinct().Count() == ids.Length;
            Require(Progress != null && Unique(Progress.PendingOperationIds) && Unique(Progress.SeenTopicIds) &&
                Progress.ObjectiveTargetId == null && Progress.SurvivalUntil == null, "Invalid campaign progress.");
            var equipment = Progress.EquipmentSlots;
            Require(equipment.All(e => field.Find(e.ActorId) != null && e.Durability >= 0 &&
                    !string.IsNullOrWhiteSpace(e.SlotId)) &&
                Unique(equipment.Select(e => e.CopyId).ToArray()) &&
                equipment.Select(e => (e.ActorId, e.SlotId)).Distinct().Count() == equipment.Length &&
                Progress.BossPhases.All(b => field.Find(b.ActorId)?.Team == Rules.Team.Enemy && b.Phase > 0) &&
                Unique(Progress.BossPhases.Select(b => b.ActorId).ToArray()), "Invalid unit progress.");
        }
    }

    internal sealed class SavedActor
    {
        public string Id;
        public Cell Position;
        public Rules.Facing Facing;
        public int Hp, Shield;
        public Cooldown[] Cooldowns;
        public Cell? LastOrigin;
        public bool RetreatedLastTurn, RetreatedThisTurn;
        public Ratio SafetyLost, OpportunityLost;
        public int StepsLost;

        internal sealed class Cooldown
        {
            public string CardId;
            public BattleTime ReadyAt;
        }

        internal static SavedActor Capture(Combatant actor, BattleState state)
        {
            var history = state.MovementHistory(actor.Id);
            return new SavedActor
            {
                Id = actor.Id, Position = actor.Position, Facing = actor.Facing, Hp = actor.Vitals.Hp,
                Shield = actor.Vitals.Shield, Cooldowns = state.Catalog.Units[actor.DefinitionId].FixedCards
                    .Select(id => new Cooldown { CardId = id, ReadyAt = state.CardReadyAt(actor.Id, id) }).ToArray(),
                LastOrigin = history.LastOrigin, RetreatedLastTurn = history.RetreatedLastTurn,
                RetreatedThisTurn = history.RetreatedThisTurn, StepsLost = history.StepsLost,
                SafetyLost = history.SafetyLost, OpportunityLost = history.OpportunityLost
            };
        }

        internal Combatant Restore(ConfirmedBattle start, Dictionary<(string, string), BattleTime> cooldowns,
            Dictionary<string, EnemyMovementHistory> history)
        {
            var deployment = start.Deployment.Setup;
            var actor = deployment.Find(Id);
            var unit = start.Catalog.Units[actor.DefinitionId];
            Require(deployment.Field.Walkable(Position) && Cooldowns.Select(c => c.CardId).SequenceEqual(unit.FixedCards),
                "Invalid participant position or cooldown list.");
            foreach (var card in Cooldowns) cooldowns.Add((Id, card.CardId), card.ReadyAt);
            Require(LastOrigin.HasValue
                ? actor.Team == Rules.Team.Enemy && !LastOrigin.Value.Equals(Position) &&
                    deployment.Field.Walkable(LastOrigin.Value) && StepsLost >= 0 && SafetyLost.CompareTo(100) <= 0
                : !RetreatedLastTurn && !RetreatedThisTurn && StepsLost == 0 && SafetyLost.IsZero && OpportunityLost.IsZero,
                "Invalid enemy movement history.");
            history.Add(Id, new EnemyMovementHistory(LastOrigin, RetreatedLastTurn, RetreatedThisTurn,
                SafetyLost, StepsLost, OpportunityLost));
            return new Combatant(Id, actor.Team, Position, Facing,
                new Vitals(actor.Vitals.MaxHp, Hp, Shield, actor.Vitals.ShieldLimit), actor.DefinitionId);
        }
    }

    internal sealed class SavedZones
    {
        public string ActorId;
        public int[] Hand, DrawPile, Graveyard, Exhausted;

        internal static SavedZones Capture(string actorId, CardZones zones)
        {
            static int[] Ids(IEnumerable<BattleCard> cards) => cards.Select(c => c.InstanceId).ToArray();
            return new SavedZones
            {
                ActorId = actorId, Hand = Ids(zones.Hand), DrawPile = Ids(zones.DrawPile),
                Graveyard = Ids(zones.Graveyard), Exhausted = Ids(zones.Exhausted)
            };
        }

        internal CardZones Restore(SavedHero hero, int capacity, IReadOnlyDictionary<int, BattleCard> instances)
        {
            var remaining = new HashSet<string>(hero.Deck);
            BattleCard[] Resolve(int[] ids) => ids.Select(i =>
            {
                var card = instances[i];
                Require(remaining.Remove(card.Copy.CopyId), "Repeated or foreign battle card.");
                return card;
            }).ToArray();
            var zones = new CardZones(capacity, Resolve(Hand), Resolve(DrawPile), Resolve(Graveyard), Resolve(Exhausted));
            Require(remaining.Count == 0 && Hand.Length <= capacity &&
                zones.Exhausted.All(c => c.Definition.AfterUse == CardDisposition.Exhaust),
                "Missing card, invalid hand or invalid exhausted card.");
            return zones;
        }
    }
}

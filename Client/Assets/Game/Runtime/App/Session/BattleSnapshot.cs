using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;

namespace Game.App
{
    public enum BattlePhase { AwaitingCommand, AwaitingFacing, Completed }
    public enum BattleOutcome { Ongoing, Victory, Defeat }
    public enum MeleePattern { Adjacent, Orthogonal, StraightTwo }
    public enum RangeMetric { Euclidean, Manhattan, Chebyshev }
    public enum CardEffect { Melee, Ranged, Shield, Move }
    public enum CardRarity { Common, Uncommon, Rare, Epic, Legendary }
    public enum AttackSide { Front, Flank, Rear }

    public readonly struct ExactTime : IComparable<ExactTime>
    {
        private readonly Rules.BattleTime time;
        internal ExactTime(Rules.BattleTime value) => time = value;
        public BigInteger Numerator => time.Numerator;
        public BigInteger Denominator => time.Denominator;
        public int CompareTo(ExactTime other) => time.CompareTo(other.time);
        public override string ToString() => time.ToString();
    }

    public sealed class TurnView
    {
        public string ActorId { get; }
        public ExactTime ReadyAt { get; }
        public ExactTime Remaining { get; }
        public long RegistrationOrder { get; }
        public bool IsActive { get; }
        public bool IsProjected { get; }

        private TurnView(Rules.TurnEntry entry)
        {
            ActorId = entry.CombatantId;
            ReadyAt = new(entry.ReadyAt);
            Remaining = new(entry.Remaining);
            RegistrationOrder = entry.RegistrationOrder;
            IsActive = entry.IsActive;
            IsProjected = entry.IsPreview;
        }

        internal static IReadOnlyList<TurnView> Map(IEnumerable<Rules.TurnEntry> order) =>
            Array.AsReadOnly(order.Select(t => new TurnView(t)).ToArray());
    }

    public sealed class CardView
    {
        public string OwnerId { get; }
        public int? InstanceId { get; }
        public string CopyId { get; }
        public string BaseId { get; }
        public int Level { get; }
        public CardEffect Effect { get; }
        public CardRarity? Rarity { get; }
        public int Amount { get; }
        public AttackSide? Condition { get; }
        public int? ConditionalAmount { get; }
        public bool BypassShieldOnCondition { get; }
        public bool ExhaustOnAbility { get; }
        public int MinRange { get; }
        public int MaxRange { get; }
        public MeleePattern? Pattern { get; }
        public RangeMetric? Metric { get; }
        public bool RequiresLineOfSight { get; }
        public int MovementRange { get; }
        public bool FacesTarget { get; }
        public int Cooldown { get; }
        public ExactTime ReadyAt { get; }
        public int BaseCost { get; }
        public ExactTime EffectiveCost { get; }
        public bool SupportsAbility => Effect != CardEffect.Move;
        public bool SupportsMove => InstanceId.HasValue || Effect == CardEffect.Move;
        public bool SupportsExchange => InstanceId.HasValue;

        internal CardView(Rules.BattleState state, string owner, Rules.BattleCard instance, string fixedId = null)
        {
            var actor = state.Setup.Participants.First(c => c.Id == owner);
            var unit = state.Catalog.Units[actor.DefinitionId];
            var card = instance?.Definition ?? state.Catalog.Cards[fixedId];
            OwnerId = owner;
            InstanceId = instance?.InstanceId;
            CopyId = instance?.Copy.CopyId;
            BaseId = card.Id;
            Level = instance?.Copy.Level ?? 1;
            var level = card.AtLevel(Level);
            Effect = (CardEffect)card.Effect;
            Rarity = (CardRarity?)card.Rarity;
            Amount = level.Amount;
            Condition = (AttackSide?)level.Directional?.Side;
            ConditionalAmount = level.Directional?.Amount;
            BypassShieldOnCondition = level.Directional?.BypassShield ?? false;
            ExhaustOnAbility = card.AfterUse == Rules.CardDisposition.Exhaust;
            MinRange = card.MinRange ?? state.TargetingRules.MinRange;
            MaxRange = card.MaxRange;
            if (Effect == CardEffect.Melee) Pattern = (MeleePattern)(card.MeleePattern ?? state.TargetingRules.MeleePattern);
            if (Effect == CardEffect.Ranged) Metric = (RangeMetric)(card.RangeMetric ?? state.TargetingRules.RangeMetric);
            RequiresLineOfSight = card.RequiresLineOfSight;
            MovementRange = unit.MovementRange;
            FacesTarget = card.FacingAfterUse == Rules.FacingBehavior.FaceTarget;
            Cooldown = card.Cooldown;
            ReadyAt = new(state.CardReadyAt(owner, card.Id));
            BaseCost = level.TimeCost;
            EffectiveCost = new(Rules.BattleTime.EffectiveCost(BaseCost, unit.Speed));
        }
    }

    public sealed class HandView
    {
        public IReadOnlyList<CardView> Hand { get; }
        public int DrawCount { get; }
        public int GraveyardCount { get; }
        public int ExhaustedCount { get; }
        public int Capacity { get; }

        internal HandView(Rules.BattleState state, string owner, Rules.CardZones cards)
        {
            Hand = Array.AsReadOnly(cards.Hand.Select(c => new CardView(state, owner, c)).ToArray());
            DrawCount = cards.DrawPile.Count;
            GraveyardCount = cards.Graveyard.Count;
            ExhaustedCount = cards.Exhausted.Count;
            Capacity = cards.HandSize;
        }
    }

    public sealed class BattleSnapshot
    {
        public BattleKey Key { get; }
        public string BattleId => Key.BattleId;
        public long Revision => Key.Revision;
        public string ActiveId => Key.ActorId;
        public string MissionId => Field.Id;
        public int CatalogVersion { get; }
        public int? TutorialVersion => Opening.ConfigVersion;
        public BattlePhase Phase { get; }
        public BattleOutcome Outcome { get; }
        public string LeaderId { get; }
        public ExactTime Now { get; }
        public ExactTime TurnCost { get; }
        public int ActionsRemaining { get; }
        public int ExchangesUsed { get; }
        public bool CanExchange { get; }
        public ExactTime ExchangeCost { get; }
        public ExactTime WaitCost { get; }
        public Facing? PendingFacing { get; }
        public long PlayerCardPlays { get; }
        public int DefeatedEnemies { get; }
        public BattlefieldView Field { get; }
        public IReadOnlyDictionary<string, HandView> Heroes { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<CardView>> EnemyCards { get; }
        public IReadOnlyList<TurnView> Order { get; }
        public OpeningView Opening { get; }

        internal BattleSnapshot(ConfirmedBattle start, Rules.BattleState state, OpeningView opening)
        {
            Key = new(state.Id, state.Active?.Id, state.Revision);
            CatalogVersion = start.CatalogVersion;
            Phase = (BattlePhase)state.Phase;
            Outcome = (BattleOutcome)state.Outcome;
            LeaderId = state.LeaderId;
            Now = new(state.Now);
            TurnCost = new(state.TurnCost);
            ActionsRemaining = state.ActionsRemaining;
            ExchangesUsed = state.ExchangesUsed;
            ExchangeCost = new(state.Rules.ExchangeCost);
            WaitCost = new(state.Rules.WaitingCost);
            PendingFacing = (Facing?)state.PendingFacing;
            PlayerCardPlays = state.Performance.PlayerCardPlays;
            DefeatedEnemies = state.Performance.DefeatedEnemies;
            Field = new BattlefieldView(start.Deployment, state);
            Heroes = new ReadOnlyDictionary<string, HandView>(state.Heroes.ToDictionary(
                p => p.Key, p => new HandView(state, p.Key, p.Value)));
            EnemyCards = new ReadOnlyDictionary<string, IReadOnlyList<CardView>>(state.Setup.Participants
                .Where(c => c.Team == Rules.Team.Enemy).ToDictionary(c => c.Id, c =>
                    (IReadOnlyList<CardView>)Array.AsReadOnly(state.Catalog.Units[c.DefinitionId].FixedCards
                        .Select(id => new CardView(state, c.Id, null, id)).ToArray())));
            if (ActiveId != null && state.Heroes.TryGetValue(ActiveId, out var zones) && zones.Hand.Count > 0)
                CanExchange = state.Preview(Rules.BattleCommand.Exchange(state.Current, zones.Hand[0].InstanceId)).IsValid;
            Order = TurnView.Map(state.Order);
            Opening = opening ?? new OpeningView(state, start.Deployment.Setup);
        }
    }
}

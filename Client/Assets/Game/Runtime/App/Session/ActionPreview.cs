using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.App
{
    public sealed class EffectView
    {
        public int Order { get; }
        public string ActorId { get; }
        public string TargetId { get; }
        public CellPosition TargetPosition { get; }
        public CardEffect Effect { get; }
        public int BaseAmount { get; }
        public int Amount { get; }
        public AttackSide? Side { get; }
        public bool ConditionMet { get; }
        public bool BypassShield { get; }
        public int HpBefore { get; }
        public int HpAfter { get; }
        public int ShieldBefore { get; }
        public int ShieldAfter { get; }
        public int ShieldAbsorbed { get; }
        public int HpDamage { get; }
        public int ShieldGained { get; }
        public int WastedShield { get; }
        public int ExcessDamage { get; }
        public bool IsLethal { get; }
        public bool Removed { get; }
        public Facing FacingBefore { get; }
        public Facing FacingAfter { get; }

        internal EffectView(Rules.ResolvedEffect effect, CellPosition target)
        {
            Order = effect.Order;
            ActorId = effect.ActorId;
            TargetId = effect.TargetId;
            TargetPosition = target;
            Effect = (CardEffect)effect.Effect;
            BaseAmount = effect.BaseAmount;
            Amount = effect.Amount;
            Side = (AttackSide?)effect.Side;
            ConditionMet = effect.ConditionMet;
            BypassShield = effect.BypassShield;
            HpBefore = effect.Before.Hp;
            HpAfter = effect.After.Hp;
            ShieldBefore = effect.Before.Shield;
            ShieldAfter = effect.After.Shield;
            ShieldAbsorbed = effect.ShieldAbsorbed;
            HpDamage = effect.HpDamage;
            ShieldGained = effect.ShieldGained;
            WastedShield = effect.WastedShield;
            ExcessDamage = effect.ExcessDamage;
            IsLethal = effect.IsLethal;
            Removed = effect.Removed;
            FacingBefore = (Facing)effect.FacingBefore;
            FacingAfter = (Facing)effect.FacingAfter;
        }
    }

    public sealed class ActionPreview
    {
        public BattleRequest Request { get; }
        public bool IsValid => Rejection == Rejection.None;
        public Rejection Rejection { get; }
        public TargetRejection TargetRejection { get; }
        public IReadOnlyList<CardView> Cards { get; }
        public CellPosition Origin { get; }
        public CellPosition? Destination => Request?.Destination;
        public IReadOnlyList<CellPosition> Destinations { get; }
        public IReadOnlyList<CellPosition> Path { get; }
        public Facing? SuggestedFacing { get; }
        public CellPosition? TargetPosition { get; }
        public IReadOnlyList<EffectView> Effects { get; }
        public ExactTime TimeCost { get; }
        public ExactTime TotalTurnCost { get; }
        public int ActionsRemaining { get; }
        public bool CompletesTurn { get; }
        public IReadOnlyList<TurnView> Order { get; }
        public TurnView NextTurn { get; }
        public BattleOutcome Outcome { get; }

        internal ActionPreview(Rules.BattleState state, Rules.BattlePreview plan, Rules.BattleTime? priorCost = null,
            Rules.BattleSetup deployment = null)
        {
            Request = plan.Command == null ? null : new BattleRequest(plan.Command);
            Rejection = (Rejection)plan.Rejection;
            TargetRejection = (TargetRejection)plan.TargetRejection;
            Origin = CellPosition.From(plan.Origin);
            Destinations = Array.AsReadOnly(plan.Destinations.Select(CellPosition.From).ToArray());
            Path = Array.AsReadOnly(plan.Path.Select(CellPosition.From).ToArray());
            SuggestedFacing = (Facing?)plan.SuggestedFacing;
            var setup = deployment ?? state.Setup;
            var target = setup.Find(Request?.TargetId);
            if (target != null) TargetPosition = CellPosition.From(target.Position);
            var cards = plan.Cards.Select(c => new CardView(state, Request.Key.ActorId, c)).ToList();
            if (IsValid && Request.FixedCardId != null)
                cards.Add(new CardView(state, Request.Key.ActorId, null, Request.FixedCardId));
            Cards = cards.AsReadOnly();
            Effects = Array.AsReadOnly(plan.Effects.Select(e =>
                new EffectView(e, CellPosition.From(setup.Find(e.TargetId).Position))).ToArray());
            TimeCost = new(plan.TimeCost);
            TotalTurnCost = new((priorCost ?? state.TurnCost) + plan.TimeCost);
            ActionsRemaining = plan.ActionsRemaining;
            CompletesTurn = plan.CompletesTurn;
            Order = TurnView.Map(plan.Order);
            NextTurn = Order.FirstOrDefault(e => e.IsProjected);
            Outcome = (BattleOutcome)plan.Outcome;
        }
    }

    public enum OpeningFallback
    {
        None, NotRequested, WrongMission, MissingConfiguration, HandTooSmall, TooFewActions, NoValidCandidate
    }

    public sealed class OpeningView
    {
        public BattleKey Identity { get; }
        public string MissionId { get; }
        public int? ConfigVersion { get; }
        public bool Requested { get; }
        public bool Found { get; }
        public bool UsedOrdinaryDeal { get; }
        public OpeningFallback Fallback { get; }
        public int EvaluatedCount { get; }
        public string CandidateId { get; }
        public ActionPreview Movement { get; }
        public ActionPreview Attack { get; }

        internal OpeningView(Rules.BattleState initial, Rules.BattleSetup deployment)
        {
            var source = initial.Opening;
            Identity = new(source.Identity.BattleId, source.Identity.ActorId, source.Identity.Revision);
            MissionId = source.MissionId;
            ConfigVersion = source.ConfigVersion;
            Requested = source.Requested;
            Found = source.Found;
            UsedOrdinaryDeal = source.UsedOrdinaryDeal;
            Fallback = (OpeningFallback)source.Fallback;
            EvaluatedCount = source.EvaluatedCount;
            CandidateId = source.Candidate?.Id;
            if (!Found) return;
            Movement = new ActionPreview(initial, source.Movement, Rules.BattleTime.Zero, deployment);
            Attack = new ActionPreview(initial, source.Attack, source.Movement.TimeCost, deployment);
        }
    }
}

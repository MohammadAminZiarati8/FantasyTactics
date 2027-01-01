namespace Game.Rules
{
    // One entry per direct effect, in definition order. All deltas come from the same Vitals transition.
    public sealed class ResolvedEffect
    {
        private readonly TargetResult targeting;

        public int Order { get; }
        public string ActorId { get; }
        public string TargetId => targeting.Target.Id;
        public CardDefinition Card { get; }
        public BattleCard Instance { get; }
        public int Level { get; }
        public CardEffect Effect => Card.Effect;
        public int BaseAmount => Card.AtLevel(Level).Amount;
        public int Amount => targeting.Amount;
        public AttackSide? Side => targeting.Side;
        public bool ConditionMet => targeting.ConditionMet;
        public bool BypassShield => targeting.BypassShield;
        public Vitals Before => targeting.Target.Vitals;
        public Vitals After { get; }
        public int ShieldAbsorbed => Effect == CardEffect.Shield ? 0 : Before.Shield - After.Shield;
        public int HpDamage => Before.Hp - After.Hp;
        public int ShieldGained => Effect == CardEffect.Shield ? After.Shield - Before.Shield : 0;
        public int WastedShield => Effect == CardEffect.Shield ? Amount - ShieldGained : 0;
        public int ExcessDamage => Effect == CardEffect.Shield ? 0 : Amount - ShieldAbsorbed - HpDamage;
        public bool IsLethal => Before.IsAlive && !After.IsAlive;
        public bool Removed => IsLethal;
        public Facing FacingBefore { get; }
        public Facing FacingAfter => targeting.FacingAfterUse.Value;
        public BattleOutcome Outcome { get; }

        internal ResolvedEffect(int order, Combatant actor, CardDefinition card, BattleCard instance,
            int level, TargetResult targeting, Vitals after, BattleOutcome outcome)
        {
            Order = order;
            ActorId = actor.Id;
            FacingBefore = actor.Facing;
            Card = card;
            Instance = instance;
            Level = level;
            this.targeting = targeting;
            After = after;
            Outcome = outcome;
        }
    }
}

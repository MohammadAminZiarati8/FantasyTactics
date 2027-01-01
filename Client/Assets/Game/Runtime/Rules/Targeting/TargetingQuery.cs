using System;
using System.Collections.Generic;

namespace Game.Rules
{
    public enum TargetRejection
    {
        None, UnknownActor, UnknownTarget, InvalidUnit, UnknownCard, CardNotAllowed, InvalidLevel,
        UnsupportedEffect, WrongTeam, OutsideField, InvalidRange, TooClose, OutOfRange, BlockedSight
    }

    public sealed class TargetResult
    {
        public TargetRejection Rejection { get; }
        public bool IsValid => Rejection == TargetRejection.None;
        public Combatant Target { get; }
        public Facing? FacingAfterUse { get; }
        public AttackSide? Side { get; }
        public int Amount { get; }
        public bool BypassShield { get; }
        public bool ConditionMet { get; }

        internal TargetResult(TargetRejection reason) => Rejection = reason;

        internal TargetResult(Combatant target, Facing facing, AttackSide? side, CardLevel level)
        {
            Target = target;
            FacingAfterUse = facing;
            Side = side;
            var condition = level.Directional;
            ConditionMet = condition != null && condition.Side == side;
            Amount = ConditionMet ? condition.Amount ?? level.Amount : level.Amount;
            BypassShield = ConditionMet && condition.BypassShield;
        }
    }

    // Checks the primary effect only. Hand ownership, action availability and resolution belong to the caller.
    public sealed class TargetingQuery
    {
        private readonly BattleSetup setup;
        private readonly BattleCatalog catalog;
        private readonly TargetingRules rules;

        public TargetingQuery(BattleSetup setup, BattleCatalog catalog, TargetingRules rules = null)
        {
            this.setup = setup ?? throw new ArgumentNullException(nameof(setup));
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.rules = rules ?? new TargetingRules();
        }

        public IReadOnlyList<Combatant> ValidTargets(string actorId, string cardId, int level)
        {
            var targets = new List<Combatant>();
            foreach (var target in setup.Combatants)
                if (Evaluate(actorId, cardId, level, target.Id).IsValid)
                    targets.Add(target);
            return targets.AsReadOnly();
        }

        public TargetResult Evaluate(string actorId, string cardId, int level, string targetId)
        {
            var actor = setup.Find(actorId);
            if (actor == null) return new TargetResult(TargetRejection.UnknownActor);
            var target = setup.Find(targetId);
            if (target == null) return new TargetResult(TargetRejection.UnknownTarget);
            if (!catalog.Units.TryGetValue(actor.DefinitionId, out var unit) || unit.Team != actor.Team)
                return new TargetResult(TargetRejection.InvalidUnit);
            if (cardId == null || !catalog.Cards.TryGetValue(cardId, out var card))
                return new TargetResult(TargetRejection.UnknownCard);
            if (!card.Allows(unit)) return new TargetResult(TargetRejection.CardNotAllowed);
            if (level < 1 || level > card.MaxLevel) return new TargetResult(TargetRejection.InvalidLevel);
            if (card.Effect == CardEffect.Move) return new TargetResult(TargetRejection.UnsupportedEffect);

            bool shield = card.Effect == CardEffect.Shield;
            if (shield != (actor.Team == target.Team)) return new TargetResult(TargetRejection.WrongTeam);
            var from = actor.Position;
            var to = target.Position;
            var rejection = rules.CheckRange(setup.Field, from, to, card);
            if (rejection != TargetRejection.None) return new TargetResult(rejection);

            bool Occupied(Cell cell) => setup.OccupantAt(cell, actor.Team) != Occupant.Empty;
            if (card.RequiresLineOfSight &&
                !setup.Field.HasLineOfSight(from, to, rules.CombatantsBlockSight ? Occupied : null))
                return new TargetResult(TargetRejection.BlockedSight);

            AttackSide? side = shield ? null : rules.Classify(from, to, target.Facing);
            return new TargetResult(target, FacingRules.AfterUse(actor, to, card), side, card.AtLevel(level));
        }
    }
}

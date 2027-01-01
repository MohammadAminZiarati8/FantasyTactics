using System.Collections.Generic;

namespace Game.Rules
{
    // One query receives only public unit definitions, the projected field and its scheduled turns.
    internal sealed class ThreatEstimator
    {
        private static readonly PublicAttackProfile Melee = new();
        private readonly IReadOnlyDictionary<string, UnitDefinition> units;
        private readonly MovementRules movement;
        private readonly TargetingRules targeting;
        private readonly int actionLimit;
        private readonly ThreatWeights weights;

        internal ThreatEstimator(IReadOnlyDictionary<string, UnitDefinition> units, MovementRules movement,
            TargetingRules targeting, int actionLimit, ThreatWeights weights)
        {
            this.units = units;
            this.movement = movement;
            this.targeting = targeting;
            this.actionLimit = actionLimit;
            this.weights = weights;
        }

        internal (Ratio Exposure, Ratio Threat) Estimate(BattleSetup setup, IReadOnlyList<TurnEntry> order, string enemyId)
        {
            var enemy = setup.Find(enemyId);
            Ratio exposure = 0, highestExposure = 0, threat = 0, highestThreat = 0;
            bool heroFirst = true;
            // Each survivor has one future entry, already sorted by exact readiness and FIFO registration.
            foreach (var turn in order)
            {
                if (turn.IsActive) continue;
                if (turn.CombatantId == enemyId) heroFirst = false;
                var hero = setup.Find(turn.CombatantId);
                if (hero?.Team != Team.Player) continue;
                var reach = Reach(setup, hero, enemy.Position);
                var danger = (reach * (heroFirst ? weights.HeroFirst : weights.EnemyFirst)).CappedAt(100);
                exposure += reach;
                threat += danger;
                if (reach.CompareTo(highestExposure) > 0) highestExposure = reach;
                if (danger.CompareTo(highestThreat) > 0) highestThreat = danger;
            }

            Ratio Combine(Ratio sum, Ratio highest) =>
                (highest + weights.AdditionalThreatWeight * (sum - highest)).CappedAt(100);
            return (Combine(exposure, highestExposure), Combine(threat, highestThreat));
        }

        private Ratio Reach(BattleSetup setup, Combatant hero, Cell target)
        {
            var unit = units[hero.DefinitionId];
            bool CanHit(Cell from)
            {
                if (unit.PublicAttacks.Count == 0) return Melee.Reaches(setup, targeting, hero, from, target);
                foreach (var attack in unit.PublicAttacks)
                    if (attack.Reaches(setup, targeting, hero, from, target)) return true;
                return false;
            }

            if (CanHit(hero.Position)) return weights.Immediate;
            // The hero will start a fresh turn, regardless of the evaluating enemy's remaining actions.
            if (actionLimit >= 2)
                foreach (var cell in movement.Search(setup, hero, unit.MovementRange).Destinations)
                    if (CanHit(cell)) return weights.AfterMove;
            return weights.Unreachable;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Game.Rules
{
    internal static class EnemyPositioning
    {
        // Fix one set of goals for the entire decision. Occupied cells may be transit cells only.
        internal static Movement Distances(BattleState state, ScoringRole role)
        {
            var actor = state.Active;
            var setup = state.Setup;
            var cards = PositioningCards(state, actor, role);
            var heroes = setup.Combatants.Where(c => c.Team == Team.Player).ToArray();
            var reachable = state.MovementRules.Search(setup, actor, int.MaxValue);
            var goals = new List<Cell>();
            int bestRank = 0;
            long nearest = long.MaxValue;

            foreach (var cell in reachable.Destinations.Prepend(actor.Position))
            {
                int rank = 0;
                long distance = long.MaxValue;
                foreach (var hero in heroes)
                {
                    distance = Math.Min(distance, TargetingRules.SquaredDistance(cell, hero.Position));
                    foreach (var card in cards)
                    {
                        if (state.TargetingRules.CheckReach(setup, actor, cell, hero.Position, card) != TargetRejection.None)
                            continue;
                        if (role == ScoringRole.Shooter && card.Effect == CardEffect.Ranged &&
                            FarHalf(state.TargetingRules, card, cell, hero.Position))
                            rank = 2;
                        else if (rank == 0) rank = 1;
                    }
                }
                // Compare direct distances only if no reachable attack position exists.
                if (rank < bestRank || rank == 0 && distance > nearest) continue;
                if (rank > bestRank || rank == 0 && distance < nearest) goals.Clear();
                bestRank = rank;
                nearest = distance;
                goals.Add(cell);
            }

            return state.MovementRules.Search(setup, actor, int.MaxValue, goals);
        }

        private static CardDefinition[] PositioningCards(BattleState state, Combatant actor, ScoringRole role)
        {
            var attacks = state.Catalog.Units[actor.DefinitionId].FixedCards.Select(id => state.Catalog.Cards[id])
                .Where(c => c.Effect == CardEffect.Melee || c.Effect == CardEffect.Ranged).ToArray();
            var main = attacks.Where(c => role == ScoringRole.Shooter && c.Effect == CardEffect.Ranged ||
                role == ScoringRole.Frontline && c.Effect == CardEffect.Melee).ToArray();
            if (main.Length == 0) main = attacks;
            // Cooldowns affect the approach only if every attack of this role is cooling down.
            BattleTime Delay(CardDefinition card) => state.Now.RemainingUntil(state.CardReadyAt(actor.Id, card.Id));
            var earliest = main.Min(Delay);
            return main.Where(c => Delay(c).Equals(earliest)).ToArray();
        }

        private static bool FarHalf(TargetingRules targeting, CardDefinition card, Cell from, Cell to)
        {
            long sum = (long)(card.MinRange ?? targeting.MinRange) + card.MaxRange;
            long dx = Math.Abs((long)from.X - to.X), dy = Math.Abs((long)from.Y - to.Y);
            return (card.RangeMetric ?? targeting.RangeMetric) switch
            {
                RangeMetric.Manhattan => 2 * (dx + dy) >= sum,
                RangeMetric.Chebyshev => 2 * Math.Max(dx, dy) >= sum,
                _ => 4 * (BigInteger)TargetingRules.SquaredDistance(from, to) >= (BigInteger)sum * sum
            };
        }

        // Check the ally's actual one-move reach after the step, including the new obstruction.
        internal static bool OpensWay(BattleState state, BattlePreview step)
        {
            if (state.Rules.ActionLimit < 2) return false;
            var setup = step.ProjectedSetup;
            foreach (var ally in setup.Combatants)
            {
                if (ally.Team != Team.Enemy || ally.Id == step.Command.Identity.ActorId) continue;
                var unit = state.Catalog.Units[ally.DefinitionId];
                var reach = state.MovementRules.Search(setup, ally, unit.MovementRange);
                if (!reach.CanStop(step.Origin)) continue;
                var turn = step.Order.First(t => t.CombatantId == ally.Id);
                foreach (var id in unit.FixedCards)
                {
                    if (id == unit.BasicMoveId || state.CardReadyAt(ally.Id, id).CompareTo(turn.ReadyAt) > 0) continue;
                    var card = state.Catalog.Cards[id];
                    foreach (var target in setup.Combatants)
                    {
                        bool shield = card.Effect == CardEffect.Shield;
                        if (target == ally || shield != (target.Team == ally.Team)) continue;
                        if (shield && target.Vitals.Shield == target.Vitals.ShieldLimit) continue;
                        bool Reaches(BattleSetup field, Cell cell) => state.TargetingRules.CheckReach(field, ally, cell,
                            field.Find(target.Id).Position, card) == TargetRejection.None;
                        if (!Reaches(setup, step.Origin) || Reaches(setup, ally.Position) ||
                            reach.Destinations.Any(c => !c.Equals(step.Origin) && Reaches(setup, c))) continue;

                        // Occupying an existing firing position while freeing another is only a swap.
                        var before = state.MovementRules.Search(state.Setup, ally, unit.MovementRange);
                        if (!Reaches(state.Setup, ally.Position) && !before.Destinations.Any(c => Reaches(state.Setup, c)))
                            return true;
                    }
                }
            }
            return false;
        }
    }
}

using System;
using System.Collections.Generic;

namespace Game.Rules
{
    public sealed class EnemyMoveScore
    {
        public int? DistanceBefore { get; }
        public int? DistanceAfter { get; }
        public Ratio Progress { get; }
        public Ratio BestBefore { get; }
        public Ratio BestAfter { get; }
        public Ratio Opportunity { get; }
        public Ratio SafetyBefore { get; }
        public bool OpensWay { get; }
        public bool Advances => !Progress.IsZero || !Opportunity.IsZero || OpensWay;

        internal EnemyMoveScore(int? before, int? after, int range, Ratio bestBefore, Ratio bestAfter,
            Ratio safetyBefore, bool opensWay)
        {
            DistanceBefore = before;
            DistanceAfter = after;
            if (before > after)
                Progress = new Ratio(before.Value - after.Value, Math.Max(1, Math.Min(before.Value, range))).CappedAt(1);
            BestBefore = bestBefore;
            BestAfter = bestAfter;
            Opportunity = bestAfter - bestBefore.CappedAt(bestAfter);
            SafetyBefore = safetyBefore;
            OpensWay = opensWay;
        }

        public override string ToString() =>
            $"distance={DistanceBefore}->{DistanceAfter} progress={Progress} best={BestBefore}->{BestAfter} " +
            $"opportunity={Opportunity} opensWay={OpensWay} safetyBefore={SafetyBefore}";
    }

    public readonly struct EnemyMovementHistory
    {
        public Cell? LastOrigin { get; }
        public bool RetreatedLastTurn { get; }
        public bool RetreatedThisTurn { get; }
        internal Ratio SafetyLost { get; }
        internal int StepsLost { get; }
        internal Ratio OpportunityLost { get; }

        internal EnemyMovementHistory(Cell? origin, bool last, bool current, Ratio safety, int steps, Ratio opportunity)
        {
            LastOrigin = origin;
            RetreatedLastTurn = last;
            RetreatedThisTurn = current;
            SafetyLost = safety;
            StepsLost = steps;
            OpportunityLost = opportunity;
        }

        internal EnemyMovementHistory(EnemyMovementHistory history, EnemyActionScore step)
        {
            LastOrigin = step.Preview.Origin;
            RetreatedLastTurn = history.RetreatedLastTurn;
            RetreatedThisTurn = history.RetreatedThisTurn || step.IsRetreat;
            var move = step.Move;
            SafetyLost = move.SafetyBefore - step.Safety.CappedAt(move.SafetyBefore);
            StepsLost = Math.Max(0, move.DistanceAfter - move.DistanceBefore ?? 0);
            OpportunityLost = move.BestBefore - move.BestAfter.CappedAt(move.BestBefore);
        }

        internal EnemyMovementHistory(EnemyMovementHistory history)
        {
            this = history;
            RetreatedLastTurn = history.RetreatedThisTurn;
            RetreatedThisTurn = false;
        }

        // A return that merely restores what the outward step gave up has no new tactical reason.
        internal bool NewBenefit(EnemyActionScore back)
        {
            var move = back.Move;
            return move.OpensWay || move.DistanceBefore - move.DistanceAfter > StepsLost ||
                move.Opportunity.CompareTo(OpportunityLost) > 0 ||
                back.Safety.CompareTo(move.SafetyBefore + SafetyLost) > 0;
        }
    }

    public sealed partial class BattleState
    {
        private readonly Dictionary<string, EnemyMovementHistory> movementHistory;

        public EnemyMovementHistory MovementHistory(string actorId) =>
            movementHistory.TryGetValue(actorId, out var history) ? history : default;

        // Only a committed basic move records its origin. Roll history on this unit's own turn boundary.
        private EnemyMovementHistory HistoryAfter(BattlePreview plan)
        {
            var history = MovementHistory(Active.Id);
            if (plan.CompletesTurn) return new EnemyMovementHistory(history);

            var rules = Catalog.Units[Active.DefinitionId].Scoring;
            var threats = Threats(rules);
            var best = ActionsRemaining > 1 ? BestDirectValue(rules, threats) : default;
            var distances = EnemyPositioning.Distances(this, rules.Role);
            var step = ScoreMove(plan, rules, threats, distances, best, CurrentSafety(threats));
            return new EnemyMovementHistory(history, step);
        }

        // A private query at the end of the move. No turn registration, facing prompt or history write.
        // Basic movement has zero cooldown and never advances Now or readies another card.
        private BattleState(BattleState source, BattlePreview step) : this(source)
        {
            Revision = checked(source.Revision + 2); // move and its facing confirmation
            Setup = step.ProjectedSetup;
            Performance = source.Performance;
            Random = source.Random;
            Heroes = source.Heroes;
            turns.RecordActionCost(step.TimeCost, deferEnd: true);
        }

        private Ratio CurrentSafety(ThreatEstimator threats) => 100 - threats.Estimate(Setup, Order, Active.Id).Exposure;

        private Ratio BestDirectValue(EnemyScoringRules rules, ThreatEstimator threats)
        {
            Ratio best = 0;
            foreach (var preview in EnemyCardOptions(Active, directOnly: true))
            {
                if (!IsEffective(preview)) continue;
                var value = EnemyActionScore.DirectValue(preview, rules, threats).Value;
                if (value.CompareTo(best) > 0) best = value;
            }
            return best;
        }

        private EnemyActionScore ScoreMove(BattlePreview step, EnemyScoringRules rules, ThreatEstimator threats,
            Movement distances, Ratio bestBefore, Ratio safetyBefore)
        {
            bool continues = step.ActionsRemaining > 0 && step.Outcome == BattleOutcome.Ongoing;
            var bestAfter = continues ? new BattleState(this, step).BestDirectValue(rules, threats) : default;
            var move = new EnemyMoveScore(distances.DistanceTo(step.Origin), distances.DistanceTo(step.Destination.Value),
                Catalog.Units[Active.DefinitionId].MovementRange, bestBefore, bestAfter, safetyBefore,
                EnemyPositioning.OpensWay(this, step));
            return new EnemyActionScore(step, rules, threats, move);
        }
    }
}

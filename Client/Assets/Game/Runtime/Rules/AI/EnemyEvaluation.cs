using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    public sealed class EnemyEvaluation
    {
        public IReadOnlyList<EnemyActionScore> Scores { get; }
        public IReadOnlyList<EnemyActionScore> Candidates { get; }
        public BattlePreview Forced { get; }

        internal EnemyEvaluation(List<EnemyActionScore> scores, List<EnemyActionScore> candidates, BattlePreview forced)
        {
            Scores = scores.AsReadOnly();
            Candidates = candidates.AsReadOnly();
            Forced = forced;
        }
    }

    public sealed partial class BattleState
    {
        private ThreatEstimator Threats(EnemyScoringRules rules) =>
            new(Catalog.Units, MovementRules, TargetingRules, Rules.ActionLimit, rules.Threat);

        public IReadOnlyList<EnemyActionScore> ScoreEnemyActions(EnemyScoringRules rules = null) =>
            EvaluateEnemyActions(rules).Candidates;

        // Rebuild from this revision on every query. A projected opportunity never commits a second action.
        public EnemyEvaluation EvaluateEnemyActions(EnemyScoringRules rules = null)
        {
            var legal = LegalEnemyActions();
            var scores = new List<EnemyActionScore>();
            if (legal.Count == 0) return new EnemyEvaluation(scores, scores, null);
            var unit = Catalog.Units[Active.DefinitionId];
            rules ??= unit.Scoring;
            var threats = Threats(rules);
            var direct = legal.Where(p => p.Command.Kind == CommandKind.EnemyCard)
                .ToDictionary(p => p, p => new EnemyActionScore(p, rules, threats));
            var best = direct.Values.Select(s => s.EffectValue).DefaultIfEmpty().Max();
            Movement distances = null;
            Ratio? safety = null;
            BattlePreview end = null;
            foreach (var preview in legal)
            {
                switch (preview.Command.Kind)
                {
                    case CommandKind.EnemyCard:
                        scores.Add(direct[preview]);
                        break;
                    case CommandKind.BasicMove:
                        distances ??= EnemyPositioning.Distances(this, rules.Role);
                        safety ??= CurrentSafety(threats);
                        scores.Add(ScoreMove(preview, rules, threats, distances, best, safety.Value));
                        break;
                    default:
                        end = preview;
                        break;
                }
            }

            // Defeat is the player's defeat. Removing one of several heroes does not decide the battle.
            var wins = scores.FindAll(s => s.Preview.Outcome == BattleOutcome.Defeat);
            if (wins.Count > 0) return new EnemyEvaluation(scores, wins, null);

            var candidates = ContinuingActions(scores);
            if (candidates.Count == 0) return new EnemyEvaluation(scores, candidates, end);
            if (end != null)
            {
                bool lethal = candidates.Any(s => s.Preview.Effects.Any(e => e.Removed));
                bool recovers = unit.KeyCards.Any(id => OnCooldown(Active, id) &&
                    CardReadyAt(Active.Id, id).CompareTo(end.NextTurn.ReadyAt) <= 0);
                var finish = new EnemyActionScore(end, rules, threats, readyBonus: recovers && !lethal ? 20 : 0,
                    bestForgoneValue: candidates.Max(s => s.EffectValue));
                scores.Add(finish);
                candidates.Add(finish);
            }
            return new EnemyEvaluation(scores, candidates, null);
        }

        private List<EnemyActionScore> ContinuingActions(List<EnemyActionScore> scores)
        {
            var history = MovementHistory(Active.Id);
            var options = scores.FindAll(s => s.IsUseful);
            if (history.RetreatedLastTurn && options.Any(s => !s.IsRetreat))
                options.RemoveAll(s => s.IsRetreat);

            // Without a useful continuation the free end replaces aimless moves. Only a fresh
            // turn can fall back to the closest remaining destinations.
            bool fallback = options.Count == 0 && !turns.HasActed;
            if (fallback) options = scores.FindAll(s => s.Move != null);

            if (history.LastOrigin.HasValue)
            {
                var back = options.Find(s => s.Preview.Destination.Equals(history.LastOrigin));
                if (back != null && !history.NewBenefit(back) &&
                    options.Any(s => s != back && s.FinalScore.CompareTo(back.FinalScore) >= 0))
                    options.Remove(back);
            }
            if (fallback && options.Count > 0)
            {
                var closest = options.Min(s => s.Move.DistanceAfter);
                if (closest.HasValue) options.RemoveAll(s => s.Move.DistanceAfter != closest);
            }
            return options;
        }
    }
}

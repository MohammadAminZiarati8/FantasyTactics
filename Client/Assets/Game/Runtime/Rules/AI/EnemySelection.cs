using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Game.Rules
{
    public sealed class EnemySelection
    {
        // No command is issued outside an active enemy decision. Neither field commits a change.
        public BattleCommand Command { get; }
        public BattleRandomState ProvisionalRandom { get; }
        public EnemySelectionReport Diagnostics { get; }

        internal EnemySelection(BattleCommand command, BattleRandomState random, EnemySelectionReport report)
        {
            Command = command;
            ProvisionalRandom = random;
            Diagnostics = report;
            if (report != null) report.Selected = command;
        }
    }

    public sealed class EnemyDraw
    {
        public Ratio Top { get; }
        public IReadOnlyList<(EnemyActionScore Option, Ratio Weight)> Entries { get; }
        public Ratio TotalWeight { get; }
        public Ratio? Roll { get; }
        public EnemyActionScore Selected { get; }

        internal EnemyDraw(EnemyActionScore[] options, Ratio lower, EnemySelectionRules rules, BattleRandomStream ai)
        {
            Top = options.Max(s => s.FinalScore);
            if (options.Length == 1)
            {
                Selected = options[0];
                TotalWeight = rules.MaxWeight;
                Entries = Array.AsReadOnly(new[] { (Selected, TotalWeight) });
                return;
            }

            // The least common denominator makes each weight an exact integer count. Its
            // value and the order of the intervals are part of the deterministic draw.
            var scale = BigInteger.One;
            var entries = new (EnemyActionScore Option, Ratio Weight)[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                var weight = rules.Weight(options[i].FinalScore, lower, Top);
                entries[i] = (options[i], weight);
                var denominator = weight.Denominator;
                scale = scale / BigInteger.GreatestCommonDivisor(scale, denominator) * denominator;
            }
            Entries = Array.AsReadOnly(entries);
            BigInteger Tickets(Ratio weight) => weight.Numerator * (scale / weight.Denominator);
            var total = BigInteger.Zero;
            foreach (var entry in entries) total += Tickets(entry.Weight);
            var ticket = ai.NextBelow(total);
            TotalWeight = new Ratio(total, scale);
            Roll = new Ratio(ticket, scale);
            foreach (var entry in entries)
            {
                ticket -= Tickets(entry.Weight);
                if (ticket.Sign < 0)
                {
                    Selected = entry.Option;
                    return;
                }
            }
            throw new InvalidOperationException("Draw exceeded its weight total.");
        }
    }

    public sealed partial class BattleState
    {
        public EnemySelection SelectEnemyAction(EnemySelectionRules rules = null,
            EnemyScoringRules scoring = null, bool diagnostics = false)
        {
            rules ??= EnemySelectionRules.Default;
            var report = diagnostics ? new EnemySelectionReport(Current, Now, rules) : null;
            var evaluation = EvaluateEnemyActions(scoring, report);
            if (report != null) report.Scores = evaluation.Scores;
            if (evaluation.Candidates.Count == 0)
                return new EnemySelection(evaluation.Forced?.Command, Random, report);

            var best = evaluation.Candidates.Max(s => s.FinalScore);
            var lower = best * (1 - rules.ChoiceWindow);
            if (report != null)
            {
                report.LowerBound = lower;
                foreach (var score in evaluation.Candidates)
                    if (score.FinalScore.CompareTo(lower) < 0) report.Exclude(score, EnemyExclusion.BelowBound);
            }

            // P23 already supplies a single path per destination. Each fixed card currently
            // has one use (command kind) and no equipment slot. Keep end-of-turn last.
            var eligible = evaluation.Candidates.Where(s => s.FinalScore.CompareTo(lower) >= 0)
                .OrderBy(s => s.Preview.Command.Kind == CommandKind.EndTurn)
                .ThenBy(s => s.Preview.Command.FixedCardId, StringComparer.Ordinal)
                .ThenBy(s => s.Preview.Command.Kind)
                .ThenBy(s => s.Preview.Command.TargetId, StringComparer.Ordinal)
                .ThenBy(s => s.Preview.Destination?.Y)
                .ThenBy(s => s.Preview.Destination?.X)
                .ToArray();
            var representatives = eligible.GroupBy(s => s.Preview.Command.FixedCardId, StringComparer.Ordinal)
                .Select(group => group.OrderByDescending(s => s.FinalScore).First()).ToArray();

            var trial = BattleRandom.Restore(Random);
            var cards = new EnemyDraw(representatives, lower, rules, trial.Ai);
            if (report != null) report.Cards = cards;
            var chosen = cards.Selected.Preview.Command;
            if (chosen.Kind != CommandKind.EndTurn)
            {
                var options = eligible.Where(s => s.Preview.Command.FixedCardId == chosen.FixedCardId).ToArray();
                var targets = new EnemyDraw(options, lower, rules, trial.Ai);
                if (report != null) report.Targets = targets;
                chosen = targets.Selected.Preview.Command;
            }
            return new EnemySelection(chosen, trial.Capture(), report);
        }
    }
}

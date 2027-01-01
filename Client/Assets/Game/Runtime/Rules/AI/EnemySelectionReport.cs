using System.Collections.Generic;
using System.Text;

namespace Game.Rules
{
    public enum EnemyExclusion
    {
        None, NoBenefit, RepeatedRetreat, ReturnWithoutBenefit, FartherFallback, WinningActionAvailable, BelowBound
    }

    // Only public previews, scores and the two completed draws. No battle state or RNG is retained.
    public sealed class EnemySelectionReport
    {
        private readonly Dictionary<EnemyActionScore, EnemyExclusion> exclusions = new();

        public CommandIdentity Identity { get; }
        public BattleTime Time { get; }
        public EnemySelectionRules Rules { get; }
        public ScoringRole? Role { get; internal set; }
        public IReadOnlyList<EnemyActionScore> Scores { get; internal set; }
        public bool EndSuppressedByWin { get; internal set; }
        public Ratio? LowerBound { get; internal set; }
        public EnemyDraw Cards { get; internal set; }
        public EnemyDraw Targets { get; internal set; }
        public BattleCommand Selected { get; internal set; }

        internal EnemySelectionReport(CommandIdentity identity, BattleTime time, EnemySelectionRules rules)
        {
            Identity = identity;
            Time = time;
            Rules = rules;
        }

        internal void Exclude(EnemyActionScore score, EnemyExclusion reason) => exclusions.Add(score, reason);

        public EnemyExclusion ExclusionOf(EnemyActionScore score) =>
            exclusions.TryGetValue(score, out var reason) ? reason : EnemyExclusion.None;

        private static string Label(BattleCommand command) => command?.Kind switch
        {
            CommandKind.EnemyCard => $"{command.FixedCardId}->{command.TargetId}",
            CommandKind.BasicMove => $"{command.FixedCardId}->{command.Destination}",
            _ => command?.Kind.ToString() ?? "none"
        };

        public override string ToString()
        {
            var text = new StringBuilder();
            text.AppendLine($"t={Time} actor={Identity.ActorId} revision={Identity.Revision} role={Role} " +
                $"version={Rules.Version} window={Rules.ChoiceWindow} weights={Rules.MinWeight}..{Rules.MaxWeight}");
            foreach (var score in Scores)
            {
                text.Append(score);
                var reason = ExclusionOf(score);
                if (reason != EnemyExclusion.None) text.Append($" excluded={reason} weight=0");
                text.AppendLine();
            }
            if (EndSuppressedByWin) text.AppendLine("EndTurn excluded=WinningActionAvailable");
            if (LowerBound.HasValue) text.AppendLine($"lower={LowerBound}");

            void AppendDraw(string name, EnemyDraw draw)
            {
                if (draw == null) return;
                var roll = draw.Roll?.ToString() ?? "skipped";
                text.AppendLine($"{name} top={draw.Top} total={draw.TotalWeight} roll={roll}");
                foreach (var (option, weight) in draw.Entries)
                    text.AppendLine($"  {Label(option.Preview.Command)} score={option.FinalScore} " +
                        $"weight={weight} probability={weight / draw.TotalWeight}");
                text.AppendLine($"  chosen={Label(draw.Selected.Preview.Command)}");
            }

            AppendDraw("cards", Cards);
            AppendDraw("targets", Targets);
            return text.Append($"selected={Label(Selected)}").ToString();
        }
    }
}

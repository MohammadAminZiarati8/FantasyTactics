namespace Game.Rules
{
    public sealed class EnemyActionScore
    {
        public BattlePreview Preview { get; }
        public EnemyScoringRules Rules { get; }
        public ScoreWeights Weights { get; }
        public Ratio DamageValue { get; }
        public Ratio BaseShieldValue { get; }
        public Ratio RecipientThreat { get; }
        public Ratio EffectValue { get; }
        public Ratio Safety { get; }
        public Ratio SpeedScore { get; }
        public Ratio OrderScore { get; }
        public Ratio Timing { get; }
        public Ratio FinalScore { get; }
        public EnemyMoveScore Move { get; }
        public bool IsRetreat => Move != null && !Move.Advances && Safety.CompareTo(Move.SafetyBefore) > 0;
        public bool IsUseful => Move == null ? Preview.Command.Kind == CommandKind.EndTurn ||
            BattleState.IsEffective(Preview) : Move.Advances || IsRetreat;
        public Ratio ReadyBonus { get; }
        public Ratio BestForgoneValue { get; }

        internal EnemyActionScore(BattlePreview preview, EnemyScoringRules rules, ThreatEstimator threats,
            EnemyMoveScore move = null, Ratio readyBonus = default, Ratio bestForgoneValue = default)
        {
            Preview = preview;
            Rules = rules;
            var field = preview.ProjectedSetup;
            Move = move;
            ReadyBonus = readyBonus;
            BestForgoneValue = bestForgoneValue;
            var actor = threats.Estimate(field, preview.Order, preview.Command.Identity.ActorId);
            Safety = 100 - actor.Exposure;
            (SpeedScore, OrderScore) = TimeComponents(preview, rules.ReferenceDelay);
            Timing = (SpeedScore * rules.SpeedWeight + OrderScore * rules.OrderWeight) /
                (rules.SpeedWeight + rules.OrderWeight);

            if (move != null)
            {
                Weights = rules.Move;
                EffectValue = (rules.ProgressValue * move.Progress + rules.OpportunityWeight * move.Opportunity)
                    .CappedAt(100);
            }
            else if (preview.Command.Kind == CommandKind.EndTurn)
            {
                Weights = rules.EndTurn;
                EffectValue = readyBonus - bestForgoneValue.CappedAt(readyBonus);
            }
            else
            {
                Weights = preview.Effects[0].Effect == CardEffect.Shield ? rules.Shield : rules.Attack;
                (EffectValue, DamageValue, BaseShieldValue, RecipientThreat) = DirectValue(preview, rules, threats, actor.Threat);
            }
            FinalScore = Weights.Combine(EffectValue, Safety, Timing);
        }

        // A follow-up pays its own cost for shield threat, but contributes no safety or timing score.
        internal static (Ratio Value, Ratio Damage, Ratio Shield, Ratio Threat) DirectValue(
            BattlePreview preview, EnemyScoringRules rules, ThreatEstimator threats, Ratio? actorThreat = null)
        {
            var effect = preview.Effects[0];
            if (effect.Effect != CardEffect.Shield)
            {
                var damage = effect.HpDamage + effect.ShieldAbsorbed * rules.ShieldDamageWeight;
                return (effect.Removed ? rules.LethalValue : NonLethalValue(effect, damage, rules), damage, 0, 0);
            }

            bool self = effect.TargetId == effect.ActorId;
            var threat = self && actorThreat.HasValue ? actorThreat.Value :
                threats.Estimate(preview.ProjectedSetup, preview.Order, effect.TargetId).Threat;
            var grant = effect.ShieldGained * rules.ShieldGrantWeight;
            var factor = 1 - rules.ShieldThreatWeight + rules.ShieldThreatWeight * threat / 100;
            var shield = (grant * factor).CappedAt(100);
            return (self ? (shield * rules.SelfShieldWeight).CappedAt(100) : shield, 0, grant, threat);
        }

        private static Ratio NonLethalValue(ResolvedEffect effect, Ratio damage, EnemyScoringRules rules)
        {
            var before = effect.Before;
            var shield = effect.BypassShield ? 0 : before.Shield;
            var currentBase = before.Hp + shield * rules.ShieldDamageWeight;
            var maxScore = (100 * damage / before.MaxHp).CappedAt(100);
            var currentScore = 100 * damage / currentBase;
            return (maxScore * rules.MaxHpWeight + currentScore * rules.CurrentHpWeight) /
                (rules.MaxHpWeight + rules.CurrentHpWeight);
        }

        private static (Ratio Speed, Ratio Order) TimeComponents(BattlePreview preview, Ratio referenceDelay)
        {
            if (preview.QueuePosition == 0) return default;
            int heroes = 0, after = 0;
            for (int i = 1; i < preview.Order.Count; i++)
            {
                if (preview.ProjectedSetup.Find(preview.Order[i].CombatantId)?.Team != Team.Player) continue;
                heroes++;
                if (i > preview.QueuePosition) after++;
            }
            if (heroes == 0) return default;
            // Remaining includes the effective costs already paid this turn and the proposed card.
            var delay = preview.NextTurn.Remaining.Value;
            var speed = 100 * (1 - (delay / referenceDelay).CappedAt(1));
            return (speed, 100 * new Ratio(after, heroes));
        }

        public override string ToString()
        {
            var command = Preview.Command;
            var details = command.Kind switch
            {
                CommandKind.BasicMove => $"{command.FixedCardId}->{command.Destination} {Move} facing={Preview.SuggestedFacing}",
                CommandKind.EndTurn => $"end readyBonus={ReadyBonus} forgone={BestForgoneValue}",
                _ => $"{command.FixedCardId}->{command.TargetId} " + (Preview.Effects[0].Effect == CardEffect.Shield
                    ? $"baseShield={BaseShieldValue} threat={RecipientThreat}"
                    : $"damage={DamageValue} lethal={Preview.Effects[0].Removed}")
            };
            var ready = Preview.QueuePosition == 0 ? "-" : Preview.NextTurn.ReadyAt.ToString();
            return $"{command.Identity.ActorId} {details} effect={EffectValue} " +
                $"safety={Safety} ready={ready} timing={Timing} (speed={SpeedScore}, order={OrderScore}) " +
                $"weights={Weights} score={FinalScore}";
        }
    }
}

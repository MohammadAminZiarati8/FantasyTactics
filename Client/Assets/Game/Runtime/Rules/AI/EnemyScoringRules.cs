using System;

namespace Game.Rules
{
    public sealed class ScoreWeights
    {
        public Ratio Effect { get; }
        public Ratio Safety { get; }
        public Ratio Timing { get; }

        public ScoreWeights(Ratio effect, Ratio safety, Ratio timing)
        {
            if ((effect + safety + timing).IsZero) throw new ArgumentException("At least one weight must be positive.");
            Effect = effect;
            Safety = safety;
            Timing = timing;
        }

        public Ratio Combine(Ratio effect, Ratio safety, Ratio timing) =>
            (effect * Effect + safety * Safety + timing * Timing) / (Effect + Safety + Timing);

        public override string ToString() => $"({Effect}, {Safety}, {Timing})";
    }

    public sealed class ThreatWeights
    {
        public Ratio Immediate { get; }
        public Ratio AfterMove { get; }
        public Ratio Unreachable { get; }
        public Ratio HeroFirst { get; }
        public Ratio EnemyFirst { get; }
        public Ratio AdditionalThreatWeight { get; }

        public ThreatWeights(Ratio? immediate = null, Ratio? afterMove = null, Ratio? unreachable = null,
            Ratio? heroFirst = null, Ratio? enemyFirst = null, Ratio? additionalThreatWeight = null)
        {
            Immediate = immediate ?? 100;
            AfterMove = afterMove ?? 50;
            Unreachable = unreachable ?? 0;
            if (Immediate.CompareTo(100) > 0 || AfterMove.CompareTo(100) > 0 || Unreachable.CompareTo(100) > 0)
                throw new ArgumentException("Base threat scores must be in [0, 100].");
            HeroFirst = heroFirst ?? 1;
            EnemyFirst = enemyFirst ?? new Ratio(1, 2);
            AdditionalThreatWeight = additionalThreatWeight ?? new Ratio(1, 2);
        }
    }

    public enum ScoringRole { Standard, Shooter, Agile, Protector, Frontline }

    public sealed class EnemyScoringRules
    {
        public ScoringRole Role { get; }
        public ScoreWeights Move { get; }
        public ScoreWeights EndTurn { get; }
        public Ratio ProgressValue { get; }
        public Ratio OpportunityWeight { get; }
        public ScoreWeights Attack { get; }
        public ScoreWeights Shield { get; }
        public Ratio ShieldDamageWeight { get; }
        public Ratio LethalValue { get; }
        public Ratio MaxHpWeight { get; }
        public Ratio CurrentHpWeight { get; }
        public Ratio ShieldGrantWeight { get; }
        public Ratio ShieldThreatWeight { get; }
        public Ratio SelfShieldWeight { get; }
        public ThreatWeights Threat { get; }
        public Ratio ReferenceDelay { get; }
        public Ratio SpeedWeight { get; }
        public Ratio OrderWeight { get; }

        public EnemyScoringRules(ScoringRole role = ScoringRole.Standard,
            ScoreWeights attack = null, ScoreWeights shield = null,
            Ratio? shieldDamageWeight = null, Ratio? lethalValue = null,
            Ratio? maxHpWeight = null, Ratio? currentHpWeight = null,
            Ratio? shieldGrantWeight = null, Ratio? shieldThreatWeight = null, Ratio? selfShieldWeight = null,
            ThreatWeights threat = null, Ratio? referenceDelay = null, Ratio? speedWeight = null, Ratio? orderWeight = null,
            ScoreWeights move = null, ScoreWeights endTurn = null, Ratio? progressValue = null, Ratio? opportunityWeight = null)
        {
            if (!Enum.IsDefined(typeof(ScoringRole), role)) throw new ArgumentOutOfRangeException(nameof(role));
            Role = role;
            Move = move ?? role switch
            {
                ScoringRole.Frontline or ScoringRole.Protector => new ScoreWeights(80, 10, 10),
                ScoringRole.Shooter => new ScoreWeights(60, 30, 10),
                _ => new ScoreWeights(70, 20, 10)
            };
            EndTurn = endTurn ?? new ScoreWeights(70, 10, 20);
            ProgressValue = progressValue ?? 25;
            OpportunityWeight = opportunityWeight ?? (role == ScoringRole.Agile ? new Ratio(3, 5) : new Ratio(1, 2));
            Attack = attack ?? (role == ScoringRole.Shooter ? new ScoreWeights(65, 20, 15) : new ScoreWeights(75, 10, 15));
            Shield = shield ?? new ScoreWeights(75, 15, 10);
            ShieldDamageWeight = shieldDamageWeight ?? new Ratio(3, 4);
            LethalValue = lethalValue ?? 100;
            MaxHpWeight = maxHpWeight ?? (role == ScoringRole.Agile ? 20 : 50);
            CurrentHpWeight = currentHpWeight ?? (role == ScoringRole.Agile ? 80 : 50);
            ShieldGrantWeight = shieldGrantWeight ?? new Ratio(3, 4);
            ShieldThreatWeight = shieldThreatWeight ?? new Ratio(1, 2);
            SelfShieldWeight = selfShieldWeight ?? (role == ScoringRole.Protector ? new Ratio(4, 5) : 1);
            Threat = threat ?? new ThreatWeights();
            ReferenceDelay = referenceDelay ?? 10;
            SpeedWeight = speedWeight ?? 1;
            OrderWeight = orderWeight ?? 1;

            if (LethalValue.CompareTo(100) > 0) throw new ArgumentOutOfRangeException(nameof(lethalValue));
            if (ShieldThreatWeight.CompareTo(1) > 0) throw new ArgumentOutOfRangeException(nameof(shieldThreatWeight));
            if (ReferenceDelay.IsZero) throw new ArgumentOutOfRangeException(nameof(referenceDelay));
            if ((MaxHpWeight + CurrentHpWeight).IsZero || (SpeedWeight + OrderWeight).IsZero)
                throw new ArgumentException("Each weighted mean needs at least one positive weight.");
        }
    }
}

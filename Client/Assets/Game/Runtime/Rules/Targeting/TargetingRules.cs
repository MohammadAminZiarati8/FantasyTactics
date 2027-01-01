using System;

namespace Game.Rules
{
    public sealed class TargetingRules
    {
        public MeleePattern MeleePattern { get; }
        public RangeMetric RangeMetric { get; }
        public int MinRange { get; }
        public bool CombatantsBlockSight { get; }
        public bool IncludeRearDiagonals { get; }
        public int RearArcDegrees { get; }
        private readonly decimal rearCosine;

        public TargetingRules(MeleePattern meleePattern = MeleePattern.Adjacent,
            RangeMetric rangeMetric = RangeMetric.Euclidean, int minRange = 1, bool combatantsBlockSight = false,
            bool includeRearDiagonals = true, int rearArcDegrees = 90)
        {
            if (!Enum.IsDefined(typeof(MeleePattern), meleePattern))
                throw new ArgumentOutOfRangeException(nameof(meleePattern));
            if (!Enum.IsDefined(typeof(RangeMetric), rangeMetric))
                throw new ArgumentOutOfRangeException(nameof(rangeMetric));
            if (minRange < 1) throw new ArgumentOutOfRangeException(nameof(minRange));
            if (rearArcDegrees < 1 || rearArcDegrees > 180)
                throw new ArgumentOutOfRangeException(nameof(rearArcDegrees));
            MeleePattern = meleePattern;
            RangeMetric = rangeMetric;
            MinRange = minRange;
            CombatantsBlockSight = combatantsBlockSight;
            IncludeRearDiagonals = includeRearDiagonals;
            RearArcDegrees = rearArcDegrees;
            rearCosine = Cosine(rearArcDegrees);
        }

        // Geometry only, including empty cells. Team, access and line of sight are checked by TargetingQuery.
        public TargetRejection CheckRange(Battlefield field, Cell from, Cell to, CardDefinition card)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (card == null) return TargetRejection.UnknownCard;
            if (!field.Contains(from) || !field.Contains(to)) return TargetRejection.OutsideField;
            if (card.Effect == CardEffect.Move) return TargetRejection.UnsupportedEffect;
            return CheckRange(from, to, card.Effect == CardEffect.Melee ? card.MeleePattern ?? MeleePattern : null,
                card.MinRange ?? MinRange, card.MaxRange, card.RangeMetric ?? RangeMetric);
        }

        // Both actual cards and public attack profiles use this geometry on in-bounds cells.
        internal static TargetRejection CheckRange(Cell from, Cell to, MeleePattern? melee,
            long min, long max, RangeMetric metric)
        {
            long x = Math.Abs((long)to.X - from.X);
            long y = Math.Abs((long)to.Y - from.Y);
            if (melee.HasValue)
            {
                if (from.Equals(to)) return TargetRejection.TooClose;
                // The effective pattern replaces the entire melee footprint, including its reach.
                bool inside = melee.Value switch
                {
                    MeleePattern.Adjacent => Battlefield.Adjacent(from, to),
                    MeleePattern.Orthogonal => x + y == 1,
                    MeleePattern.StraightTwo => (x == 0 || y == 0) && x + y <= 2,
                    _ => false
                };
                return inside ? TargetRejection.None : TargetRejection.OutOfRange;
            }

            if (min > max) return TargetRejection.InvalidRange;
            long distance;
            switch (metric)
            {
                case RangeMetric.Manhattan: distance = x + y; break;
                case RangeMetric.Chebyshev: distance = Math.Max(x, y); break;
                default:
                    distance = SquaredDistance(from, to);
                    min *= min;
                    max *= max;
                    break;
            }
            if (distance < min) return TargetRejection.TooClose;
            return distance <= max ? TargetRejection.None : TargetRejection.OutOfRange;
        }

        internal TargetRejection CheckReach(BattleSetup setup, Combatant actor, Cell from, Cell to, CardDefinition card)
        {
            var rejection = CheckRange(setup.Field, from, to, card);
            if (rejection != TargetRejection.None) return rejection;
            return card.RequiresLineOfSight && !HasLineOfSight(setup, actor, from, to)
                ? TargetRejection.BlockedSight : TargetRejection.None;
        }

        internal bool HasLineOfSight(BattleSetup setup, Combatant actor, Cell from, Cell to)
        {
            // A hypothetical move vacates the attacker's old cell. The ray excludes its endpoints.
            bool Occupied(Cell cell) => !cell.Equals(actor.Position) &&
                setup.OccupantAt(cell, actor.Team) != Occupant.Empty;
            return setup.Field.HasLineOfSight(from, to, CombatantsBlockSight ? Occupied : null);
        }

        // Both cells are on the board, so even the sum of two squared differences fits in Int64.
        internal static long SquaredDistance(Cell a, Cell b)
        {
            long x = (long)a.X - b.X, y = (long)a.Y - b.Y;
            return checked(x * x + y * y);
        }

        public AttackSide Classify(Cell attacker, Cell defender, Facing defenderFacing)
        {
            if (attacker.Equals(defender)) throw new ArgumentException("An attack needs distinct cells.");
            long dx = (long)attacker.X - defender.X, dy = (long)attacker.Y - defender.Y;
            // Rotate the offset into the defender's frame. Positive depth points behind the defender.
            var (depth, lateral) = defenderFacing switch
            {
                Facing.North => (dy, Math.Abs(dx)),
                Facing.East => (-dx, Math.Abs(dy)),
                Facing.South => (-dy, Math.Abs(dx)),
                Facing.West => (dx, Math.Abs(dy)),
                _ => throw new ArgumentOutOfRangeException(nameof(defenderFacing))
            };
            if (Battlefield.Adjacent(attacker, defender))
            {
                if (depth < 0) return AttackSide.Front;
                return depth > 0 && (lateral == 0 || IncludeRearDiagonals) ? AttackSide.Rear : AttackSide.Flank;
            }
            if (-depth >= lateral) return AttackSide.Front;
            if (depth < 0) return AttackSide.Flank;
            if (RearArcDegrees == 90) return depth >= lateral ? AttackSide.Rear : AttackSide.Flank;

            // Compare cos(2 * offset) with cos(full arc), without normalizing the vector or measuring angles.
            decimal d2 = (decimal)depth * depth, l2 = (decimal)lateral * lateral;
            return d2 - l2 >= rearCosine * (d2 + l2) ? AttackSide.Rear : AttackSide.Flank;
        }

        // Computed once per configuration. Use decimal arithmetic for reproducible nonstandard arcs.
        private static decimal Cosine(int degrees)
        {
            if (degrees > 90) return -Cosine(180 - degrees);
            if (degrees == 90) return 0;
            if (degrees == 60) return 0.5m;
            const decimal pi = 3.1415926535897932384626433833m;
            decimal angle = pi * degrees / 180;
            decimal sum = 1, term = 1;
            // On [0, pi/2] the next Taylor term after degree 36 is below decimal precision.
            for (int n = 2; n <= 36; n += 2)
            {
                term *= -angle * angle / (n * (n - 1));
                sum += term;
            }
            return sum;
        }
    }
}

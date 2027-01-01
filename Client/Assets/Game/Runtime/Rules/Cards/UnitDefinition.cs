using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    // One definition per hero or enemy type. Enemy spawn IDs and cells belong to the battlefield.
    public sealed class UnitDefinition
    {
        public string Id { get; }
        public Team Team { get; }
        public Facing Facing { get; }
        public Vitals Vitals { get; }
        internal int ShieldPercent { get; }
        public int Speed { get; }
        public int MovementRange { get; }
        public IReadOnlyList<string> Tags { get; }
        public IReadOnlyList<string> FixedCards { get; }
        public IReadOnlyList<string> KeyCards { get; }
        public string BasicMoveId { get; }
        public IReadOnlyList<PublicAttackProfile> PublicAttacks { get; }
        public EnemyScoringRules Scoring { get; }

        public UnitDefinition(string id, Team team, Facing facing, int hp, int speed = 100,
            int movementRange = 3, int shieldPercent = 50, IEnumerable<string> tags = null,
            IEnumerable<string> fixedCards = null, string basicMoveId = null,
            IEnumerable<PublicAttackProfile> publicAttacks = null, EnemyScoringRules scoring = null,
            IEnumerable<string> keyCards = null)
        {
            Id = BattleCatalog.Identifier(id);
            if (!Enum.IsDefined(typeof(Team), team) || !Enum.IsDefined(typeof(Facing), facing))
                throw new ArgumentException($"Unknown team or facing for '{id}'.");
            if (speed <= 0 || movementRange <= 0)
                throw new ArgumentException($"Invalid speed or movement range for '{id}'.");
            Team = team;
            Facing = facing;
            Vitals = Vitals.Full(hp, shieldPercent);
            ShieldPercent = shieldPercent;
            Speed = speed;
            MovementRange = movementRange;
            Tags = Identifiers(tags);
            FixedCards = Identifiers(fixedCards);
            KeyCards = Identifiers(keyCards);
            foreach (var key in KeyCards)
                if (!FixedCards.Contains(key) || key == basicMoveId)
                    throw new ArgumentException($"Invalid key card '{key}' for '{id}'.");
            PublicAttacks = Array.AsReadOnly(publicAttacks?.ToArray() ?? Array.Empty<PublicAttackProfile>());
            if (team == Team.Enemy)
            {
                if (PublicAttacks.Count != 0) throw new ArgumentException("Only heroes need public attack profiles.");
                Scoring = scoring ?? new EnemyScoringRules();
                if (!FixedCards.Contains(basicMoveId))
                    throw new ArgumentException($"Missing basic move for '{id}'.");
                BasicMoveId = basicMoveId;
            }
            else
            {
                if (FixedCards.Count != 0 || basicMoveId != null || scoring != null)
                    throw new ArgumentException($"A hero cannot have enemy settings: '{id}'.");
                if (PublicAttacks.Contains(null)) throw new ArgumentException($"Invalid public attack for '{id}'.");
            }
        }

        private static IReadOnlyList<string> Identifiers(IEnumerable<string> ids)
        {
            var values = ids?.Select(BattleCatalog.Identifier).ToArray() ?? Array.Empty<string>();
            if (values.Distinct().Count() != values.Length)
                throw new ArgumentException("Repeated unit tag or fixed card ID.");
            return Array.AsReadOnly(values);
        }
    }
}

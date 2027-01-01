using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    // Supplied by the caller for this accepted start. Rules owns no account history.
    public sealed class TutorialStart
    {
        public string MissionId { get; }
        public bool FirstConfirmedM1Start { get; }
        public TutorialConfig Config { get; }

        public TutorialStart(string missionId, bool firstConfirmedM1Start = false, TutorialConfig config = null)
        {
            MissionId = BattleCatalog.Identifier(missionId);
            FirstConfirmedM1Start = firstConfirmedM1Start;
            Config = config;
        }
    }

    public sealed class TutorialConfig
    {
        public string MissionId { get; }
        public int Version { get; }
        public IReadOnlyList<TutorialCandidate> Candidates { get; }

        public TutorialConfig(string missionId, int version, IEnumerable<TutorialCandidate> candidates)
        {
            MissionId = BattleCatalog.Identifier(missionId);
            if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
            Version = version;
            var ordered = candidates?.ToArray() ?? throw new ArgumentNullException(nameof(candidates));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in ordered)
                if (candidate == null || !ids.Add(candidate.Id))
                    throw new ArgumentException("Missing or repeated tutorial candidate.", nameof(candidates));
            Candidates = Array.AsReadOnly(ordered);
        }
    }

    public sealed class TutorialCandidate
    {
        public string Id { get; }
        public string HeroId { get; }
        public string MoveCardId { get; }
        public string AttackCardId { get; }
        public Cell Destination { get; }
        public string TargetId { get; }

        public TutorialCandidate(string id, string moveCardId, string attackCardId, Cell destination,
            string targetId, string heroId = null)
        {
            Id = BattleCatalog.Identifier(id);
            HeroId = heroId == null ? null : BattleCatalog.Identifier(heroId);
            MoveCardId = BattleCatalog.Identifier(moveCardId);
            AttackCardId = BattleCatalog.Identifier(attackCardId);
            Destination = destination;
            TargetId = BattleCatalog.Identifier(targetId);
        }
    }
}

using System.Linq;

namespace Game.Rules
{
    public enum BattleOutcome { Ongoing, Victory, Defeat }

    internal static class Elimination
    {
        internal static BattleOutcome Evaluate(BattleSetup setup)
        {
            if (!setup.Combatants.Any(c => c.Team == Team.Player)) return BattleOutcome.Defeat;
            if (!setup.Combatants.Any(c => c.Team == Team.Enemy)) return BattleOutcome.Victory;
            return BattleOutcome.Ongoing;
        }
    }

    public readonly struct BattlePerformance
    {
        public long PlayerCardPlays { get; }
        public int DefeatedEnemies { get; }
        public BattleOutcome Outcome { get; }

        internal BattlePerformance(long playerCardPlays, BattleSetup setup, BattleOutcome outcome)
        {
            PlayerCardPlays = playerCardPlays;
            // Each deployment has exactly one participant, even when several share a definition.
            DefeatedEnemies = setup.Participants.Count(c => c.Team == Team.Enemy && !c.Vitals.IsAlive);
            Outcome = outcome;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Game.App")]

namespace Game.Rules
{
    public sealed partial class BattleState
    {
        internal ulong NextRegistration => (ulong)turns.LastRegistration + 1;

        // A checkpoint is already dealt and scheduled. No command, selection or random stream runs here.
        internal BattleState(string id, long revision, BattleSetup setup, BattleCatalog catalog, string leader,
            MovementRules movement, TargetingRules targeting, TurnQueue queue, Facing? pending,
            Dictionary<string, CardZones> heroes, BattleRandomState random, TutorialOpening opening,
            Dictionary<(string, string), BattleTime> cooldowns, Dictionary<string, EnemyMovementHistory> history,
            long plays, EnemySelectionRules selection)
        {
            Id = BattleCatalog.Identifier(id);
            Revision = revision;
            Setup = setup;
            Catalog = catalog;
            LeaderId = leader;
            MovementRules = movement;
            TargetingRules = targeting;
            selectionRules = selection;
            turns = queue;
            PendingFacing = pending;
            Heroes = new ReadOnlyDictionary<string, CardZones>(heroes);
            Random = random;
            Opening = opening;
            readyAt = cooldowns;
            movementHistory = history;
            Performance = new BattlePerformance(plays, setup, Elimination.Evaluate(setup));

            if (revision < 0 || plays < 0 || plays > revision || turns.ExchangesUsed < 0 ||
                turns.ExchangesUsed > Rules.MaxExchanges || ActionsRemaining < 0 || ActionsRemaining > Rules.ActionLimit)
                throw new ArgumentException("Invalid battle counters.");
            if (Outcome != BattleOutcome.Ongoing)
            {
                if (Order.Count != 0 || ActionsRemaining != 0 || pending.HasValue)
                    throw new ArgumentException("Completed battle still has an active turn.");
                return;
            }

            var living = new HashSet<string>(Setup.Combatants.Select(c => c.Id));
            if (Active == null || Order.Count != living.Count || !living.SetEquals(Order.Select(e => e.CombatantId)) ||
                !Order[0].ReadyAt.Equals(Now) || (!pending.HasValue && ActionsRemaining == 0) ||
                (Active.Team == Team.Enemy && ExchangesUsed != 0))
                throw new ArgumentException("Invalid active turn or living roster.");
            if (pending.HasValue && (!turns.HasActed || pending != Active.Facing ||
                pending != FacingRules.SuggestAfterMove(Setup, turns, Active.Id, Active.Position)))
                throw new ArgumentException("Invalid pending facing.");
        }
    }
}

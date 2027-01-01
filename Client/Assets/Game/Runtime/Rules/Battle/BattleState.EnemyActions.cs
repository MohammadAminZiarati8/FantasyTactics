using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Rules
{
    public sealed partial class BattleState
    {
        // Return executable previews without selecting or advancing the turn. Facing is a separate phase.
        public IReadOnlyList<BattlePreview> LegalEnemyActions()
        {
            var actor = Active;
            if (Phase != BattlePhase.AwaitingCommand || actor?.Team != Team.Enemy || ActionsRemaining == 0)
                return Array.Empty<BattlePreview>();

            var options = EnemyCardOptions(actor).ToList();
            if (turns.HasActed || !options.Any(IsEffective))
            {
                var end = Preview(turns.HasActed ? BattleCommand.EndTurn(Current) : BattleCommand.ForcedWait(Current));
                if (end.IsValid) options.Add(end);
            }
            return options.AsReadOnly();
        }

        internal static bool IsEffective(BattlePreview preview) => preview.Command.Kind == CommandKind.BasicMove ||
            preview.Effects.Any(e => e.HpDamage > 0 || e.ShieldAbsorbed > 0 || e.ShieldGained > 0);

        private IEnumerable<BattlePreview> EnemyCardOptions(Combatant actor, bool directOnly = false)
        {
            var unit = Catalog.Units[actor.DefinitionId];
            var targets = Setup.Combatants.OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
            foreach (var id in unit.FixedCards.OrderBy(id => id, StringComparer.Ordinal))
            {
                if (id == unit.BasicMoveId)
                {
                    if (directOnly) continue;
                    // One shared search gives each destination its first shortest path.
                    var moves = MovementRules.Search(Setup, actor, unit.MovementRange);
                    foreach (var cell in moves.Destinations.OrderBy(c => c.Y).ThenBy(c => c.X))
                    {
                        var move = Preview(BattleCommand.BasicMove(Current, id, cell), moves);
                        if (move.IsValid) yield return move;
                    }
                    continue;
                }

                if (OnCooldown(actor, id)) continue;
                foreach (var target in targets)
                {
                    var ability = Preview(BattleCommand.EnemyCard(Current, id, target.Id));
                    if (ability.IsValid) yield return ability;
                }
            }
        }

        private IEnumerable<BattleTime> CooldownEnds(Combatant actor) =>
            Catalog.Units[actor.DefinitionId].FixedCards.Select(id => CardReadyAt(actor.Id, id));

        private BattlePreview PreviewForcedWait(BattleCommand command, Combatant actor)
        {
            if (actor.Team != Team.Enemy) return Reject(command, CommandRejection.WrongTeam);
            if (turns.HasActed) return Reject(command, CommandRejection.AlreadyActed);
            if (EnemyCardOptions(actor).Any(IsEffective)) return Reject(command, CommandRejection.ActionsAvailable);

            var order = turns.PreviewForcedEnd(CooldownEnds(actor));
            return new BattlePreview(command, actor.Position, ActionsRemaining,
                cost: order.Single(t => t.IsPreview).Remaining, completesTurn: true, order: order);
        }
    }
}

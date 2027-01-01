using System;
using System.Collections.Generic;
using System.Linq;
using Game.Rules;
using static Game.App.BattleSave;

namespace Game.App
{
    // These are P16's two historical projections. Neither becomes an active selection on load.
    internal sealed class SavedOpening
    {
        public TutorialFallback Fallback;
        public int EvaluatedCount;
        public string CandidateId;
        public int? MoveInstance, AttackInstance;
        public Cell[] Path, Destinations;
        public Rules.Facing? MoveFacing, AttackFacing;
        public Rules.AttackSide? Side;
        public int? ProjectedHp, ProjectedShield;
        public SavedTurn[] MoveOrder, AttackOrder;

        internal static SavedOpening Capture(TutorialOpening opening) => new()
        {
            Fallback = opening.Fallback, EvaluatedCount = opening.EvaluatedCount,
            CandidateId = opening.Candidate?.Id, MoveInstance = opening.MovementCard?.InstanceId,
            AttackInstance = opening.AttackCard?.InstanceId, Path = opening.Movement?.Path.ToArray(),
            Destinations = opening.Movement?.Destinations.ToArray(), MoveFacing = opening.Movement?.SuggestedFacing,
            AttackFacing = opening.Attack?.SuggestedFacing, Side = opening.ProjectedEffect?.Side,
            ProjectedHp = opening.ProjectedEffect?.After.Hp, ProjectedShield = opening.ProjectedEffect?.After.Shield,
            MoveOrder = opening.Movement?.Order.Select(SavedTurn.Capture).ToArray(),
            AttackOrder = opening.Attack?.Order.Select(SavedTurn.Capture).ToArray()
        };

        internal TutorialOpening Restore(ConfirmedBattle start, IReadOnlyDictionary<int, BattleCard> instances)
        {
            var actor = start.TeamOrder[0];
            var key = new CommandIdentity(start.BattleId, actor.Id, 0);
            var setup = start.Deployment.Setup;
            var config = start.Tutorial;
            var tutorial = new TutorialStart(start.MissionId, start.FirstConfirmedM1Start, config);
            int actions = start.Settings.Turns.ActionLimit;
            var expected = !start.FirstConfirmedM1Start ? TutorialFallback.NotRequested :
                config == null ? TutorialFallback.MissingConfiguration :
                start.Settings.HandSize < 2 ? TutorialFallback.HandTooSmall :
                actions < 2 ? TutorialFallback.TooFewActions :
                CandidateId == null ? TutorialFallback.NoValidCandidate : TutorialFallback.None;
            Require(Fallback == expected, "Tutorial start and fallback disagree.");
            if (Fallback != TutorialFallback.None)
            {
                Require(EvaluatedCount == (Fallback == TutorialFallback.NoValidCandidate ? config.Candidates.Count : 0),
                    "Invalid tutorial fallback count.");
                return new TutorialOpening(key, setup, tutorial, Fallback, EvaluatedCount, null, null, null);
            }

            Require(EvaluatedCount > 0 && EvaluatedCount <= config.Candidates.Count && Path != null &&
                Destinations != null && MoveOrder != null && AttackOrder != null, "Incomplete tutorial choice.");
            var candidate = config.Candidates[EvaluatedCount - 1];
            var move = instances[MoveInstance.Value];
            var attack = instances[AttackInstance.Value];
            var origin = actor.Position.ToCell();
            var to = candidate.Destination;
            var target = setup.Find(candidate.TargetId);
            Require(candidate.Id == CandidateId && (candidate.HeroId == null || candidate.HeroId == actor.DefinitionId) &&
                move != attack && actor.Deck.Contains(move.Copy.CopyId) && actor.Deck.Contains(attack.Copy.CopyId) &&
                move.Copy.BaseId == candidate.MoveCardId && attack.Copy.BaseId == candidate.AttackCardId &&
                attack.Definition.Effect is Rules.CardEffect.Melee or Rules.CardEffect.Ranged &&
                Path.Length >= 2 && Path[0].Equals(origin) && Path[^1].Equals(to) && Destinations.Contains(to) &&
                Path.Concat(Destinations).All(setup.Field.Walkable), "Invalid opening instructions.");

            int speed = start.Catalog.Units[actor.DefinitionId].Speed;
            BattleTime Cost(BattleCard c) => BattleTime.EffectiveCost(c.Definition.AtLevel(c.Copy.Level).TimeCost, speed);
            var step = new BattlePreview(BattleCommand.Move(key, move.InstanceId, to), origin, actions - 1,
                cards: Array.AsReadOnly(new[] { move }), destinations: Array.AsReadOnly(Destinations),
                path: Array.AsReadOnly(Path), suggestion: MoveFacing.Value, cost: Cost(move),
                order: HistoricalOrder(MoveOrder, setup, actor.Id, Cost(move)));

            var moved = new Combatant(actor.Id, Rules.Team.Player, to, MoveFacing.Value,
                setup.Find(actor.Id).Vitals, actor.DefinitionId);
            var targeting = new TargetResult(target, AttackFacing.Value, Side.Value, attack.Definition.AtLevel(attack.Copy.Level));
            var after = new Vitals(target.Vitals.MaxHp, ProjectedHp.Value, ProjectedShield.Value, target.Vitals.ShieldLimit);
            var effect = new ResolvedEffect(0, moved, attack.Definition, attack, attack.Copy.Level,
                targeting, after, Rules.BattleOutcome.Ongoing);
            Require(after.Hp <= target.Vitals.Hp && after.Shield <= target.Vitals.Shield &&
                effect.ExcessDamage >= 0 && (effect.Removed || effect.ExcessDamage == 0),
                "Invalid opening projection.");
            var hit = new BattlePreview(BattleCommand.PlayCard(new CommandIdentity(start.BattleId, actor.Id, 2),
                attack.InstanceId, target.Id), to, actions - 2, cards: Array.AsReadOnly(new[] { attack }),
                suggestion: AttackFacing, cost: Cost(attack), completesTurn: actions == 2,
                order: HistoricalOrder(AttackOrder, setup, actor.Id, Cost(move) + Cost(attack),
                    effect.Removed ? target.Id : null),
                effects: Array.AsReadOnly(new[] { effect }));
            return new TutorialOpening(key, setup, tutorial, Fallback, EvaluatedCount, candidate, step, hit);
        }

        private static IReadOnlyList<TurnEntry> HistoricalOrder(SavedTurn[] order, BattleSetup setup,
            string actor, BattleTime projected, string removed = null)
        {
            int count = setup.Participants.Count;
            int survivors = count - (removed == null ? 0 : 1);
            Require(order.Length == survivors + 1 && order[0].ActorId == actor &&
                order[^1].ActorId == actor && order[^1].ReadyAt.Equals(projected) &&
                order.Take(survivors).Select(t => t.ActorId).Distinct().Count() == survivors,
                "Invalid opening turn order.");
            return Array.AsReadOnly(order.Select((t, i) =>
            {
                Require(setup.Find(t.ActorId) != null && t.ActorId != removed &&
                    (i == 0 ? t.Registration == 1 : t.Registration > order[i - 1].Registration) &&
                    (i == survivors ? t.Registration == count + 1 : t.ReadyAt.Equals(BattleTime.Zero)),
                    "Invalid opening registration.");
                return new TurnEntry(t.ActorId, (t.ReadyAt, t.Registration), BattleTime.Zero, i == 0, i == order.Length - 1);
            }).ToArray());
        }
    }

    internal sealed class SavedTurn
    {
        public string ActorId;
        public BattleTime ReadyAt;
        public long Registration;

        internal static SavedTurn Capture(TurnEntry entry) => new()
        {
            ActorId = entry.CombatantId, ReadyAt = entry.ReadyAt, Registration = entry.RegistrationOrder
        };
    }
}

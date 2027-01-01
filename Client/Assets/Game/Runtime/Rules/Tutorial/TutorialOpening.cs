using System.Linq;

namespace Game.Rules
{
    public enum TutorialFallback
    {
        None, NotRequested, WrongMission, MissingConfiguration, HandTooSmall, TooFewActions, NoValidCandidate
    }

    // Historical previews for revision zero and the projected attack after confirming the suggested facing.
    // They are never a Battle's active selection. Commands must still be checked against the current revision.
    public sealed class TutorialOpening
    {
        public CommandIdentity Identity { get; }
        public string MissionId { get; }
        public int? ConfigVersion { get; }
        public bool Requested { get; }
        public bool Found => Candidate != null;
        public bool UsedOrdinaryDeal => !Found;
        public TutorialFallback Fallback { get; }
        public int EvaluatedCount { get; }
        public TutorialCandidate Candidate { get; }
        public BattlePreview Movement { get; }
        public BattlePreview Attack { get; }
        public Cell? TargetCell { get; }
        public BattleCard MovementCard => Movement?.Cards[0];
        public BattleCard AttackCard => Attack?.Cards[0];
        public ResolvedEffect ProjectedEffect => Attack?.Effects[0];

        private TutorialOpening(BattleState initial, TutorialStart start, TutorialFallback fallback,
            int evaluated = 0, TutorialCandidate candidate = null, BattlePreview movement = null,
            BattlePreview attack = null)
            : this(initial.Current, initial.Setup, start, fallback, evaluated, candidate, movement, attack) { }

        internal TutorialOpening(CommandIdentity identity, BattleSetup deployment, TutorialStart start,
            TutorialFallback fallback, int evaluated, TutorialCandidate candidate, BattlePreview movement,
            BattlePreview attack)
        {
            Identity = identity;
            MissionId = start?.MissionId;
            ConfigVersion = start?.Config?.Version;
            Requested = start?.FirstConfirmedM1Start == true;
            Fallback = fallback;
            EvaluatedCount = evaluated;
            Candidate = candidate;
            Movement = movement;
            Attack = attack;
            TargetCell = deployment.Find(candidate?.TargetId)?.Position;
        }

        internal static TutorialOpening Select(BattleState initial, HeroDeck deck, TutorialStart start,
            out BattleState selected)
        {
            selected = initial;
            if (start?.FirstConfirmedM1Start != true)
                return new TutorialOpening(initial, start, TutorialFallback.NotRequested);
            if (start.MissionId != "m1" || (start.Config != null && start.Config.MissionId != start.MissionId))
                return new TutorialOpening(initial, start, TutorialFallback.WrongMission);
            if (start.Config == null)
                return new TutorialOpening(initial, start, TutorialFallback.MissingConfiguration);
            if (initial.Heroes[initial.Active.Id].HandSize < 2)
                return new TutorialOpening(initial, start, TutorialFallback.HandTooSmall);
            if (initial.ActionsRemaining < 2)
                return new TutorialOpening(initial, start, TutorialFallback.TooFewActions);

            int evaluated = 0;
            foreach (var candidate in start.Config.Candidates)
            {
                evaluated++;
                if (candidate.HeroId != null && candidate.HeroId != deck.HeroId) continue;

                // Deal validated every saved slot's definition, level, access and exact ownership.
                var move = deck.Cards.FirstOrDefault(c => c.BaseId == candidate.MoveCardId);
                var attack = deck.Cards.FirstOrDefault(c => c != move && c.BaseId == candidate.AttackCardId);
                if (move == null || attack == null) continue;
                var effect = initial.Catalog.Cards[attack.BaseId].Effect;
                if (effect != CardEffect.Melee && effect != CardEffect.Ranged) continue;

                // Only advance the private projection far enough to preview the hit from the new cell.
                // Attack legality depends on the defender's facing, never on the chosen direction of the mover.
                var deal = new BattleState(initial, move, attack);
                var trial = new Battle(deal);
                var hand = deal.Heroes[deal.Active.Id].Hand;
                var step = trial.Execute(BattleCommand.Move(deal.Current, hand[0].InstanceId, candidate.Destination));
                if (!step.Applied || !trial.Execute(BattleCommand.ConfirmFacing(trial.State.Current)).Applied)
                    continue;
                var hit = trial.State.Preview(BattleCommand.PlayCard(trial.State.Current,
                    hand[1].InstanceId, candidate.TargetId));
                if (!hit.IsValid || hit.Outcome != BattleOutcome.Ongoing) continue;

                selected = deal;
                return new TutorialOpening(initial, start, TutorialFallback.None, evaluated, candidate, step.Preview, hit);
            }
            return new TutorialOpening(initial, start, TutorialFallback.NoValidCandidate, evaluated);
        }
    }
}

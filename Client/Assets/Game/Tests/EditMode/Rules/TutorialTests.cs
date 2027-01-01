using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;
using static Game.Rules.Tests.TutorialFixture;

namespace Game.Rules.Tests
{
    [Category("Tutorial"), Category("Campaign"), Category("Cards"), Category("Battle"), Category("Combat")]
    [Category("Turns"), Category("Board"), Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class TutorialTests
    {
        private TutorialFixture data;

        [SetUp]
        public void ReadContent() => data = new TutorialFixture();

        private static void ShowOpening(BattleState state, TutorialConfig config)
        {
            var o = state.Opening;
            var order = string.Join(" ", config.Candidates.Take(o.EvaluatedCount).Select(c => c.Id));
            var z = state.Heroes[o.Identity.ActorId];
            TestContext.WriteLine($"firstConfirmed={o.Requested} mission={o.MissionId} version={o.ConfigVersion} " +
                $"actor={o.Identity.ActorId} leader={state.LeaderId} evaluated=[{order}] " +
                $"selected={o.Candidate?.Id ?? "-"} fallback={o.Fallback} ordinary={o.UsedOrdinaryDeal} " +
                $"hand=[{Ids(z.Hand)}] draw=[{Ids(z.DrawPile.Reverse())}] rng={state.Random.Serialize()}");
            Trace(state, "Deal");
            if (!o.Found) return;
            TestContext.WriteLine($"projection move={o.Movement.TimeCost} facing={o.Movement.SuggestedFacing} " +
                $"attack={o.Attack.TimeCost} actionsLeft={o.Attack.ActionsRemaining} ready={o.Attack.NextTurn.ReadyAt}");
            Trace(state, "Projected move", o.Movement, o.Movement.TimeCost);
            Trace(state, "Projected attack", o.Attack, o.Movement.TimeCost + o.Attack.TimeCost);
        }

        private static void ShowZones(BattleState state)
        {
            var z = state.Heroes[state.Opening.Identity.ActorId];
            TestContext.WriteLine($"r{state.Revision} hand=[{Ids(z.Hand)}] draw=[{Ids(z.DrawPile.Reverse())}] " +
                $"grave=[{Ids(z.Graveyard)}] exhaust=[{Ids(z.Exhausted)}] rng={state.Random.Serialize()}");
        }

        [TestCase(Facing.North)]
        [TestCase(Facing.East)]
        [TestCase(Facing.South)]
        [TestCase(Facing.West)]
        public void M1TutorialTraceMatchesExecutionAndResumesAtFacing(Facing facing)
        {
            var ordinary = data.Start(new TutorialStart("m1", config: data.Config));
            var initial = data.Start(data.First);
            var o = initial.Opening;
            var z = initial.Heroes["aldric"];
            TestContext.WriteLine($"seed=42 before={BattleRandom.FromSeed(42).Capture().Serialize()} " +
                $"saved=[{string.Join(" ", data.Decks[0].Cards.Select(c => c.CopyId))}]");
            ShowOpening(ordinary, data.Config);
            ShowOpening(initial, data.Config);
            Assert.That(Ids(ordinary.Heroes["aldric"].Hand), Is.EqualTo("a04 a05 a11 a08"));
            Assert.That(Ids(ordinary.Heroes["aldric"].DrawPile.Reverse()), Is.EqualTo("a12 a03 a06 a01 a07 a09 a10 a02"));
            Assert.That(Ids(z.Hand), Is.EqualTo("a05 a03 a04 a11"));
            Assert.That(Ids(z.DrawPile.Reverse()), Is.EqualTo("a08 a12 a06 a01 a07 a09 a10 a02"));
            Assert.That(z.Graveyard, Is.Empty);
            Assert.That(z.Exhausted, Is.Empty);
            Assert.That(initial.ActionsRemaining, Is.EqualTo(2));
            Assert.That(initial.Active.Id, Is.EqualTo("aldric"));
            Assert.That(initial.LeaderId, Is.EqualTo("lyra"));
            Assert.That(initial.Setup.Participants.Select(c => c.Position),
                Is.EqualTo(new[] { "D7", "C7", "E7", "D4", "B2", "G2" }.Select(At)));
            Assert.That(initial.Random.Serialize(), Is.EqualTo(
                "1:1:1:000000000000002a:2b421fd940840365:c8faef12c5590254:799ed76d5e8400b0"));
            Assert.That(o.Identity, Is.EqualTo(initial.Current));
            Assert.That((o.MissionId, o.ConfigVersion, o.Candidate.Id, o.EvaluatedCount),
                Is.EqualTo(("m1", (int?)1, "knight_cut", 1)));
            Assert.That(o.MovementCard, Is.SameAs(z.Hand[0]));
            Assert.That(o.AttackCard, Is.SameAs(z.Hand[1]));
            Assert.That((o.MovementCard.InstanceId, o.MovementCard.Definition.Id, o.MovementCard.Copy.Level),
                Is.EqualTo((5, "guard", 1)));
            Assert.That((o.AttackCard.InstanceId, o.AttackCard.Definition.Id, o.AttackCard.Copy.Level),
                Is.EqualTo((3, "sword_cut", 1)));
            Assert.That(o.Movement.Origin, Is.EqualTo(At("D7")));
            Assert.That(o.Movement.Destination, Is.EqualTo(At("D5")));
            Assert.That(o.TargetCell, Is.EqualTo(At("D4")));
            Assert.That(o.ProjectedEffect.TargetId, Is.EqualTo("m1_enemy_1"));

            var game = new Battle(initial);
            var move = Move(initial.Current, 5, At("D5"));
            var step = Play(game, move, true);
            Assert.That(step.Path, Is.EqualTo(new[] { At("D7"), At("D6"), At("D5") }));
            Assert.That(step.Path, Is.EqualTo(o.Movement.Path));
            Assert.That(step.TimeCost, Is.EqualTo(o.Movement.TimeCost));
            Assert.That(step.SuggestedFacing, Is.EqualTo(o.Movement.SuggestedFacing));
            Assert.That(step.Effects, Is.Empty);
            var pending = game.State;
            ShowZones(pending);
            Reject(game, move, CommandRejection.StaleRevision);
            game = new Battle(pending);
            Assert.That(game.State, Is.SameAs(pending));
            Assert.That(pending.Phase, Is.EqualTo(BattlePhase.AwaitingFacing));
            Assert.That(pending.PendingFacing, Is.EqualTo(Facing.North));
            Assert.That(pending.Active.Position, Is.EqualTo(At("D5")));
            Assert.That(pending.Active.Vitals.Shield, Is.Zero);
            Assert.That(pending.ActionsRemaining, Is.EqualTo(1));
            Assert.That(pending.TurnCost, Is.EqualTo(new BattleTime(4)));
            Assert.That(pending.Performance.PlayerCardPlays, Is.EqualTo(1));
            Assert.That(pending.Heroes["aldric"].Hand, Is.EqualTo(z.Hand.Skip(1)));
            Assert.That(pending.Heroes["aldric"].DrawPile, Is.EqualTo(z.DrawPile));
            Assert.That(pending.Heroes["aldric"].Graveyard.Single(), Is.SameAs(o.MovementCard));
            Reject(game, PlayCard(pending.Current, 3, "m1_enemy_1"), CommandRejection.AwaitingFacing);
            Play(game, ConfirmFacing(pending.Current, facing), true);
            var ready = game.State;
            ShowZones(ready);
            Assert.That(ready.Heroes, Is.SameAs(pending.Heroes));
            Assert.That(ready.Active.Facing, Is.EqualTo(facing));
            Assert.That(ready.Performance, Is.EqualTo(pending.Performance));
            Assert.That(ready.Current, Is.EqualTo(o.Attack.Command.Identity));

            var attack = PlayCard(ready.Current, 3, "m1_enemy_1");
            var hit = Play(game, attack, true);
            var effect = hit.Effects.Single();
            Assert.That(effect.Instance, Is.SameAs(o.AttackCard));
            Assert.That((effect.Before.Hp, effect.Before.Shield, effect.Amount, effect.After.Hp, effect.After.Shield),
                Is.EqualTo((64, 0, 24, 40, 0)));
            Assert.That(o.ProjectedEffect.HpDamage, Is.EqualTo(effect.HpDamage));
            Assert.That(o.ProjectedEffect.After.Hp, Is.EqualTo(effect.After.Hp));
            Assert.That(hit.TimeCost, Is.EqualTo(new BattleTime(5)));
            Assert.That(hit.TimeCost, Is.EqualTo(o.Attack.TimeCost));
            Assert.That(hit.ActionsRemaining, Is.Zero);
            Assert.That(o.Attack.ActionsRemaining, Is.Zero);
            Assert.That(o.Attack.NextTurn, Is.EqualTo(hit.NextTurn));
            Assert.That(step.TimeCost + hit.TimeCost, Is.EqualTo(new BattleTime(9)));
            var done = game.State;
            Assert.That((done.Active.Id, done.Active.Vitals.Hp, done.Active.Vitals.Shield),
                Is.EqualTo(("m1_enemy_1", 40, 0)));
            Assert.That((done.Order.Last().CombatantId, done.Order.Last().RegistrationOrder, done.Order.Last().ReadyAt),
                Is.EqualTo(("aldric", 7L, new BattleTime(9))));
            Assert.That((done.Performance.PlayerCardPlays, done.Performance.DefeatedEnemies, done.Outcome),
                Is.EqualTo((2L, 0, BattleOutcome.Ongoing)));
            var end = done.Heroes["aldric"];
            Assert.That(Ids(end.Hand), Is.EqualTo("a04 a11 a08 a12"));
            Assert.That(Ids(end.DrawPile.Reverse()), Is.EqualTo("a06 a01 a07 a09 a10 a02"));
            Assert.That(Ids(end.Graveyard), Is.EqualTo("a05 a03"));
            Assert.That(end.Exhausted, Is.Empty);
            foreach (var id in new[] { "lyra", "thorgar" })
                Assert.That(done.Heroes[id], Is.SameAs(initial.Heroes[id]));
            Assert.That(done.Random.Serialize(), Is.EqualTo(initial.Random.Serialize()));
            ShowZones(done);
            Reject(game, attack, CommandRejection.StaleRevision);
        }

        [TestCase(0UL, 2)]
        [TestCase(1UL, 3)]
        [TestCase(42UL, 4)]
        [TestCase(0x8000000000000000UL, 5)]
        [TestCase(ulong.MaxValue, 12)]
        public void EverySlotAndStreamMatchesOneOrdinaryDealExceptTheStablePair(ulong seed, int hand)
        {
            var slots = data.Decks.SelectMany(d => d.Cards).ToArray();
            var owned = data.Inventory.ToArray();
            var plain = data.Start(seed: seed, hand: hand);
            var accepted = data.First;
            var first = data.Start(accepted, seed, hand: hand);
            var retry = data.Start(accepted, seed, hand: hand);
            Assert.That(first.Opening.Requested && first.Opening.Found, Is.True);
            Assert.That(first.Opening.UsedOrdinaryDeal, Is.False);
            Assert.That(first.Opening.Fallback, Is.EqualTo(TutorialFallback.None));
            Assert.That(first.Random.Serialize(), Is.EqualTo(plain.Random.Serialize()));
            Assert.That(first.Setup, Is.SameAs(plain.Setup));
            Assert.That(first.Order, Is.EqualTo(plain.Order));
            Assert.That(first.Now, Is.EqualTo(plain.Now));
            Assert.That(first.Current, Is.EqualTo(plain.Current));
            Assert.That(first.TurnCost, Is.EqualTo(plain.TurnCost));
            Assert.That(first.Performance, Is.EqualTo(plain.Performance));
            Assert.That(Snapshot(first), Is.EqualTo(Snapshot(retry)));
            Assert.That(retry.Opening.Candidate.Id, Is.EqualTo(first.Opening.Candidate.Id));
            Assert.That(retry.Opening.Movement.Path, Is.EqualTo(first.Opening.Movement.Path));
            Assert.That(retry.Opening.Movement.SuggestedFacing, Is.EqualTo(first.Opening.Movement.SuggestedFacing));
            Assert.That(retry.Opening.ProjectedEffect.TargetId, Is.EqualTo(first.Opening.ProjectedEffect.TargetId));
            Assert.That(retry.Opening.Attack.NextTurn, Is.EqualTo(first.Opening.Attack.NextTurn));
            Assert.That(retry.Opening.ProjectedEffect.After.Hp, Is.EqualTo(first.Opening.ProjectedEffect.After.Hp));
            foreach (var state in new[] { plain, first, retry })
            {
                Conserved(state);
                var all = state.Heroes.Values.SelectMany(z => z.Hand.Concat(z.DrawPile)).ToArray();
                Assert.That(all.Length, Is.EqualTo(36));
                foreach (var card in all)
                    Assert.That(card.Copy, Is.SameAs(slots[card.InstanceId - 1]));
                foreach (var z in state.Heroes.Values)
                    Assert.That((z.Hand.Count, z.DrawPile.Count, z.Graveyard.Count, z.Exhausted.Count),
                        Is.EqualTo((hand, 12 - hand, 0, 0)));
            }
            Assert.That(data.Decks.SelectMany(d => d.Cards), Is.EqualTo(slots));
            Assert.That(data.Inventory, Is.EqualTo(owned));
            foreach (string ally in new[] { "lyra", "thorgar" })
                Assert.That(Piles(first.Heroes[ally]), Is.EqualTo(Piles(plain.Heroes[ally])));
            var original = plain.Heroes["aldric"];
            var ordered = original.Hand.Concat(original.DrawPile.Reverse()).Select(c => c.InstanceId);
            var expected = new[] { 5, 3 }.Concat(ordered.Where(id => id != 5 && id != 3)).ToArray();
            var changed = first.Heroes["aldric"];
            Assert.That(changed.Hand.Select(c => c.InstanceId), Is.EqualTo(expected.Take(hand)));
            Assert.That(changed.DrawPile.Select(c => c.InstanceId), Is.EqualTo(expected.Skip(hand).Reverse()));
        }

        [Test]
        public void TutorialTracePriorityAndFallbackDoNotAlterOrdinaryRandomness()
        {
            var primary = data.Config.Candidates[0];
            var blocked = Option("occupied", destination: "C7");
            var outOfRange = Option("too_far", destination: "D6");
            var spare = Option("other", move: "brace", attack: "short_blade");
            var ordinary = data.Start();
            var original = data.Start(data.First);
            data.Configure(blocked, outOfRange, primary, spare);
            var chosen = data.Start(data.First);
            ShowOpening(chosen, data.Config);
            Assert.That(chosen.Opening.EvaluatedCount, Is.EqualTo(3));
            Assert.That(chosen.Opening.ConfigVersion, Is.EqualTo(2));
            Assert.That(chosen.Opening.Candidate, Is.SameAs(primary));
            Assert.That(Snapshot(chosen), Is.EqualTo(Snapshot(original)));
            data.Configure(spare, primary);
            var other = data.Start(data.First);
            Assert.That(other.Opening.Candidate, Is.SameAs(spare));
            Assert.That(other.Opening.EvaluatedCount, Is.EqualTo(1));
            Assert.That(other.Opening.ProjectedEffect.Amount, Is.EqualTo(17));
            Assert.That(other.Random.Serialize(), Is.EqualTo(original.Random.Serialize()));
            data.Configure(blocked, outOfRange);
            var fallback = data.Start(data.First);
            ShowOpening(fallback, data.Config);
            Assert.That(fallback.Opening.EvaluatedCount, Is.EqualTo(2));
            Ordinary(fallback, ordinary, TutorialFallback.NoValidCandidate);
        }

        [Test]
        public void ReplayWithCancellationsMatchesConsecutiveTurnsThroughExchangeAndReshuffle()
        {
            var json = CatalogFixture.Json();
            json["cards"].Single(c => (string)c["id"] == "blade_step")["levels"][0]["timeCost"] = 1000;
            data = new TutorialFixture(json);
            var setup = new BattleSetup(data.Setup.Field,
                new[] { data.Setup.Find("aldric"), data.Setup.Find("m1_enemy_1") });
            Battle Start() => new(new BattleState("replay", setup, data.Catalog, data.Decks.Take(1).ToArray(),
                data.Inventory, BattleRandom.FromSeed(42).Capture(), tutorial: data.First));
            var game = Start();
            var replay = Start();
            var original = game.State;
            var saved = Snapshot(original);
            void Both(BattleCommand command)
            {
                var previous = replay.State;
                var before = Snapshot(previous);
                for (int i = 0; i < 10; i++)
                {
                    var cancelled = replay.Select(command);
                    replay.Cancel();
                    Assert.That(replay.Confirm(cancelled).Applied, Is.False);
                }
                Assert.That(Snapshot(previous), Is.EqualTo(before));
                Play(game, command);
                Assert.That(replay.Confirm(replay.Select(command)).Applied, Is.True);
                Assert.That(Snapshot(replay.State), Is.EqualTo(Snapshot(game.State)));
                Assert.That(Snapshot(previous), Is.EqualTo(before));
                Assert.That(new Battle(replay.State).State, Is.SameAs(replay.State));
                Reject(replay, command, CommandRejection.StaleRevision);
            }
            Both(Move(game.State.Current, 5, At("D5")));
            Both(ConfirmFacing(game.State.Current));
            Both(PlayCard(game.State.Current, 3, "m1_enemy_1"));
            Both(BasicMove(game.State.Current, "blade_step", At("C4")));
            Both(ConfirmFacing(game.State.Current));
            Both(EndTurn(game.State.Current));
            var startRandom = game.State.Random.Serialize();
            for (int i = 0; i < 4; i++)
            {
                Assert.That(game.State.Active.Id, Is.EqualTo("aldric"));
                var z = game.State.Heroes["aldric"];
                var next = z.DrawPile.Reverse().Take(2).ToArray();
                Both(Exchange(game.State.Current, z.Hand[0].InstanceId));
                Assert.That(game.State.Heroes["aldric"].Hand[0], Is.SameAs(next[0]));
                Both(Move(game.State.Current, z.Hand[1].InstanceId, At(i % 2 == 0 ? "D6" : "D5")));
                Both(ConfirmFacing(game.State.Current, Facing.East));
                Both(EndTurn(game.State.Current));
                var after = game.State.Heroes["aldric"];
                Assert.That(after.Hand, Is.EqualTo(new[] { next[0], z.Hand[2], z.Hand[3], next[1] }));
                if (i < 2) Assert.That(game.State.Random.Serialize(), Is.EqualTo(startRandom));
                if (i == 2)
                {
                    Assert.That(after.Graveyard, Is.Empty);
                    Assert.That(after.DrawPile.Count, Is.EqualTo(8));
                    Assert.That(game.State.Random.Serialize(), Is.Not.EqualTo(startRandom));
                }
            }
            Assert.That(Snapshot(original), Is.EqualTo(saved));
        }

        [Test]
        public void RecommendationIsReadOnlyAndNeverAnActiveSelection()
        {
            var game = new Battle(data.Start(data.First));
            var initial = game.State;
            string before = Snapshot(initial);
            var o = initial.Opening;
            Assert.Throws<NotSupportedException>(() => ((IList<Cell>)o.Movement.Path).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<ResolvedEffect>)o.Attack.Effects).Clear());
            for (int i = 0; i < 100; i++)
            {
                Assert.That(initial.Opening, Is.SameAs(o));
                Assert.That(initial.Preview(o.Movement.Command).Path, Is.EqualTo(o.Movement.Path));
                Assert.That(game.Confirm(o.Movement).Rejection, Is.EqualTo(CommandRejection.InactivePreview));
                Assert.That(game.Confirm(o.Attack).Rejection, Is.EqualTo(CommandRejection.InactivePreview));
            }
            Assert.That(Snapshot(initial), Is.EqualTo(before));
            Play(game, Exchange(initial.Current, o.MovementCard.InstanceId));
            Reject(game, o.Movement.Command, CommandRejection.StaleRevision);
            Reject(game, Move(game.State.Current, 5, At("D5")), CommandRejection.CardNotInHand);
            Play(game, Wait(game.State.Current));
            Assert.That(game.State.Opening.Identity, Is.EqualTo(initial.Current));
            Assert.That(Snapshot(initial), Is.EqualTo(before));
        }
    }
}

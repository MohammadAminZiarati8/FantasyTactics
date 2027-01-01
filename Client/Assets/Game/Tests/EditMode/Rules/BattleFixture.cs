using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    internal static class BattleFixture
    {
        internal static Battle Tutorial(MovementRules movement = null, int handSize = 4, TurnRules rules = null)
        {
            var (catalog, team) = CatalogFixture.Read(CatalogFixture.Json());
            var setup = CampaignTests.TutorialDeployment(catalog, team);
            return new Battle(new BattleState("m1", setup, catalog, team.Decks, team.Inventory,
                BattleRandom.FromSeed(42).Capture(), rules, movement, handSize));
        }

        // Seed 42 deals instances 4, 5, 11, 8 and draws 12 next. Distinct prices make mistakes visible.
        internal static Battle Duel(TurnRules rules = null, MovementRules movement = null,
            int range = 3, int speed = 100, int level = 1, int handSize = 4, int enemyCost = 13,
            Battlefield field = null, string hero = "E6", string foe = "I9")
        {
            var cards = new List<CardDefinition>
            {
                new("step", CardAccess.Enemy, null, null, CardEffect.Move, 0, 0, false,
                    new[] { new CardLevel(enemyCost, 0) }),
                new("hit", CardAccess.Enemy, null, null, CardEffect.Melee, 1, 1, true,
                    new[] { new CardLevel(5, 10) })
            };
            var copies = new List<CardCopy>();
            for (int i = 1; i <= 12; i++)
            {
                int cost = i switch { 4 => 10, 5 => 4, 8 => 5, 11 => 3, _ => 8 };
                cards.Add(new CardDefinition($"card{i}", CardAccess.Universal, null, CardRarity.Common,
                    CardEffect.Melee, 1, 1, true, new[] { new CardLevel(cost, 50), new CardLevel(6, 60) },
                    afterUse: CardDisposition.Exhaust));
                copies.Add(new CardCopy($"copy{i}", $"card{i}", i == 12 ? level : 1));
            }
            var player = new UnitDefinition("knight", Team.Player, Facing.West, 100, speed, range);
            var enemy = new UnitDefinition("soldier", Team.Enemy, Facing.South, 100,
                fixedCards: new[] { "hit", "step" }, basicMoveId: "step");
            var catalog = new BattleCatalog(cards, new[] { player, enemy });
            var setup = new BattleSetup(field ?? new Battlefield(9, 9, Array.Empty<Cell>(), Array.Empty<Cell>()),
                new[]
                {
                    new Combatant("hero", Team.Player, At(hero), Facing.West, new Vitals(100, 79, 7, 50), player.Id),
                    new Combatant("foe", Team.Enemy, At(foe), Facing.South, enemy.Vitals, enemy.Id)
                });
            return new Battle(new BattleState("duel", setup, catalog, new[] { new HeroDeck(player.Id, copies) },
                copies, BattleRandom.FromSeed(42).Capture(), rules, movement, handSize));
        }

        internal static Battle AtTen(TurnRules rules = null, int enemyCost = 13, bool adjacent = false)
        {
            var game = Duel(rules, enemyCost: enemyCost, foe: adjacent ? "F6" : "I9");
            Play(game, Move(game.State.Current, 4, At("E5")));
            Play(game, ConfirmFacing(game.State.Current));
            if (game.State.Active.Team == Team.Player) Play(game, EndTurn(game.State.Current));
            Play(game, BasicMove(game.State.Current, "step", At(adjacent ? "F5" : "I8")));
            Play(game, ConfirmFacing(game.State.Current));
            if (game.State.Active.Team == Team.Enemy) Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(10)));
            Assert.That(game.State.Active.Id, Is.EqualTo("hero"));
            return game;
        }

        internal static string Piles(CardZones zones)
        {
            string Ids(IEnumerable<BattleCard> pile) => string.Join(",", pile.Select(c => c.InstanceId));
            return $"{Ids(zones.Hand)}/{Ids(zones.DrawPile)}/{Ids(zones.Graveyard)}/{Ids(zones.Exhausted)}";
        }

        // Include all card zones, registration numbers, vitals, occupancy and every RNG stream in the comparison.
        internal static string Snapshot(BattleState state)
        {
            var units = state.Setup.Participants.Select(c => $"{c.Id}/{c.DefinitionId}/{c.Team}/{c.Position}/" +
                $"{c.Facing}/{c.Vitals.Hp}/{c.Vitals.Shield}/{state.Setup.OccupantAt(c.Position, Team.Player)}");
            var turns = state.Order.Select(t => $"{t.CombatantId}@{t.ReadyAt}#{t.RegistrationOrder}");
            var cooldowns = state.Setup.Participants.SelectMany(c => state.Catalog.Units[c.DefinitionId].FixedCards
                .Select(id => $"{c.Id}/{id}@{state.CardReadyAt(c.Id, id)}"));
            return $"{state.Id} {state.LeaderId} {state.Revision} {state.Active?.Id} {state.Phase} {state.PendingFacing} {state.ActionsRemaining} " +
                $"{state.ExchangesUsed} {state.Now} {state.TurnCost} {state.Random.Serialize()} {state.Outcome} " +
                $"{state.Performance.PlayerCardPlays} {state.Performance.DefeatedEnemies} {string.Join(" ", units)} " +
                $"{string.Join(" ", turns)} {string.Join(" ", state.Heroes.Values.Select(Piles))} " +
                string.Join(" ", cooldowns);
        }

        internal static void Conserved(BattleState state)
        {
            var ids = new List<int>();
            foreach (var zones in state.Heroes.Values)
            {
                var all = zones.Hand.Concat(zones.DrawPile).Concat(zones.Graveyard).Concat(zones.Exhausted).ToArray();
                Assert.That(all.Length, Is.EqualTo(state.Catalog.DeckSize));
                ids.AddRange(all.Select(c => c.InstanceId));
            }
            Assert.That(ids, Is.EquivalentTo(Enumerable.Range(1, ids.Count)));
        }

        internal static BattlePreview Play(Battle game, BattleCommand command, bool trace = false)
        {
            var before = game.State;
            var preview = before.Preview(command);
            Assert.That(preview.Rejection, Is.EqualTo(CommandRejection.None), command.Kind.ToString());
            var result = command.Kind == CommandKind.Wait && before.Rules.ConfirmWait
                ? game.Confirm(game.Select(command)) : game.Execute(command);
            Assert.That(result.Rejection, Is.EqualTo(CommandRejection.None));
            Assert.That(result.Applied, Is.True);
            Assert.That(result.State, Is.SameAs(game.State));
            Assert.That(result.State.Revision, Is.EqualTo(before.Revision + 1));
            Assert.That(result.Preview.Path, Is.EqualTo(preview.Path));
            Assert.That(result.Preview.Cards, Is.EqualTo(preview.Cards));
            Assert.That(result.Preview.TimeCost, Is.EqualTo(preview.TimeCost));
            Assert.That(result.Preview.Order, Is.EqualTo(preview.Order));
            Assert.That(result.Preview.SuggestedFacing, Is.EqualTo(preview.SuggestedFacing));
            Assert.That(result.Preview.ActionsRemaining, Is.EqualTo(preview.ActionsRemaining));
            Assert.That(result.Preview.CompletesTurn, Is.EqualTo(preview.CompletesTurn));
            Assert.That(result.Outcome, Is.EqualTo(preview.Outcome));
            Assert.That(result.Performance.Outcome, Is.EqualTo(result.Outcome));
            Assert.That(result.Effects.Select(Describe), Is.EqualTo(preview.Effects.Select(Describe)));
            foreach (var effect in preview.Effects)
            {
                var target = game.State.Setup.Participants.Single(c => c.Id == effect.TargetId);
                Assert.That(effect.Before, Is.SameAs(before.Setup.Find(effect.TargetId).Vitals));
                Assert.That((target.Vitals.Hp, target.Vitals.Shield), Is.EqualTo((effect.After.Hp, effect.After.Shield)));
                Assert.That(game.State.Setup.Find(effect.TargetId) == null, Is.EqualTo(effect.Removed));
                Assert.That(game.State.Setup.Find(effect.ActorId).Facing, Is.EqualTo(effect.FacingAfter));
                Assert.That(effect.Outcome, Is.EqualTo(result.Outcome));
            }
            if (preview.Outcome != BattleOutcome.Ongoing)
            {
                Assert.That(preview.Order, Is.Empty);
                Assert.That(preview.QueuePosition, Is.Zero);
                Assert.That(game.State.Active, Is.Null);
                Assert.That(game.State.Order, Is.Empty);
                Assert.That(game.State.ActionsRemaining, Is.Zero);
                Assert.That(game.State.TurnCost, Is.EqualTo(before.TurnCost + preview.TimeCost));
                Assert.That(game.State.Now, Is.EqualTo(before.Now));
                Assert.That(game.State.Random.Serialize(), Is.EqualTo(before.Random.Serialize()));
            }
            else if (preview.CompletesTurn)
            {
                var actual = result.State.Order;
                Assert.That(actual.Select(t => (t.CombatantId, t.ReadyAt, t.RegistrationOrder)), Is.EqualTo(
                    preview.Order.Skip(1).Select(t => (t.CombatantId, t.ReadyAt, t.RegistrationOrder))));
                Assert.That(actual[preview.QueuePosition - 1].CombatantId, Is.EqualTo(before.Active.Id));
                Assert.That(result.State.Now, Is.EqualTo(actual[0].ReadyAt));
            }
            else
            {
                var removed = preview.Effects.Where(e => e.Removed).Select(e => e.TargetId);
                Assert.That(game.State.Order, Is.EqualTo(before.Order.Where(t => !removed.Contains(t.CombatantId))));
                Assert.That(game.State.Order, Is.EqualTo(preview.Order.Where(t => !t.IsPreview)));
                Assert.That(game.State.Now, Is.EqualTo(before.Now));
                Assert.That(game.State.TurnCost, Is.EqualTo(before.TurnCost + preview.TimeCost));
                Assert.That(game.State.ActionsRemaining, Is.EqualTo(preview.ActionsRemaining));
            }
            Conserved(result.State);
            if (trace) Trace(game.State, command.Kind.ToString(), preview, before.TurnCost + preview.TimeCost);
            return preview;
        }

        internal static void Reject(Battle game, BattleCommand command, CommandRejection reason)
        {
            var state = game.State;
            var order = state.Order;
            var random = state.Random.Serialize();
            var zones = state.Heroes.Values.Select(Piles).ToArray();
            var performance = state.Performance;
            var units = state.Setup.Participants.ToArray();
            Assert.That(state.Preview(command).Rejection, Is.EqualTo(reason));
            var result = game.Execute(command);
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Rejection, Is.EqualTo(reason));
            Assert.That(result.Effects, Is.Empty);
            Assert.That(result.Performance, Is.EqualTo(performance));
            Assert.That(game.State.Setup.Participants, Is.EqualTo(units));
            Assert.That(game.State, Is.SameAs(state));
            Assert.That(game.State.Order, Is.EqualTo(order));
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(random));
            Assert.That(game.State.Heroes.Values.Select(Piles), Is.EqualTo(zones));
        }

        private static string Describe(ResolvedEffect e) =>
            $"{e.Order}:{e.ActorId}->{e.TargetId} {e.Card.Id}/{e.Instance?.InstanceId} L{e.Level} " +
            $"{e.Effect} {e.BaseAmount}->{e.Amount} {e.Side} condition={e.ConditionMet} bypass={e.BypassShield} " +
            $"HP/S={e.Before.Hp}/{e.Before.Shield}->{e.After.Hp}/{e.After.Shield} " +
            $"absorb={e.ShieldAbsorbed} damage={e.HpDamage} gain={e.ShieldGained} waste={e.WastedShield} " +
            $"excess={e.ExcessDamage} lethal={e.IsLethal} removed={e.Removed} " +
            $"facing={e.FacingBefore}->{e.FacingAfter} outcome={e.Outcome}";

        internal static void Trace(BattleState state, string step, BattlePreview plan = null, BattleTime? paid = null)
        {
            string Label(Cell c) => $"{(char)('A' + c.X)}{c.Y + 1}";
            string Unit(Combatant c) => $"{c.Id}@{Label(c.Position)}/{c.Facing}={c.Vitals.Hp}/{c.Vitals.Shield}" +
                (c.Vitals.IsAlive ? "" : $"(out,cell={state.Setup.OccupantAt(c.Position, Team.Player)})");
            string Counts(CardZones z) => $"{z.Hand.Count}/{z.DrawPile.Count}/{z.Graveyard.Count}/{z.Exhausted.Count}";
            var roster = string.Join(" ", state.Setup.Participants.Select(Unit));
            var zones = string.Join(" ", state.Heroes.Select(h => $"{h.Key}={Counts(h.Value)}"));
            var queue = string.Join(" ", state.Order.Select(t => $"{t.CombatantId}@{t.ReadyAt}#{t.RegistrationOrder}"));
            string cards = plan?.Command.FixedCardId ?? (plan == null ? "-" :
                string.Join(",", plan.Cards.Select(c => $"{c.InstanceId}/{c.Copy.CopyId}/{c.Definition.Id} L{c.Copy.Level}")));
            string effects = plan == null ? "" : string.Join(" | ", plan.Effects.Select(Describe));
            string path = plan == null ? "-" : string.Join(">", plan.Path.Select(Label));
            string next = plan == null || plan.QueuePosition == 0 ? "-" :
                $"{plan.NextTurn.ReadyAt}#{plan.NextTurn.RegistrationOrder}";
            TestContext.WriteLine($"{step} r{state.Revision} active={state.Active?.Id ?? "-"} " +
                $"actor={plan?.Command.Identity.ActorId} card={cards} path={path} [{roster}] effects=[{effects}] " +
                $"H/D/G/X=[{zones}] actions={state.ActionsRemaining} paid={paid ?? state.TurnCost} " +
                $"cost={state.TurnCost} now={state.Now} projected={next} queue=[{queue}] " +
                $"plays={state.Performance.PlayerCardPlays} kills={state.Performance.DefeatedEnemies} " +
                $"{state.Phase} {state.Outcome}");
        }
    }
}

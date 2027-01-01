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

        internal static Battle AtTen(TurnRules rules = null, int enemyCost = 13)
        {
            var game = Duel(rules, enemyCost: enemyCost);
            Play(game, Move(game.State.Current, 4, At("E5")));
            Play(game, ConfirmFacing(game.State.Current));
            if (game.State.Active.Team == Team.Player) Play(game, EndTurn(game.State.Current));
            Play(game, BasicMove(game.State.Current, "step", At("I8")));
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
            if (preview.CompletesTurn)
            {
                var actual = result.State.Order;
                Assert.That(actual.Select(t => (t.CombatantId, t.ReadyAt, t.RegistrationOrder)), Is.EqualTo(
                    preview.Order.Skip(1).Select(t => (t.CombatantId, t.ReadyAt, t.RegistrationOrder))));
                Assert.That(actual[preview.QueuePosition - 1].CombatantId, Is.EqualTo(before.Active.Id));
                Assert.That(result.State.Now, Is.EqualTo(actual[0].ReadyAt));
            }
            else
            {
                Assert.That(game.State.Order, Is.EqualTo(before.Order));
                Assert.That(game.State.Now, Is.EqualTo(before.Now));
                Assert.That(game.State.TurnCost, Is.EqualTo(before.TurnCost + preview.TimeCost));
                Assert.That(game.State.ActionsRemaining, Is.EqualTo(preview.ActionsRemaining));
            }
            Conserved(result.State);
            if (trace) Trace(game.State, command.Kind.ToString(), preview);
            return preview;
        }

        internal static void Reject(Battle game, BattleCommand command, CommandRejection reason)
        {
            var state = game.State;
            var order = state.Order;
            var random = state.Random.Serialize();
            var zones = state.Heroes.Values.Select(Piles).ToArray();
            Assert.That(state.Preview(command).Rejection, Is.EqualTo(reason));
            var result = game.Execute(command);
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Rejection, Is.EqualTo(reason));
            Assert.That(game.State, Is.SameAs(state));
            Assert.That(game.State.Order, Is.EqualTo(order));
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(random));
            Assert.That(game.State.Heroes.Values.Select(Piles), Is.EqualTo(zones));
        }

        internal static void Trace(BattleState state, string step, BattlePreview plan = null)
        {
            string Label(Cell c) => $"{(char)('A' + c.X)}{c.Y + 1}";
            string Unit(Combatant c) => $"{c.Id}@{Label(c.Position)}/{c.Facing}";
            var hero = state.Setup.Combatants.First(c => c.Team == Team.Player);
            var z = state.Heroes[hero.Id];
            var queue = string.Join(" ", state.Order.Select(t => $"{t.CombatantId}@{t.ReadyAt}#{t.RegistrationOrder}"));
            string cards = plan == null ? "-" : string.Join(",", plan.Cards.Select(c => $"{c.InstanceId}/{c.Copy.CopyId}"));
            string path = plan == null ? "-" : string.Join(">", plan.Path.Select(Label));
            string next = plan == null ? "-" : $"{plan.NextTurn.ReadyAt}#{plan.NextTurn.RegistrationOrder}";
            TestContext.WriteLine($"{step} active={Unit(state.Active)} hero={Unit(hero)} card={cards} path={path} " +
                $"H/D/G/X={z.Hand.Count}/{z.DrawPile.Count}/{z.Graveyard.Count}/{z.Exhausted.Count} " +
                $"actions={state.ActionsRemaining} cost={state.TurnCost} now={state.Now} projected={next} " +
                $"pending={state.PendingFacing?.ToString() ?? "-"} queue=[{queue}]");
        }
    }
}

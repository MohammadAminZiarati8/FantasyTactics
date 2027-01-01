using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("AI"), Category("Battle"), Category("Cards"), Category("Turns"), Category("Board")]
    [Category("Combat"), Category("Movement"), Category("Targeting"), Category("Randomness")]
    public sealed class EnemyActionTests
    {
        private static string Label(BattleCommand command)
        {
            if (command.Destination is Cell cell)
                return $"{command.FixedCardId}:{(char)('A' + cell.X)}{cell.Y + 1}";
            return command.FixedCardId == null ? command.Kind.ToString() : $"{command.FixedCardId}:{command.TargetId}";
        }

        // Brute force the full board and roster, independently of the generator's candidate search.
        private static IEnumerable<BattleCommand> Commands(BattleState state)
        {
            var key = state.Current;
            var field = state.Setup.Field;
            foreach (var card in state.Catalog.Cards.Values.Where(c => c.Access == CardAccess.Enemy))
            {
                foreach (var target in state.Setup.Participants)
                    yield return EnemyCard(key, card.Id, target.Id);
                for (int y = 0; y < field.Rows; y++)
                    for (int x = 0; x < field.Columns; x++)
                        yield return BasicMove(key, card.Id, new Cell(x, y));
            }
            yield return ForcedWait(key);
            yield return EndTurn(key);
        }

        private static IReadOnlyList<BattlePreview> Compare(BattleState state)
        {
            var before = Snapshot(state);
            var options = state.LegalEnemyActions();
            var generated = options.Select(p => Label(p.Command)).ToArray();
            var accepted = Commands(state).Where(c => state.Preview(c).IsValid).Select(Label).ToArray();
            TestContext.WriteLine($"{state.Active.Id} r{state.Revision} t={state.Now}");
            TestContext.WriteLine($"Generated ({generated.Length}) {string.Join(" ", generated)}");
            TestContext.WriteLine($"Accepted  ({accepted.Length}) {string.Join(" ", accepted)}");
            Assert.That(generated, Is.Unique);
            Assert.That(generated, Is.EquivalentTo(accepted));
            Assert.That(state.LegalEnemyActions().Select(p => Label(p.Command)), Is.EqualTo(generated));
            foreach (var option in options)
            {
                Assert.That(option.IsValid, Is.True);
                Assert.That(option.Command.Identity, Is.EqualTo(state.Current));
                var applied = new Battle(state).Execute(option.Command);
                Assert.That(applied.Applied, Is.True, Label(option.Command));
                Assert.That(applied.Preview.Path, Is.EqualTo(option.Path));
                Assert.That(applied.Preview.Order, Is.EqualTo(option.Order));
                Assert.That(applied.Preview.TimeCost, Is.EqualTo(option.TimeCost));
            }
            Assert.That(Snapshot(state), Is.EqualTo(before));
            return options;
        }

        [Test, Category("Campaign")]
        public void M1EnemyOptionsTraceMatchesEveryCommandAndKeepsBanditCooldownsSeparate()
        {
            var game = Tutorial();
            Assert.That(game.State.LegalEnemyActions(), Is.Empty);
            Play(game, Move(game.State.Current, 5, At("D5")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, PlayCard(game.State.Current, 4, "m1_enemy_1"));
            var first = game.State;
            var options = Compare(first);
            Assert.That(options.Take(2).Select(p => Label(p.Command)),
                Is.EqualTo(new[] { "bandit_cut:aldric", "bandit_guard:m1_enemy_1" }));
            // Two equally short paths to E3, with north before east in the shared search.
            Assert.That(options.Single(p => p.Destination.Equals(At("E3"))).Path,
                Is.EqualTo(new[] { At("D4"), At("D3"), At("E3") }));
            Reject(game, ForcedWait(first.Current), CommandRejection.ActionsAvailable);
            Play(game, options[1].Command);
            var next = Compare(game.State);
            Assert.That(next.Last().Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(next.Any(p => p.Command.FixedCardId == "bandit_guard"), Is.False);
            Assert.That(game.State.CardReadyAt("m1_enemy_1", "bandit_guard"), Is.EqualTo(new BattleTime(8)));
            Assert.That(first.CardReadyAt("m1_enemy_1", "bandit_guard"), Is.EqualTo(BattleTime.Zero));
            Play(game, next.Last().Command);
            Play(game, Wait(game.State.Current));
            Assert.That(game.State.Active.Id, Is.EqualTo("m1_enemy_2"));
            Assert.That(game.State.CardReadyAt("m1_enemy_2", "bandit_guard"), Is.EqualTo(BattleTime.Zero));
            var second = Compare(game.State);
            Play(game, second.Single(p => p.Command.FixedCardId == "bandit_guard").Command);
            Play(game, EndTurn(game.State.Current));
            Play(game, Wait(game.State.Current));
            Assert.That(game.State.Active.DefinitionId, Is.EqualTo("bow"));
            Compare(game.State);
        }

        [TestCase(4)]
        [TestCase(8)]
        public void BowOptionsTraceUsesStableTargetAndDestinationOrderAndRechecksAfterMoving(int directions)
        {
            var game = EnemyFixture.Bow(movement: new MovementRules(directions), secondHero: true);
            var options = Compare(game.State);
            Assert.That(options.Take(4).Select(p => Label(p.Command)), Is.EqualTo(new[]
                { "bandit_arrow:aldric", "bandit_arrow:lyra", "bow_step:B1", "bow_step:C1" }));
            Assert.That(options.TakeLast(2).Select(p => Label(p.Command)),
                Is.EqualTo(new[] { "heavy_arrow:aldric", "heavy_arrow:lyra" }));
            Play(game, options.Single(p => p.Destination.Equals(At("C1"))).Command);
            Assert.That(game.State.LegalEnemyActions(), Is.Empty);
            Reject(game, ForcedWait(game.State.Current), CommandRejection.AwaitingFacing);
            Play(game, ConfirmFacing(game.State.Current));
            var after = Compare(game.State);
            Assert.That(after.Select(p => Label(p.Command)), Has.No.Member("heavy_arrow:aldric"));
            Assert.That(after.Select(p => Label(p.Command)), Has.Member("bandit_arrow:aldric"));
            Assert.That(after.Last().Command.Kind, Is.EqualTo(CommandKind.EndTurn));
        }

        [Test]
        public void OnlyAMoveIsLegalBehindAWallAndOnlyAnAttackIsLegalWhenTrapped()
        {
            var wall = new[] { At("B1") };
            var game = EnemyFixture.Bow(field: new Battlefield(4, 2, wall, wall));
            var moves = Compare(game.State);
            Assert.That(moves, Is.Not.Empty);
            Assert.That(moves.All(p => p.Command.Kind == CommandKind.BasicMove), Is.True);
            Reject(game, ForcedWait(game.State.Current), CommandRejection.ActionsAvailable);
            var trapped = Duel(field: new Battlefield(2, 1, Array.Empty<Cell>(), Array.Empty<Cell>()),
                hero: "B1", foe: "A1");
            Play(trapped, Wait(trapped.State.Current));
            Assert.That(Label(Compare(trapped.State).Single().Command), Is.EqualTo("hit:hero"));
            Reject(trapped, ForcedWait(trapped.State.Current), CommandRejection.ActionsAvailable);
        }

        [Test]
        public void NoEnemyOptionsWhenTheFirstAttackEndsTheBattle()
        {
            var game = CombatFixture.Encounter(hero: Vitals.Full(1));
            Play(game, Wait(game.State.Current));
            Play(game, EnemyCard(game.State.Current, "hit", "hero"));
            Assert.That(game.State.Outcome, Is.EqualTo(BattleOutcome.Defeat));
            Assert.That(game.State.LegalEnemyActions(), Is.Empty);
            Reject(game, ForcedWait(game.State.Current), CommandRejection.BattleCompleted);
        }
    }
}

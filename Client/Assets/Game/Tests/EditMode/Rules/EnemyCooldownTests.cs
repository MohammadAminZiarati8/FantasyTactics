using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.BattleCommand;
using static Game.Rules.Tests.BattleFixture;
using static Game.Rules.Tests.EnemyFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("AI"), Category("Turns"), Category("Battle"), Category("Cards"), Category("Board")]
    [Category("Movement"), Category("Combat"), Category("Targeting"), Category("Randomness")]
    public sealed class EnemyCooldownTests
    {
        private const string Heavy = "heavy_arrow";
        private const string Quick = "bandit_arrow";

        private static bool Offered(BattleState state, string id) =>
            state.LegalEnemyActions().Any(p => p.Command.FixedCardId == id);

        private static void Step(Battle game, string destination)
        {
            Play(game, BasicMove(game.State.Current, "bow_step", At(destination)));
            Play(game, ConfirmFacing(game.State.Current));
        }

        [Test]
        public void PreviewCancelRejectionAndStaleCommandsCannotStartOrExtendCooldown()
        {
            var game = Bow();
            var before = game.State;
            var shot = EnemyCard(before.Current, Heavy, "aldric");
            var selected = game.Select(shot);
            Assert.That(selected.IsValid, Is.True);
            Assert.That(Offered(before, Heavy), Is.True);
            game.Cancel();
            Assert.That(game.Confirm(selected).Rejection, Is.EqualTo(CommandRejection.InactivePreview));
            Reject(game, EnemyCard(before.Current, Heavy, "archer"), CommandRejection.TargetingFailed);
            Assert.That(before.CardReadyAt("archer", Heavy), Is.EqualTo(BattleTime.Zero));
            Assert.That(game.Confirm(game.Select(shot)).Applied, Is.True);
            Reject(game, shot, CommandRejection.StaleRevision);
            Reject(game, EnemyCard(game.State.Current, Heavy, "aldric"), CommandRejection.CardOnCooldown);
            Assert.That(before.CardReadyAt("archer", Heavy), Is.EqualTo(BattleTime.Zero));
            Assert.That(game.State.CardReadyAt("archer", Heavy), Is.EqualTo(new BattleTime(15)));
            Assert.That(game.State.Heroes, Is.SameAs(before.Heroes));
            Assert.That(game.State.Random.Serialize(), Is.EqualTo(before.Random.Serialize()));
            Assert.That(Offered(game.State, Quick), Is.True);
            Assert.That(Offered(game.State, Heavy), Is.False);
        }

        [Test]
        public void BattleClockAloneControlsReadinessAcrossMovementAndResume()
        {
            var game = Bow();
            Step(game, "B1");
            Step(game, "A1");
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(10)));
            Play(game, EnemyCard(game.State.Current, Heavy, "aldric"));
            Play(game, EndTurn(game.State.Current));
            game = new Battle(game.State);
            var state = game.State;
            Assert.That(state.Now, Is.EqualTo(new BattleTime(18)));
            Assert.That(state.CardReadyAt("archer", Heavy), Is.EqualTo(new BattleTime(25)));
            Assert.That(Offered(state, "bow_step"), Is.True);
            Step(game, "B1");
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(23)));
            Step(game, "A1");
            Assert.That(game.State.TurnCost, Is.EqualTo(new BattleTime(5)));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(23)));
            Assert.That(game.State.CardReadyAt("archer", "bow_step"), Is.EqualTo(game.State.Now));
            Assert.That(Offered(game.State, Heavy), Is.False);
            Reject(game, EnemyCard(game.State.Current, Heavy, "aldric"), CommandRejection.CardOnCooldown);
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(28)));
            Assert.That(Offered(game.State, Heavy), Is.True);
        }

        [Test]
        public void ZeroCooldownCanHitTwiceWithTwoCostsAndNoExtraTurn()
        {
            var game = Bow();
            var initial = game.State;
            for (int i = 0; i < 2; i++)
            {
                var shot = game.State.LegalEnemyActions().Single(p => p.Command.FixedCardId == Quick);
                Assert.That(shot.NextTurn.ReadyAt, Is.EqualTo(new BattleTime(4 * (i + 1))));
                Play(game, shot.Command);
            }
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(8)));
            Assert.That(game.State.Setup.Find("aldric").Vitals.Hp, Is.EqualTo(120 - 2 * 13));
            Assert.That(game.State.Heroes, Is.SameAs(initial.Heroes));
            Assert.That(game.State.Catalog.Units["bow"].FixedCards, Is.EqualTo(new[] { "bow_step", Quick, Heavy }));
        }

        [Test]
        public void MovementAndAnotherArchersShotStayAvailableDuringCooldown()
        {
            var game = Bow("G1", secondBow: "B2");
            var other = game.State.Order.Single(t => t.CombatantId == "other");
            Play(game, EnemyCard(game.State.Current, Heavy, "aldric"));
            var actions = game.State.LegalEnemyActions();
            Assert.That(actions.Any(p => p.Command.Kind == CommandKind.EnemyCard), Is.False);
            Assert.That(actions.Any(p => p.Command.Kind == CommandKind.BasicMove), Is.True);
            Assert.That(game.State.Order.Single(t => t.CombatantId == "other"), Is.EqualTo(other));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Active.Id, Is.EqualTo("other"));
            Assert.That(game.State.CardReadyAt("other", Heavy), Is.EqualTo(BattleTime.Zero));
            Assert.That(Offered(game.State, Heavy), Is.True);
            Step(game, "B1");
            Play(game, EnemyCard(game.State.Current, Heavy, "aldric"));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(8)));
            Assert.That(game.State.CardReadyAt("other", Heavy), Is.EqualTo(new BattleTime(15)));
            Assert.That(game.State.CardReadyAt("archer", Heavy), Is.EqualTo(new BattleTime(15)));
            Assert.That(Offered(game.State, Heavy), Is.False);
            Assert.That(Offered(game.State, "bow_step"), Is.True);
            Reject(game, ForcedWait(game.State.Current), CommandRejection.ActionsAvailable);
        }

        [Test]
        public void ForcedWaitIgnoresAnotherArchersEarlierCooldown()
        {
            var field = new Battlefield(7, 2, new[] { At("B1"), At("B2") }, Array.Empty<Cell>());
            var game = Bow("G1", field: field, secondBow: "A2", configure: json =>
                json["cards"].Single(c => (string)c["id"] == Heavy)["cooldown"] = 2);
            Play(game, EnemyCard(game.State.Current, Heavy, "aldric"));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Active.Id, Is.EqualTo("other"));
            Assert.That(game.State.CardReadyAt("archer", Heavy), Is.EqualTo(new BattleTime(2)));
            var wait = Play(game, game.State.LegalEnemyActions().Single().Command);
            Assert.That(wait.TimeCost, Is.EqualTo(new BattleTime(3)));
        }

        [Test]
        public void TwoCoolingCardsUseTheNearestFutureTimeForThisActor()
        {
            var blocked = new Battlefield(7, 1, new[] { At("B1") }, Array.Empty<Cell>());
            var game = Bow("G1", field: blocked, configure: json =>
            {
                ((JArray)json["enemies"][1]["fixedCards"]).Add("bandit_guard");
                json["cards"].Single(c => (string)c["id"] == "bandit_guard")["cooldown"] = 13;
            });
            Play(game, EnemyCard(game.State.Current, Heavy, "aldric"));
            Play(game, EnemyCard(game.State.Current, "bandit_guard", "archer"));
            var state = game.State;
            Assert.That(state.Now, Is.EqualTo(new BattleTime(12)));
            Assert.That(state.CardReadyAt("archer", Heavy), Is.EqualTo(new BattleTime(15)));
            Assert.That(state.CardReadyAt("archer", "bandit_guard"), Is.EqualTo(new BattleTime(13)));
            var wait = Play(game, state.LegalEnemyActions().Single().Command);
            Assert.That(wait.TimeCost, Is.EqualTo(new BattleTime(1)));
            Assert.That(Offered(game.State, "bandit_guard"), Is.True);
            Assert.That(Offered(game.State, Heavy), Is.False);
        }

        [TestCase(3, 100)]
        [TestCase(5, 100)]
        [TestCase(3, 150)]
        public void TrappedArcherEndsForFreeThenWaitsOnlyUntilReady(int cap, int speed)
        {
            // The log blocks movement, and G1 is outside the repeatable shot's range.
            var field = new Battlefield(7, 1, new[] { At("B1") }, Array.Empty<Cell>());
            var game = Bow("G1", field: field, rules: new TurnRules(waitingCost: 40, enemyWaitingCap: cap),
                configure: json => json["enemies"][1]["speed"] = speed);
            var shot = game.State.LegalEnemyActions().Single();
            Assert.That(shot.Command.FixedCardId, Is.EqualTo(Heavy));
            Play(game, shot.Command);
            Reject(game, ForcedWait(game.State.Current), CommandRejection.AlreadyActed);
            var end = game.State.LegalEnemyActions().Single();
            Assert.That(end.Command.Kind, Is.EqualTo(CommandKind.EndTurn));
            Assert.That(end.TimeCost, Is.EqualTo(BattleTime.Zero));
            Play(game, end.Command);
            var expected = new BattleTime(800, speed);
            Assert.That(game.State.Now, Is.EqualTo(expected));
            var ready = new BattleTime(15);
            while (expected.CompareTo(ready) < 0)
            {
                var state = game.State;
                var wait = state.LegalEnemyActions().Single();
                Assert.That(wait.Command.Kind, Is.EqualTo(CommandKind.ForcedWait));
                Assert.That(state.CardReadyAt("archer", Heavy), Is.EqualTo(ready));
                Reject(game, EnemyCard(state.Current, Heavy, "aldric"), CommandRejection.CardOnCooldown);
                expected += new BattleTime(cap);
                if (expected.CompareTo(ready) > 0) expected = ready;
                Assert.That(wait.TimeCost, Is.EqualTo(expected - state.Now));
                Assert.That(wait.NextTurn.ReadyAt, Is.EqualTo(expected));
                Play(game, wait.Command);
                Assert.That(game.State.Now, Is.EqualTo(expected));
            }
            Assert.That(Offered(game.State, Heavy), Is.True);
            Reject(game, ForcedWait(game.State.Current), CommandRejection.ActionsAvailable);
            Play(game, EnemyCard(game.State.Current, Heavy, "aldric"));
            Assert.That(game.State.CardReadyAt("archer", Heavy), Is.EqualTo(new BattleTime(30)));
        }

        [Test]
        public void FullyBlockedWithoutCooldownWaitsThreeAndLetsAnEarlierHeroReopenTheRoute()
        {
            var field = new Battlefield(4, 1, Array.Empty<Cell>(), Array.Empty<Cell>());
            var game = Bow("B1", field: field, rules: new TurnRules(waitingCost: 2), configure: json =>
                json["cards"].Single(c => (string)c["id"] == Quick)["minRange"] = 2);
            var wait = game.State.LegalEnemyActions().Single();
            Assert.That(wait.Command.Kind, Is.EqualTo(CommandKind.ForcedWait));
            Assert.That(wait.TimeCost, Is.EqualTo(new BattleTime(3)));
            Play(game, wait.Command);
            Assert.That(game.State.Active.Id, Is.EqualTo("aldric"));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(2)));
            Reject(game, ForcedWait(game.State.Current), CommandRejection.WrongTeam);
            Play(game, Move(game.State.Current, 5, At("C1")));
            Play(game, ConfirmFacing(game.State.Current));
            Play(game, EndTurn(game.State.Current));
            Assert.That(game.State.Now, Is.EqualTo(new BattleTime(3)));
            Assert.That(game.State.LegalEnemyActions().Select(p => p.Destination), Has.Member(At("B1")));
            Reject(game, ForcedWait(game.State.Current), CommandRejection.ActionsAvailable);
        }
    }
}

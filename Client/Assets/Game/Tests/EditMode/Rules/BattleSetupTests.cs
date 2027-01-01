using System;
using System.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Board"), Category("Combat")]
    public sealed class BattleSetupTests
    {
        private static Combatant Unit(string id, Team team, string cell, Facing facing = Facing.North) =>
            new Combatant(id, team, At(cell), facing, Vitals.Full(10));

        [TestCase("first", "B1")]  // Duplicate ID across teams.
        [TestCase("second", "A1")] // Shared cell.
        [TestCase("second", "D1")] // Outside the columns.
        [TestCase("second", "A3")] // Outside the rows.
        [TestCase("second", "A0")]
        [TestCase("second", "C2")] // Impassable.
        public void InvalidDeploymentIsRejected(string id, string cell)
        {
            var field = new Battlefield(3, 2, new[] { At("C2") }, Array.Empty<Cell>());
            var roster = new[] { Unit("first", Team.Player, "A1"), Unit(id, Team.Enemy, cell) };
            Assert.Throws<ArgumentException>(() => new BattleSetup(field, roster));
        }

        [Test]
        public void CombatantsRequireAnIdTeamFacingAndVitals()
        {
            Assert.Throws<ArgumentException>(() => Unit(" ", Team.Player, "A1"));
            Assert.Throws<ArgumentOutOfRangeException>(() => Unit("a", (Team)9, "A1"));
            Assert.Throws<ArgumentOutOfRangeException>(() => Unit("a", Team.Player, "A1", (Facing)9));
            Assert.Throws<ArgumentNullException>(() =>
                new Combatant("a", Team.Player, At("A1"), Facing.East, null));
        }

        [Test]
        public void BothTeamsMustStartWithLivingCombatants()
        {
            var field = new Battlefield(2, 1, Array.Empty<Cell>(), Array.Empty<Cell>());
            var player = Unit("a", Team.Player, "A1");
            var defeated = new Combatant("b", Team.Enemy, At("B1"), Facing.West, Vitals.Full(1).TakeDamage(1));
            Assert.Throws<ArgumentException>(() => new BattleSetup(field, new[] { player }));
            Assert.Throws<ArgumentException>(() => new BattleSetup(field, new[] { player, defeated }));
        }

        [Category("Movement")]
        [Test]
        public void UnequalTeamsKeepInputOrderAndIndependentPositionsOnLargerField()
        {
            var field = new Battlefield(10, 10, Array.Empty<Cell>(), Array.Empty<Cell>());
            var vitals = new Vitals(20, 12, 3, 7);
            var roster = new[]
            {
                new Combatant("z", Team.Player, At("J10"), Facing.West, vitals),
                Unit("a", Team.Player, "B2", Facing.East),
                Unit("x", Team.Player, "G8", Facing.South),
                Unit("b", Team.Player, "A1", Facing.North),
                Unit("other", Team.Enemy, "I10")
            };
            var battle = new BattleSetup(field, roster);
            Array.Reverse(roster);

            Assert.That(battle.Combatants.Select(c => c.Id), Is.EqualTo(new[] { "z", "a", "x", "b", "other" }));
            Assert.That(battle.Combatants.Take(4).Select(c => c.Facing),
                Is.EqualTo(new[] { Facing.West, Facing.East, Facing.South, Facing.North }));
            Assert.That(battle.Combatants[0].Vitals, Is.SameAs(vitals));
            Assert.That(battle.OccupantAt(At("J10"), Team.Enemy), Is.EqualTo(Occupant.Enemy));
            Assert.That(battle.MovementFor("z", 1).CanStop(At("J9")), Is.True);
            Assert.That(battle.MovementFor("z", 1).CanStop(At("I10")), Is.False);
        }

        [Category("Movement")]
        [Test]
        public void DefaultMovementUsesTheMoversTeamForTraversalButNeverStopsOnUnits()
        {
            var field = new Battlefield(5, 1, Array.Empty<Cell>(), Array.Empty<Cell>());
            var battle = new BattleSetup(field, new[]
            {
                Unit("left", Team.Player, "A1"),
                Unit("blocker", Team.Player, "C1"),
                Unit("right", Team.Enemy, "E1")
            });
            var left = battle.MovementFor("left", 3);
            var right = battle.MovementFor("right", 3);
            Assert.That(left.CanStop(At("C1")), Is.False);
            Assert.That(left.PathTo(At("D1")), Is.EqualTo(new[] { At("B1"), At("C1"), At("D1") }));
            Assert.That(right.CanStop(At("D1")), Is.True);
            Assert.That(right.CanStop(At("C1")), Is.False);
            Assert.That(right.CanStop(At("B1")), Is.False);
        }
    }
}

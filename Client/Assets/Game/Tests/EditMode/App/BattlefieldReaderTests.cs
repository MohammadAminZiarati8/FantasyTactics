using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Game.App.Tests
{
    [Category("App")]
    public sealed class BattlefieldReaderTests
    {
        private sealed class MemorySource : IBattlefieldSource
        {
            private readonly BattlefieldDefinition definition;

            public MemorySource(BattlefieldDefinition definition) => this.definition = definition;

            public BattlefieldDefinition Read(string id) => definition;
        }

        private static BattlefieldView Read(BattlefieldDefinition definition) =>
            new BattlefieldReader(new MemorySource(definition)).Read(definition.Id);

        private static CellPosition At(string label) => new(label[0] - 'A', int.Parse(label.Substring(1)) - 1);

        // Facing and vitals are temporary fixture values, separate from the campaign layout.
        private static CombatantStart Hero(string id, string cell) =>
            new(id, Team.Player, At(cell), Facing.North, maxHp: 10, hp: 10, shield: 0, shieldLimit: 5);

        private static CombatantStart Enemy(string id, string cell) =>
            new(id, Team.Enemy, At(cell), Facing.South, maxHp: 5, hp: 5, shield: 0, shieldLimit: 2);

        [Test]
        public void TutorialFieldPreservesOrderedStartsAndObstacles()
        {
            var view = Read(new BattlefieldDefinition("m1", "narvan_m1", 1, 8, 8,
                new[]
                {
                    new TerrainTile(At("B4"), "oak", walkable: false, transparent: false),
                    new TerrainTile(At("G5"), "tree", walkable: false, transparent: false),
                    new TerrainTile(At("B6"), "log", walkable: false, transparent: true),
                    new TerrainTile(At("F3"), "log", walkable: false, transparent: true)
                },
                new[]
                {
                    Hero("aldric", "D7"), Hero("lyra", "C7"), Hero("thorgar", "E7"),
                    Enemy("m1_enemy_1", "D4"), Enemy("m1_enemy_2", "B2"), Enemy("m1_enemy_3", "G2")
                }));

            Assert.That(view.Id, Is.EqualTo("m1"));
            Assert.That(view.LayoutId, Is.EqualTo("narvan_m1"));
            Assert.That(view.ContentVersion, Is.EqualTo(1));
            Assert.That(view.Columns, Is.EqualTo(8));
            Assert.That(view.Rows, Is.EqualTo(8));
            Assert.That(view.Combatants.Select(c => c.Id), Is.EqualTo(new[]
                { "aldric", "lyra", "thorgar", "m1_enemy_1", "m1_enemy_2", "m1_enemy_3" }));
            Assert.That(view.Combatants.Select(c => c.Position), Is.EqualTo(new[]
            {
                new CellPosition(3, 6), new CellPosition(2, 6), new CellPosition(4, 6),
                new CellPosition(3, 3), new CellPosition(1, 1), new CellPosition(6, 1)
            }));

            for (int i = 0; i < view.Combatants.Count; i++)
            {
                var unit = view.Combatants[i];
                Assert.That(unit.Team, Is.EqualTo(i < 3 ? Team.Player : Team.Enemy));
                Assert.That(unit.Facing, Is.EqualTo(i < 3 ? Facing.North : Facing.South));
                Assert.That(view.CellAt(unit.Position).Occupant, Is.SameAs(unit));
                TestContext.WriteLine($"{unit.Id} {unit.Team} ({unit.Position.X},{unit.Position.Y})");
            }

            var cells = (from y in Enumerable.Range(0, view.Rows)
                         from x in Enumerable.Range(0, view.Columns)
                         select view.CellAt(new CellPosition(x, y))).ToArray();
            Assert.That(cells.Count(c => c.Walkable), Is.EqualTo(60));
            Assert.That(cells.Count(c => c.Occupant != null), Is.EqualTo(6));
            Assert.That(view.CellAt(At("D6")).Occupant, Is.Null);
            Assert.That(view.CellAt(At("D6")).TerrainId, Is.Null);
            Assert.That(view.CellAt(At("D6")).Transparent, Is.True);
            AssertObstacle("B4", "oak", false);
            AssertObstacle("G5", "tree", false);
            AssertObstacle("B6", "log", true);
            AssertObstacle("F3", "log", true);

            void AssertObstacle(string label, string id, bool transparent)
            {
                var cell = view.CellAt(At(label));
                Assert.That(cell.Position, Is.EqualTo(At(label)));
                Assert.That(cell.TerrainId, Is.EqualTo(id));
                Assert.That(cell.Walkable, Is.False);
                Assert.That(cell.Transparent, Is.EqualTo(transparent));
                TestContext.WriteLine($"{label} {cell.TerrainId} walkable={cell.Walkable} transparent={cell.Transparent}");
            }
        }

        [TestCase("A1", true)]
        [TestCase("J8", false)]
        public void RectangularFieldUsesSuppliedTerrainAndUnequalTeams(string start, bool transparent)
        {
            var view = Read(new BattlefieldDefinition("test", "alternate", 7, 10, 8,
                new[] { new TerrainTile(At("J8"), "bridge", walkable: true, transparent: transparent) },
                new[]
                {
                    new CombatantStart("z", Team.Player, At(start), Facing.West, 20, 12, 3, 7),
                    Enemy("other", "I8"), Hero("a", "C1")
                }));

            Assert.That(view.ContentVersion, Is.EqualTo(7));
            Assert.That(view.Columns, Is.EqualTo(10));
            Assert.That(view.Rows, Is.EqualTo(8));
            Assert.That(view.Combatants.Select(c => c.Id), Is.EqualTo(new[] { "z", "other", "a" }));
            var first = view.Combatants[0];
            Assert.That(first.Facing, Is.EqualTo(Facing.West));
            Assert.That(first.MaxHp, Is.EqualTo(20));
            Assert.That(first.Hp, Is.EqualTo(12));
            Assert.That(first.Shield, Is.EqualTo(3));
            Assert.That(first.ShieldLimit, Is.EqualTo(7));
            Assert.That(view.CellAt(At(start)).Occupant, Is.SameAs(first));
            var bridge = view.CellAt(At("J8"));
            Assert.That(bridge.TerrainId, Is.EqualTo("bridge"));
            Assert.That(bridge.Transparent, Is.EqualTo(transparent));
            Assert.That(bridge.Walkable, Is.True);
            Assert.That(bridge.Occupant != null, Is.EqualTo(start == "J8"));
            Assert.Throws<ArgumentOutOfRangeException>(() => view.CellAt(At("J9")));
        }

        private static BattlefieldDefinition Small(TerrainTile[] tiles, CombatantStart[] roster) =>
            new("test", "small", 1, 3, 2, tiles, roster);

        [Test]
        public void MovementSeparatesPassageFromStopsAndReturnsImmutableSnapshots()
        {
            var view = Read(Small(new[] { new TerrainTile(At("B2"), "log", false, true) },
                new[] { Hero("a", "A1"), Hero("b", "B1"), Enemy("c", "C2") }));
            var moves = view.MovementFor("a", 3);
            Assert.That(moves.Destinations, Is.EquivalentTo(new[] { At("A2"), At("C1") }));
            Assert.That(view.MovementFor("a", 0).Destinations, Is.Empty);
            foreach (string cell in new[] { "A1", "B1", "B2", "C2", "D1" })
            {
                Assert.That(moves.TryPreview(At(cell), out var invalid), Is.False, cell);
                Assert.That(invalid, Is.Null);
            }
            Assert.That(moves.TryPreview(At("C1"), out var first), Is.True);
            Assert.That(moves.TryPreview(At("A2"), out var second), Is.True);
            Assert.That(first.Path, Is.EqualTo(new[] { At("A1"), At("B1"), At("C1") }));
            Assert.That(second.Path, Is.EqualTo(new[] { At("A1"), At("A2") }));
            Assert.That(second.Sight.Single().Visible, Is.True); // through the log
            Assert.Throws<NotSupportedException>(() => ((IList<CellPosition>)moves.Destinations).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<CellPosition>)first.Path).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<EnemySight>)second.Sight).Clear());
            Assert.That(view.CellAt(At("A1")).Occupant.Id, Is.EqualTo("a"));
            Assert.That(view.CellAt(At("C1")).Occupant, Is.Null);
        }

        [Test]
        public void SightUsesDestinationAndOpposingTeamRegardlessOfDistance()
        {
            var view = Read(new BattlefieldDefinition("test", "wide", 1, 8, 3,
                new[] { new TerrainTile(At("D1"), "wall", false, false) },
                new[] { Hero("far", "H1"), Enemy("actor", "A2"), Hero("near", "C2"), Enemy("ally", "A3") }));
            var moves = view.MovementFor("actor", 1);
            foreach (var cell in new[] { "A1", "B2", "A1" })
            {
                Assert.That(moves.TryPreview(At(cell), out var preview), Is.True);
                Assert.That(preview.Sight.Select(s => s.Id), Is.EqualTo(new[] { "far", "near" }));
                Assert.That(preview.Sight.Select(s => s.Visible), Is.EqualTo(new[] { cell == "B2", true }));
            }
        }

        [Test]
        public void ViewIsReadOnlyAndDetachedFromSourceArrays()
        {
            var tiles = new[] { new TerrainTile(At("B1"), "rock", false, true) };
            var roster = new[] { Hero("a", "A1"), Enemy("b", "C1") };
            var view = Read(Small(tiles, roster));
            tiles[0] = null;
            Array.Reverse(roster);
            Assert.Throws<NotSupportedException>(() => ((IList<CombatantStart>)view.Combatants)[0] = roster[0]);
            Assert.That(view.Combatants[0].Id, Is.EqualTo("a"));
            Assert.That(view.CellAt(At("A1")).Occupant.Id, Is.EqualTo("a"));
            Assert.That(view.CellAt(At("B1")).TerrainId, Is.EqualTo("rock"));
        }

        [TestCase(0, 2)]
        [TestCase(3, -1)]
        public void RejectsInvalidDimensions(int columns, int rows)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Read(new BattlefieldDefinition(
                "test", "small", 1, columns, rows, Array.Empty<TerrainTile>(),
                new[] { Hero("a", "A1"), Enemy("b", "C1") })));
        }

        [TestCase("a", "B1")] // duplicate ID
        [TestCase("b", "A1")] // occupied
        [TestCase("b", "B2")] // blocked
        [TestCase("b", "D1")] // outside
        [TestCase(" ", "C1")]
        public void RejectsInvalidStart(string id, string cell)
        {
            Assert.Throws<ArgumentException>(() => Read(Small(
                new[] { new TerrainTile(At("B2"), "log", false, true) },
                new[] { Hero("a", "A1"), Enemy(id, cell) })));
        }

        [Test]
        public void RejectsDefeatedCombatantAndMissingOpponent()
        {
            var hero = Hero("a", "A1");
            var defeated = new CombatantStart("b", Team.Enemy, At("C1"), Facing.East, 5, 0, 0, 2);
            Assert.Throws<ArgumentException>(() => Read(Small(Array.Empty<TerrainTile>(), new[] { hero, defeated })));
            Assert.Throws<ArgumentException>(() => Read(Small(Array.Empty<TerrainTile>(), new[] { hero })));
        }

        [TestCase((Team)9, Facing.East, 0)]
        [TestCase(Team.Enemy, (Facing)9, 0)]
        [TestCase(Team.Enemy, Facing.East, 3)]
        public void RejectsUnknownTeamFacingOrShieldAboveLimit(Team team, Facing facing, int shield)
        {
            var start = new CombatantStart("b", team, At("C1"), facing, 5, 5, shield, 2);
            Assert.Throws<ArgumentOutOfRangeException>(() => Read(Small(
                Array.Empty<TerrainTile>(), new[] { Hero("a", "A1"), start })));
        }

        [Test]
        public void RejectsMissingOrMismatchedSourceResult()
        {
            var valid = Small(Array.Empty<TerrainTile>(), new[] { Hero("a", "A1"), Enemy("b", "C1") });
            Assert.Throws<ArgumentNullException>(() => new BattlefieldReader(null));
            Assert.Throws<InvalidOperationException>(() => new BattlefieldReader(new MemorySource(null)).Read("missing"));
            var reader = new BattlefieldReader(new MemorySource(valid));
            Assert.Throws<ArgumentException>(() => reader.Read(" "));
            Assert.Throws<InvalidOperationException>(() => reader.Read("other"));
        }

        [Test]
        public void RejectsDuplicateAndOutOfBoundsTerrainEvenIfWalkable()
        {
            var roster = new[] { Hero("a", "A1"), Enemy("b", "C1") };
            var tile = new TerrainTile(At("B1"), "sand", true, true);
            Assert.Throws<ArgumentException>(() => Read(Small(new[] { tile, tile }, roster)));
            Assert.Throws<ArgumentException>(() => Read(Small(
                new[] { new TerrainTile(At("A3"), "sand", true, true) }, roster)));
        }

        [Test]
        public void RequiresIdentityVersionAndCompleteDefinition()
        {
            var tiles = Array.Empty<TerrainTile>();
            var roster = new[] { Hero("a", "A1"), Enemy("b", "C1") };
            Assert.Throws<ArgumentException>(() => new BattlefieldDefinition(" ", "layout", 1, 3, 2, tiles, roster));
            Assert.Throws<ArgumentException>(() => new BattlefieldDefinition("id", null, 1, 3, 2, tiles, roster));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattlefieldDefinition("id", "layout", 0, 3, 2, tiles, roster));
            Assert.Throws<ArgumentNullException>(() => Small(null, roster));
            Assert.Throws<ArgumentNullException>(() => Small(tiles, null));
            Assert.Throws<ArgumentException>(() => Read(Small(new TerrainTile[] { null }, roster)));
            Assert.Throws<ArgumentException>(() => Read(Small(tiles, new[] { roster[0], null })));
        }
    }
}

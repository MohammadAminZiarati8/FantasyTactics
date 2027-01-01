using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Targeting"), Category("Board"), Category("Cards"), Category("Combat")]
    public sealed class TargetingTests
    {
        private static readonly Battlefield Open = new(11, 11, Array.Empty<Cell>(), Array.Empty<Cell>());
        private static readonly Cell Center = At("F6");
        private static readonly UnitDefinition Hero = new("hero", Team.Player, Facing.North, 100);

        private static Combatant Unit(string id, Cell position, Team team = Team.Enemy, Facing facing = Facing.North) =>
            new(id, team, position, facing, new Vitals(100, 100, 20, 50));

        private static CardDefinition Card(CardEffect effect = CardEffect.Ranged, int? min = null, int max = 4,
            bool sight = true, MeleePattern? pattern = null, RangeMetric? metric = null,
            FacingBehavior? facing = null, int amount = 40, DirectionalEffect directional = null) =>
            new("test", CardAccess.Universal, null, CardRarity.Common, effect, min, max, sight,
                new[] { new CardLevel(3, amount, directional) }, meleePattern: pattern, rangeMetric: metric,
                facingAfterUse: facing);

        private static CardDefinition Sword(MeleePattern? pattern = null, FacingBehavior? facing = null) =>
            Card(CardEffect.Melee, 1, pattern == MeleePattern.StraightTwo ? 2 : 1, pattern: pattern, facing: facing);

        private static TargetResult Attack(CardDefinition card, Cell from, Cell to, TargetingRules rules = null,
            Battlefield field = null, Facing attacker = Facing.North, Facing defender = Facing.North,
            Combatant other = null)
        {
            var a = Unit("hero", from, Team.Player, attacker);
            var b = Unit("target", to, facing: defender);
            var setup = new BattleSetup(field ?? Open, other == null ? new[] { a, b } : new[] { a, b, other });
            var catalog = new BattleCatalog(new[] { card }, new[] { Hero });
            return new TargetingQuery(setup, catalog, rules).Evaluate(a.Id, card.Id, 1, b.Id);
        }

        private static Cell Offset(int x, int y) => new(Center.X + x, Center.Y + y);

        [Test]
        public void MeleePatternsAndRangedMinimumAreIndependentOfMovementAndFacing()
        {
            var orthogonal = new TargetingRules(meleePattern: MeleePattern.Orthogonal);
            var reach = new TargetingRules(meleePattern: MeleePattern.StraightTwo);
            var adjacent = Sword(MeleePattern.Adjacent);
            for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
            {
                if (x == 0 && y == 0) continue;
                var cell = Offset(x, y);
                bool neighbor = Math.Max(Math.Abs(x), Math.Abs(y)) == 1;
                bool straight = x == 0 || y == 0;
                Assert.That(Attack(Sword(), Center, cell).IsValid, Is.EqualTo(neighbor));
                Assert.That(Attack(Sword(), Center, cell, orthogonal).IsValid, Is.EqualTo(neighbor && straight));
                Assert.That(Attack(Sword(), Center, cell, reach).IsValid, Is.EqualTo(straight));
                Assert.That(Attack(adjacent, Center, cell, orthogonal).IsValid, Is.EqualTo(neighbor));
                Assert.That(Attack(Sword(MeleePattern.Orthogonal), Center, cell).IsValid,
                    Is.EqualTo(neighbor && straight));
                Assert.That(Attack(Sword(MeleePattern.StraightTwo), Center, cell).IsValid, Is.EqualTo(straight));
                if (!neighbor) continue;
                Assert.That(Attack(Card(), Center, cell).IsValid, Is.True);
                Assert.That(Attack(Card(min: 2, max: 5), Center, cell).Rejection, Is.EqualTo(TargetRejection.TooClose));
                Assert.That(Attack(Card(min: 1, max: 5), Center, cell).IsValid, Is.True);
            }
            Assert.That(Attack(Sword(MeleePattern.StraightTwo), Center, Offset(0, -3)).IsValid, Is.False);
        }

        [TestCase(3, -4, TargetRejection.None)]
        [TestCase(5, -1, TargetRejection.OutOfRange)]
        [TestCase(2, 0, TargetRejection.None)]
        [TestCase(0, 5, TargetRejection.None)]
        [TestCase(-1, -1, TargetRejection.TooClose)]
        public void EuclideanRangeIncludesBothExactBoundaries(int x, int y, TargetRejection expected)
        {
            Assert.That(Attack(Card(min: 2, max: 5), Center, Offset(x, y)).Rejection, Is.EqualTo(expected));
        }

        [TestCase(RangeMetric.Euclidean, 28, true, false)]
        [TestCase(RangeMetric.Manhattan, 24, false, false)]
        [TestCase(RangeMetric.Chebyshev, 48, true, true)]
        public void RadiusThreeOnSevenBySevenUsesTheEffectiveMetric(RangeMetric metric, int count,
            bool twoByTwo, bool threeByOne)
        {
            var field = new Battlefield(7, 7, Array.Empty<Cell>(), Array.Empty<Cell>());
            var rules = new TargetingRules(rangeMetric: metric);
            var inherited = Card(max: 3);
            var specific = Card(max: 3, metric: metric);
            var normal = new TargetingRules();
            int Coverage(TargetingRules settings, CardDefinition card) =>
                (from x in Enumerable.Range(0, 7)
                 from y in Enumerable.Range(0, 7)
                 where settings.CheckRange(field, At("D4"), new Cell(x, y), card) == TargetRejection.None
                 select x).Count();
            Assert.That(Coverage(rules, inherited), Is.EqualTo(count));
            Assert.That(Coverage(normal, specific), Is.EqualTo(count));
            Assert.That(Coverage(normal, inherited), Is.EqualTo(28));
            Assert.That(Attack(inherited, Center, Offset(3, 0), rules).IsValid, Is.True);
            Assert.That(Attack(inherited, Center, Offset(2, -2), rules).IsValid, Is.EqualTo(twoByTwo));
            Assert.That(Attack(inherited, Center, Offset(3, -1), rules).IsValid, Is.EqualTo(threeByOne));
            Assert.That(Attack(Card(min: 3, max: 3, metric: metric), Center, Offset(3, 0)).IsValid, Is.True);
        }

        [Test]
        public void DefaultMinimumIsUsedOnlyWhenOmittedAndCannotExceedMaximum()
        {
            var rules = new TargetingRules(minRange: 3);
            Assert.That(Attack(Card(), Center, Offset(2, 0), rules).Rejection, Is.EqualTo(TargetRejection.TooClose));
            Assert.That(Attack(Card(min: 1), Center, Offset(2, 0), rules).IsValid, Is.True);
            Assert.That(Attack(Card(max: 2), Center, Offset(2, 0), rules).Rejection, Is.EqualTo(TargetRejection.InvalidRange));
            Assert.That(Attack(Sword(), Center, Offset(1, 0), rules).IsValid, Is.True);
        }

        [Test]
        public void SquaringAndAddingLargeCoordinatesIsSafeAndExact()
        {
            const int max = int.MaxValue;
            var field = new Battlefield(max, max, Array.Empty<Cell>(), Array.Empty<Cell>());
            var rules = new TargetingRules();
            var card = Card(min: max - 1, max: max - 1, sight: false);
            var far = new Cell(max - 1, max - 1);
            Assert.That(Attack(card, default, new Cell(max - 1, 0), field: field).IsValid, Is.True);
            Assert.That(Attack(card, default, new Cell(max - 1, 1), field: field).Rejection, Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(rules.CheckRange(field, default, far, card), Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(rules.CheckRange(field, far, default, Card(max: max, metric: RangeMetric.Manhattan)),
                Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(rules.CheckRange(field, default, far, Card(max: max, metric: RangeMetric.Chebyshev)),
                Is.EqualTo(TargetRejection.None));
            foreach (var bad in new[] { new Cell(-1, 0), new Cell(0, int.MinValue), new Cell(max, 1) })
            {
                Assert.That(rules.CheckRange(field, bad, far, card), Is.EqualTo(TargetRejection.OutsideField));
                Assert.That(rules.CheckRange(field, far, bad, card), Is.EqualTo(TargetRejection.OutsideField));
            }
        }

        [TestCase(Team.Enemy)]
        [TestCase(Team.Player)]
        public void InterveningUnitsBlockOnlyWhenEnabledAndSightIsRequired(Team team)
        {
            var unit = Unit("near", At("B1"), team);
            var heavy = Card(min: 2, max: 5);
            var blocking = new TargetingRules(combatantsBlockSight: true);
            var a = At("A1");
            var b = At("F1");
            Assert.That(Attack(heavy, a, b, other: unit).IsValid, Is.True);
            Assert.That(Attack(heavy, a, b, blocking, other: unit).Rejection, Is.EqualTo(TargetRejection.BlockedSight));
            Assert.That(Attack(heavy, b, a, blocking, other: unit).Rejection, Is.EqualTo(TargetRejection.BlockedSight));
            Assert.That(Attack(Card(max: 5, sight: false), a, b, blocking, other: unit).IsValid, Is.True);
            Assert.That(Attack(Card(), a, b, other: unit).Rejection, Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(Attack(Card(), a, unit.Position, blocking).IsValid, Is.True);
            Assert.That(Attack(heavy, a, unit.Position).Rejection, Is.EqualTo(TargetRejection.TooClose));
            var obstacles = new[] { At("D1") };
            var wall = new Battlefield(6, 1, obstacles, obstacles);
            var river = new Battlefield(6, 1, obstacles, Array.Empty<Cell>());
            Assert.That(Attack(heavy, a, b, field: wall, other: unit).Rejection, Is.EqualTo(TargetRejection.BlockedSight));
            Assert.That(Attack(heavy, a, b, field: river, other: unit).IsValid, Is.True);
            Assert.That(Attack(Card(max: 5, sight: false), a, b, blocking, wall, other: unit).IsValid, Is.True);
            Assert.That(Attack(Card(sight: false), a, b, blocking, wall, other: unit).IsValid, Is.False);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void EveryCornerChecksBothSidesInBothDirections(int corner)
        {
            var a = new Cell(corner + 1, corner);
            var b = new Cell(corner, corner + 1);
            var sides = new[] { a, b };
            var diagonal = new Cell(corner, corner);
            var next = new Cell(corner + 1, corner + 1);
            foreach (var walls in new[] { new[] { a }, new[] { b }, sides })
            {
                var field = new Battlefield(5, 5, sides, walls);
                var expected = walls.Length == 2 ? TargetRejection.BlockedSight : TargetRejection.None;
                foreach (var (from, to) in new[] { (At("A1"), At("E5")), (At("E5"), At("A1")) })
                {
                    Assert.That(Attack(Card(max: 6), from, to, field: field).Rejection, Is.EqualTo(expected));
                    Assert.That(Attack(Card(max: 6, sight: false), from, to, field: field).IsValid, Is.True);
                }
                Assert.That(Attack(Sword(), diagonal, next, field: field).Rejection, Is.EqualTo(expected));
                Assert.That(Attack(Sword(), next, diagonal, field: field).Rejection, Is.EqualTo(expected));
            }
            var mixed = new Battlefield(5, 5, new[] { a }, new[] { a });
            var unit = Unit("side", b);
            Assert.That(Attack(Sword(), diagonal, next, field: mixed, other: unit).IsValid, Is.True);
            Assert.That(Attack(Sword(), diagonal, next, new TargetingRules(combatantsBlockSight: true), mixed,
                other: unit).Rejection, Is.EqualTo(TargetRejection.BlockedSight));
        }

        [TestCase("F2", "E3", false)] // Second of three corner crossings at slope 1/3.
        [TestCase("F2", "I3", true)]  // One side at each of two different corners.
        [TestCase("D2", "I3", false)] // The line visits the interior of D2.
        public void ObliqueSightIsSymmetricAndKeepsCornersSeparate(string first, string second, bool visible)
        {
            var walls = new[] { At(first), At(second) };
            var field = new Battlefield(10, 4, walls, walls);
            foreach (var (a, b) in new[] { (At("A1"), At("J4")), (At("J4"), At("A1")) })
            {
                Assert.That(Attack(Card(max: 10), a, b, field: field).IsValid, Is.EqualTo(visible));
                Assert.That(Attack(Card(max: 10, sight: false), a, b, field: field).IsValid, Is.True);
            }
        }

        [Test]
        public void InvalidSelectionsHaveSpecificReasonsAndShieldsTargetOnlyAllies()
        {
            var (catalog, _) = CatalogFixture.Read(CatalogFixture.Json());
            var setup = new BattleSetup(Open, new[]
            {
                Unit("aldric", Center, Team.Player), Unit("lyra", Offset(1, 0), Team.Player),
                Unit("foe", Offset(1, 1)), Unit("other", Offset(2, 2)), Unit("thorgar", Offset(-1, 0))
            });
            var query = new TargetingQuery(setup, catalog);
            foreach (string id in new[] { null, " ", "missing", "ALDRIC" })
            {
                Assert.That(query.Evaluate(id, "cover", 1, "lyra").Rejection, Is.EqualTo(TargetRejection.UnknownActor));
                Assert.That(query.Evaluate("aldric", "cover", 1, id).Rejection, Is.EqualTo(TargetRejection.UnknownTarget));
                Assert.That(query.Evaluate("aldric", id, 1, "lyra").Rejection, Is.EqualTo(TargetRejection.UnknownCard));
            }
            Assert.That(query.Evaluate("foe", "cover", 1, "lyra").Rejection, Is.EqualTo(TargetRejection.InvalidUnit));
            Assert.That(query.Evaluate("thorgar", "cover", 1, "lyra").Rejection, Is.EqualTo(TargetRejection.InvalidUnit));
            foreach (int level in new[] { 0, -1, 4, int.MaxValue })
                Assert.That(query.Evaluate("aldric", "cover", level, "lyra").Rejection, Is.EqualTo(TargetRejection.InvalidLevel));
            Assert.That(query.Evaluate("aldric", "cover", 1, "foe").Rejection, Is.EqualTo(TargetRejection.WrongTeam));
            Assert.That(query.Evaluate("aldric", "short_blade", 1, "aldric").Rejection, Is.EqualTo(TargetRejection.WrongTeam));
            Assert.That(query.Evaluate("aldric", "sling", 1, "lyra").Rejection, Is.EqualTo(TargetRejection.WrongTeam));
            Assert.That(query.Evaluate("aldric", "brace", 1, "lyra").Rejection, Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(query.Evaluate("aldric", "brace", 1, "aldric").IsValid, Is.True);
            var shield = query.Evaluate("aldric", "cover", 2, "lyra");
            Assert.That(shield.Side, Is.Null);
            Assert.That(shield.Amount, Is.EqualTo(25));
            Assert.That(shield.FacingAfterUse, Is.EqualTo(Facing.North));
            Assert.That(query.ValidTargets("aldric", "sling", 1).Select(c => c.Id),
                Is.EqualTo(new[] { "foe", "other", "thorgar" }));
            Assert.Throws<ArgumentNullException>(() => new TargetingQuery(null, catalog));
            Assert.Throws<ArgumentNullException>(() => new TargetingQuery(setup, null));
        }

        [Test]
        public void DefaultRearIncludesBothDiagonalsEvenAtLargeDistances()
        {
            var rules = new TargetingRules();
            var far = new Cell(int.MaxValue - 1, int.MaxValue - 1);
            Assert.That(rules.Classify(Offset(-1, 1), Center, Facing.North), Is.EqualTo(AttackSide.Rear));
            Assert.That(rules.Classify(Offset(1, 1), Center, Facing.North), Is.EqualTo(AttackSide.Rear));
            Assert.That(rules.Classify(far, default, Facing.North), Is.EqualTo(AttackSide.Rear));
            Assert.That(rules.Classify(new Cell(far.X, far.Y - 1), default, Facing.North), Is.EqualTo(AttackSide.Flank));
        }

        [TestCase(Facing.North, "FFF", "L.L", "RRR")]
        [TestCase(Facing.East, "RLF", "R.F", "RLF")]
        [TestCase(Facing.South, "RRR", "L.L", "FFF")]
        [TestCase(Facing.West, "FLR", "F.R", "FLR")]
        public void AdjacentSidesRotateWithDefenderOnly(Facing defender, string top, string middle, string bottom)
        {
            var dagger = Card(CardEffect.Melee, 1, 1, amount: 30, directional: new DirectionalEffect(AttackSide.Rear, 60));
            var arrow = Card(amount: 35, directional: new DirectionalEffect(AttackSide.Rear, bypassShield: true));
            var sides = new[] { top, middle, bottom };
            foreach (bool diagonals in new[] { true, false })
            foreach (Facing facing in Enum.GetValues(typeof(Facing)))
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                var from = Offset(x, y);
                var rules = new TargetingRules(includeRearDiagonals: diagonals, rearArcDegrees: 60);
                var expected = sides[y + 1][x + 1] switch
                {
                    'F' => AttackSide.Front,
                    'R' when diagonals || x == 0 || y == 0 => AttackSide.Rear,
                    _ => AttackSide.Flank
                };
                TargetResult Strike(CardDefinition card) => Attack(card, from, Center, rules,
                    attacker: facing, defender: defender);
                var normal = Strike(Sword());
                Assert.That(normal.Side, Is.EqualTo(expected));
                Assert.That(normal.Amount, Is.EqualTo(40));
                Assert.That(normal.ConditionMet, Is.False);
                var stab = Strike(dagger);
                bool rear = expected == AttackSide.Rear;
                Assert.That(stab.Amount, Is.EqualTo(rear ? 60 : 30));
                Assert.That(stab.ConditionMet, Is.EqualTo(rear));
                var shot = Strike(arrow);
                Assert.That(shot.Amount, Is.EqualTo(35));
                Assert.That(shot.BypassShield, Is.EqualTo(rear));
                Assert.That((shot.Target.Vitals.Hp, shot.Target.Vitals.Shield), Is.EqualTo((100, 20)));
            }
        }

        [TestCase(2, 3, 90, AttackSide.Rear)]
        [TestCase(3, 3, 90, AttackSide.Rear)]
        [TestCase(-3, 3, 90, AttackSide.Rear)]
        [TestCase(3, 2, 90, AttackSide.Flank)]
        [TestCase(3, 3, 60, AttackSide.Flank)]
        [TestCase(-3, 3, 60, AttackSide.Flank)]
        [TestCase(0, 3, 60, AttackSide.Rear)]
        [TestCase(1, 3, 60, AttackSide.Rear)]
        [TestCase(2, 3, 60, AttackSide.Flank)]
        [TestCase(3, 3, 89, AttackSide.Flank)]
        [TestCase(3, 3, 91, AttackSide.Rear)]
        [TestCase(3, 0, 180, AttackSide.Rear)]
        [TestCase(0, 3, 1, AttackSide.Rear)]
        [TestCase(-3, -3, 60, AttackSide.Front)]
        public void DistantBoundaryRotatesIndependentlyOfAdjacentRule(int x, int y, int arc, AttackSide expected)
        {
            var rules = new TargetingRules(includeRearDiagonals: false, rearArcDegrees: arc);
            var arrow = Card(max: 5, amount: 35, directional: new DirectionalEffect(AttackSide.Rear, bypassShield: true));
            foreach (Facing defender in Enum.GetValues(typeof(Facing)))
            {
                var shot = Attack(arrow, Offset(x, y), Center, rules, defender: defender);
                Assert.That(shot.Side, Is.EqualTo(expected));
                Assert.That(shot.Amount, Is.EqualTo(35));
                Assert.That(shot.BypassShield, Is.EqualTo(expected == AttackSide.Rear));
                (x, y) = (-y, x);
            }
        }

        [Test]
        public void CardUseSupportsPreservingAttacksAndTurningShields()
        {
            foreach (var card in new[] { Sword(), Card() })
            {
                var hit = Attack(card, Center, Offset(1, 0));
                Assert.That(hit.FacingAfterUse, Is.EqualTo(Facing.East));
                Assert.That(new TargetingRules().Classify(Offset(-1, 0), Center, hit.FacingAfterUse.Value),
                    Is.EqualTo(AttackSide.Rear));
            }
            foreach (var card in new[] { Sword(facing: FacingBehavior.Preserve), Card(facing: FacingBehavior.Preserve) })
                Assert.That(Attack(card, Center, Offset(1, 0)).FacingAfterUse, Is.EqualTo(Facing.North));

            var setup = new BattleSetup(Open, new[]
            {
                Unit("hero", Center, Team.Player), Unit("ally", Offset(1, 0), Team.Player), Unit("enemy", Offset(0, -2))
            });
            var shield = Card(CardEffect.Shield, 0, 2, facing: FacingBehavior.FaceTarget);
            var query = new TargetingQuery(setup, new BattleCatalog(new[] { shield }, new[] { Hero }));
            Assert.That(query.Evaluate("hero", "test", 1, "ally").FacingAfterUse, Is.EqualTo(Facing.East));
            Assert.That(query.Evaluate("hero", "test", 1, "hero").FacingAfterUse, Is.EqualTo(Facing.North));
        }

        [Test]
        public void OptionalCatalogSettingsAndDirectionConditionsBelongToTheirOwnCardAndLevel()
        {
            var data = CatalogFixture.Json();
            var sword = data["cards"][1];
            sword["meleePattern"] = "StraightTwo";
            sword["maxRange"] = 2;
            var sling = data["cards"][2];
            sling["minRange"].Parent.Remove();
            sling["rangeMetric"] = "Manhattan";
            sling["facingAfterUse"] = "Preserve";
            sling["levels"][1]["directional"] = new JObject
                { ["side"] = "Flank", ["amount"] = 51, ["bypassShield"] = true };
            var (catalog, _) = CatalogFixture.Read(data);
            var setup = new BattleSetup(Open, new[]
            {
                Unit("aldric", Center, Team.Player), Unit("foe", Offset(2, 0)), Unit("other", Offset(2, 2))
            });
            var query = new TargetingQuery(setup, catalog);
            var hit = query.Evaluate("aldric", "sling", 2, "foe");
            Assert.That((hit.Amount, hit.BypassShield, hit.FacingAfterUse), Is.EqualTo((51, true, Facing.North)));
            Assert.That(query.Evaluate("aldric", "sling", 1, "foe").Amount, Is.EqualTo(14));
            Assert.That(query.Evaluate("aldric", "short_blade", 1, "foe").Amount, Is.EqualTo(17));
            Assert.That(query.Evaluate("aldric", "sling", 2, "other").Rejection, Is.EqualTo(TargetRejection.OutOfRange));
            Assert.That(query.Evaluate("aldric", "spark_stone", 1, "other").IsValid, Is.True);
        }

        [Test]
        public void RejectsUnknownAndIncompatibleSettings()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new TargetingRules(minRange: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TargetingRules(rearArcDegrees: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TargetingRules(rearArcDegrees: 181));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TargetingRules(rangeMetric: (RangeMetric)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TargetingRules(meleePattern: (MeleePattern)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DirectionalEffect((AttackSide)99, 4));
            Assert.Throws<ArgumentException>(() => new DirectionalEffect(AttackSide.Rear));
            Assert.Throws<ArgumentException>(() => new DirectionalEffect(AttackSide.Rear, 0, true));
            Assert.Throws<ArgumentException>(() => Card(min: 0));
            Assert.Throws<ArgumentException>(() => Card(min: 5, max: 4));
            Assert.Throws<ArgumentException>(() => Card(metric: (RangeMetric)99));
            Assert.Throws<ArgumentException>(() => Card(facing: (FacingBehavior)99));
            Assert.Throws<ArgumentException>(() => Card(pattern: MeleePattern.Adjacent));
            Assert.Throws<ArgumentException>(() => Sword((MeleePattern)99));
            Assert.Throws<ArgumentException>(() => Card(CardEffect.Melee, 1, 2));
            Assert.Throws<ArgumentException>(() => Card(CardEffect.Melee, 1, 1, metric: RangeMetric.Euclidean));
            Assert.Throws<ArgumentException>(() => Card(CardEffect.Shield, 0, 1, directional: new DirectionalEffect(AttackSide.Front, 50)));
            Assert.Throws<ArgumentException>(() => new TargetingRules().Classify(Center, Center, Facing.East));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TargetingRules().Classify(Center, default, (Facing)4));
        }

        [TestCase(Facing.North)]
        [TestCase(Facing.East)]
        [TestCase(Facing.South)]
        [TestCase(Facing.West)]
        public void TargetingDiagrams(Facing facing)
        {
            var rules = new TargetingRules();
            var narrow = new TargetingRules(rearArcDegrees: 60);
            var heavy = Card(min: 2, max: 5);
            var sword = Sword();
            var walls = new[] { At("E6"), At("F5"), At("G4"), At("H5") };
            var log = At("G6");
            var terrain = new Battlefield(11, 11, walls.Append(log), walls);
            char Side(TargetingRules settings, Cell cell) => settings.Classify(cell, Center, facing) switch
            {
                AttackSide.Front => 'F',
                AttackSide.Rear => 'R',
                _ => 'L'
            };
            char Sight(Cell cell) => walls.Contains(cell) ? '#' : cell.Equals(log) ? 'T' :
                terrain.HasLineOfSight(Center, cell) ? '+' : 'x';

            TestContext.WriteLine($"F6 facing {facing}, north up. F front, L flank, R rear, # wall, T log, x hidden.");
            TestContext.WriteLine("    Melee        Rear 90      Rear 60      Range 2-5    Sight");
            TestContext.WriteLine("    ABCDEFGHIJK  ABCDEFGHIJK  ABCDEFGHIJK  ABCDEFGHIJK  ABCDEFGHIJK");
            for (int y = 0; y < 11; y++)
            {
                string Row(Func<Cell, char> symbol) => new string(Enumerable.Range(0, 11)
                    .Select(x => new Cell(x, y)).Select(c => c.Equals(Center) ? '@' : symbol(c)).ToArray());
                string melee = Row(c => Attack(sword, Center, c, attacker: facing).IsValid ? '+' : '.');
                string ranged = Row(c => Attack(heavy, Center, c, attacker: facing).IsValid ? '+' : '.');
                TestContext.WriteLine($"{y + 1,2}  {melee}  {Row(c => Side(rules, c))}  {Row(c => Side(narrow, c))}  {ranged}  {Row(Sight)}");
            }
            Assert.That(Sight(At("E5")), Is.EqualTo('x'));
            Assert.That(Sight(At("G5")), Is.EqualTo('+'));
            Assert.That(Sight(At("I3")), Is.EqualTo('x'));
            Assert.That(Sight(At("I6")), Is.EqualTo('+'));
        }
    }
}

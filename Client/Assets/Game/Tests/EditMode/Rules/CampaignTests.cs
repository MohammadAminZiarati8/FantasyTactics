using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Campaign"), Category("Board")]
    public sealed class CampaignTests
    {
        private static JObject Campaign()
        {
#if UNITY_EDITOR
            string path = Path.Combine(UnityEngine.Application.dataPath, "..", "..", "Content", "Campaign-Fields.json");
#else
            string path = Path.Combine(System.AppContext.BaseDirectory, "Campaign-Fields.json");
#endif
            return JObject.Parse(File.ReadAllText(path));
        }

        private static Battlefield Board(JObject data, JToken map)
        {
            var blocked = new List<Cell>();
            var opaque = new List<Cell>();
            foreach (var group in ((JObject)map["tiles"]).Properties())
            {
                var tile = data["tiles"][group.Name];
                var positions = group.Value.Values<string>().Select(At);
                if (!(bool)tile["walkable"]) blocked.AddRange(positions);
                if (!(bool)tile["transparent"]) opaque.AddRange(positions);
            }
            return new Battlefield((int)map["columns"], (int)map["rows"], blocked, opaque);
        }

        [Category("Movement")]
        [Test]
        public void TutorialMoveAndMeleeUseTheCampaignLayout()
        {
            var data = Campaign();
            var map = data["fields"].Single(m => (string)m["id"] == "m1");
            var board = Board(data, map);
            var heroes = map["starts"].Values<string>().Select(At).ToArray();
            var enemies = map["initial"].Select(e => At((string)e["cell"])).ToArray();
            Occupant Occupancy(Cell cell) => heroes.Contains(cell) ? Occupant.Ally :
                enemies.Contains(cell) ? Occupant.Enemy : Occupant.Empty;
            var moves = new Movement(board, heroes[0], 3, Occupancy);

            Assert.That(heroes[0], Is.EqualTo(At("D7")));
            Assert.That(Occupancy(At("D4")), Is.EqualTo(Occupant.Enemy));
            Assert.That(moves.PathTo(At("D5")), Is.EqualTo(new[] { At("D6"), At("D5") }));
            foreach (string target in new[] { "D7", "C7", "D4", "B6", "B4", "G5" })
                Assert.That(moves.CanStop(At(target)), Is.False, target);
            Assert.That(board.InMeleeReach(At("D7"), At("D4")), Is.False);
            Assert.That(board.InMeleeReach(At("D5"), At("D4")), Is.True);
            Assert.That(board.HasLineOfSight(At("A4"), At("D4")), Is.False);
            Assert.That(board.HasLineOfSight(At("A6"), At("D6")), Is.True);
        }

        [Test]
        public void StartingCellsOnAllCampaignFieldsAreWalkable()
        {
            var data = Campaign();
            foreach (var map in data["fields"])
            {
                var board = Board(data, map);
                foreach (var label in map["starts"].Values<string>())
                    Assert.That(board.Walkable(At(label)), Is.True, (string)map["id"] + " " + label);
            }
        }

        [Test]
        public void SightIsSymmetricForEveryPairOfWalkableTutorialCells()
        {
            var data = Campaign();
            var board = Board(data, data["fields"].Single(m => (string)m["id"] == "m1"));
            var cells = (from x in Enumerable.Range(0, board.Columns)
                         from y in Enumerable.Range(0, board.Rows)
                         select new Cell(x, y)).Where(board.Walkable).ToArray();
            foreach (var a in cells)
                foreach (var b in cells)
                    Assert.That(board.HasLineOfSight(a,b), Is.EqualTo(board.HasLineOfSight(b,a)));
        }
    }
}

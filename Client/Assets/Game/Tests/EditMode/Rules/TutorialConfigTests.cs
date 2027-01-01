using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Game.Rules.Tests.CatalogFixture;
using static Game.Rules.Tests.TestCells;

namespace Game.Rules.Tests
{
    [Category("Tutorial"), Category("Campaign"), Category("Cards"), Category("Board")]
    public sealed class TutorialConfigTests
    {
        private static JObject Content() => Json("Tutorial-Opening.json");

        [TestCase("missionId")]
        [TestCase("version")]
        [TestCase("candidates")]
        [TestCase("candidates[0].id")]
        [TestCase("candidates[0].moveCardId")]
        [TestCase("candidates[0].attackCardId")]
        [TestCase("candidates[0].destination")]
        [TestCase("candidates[0].targetId")]
        public void RequiredFieldsCannotBeOmitted(string path)
        {
            var json = Content();
            json.SelectToken(path).Parent.Remove();
            Assert.Catch<ArgumentException>(() => ReadTutorial(json));
        }

        [TestCase("missionId", "")]
        [TestCase("version", "1")]
        [TestCase("version", 0)]
        [TestCase("version", -1)]
        [TestCase("candidates", "none")]
        [TestCase("candidates[1]", null)]
        [TestCase("candidates[0].id", "ranger_shot")]
        [TestCase("candidates[0].heroId", "two words")]
        [TestCase("candidates[0].heroId", null)]
        [TestCase("candidates[0].moveCardId", "")]
        [TestCase("candidates[0].attackCardId", false)]
        [TestCase("candidates[0].targetId", " ")]
        [TestCase("candidates[0].destination", "D0")]
        [TestCase("candidates[0].destination", "D05")]
        [TestCase("candidates[0].destination", "D+5")]
        [TestCase("candidates[0].destination", "d5")]
        [TestCase("candidates[0].destination", "D2147483648")]
        public void MalformedDefinitionsFailAtTheContentBoundary(string path, object value)
        {
            var json = Content();
            json.SelectToken(path).Replace(new JValue(value));
            Assert.Catch<ArgumentException>(() => ReadTutorial(json));
        }

        [Test]
        public void UnknownPropertiesAndNullCandidatesAreRejected()
        {
            var json = Content();
            json["candidates"][0]["amount"] = 20;
            Assert.Throws<ArgumentException>(() => ReadTutorial(json));
            json = Content();
            json["priority"] = 1;
            Assert.Throws<ArgumentException>(() => ReadTutorial(json));
            Assert.Throws<ArgumentException>(() => new TutorialConfig("m1", 1, new TutorialCandidate[] { null }));
            Assert.Throws<ArgumentNullException>(() => new TutorialConfig("m1", 1, null));
            Assert.Throws<ArgumentException>(() => new TutorialStart(" "));
        }

        [Test]
        public void UnavailableReferencesAndEmptyListsAreValidAndOrderIsFrozen()
        {
            var json = Content();
            var first = (JObject)json["candidates"][0];
            first.Remove("heroId");
            first["attackCardId"] = "removed";
            first["destination"] = "Z42";
            var loaded = ReadTutorial(json);
            var input = loaded.Candidates.ToArray();
            var config = new TutorialConfig("m1", 7, input);
            Array.Reverse(input);
            Assert.That(config.Candidates, Is.EqualTo(loaded.Candidates));
            Assert.That(config.Candidates[0].HeroId, Is.Null);
            Assert.That(config.Candidates[0].Destination, Is.EqualTo(At("Z42")));
            Assert.Throws<NotSupportedException>(() => ((IList<TutorialCandidate>)config.Candidates).Clear());
            json["candidates"] = new JArray();
            Assert.That(ReadTutorial(json).Candidates, Is.Empty);
        }
    }
}

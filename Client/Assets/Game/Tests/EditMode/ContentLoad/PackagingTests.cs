using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Game.Adapters;
using Game.Bootstrap;
using Game.Editor;
using NUnit.Framework;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEngine;

namespace Game.ContentLoad.Tests
{
    [Category("ContentLoad")]
    public sealed class PackagingTests
    {
        private string root;
        private string StreamingAssets => Path.Combine(root, "StreamingAssets");
        private string Destination => Path.Combine(StreamingAssets, "Content", "Campaign-Fields.json");
        private static string Canonical => Path.GetFullPath(Path.Combine(Application.dataPath,
            "..", "..", "Content", "Campaign-Fields.json"));

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "Campaign " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.GetDirectoryName(Destination));
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, true);

        [Test]
        public async Task OnlyCanonicalBytesReachTheExpectedLocationAndBothReaders()
        {
            var paths = new[] { "Content/Campaign-Fields.json", "Content/Battle-Catalog.json", "Content/Tutorial-Opening.json" };
            int registrations = 0;
            CampaignBuildProcessor.Prepare(Application.dataPath, (source, destination) =>
            {
                Assert.That(destination, Is.EqualTo(paths[registrations++]));
                string canonical = Path.Combine(Path.GetDirectoryName(Canonical), Path.GetFileName(destination));
                Assert.That(source, Is.EqualTo(canonical));
                string copy = Path.Combine(StreamingAssets, destination);
                File.Copy(source, copy);
                Assert.That(File.ReadAllBytes(copy), Is.EqualTo(File.ReadAllBytes(canonical)));
            });
            Assert.That(registrations, Is.EqualTo(3));
            var disk = await CampaignFiles.LoadPlayerBattleAsync(StreamingAssets, false);
            var request = await CampaignFiles.LoadPlayerBattleAsync(new Uri(StreamingAssets).AbsoluteUri, true);
            foreach (var bundle in new[] { disk, request })
            {
                var campaign = bundle.Campaign;
                var start = bundle.PrepareDeployment("m1").Request(LocalGameBackend.TestAccountId, "first");
                Assert.That(new LocalGameBackend(bundle).ConfirmStart(start).Confirmation.CatalogVersion, Is.EqualTo(1));
                Assert.That(bundle.TutorialVersion, Is.EqualTo(1));
                Assert.That(campaign.Version, Is.EqualTo(1));
                Assert.That(campaign.Field("m1").LayoutId, Is.EqualTo("narvan_m1"));
                Assert.That(campaign.Field("m1").Objective, Is.EqualTo(MissionObjective.EliminateEnemies));
            }
        }

        [Test]
        public void EveryPreparationValidatesTheEntireSetBeforeRegisteringAnyFile()
        {
            var assets = Directory.CreateDirectory(Path.Combine(root, "Client", "Assets"));
            var content = Directory.CreateDirectory(Path.Combine(root, "Content"));
            string source = Path.Combine(content.FullName, "Campaign-Fields.json");
            File.WriteAllText(Path.Combine(content.FullName, "Unapproved.json"), "{}");
            int registrations = 0;
            void Prepare() => CampaignBuildProcessor.Prepare(assets.FullName, (file, path) =>
            {
                ++registrations;
                File.Copy(file, Path.Combine(StreamingAssets, path), true);
            });

            Assert.That(Assert.Throws<BuildFailedException>(Prepare).Message, Does.Contain(source));
            File.Copy(Canonical, source);
            foreach (var file in new[] { "Battle-Catalog.json", "Tutorial-Opening.json" })
            {
                Assert.That(Assert.Throws<BuildFailedException>(Prepare).Message, Does.Contain(file));
                string dest = Path.Combine(content.FullName, file);
                File.WriteAllText(dest, "{}");
                Assert.Throws<BuildFailedException>(Prepare);
                File.Copy(Path.Combine(Path.GetDirectoryName(Canonical), file), dest, true);
            }
            Assert.That(registrations, Is.Zero);
            Prepare();
            var before = File.ReadAllBytes(Destination);
            File.AppendAllText(source, "  ");
            Prepare();
            Assert.That(File.ReadAllBytes(Destination), Is.Not.EqualTo(before));
            Assert.That(File.ReadAllBytes(Destination), Is.EqualTo(File.ReadAllBytes(source)));
            File.WriteAllText(source, "{\"version\":42}");
            Assert.That(Assert.Throws<BuildFailedException>(Prepare).Message, Does.Contain("version 42"));
            File.Delete(source);
            Assert.Throws<BuildFailedException>(Prepare);
            Assert.That(registrations, Is.EqualTo(6));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RetrievalErrorsIncludeTheLocation(bool request)
        {
            string path = request ? new Uri(StreamingAssets).AbsoluteUri : StreamingAssets;
            try
            {
                await CampaignFiles.LoadPlayerAsync(path, request);
                Assert.Fail("Missing file was accepted.");
            }
            catch (IOException error)
            {
                Assert.That(error.Message, Does.Contain("Campaign-Fields.json"));
            }

            foreach (var bytes in new[] { Array.Empty<byte>(), new byte[] { 0xff } })
            {
                File.WriteAllBytes(Destination, bytes);
                try
                {
                    await CampaignFiles.LoadPlayerAsync(path, request);
                    Assert.Fail("Invalid bytes were accepted.");
                }
                catch (InvalidDataException error)
                {
                    Assert.That(error.Message, Does.Contain("Campaign-Fields.json"));
                }
            }
        }

        [Test]
        public void PlayerGraphExcludesEditorAndTestAssemblies()
        {
            var player = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Select(a => a.name).ToArray();
            Assert.That(player, Does.Contain("Game.Adapters").And.Contain("Game.Bootstrap"));
            Assert.That(player, Does.Not.Contain("Game.Editor").And.Not.Contain("Game.ContentLoad.Tests"));
            foreach (var assembly in new[] { typeof(CampaignFiles).Assembly, typeof(CampaignBootstrap).Assembly })
            {
                var references = assembly.GetReferencedAssemblies().Select(r => r.Name).ToArray();
                Assert.That(references, Does.Contain("Game.App"));
                Assert.That(references, Does.Not.Contain("Game.Editor").And.Not.Contain("nunit.framework"));
                Assert.That(references.Contains("Game.Rules"), Is.EqualTo(assembly == typeof(CampaignFiles).Assembly));
                Assert.That(references.Any(name => name.EndsWith(".Tests", StringComparison.Ordinal)), Is.False);
                Assert.That(references.Any(name => name.StartsWith("UnityEditor", StringComparison.Ordinal)), Is.False);
            }
        }
    }
}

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
            int registrations = 0;
            CampaignBuildProcessor.Prepare(Application.dataPath, (source, destination) =>
            {
                ++registrations;
                Assert.That(source, Is.EqualTo(Canonical));
                Assert.That(destination, Is.EqualTo("Content/Campaign-Fields.json"));
                // Materialize the registered build input in an isolated StreamingAssets tree.
                File.Copy(source, Path.Combine(StreamingAssets, destination));
            });
            Assert.That(registrations, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(Destination), Is.EqualTo(File.ReadAllBytes(Canonical)));
            var disk = await CampaignFiles.LoadPlayerAsync(StreamingAssets, false);
            // Exercise the UnityWebRequest branch locally, without an APK or network.
            var request = await CampaignFiles.LoadPlayerAsync(new Uri(StreamingAssets).AbsoluteUri, true);
            foreach (var campaign in new[] { disk, request })
            {
                Assert.That(campaign.Version, Is.EqualTo(1));
                Assert.That(campaign.Field("m1").LayoutId, Is.EqualTo("narvan_m1"));
                Assert.That(campaign.Field("m1").Objective, Is.EqualTo(MissionObjective.EliminateEnemies));
            }
        }

        [Test]
        public void EveryPreparationRevalidatesTheSingleFileAndRejectsBadInput()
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
            Assert.That(registrations, Is.EqualTo(2));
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
                Assert.That(references, Does.Not.Contain("Game.Editor").And.Not.Contain("Game.Rules"));
                Assert.That(references.Any(name => name.StartsWith("UnityEditor", StringComparison.Ordinal)), Is.False);
            }
        }
    }
}

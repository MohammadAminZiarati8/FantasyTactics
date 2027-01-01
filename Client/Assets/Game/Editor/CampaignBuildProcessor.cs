using System;
using System.IO;
using Game.Adapters;
using UnityEditor.Build;
using UnityEngine;

namespace Game.Editor
{
    public sealed class CampaignBuildProcessor : BuildPlayerProcessor
    {
        public override void PrepareForBuild(BuildPlayerContext context) =>
            Prepare(Application.dataPath, context.AddAdditionalPathToStreamingAssets);

        public static void Prepare(string assetsPath, Action<string, string> addFile)
        {
            string Source(string path) => CampaignFiles.RepositoryPath(assetsPath, path);
            try
            {
                byte[] Read(string path) => File.ReadAllBytes(Source(path));
                BattleContent.Parse(Read(CampaignFiles.RelativePath), Read(CampaignFiles.CatalogPath),
                    Read(CampaignFiles.TutorialPath));
                foreach (string path in CampaignFiles.BattlePaths) addFile(Source(path), path);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is InvalidDataException || error is ArgumentException)
            {
                throw new BuildFailedException($"Cannot package campaign from '{assetsPath}': {error.Message}");
            }
        }
    }
}

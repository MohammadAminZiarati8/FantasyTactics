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
            string source = CampaignFiles.RepositoryPath(assetsPath);
            try
            {
                CampaignContent.Parse(File.ReadAllBytes(source));
                // Register exactly the validated source file, never the surrounding directory.
                addFile(source, CampaignFiles.RelativePath);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is InvalidDataException || error is ArgumentException)
            {
                throw new BuildFailedException($"Cannot package campaign '{source}' as " +
                    $"StreamingAssets/{CampaignFiles.RelativePath}: {error.Message}");
            }
        }
    }
}

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

[assembly: InternalsVisibleTo("Game.ContentLoad.Tests")]

namespace Game.Adapters
{
    public static class CampaignFiles
    {
        public const string RelativePath = "Content/Campaign-Fields.json";

#if UNITY_EDITOR
        public static string RepositoryPath(string assetsPath) =>
            Path.GetFullPath(Path.Combine(assetsPath, "..", "..", RelativePath));
#endif

        // Resolve Unity paths on the main thread. File access and parsing run off it.
        public static Task<CampaignContent> LoadAsync()
        {
#if UNITY_EDITOR
            return LoadFileAsync(RepositoryPath(Application.dataPath));
#else
            return LoadPlayerAsync(Application.streamingAssetsPath, Application.platform == RuntimePlatform.Android);
#endif
        }

        internal static Task<CampaignContent> LoadPlayerAsync(string streamingAssetsPath, bool android) =>
            android ? LoadRequestAsync(streamingAssetsPath.TrimEnd('/') + "/" + RelativePath)
                    : LoadFileAsync(Path.Combine(streamingAssetsPath, RelativePath));

        private static Task<CampaignContent> LoadFileAsync(string path) =>
            Task.Run(() => Parse(path, File.ReadAllBytes(path)));

        private static async Task<CampaignContent> LoadRequestAsync(string url)
        {
            byte[] bytes;
            using (var request = UnityWebRequest.Get(url))
            {
                await request.SendWebRequest();
                if (request.responseCode == 404)
                    throw new FileNotFoundException($"Missing campaign content at '{url}'.", url);
                if (request.result != UnityWebRequest.Result.Success)
                    throw new IOException($"Cannot load campaign '{url}' ({request.result}): {request.error}");
                bytes = request.downloadHandler.data;
            }
            return await Task.Run(() => Parse(url, bytes));
        }

        private static CampaignContent Parse(string location, byte[] bytes)
        {
            try
            {
                return CampaignContent.Parse(bytes);
            }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException($"Invalid campaign '{location}': {error.Message}", error);
            }
        }
    }
}

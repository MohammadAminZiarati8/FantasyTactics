using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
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

        public const string CatalogPath = "Content/Battle-Catalog.json";
        public const string TutorialPath = "Content/Tutorial-Opening.json";
        public static IReadOnlyList<string> BattlePaths { get; } =
            Array.AsReadOnly(new[] { RelativePath, CatalogPath, TutorialPath });

#if UNITY_EDITOR
        public static string RepositoryPath(string assetsPath, string path = RelativePath) =>
            Path.GetFullPath(Path.Combine(assetsPath, "..", "..", path));
#endif

        // Capture Unity paths on the main thread. The development roster can still load just the fields.
        public static Task<CampaignContent> LoadAsync() => LoadAsync(false, bytes => CampaignContent.Parse(bytes[0]));
        public static Task<BattleContent> LoadBattleAsync() => LoadAsync(true, ParseBattle);

        private static Task<T> LoadAsync<T>(bool battle, Func<byte[][], T> parse)
        {
#if UNITY_EDITOR
            string assets = Application.dataPath;
            return Load(path => RepositoryPath(assets, path), false, battle, parse);
#else
            return LoadPlayer(Application.streamingAssetsPath, Application.platform == RuntimePlatform.Android, battle, parse);
#endif
        }

        internal static Task<CampaignContent> LoadPlayerAsync(string root, bool android) =>
            LoadPlayer(root, android, false, bytes => CampaignContent.Parse(bytes[0]));

        internal static Task<BattleContent> LoadPlayerBattleAsync(string root, bool android) =>
            LoadPlayer(root, android, true, ParseBattle);

        private static Task<T> LoadPlayer<T>(string root, bool android, bool battle, Func<byte[][], T> parse) =>
            Load(path => android ? root.TrimEnd('/') + "/" + path : Path.Combine(root, path), android, battle, parse);

        private static BattleContent ParseBattle(byte[][] bytes) => BattleContent.Parse(bytes[0], bytes[1], bytes[2]);

        private static async Task<T> Load<T>(Func<string, string> location, bool request, bool battle,
            Func<byte[][], T> parse)
        {
            var paths = BattlePaths.Take(battle ? BattlePaths.Count : 1).Select(location).ToArray();
            var bytes = new byte[paths.Length][];
            for (int i = 0; i < paths.Length; ++i)
            {
                string path = paths[i];
                bytes[i] = request ? await Request(path) : await Task.Run(() => File.ReadAllBytes(path));
            }
            try { return await Task.Run(() => parse(bytes)); }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException($"Invalid content at {string.Join(", ", paths)}: {error.Message}", error);
            }
        }

        private static async Task<byte[]> Request(string url)
        {
            using var request = UnityWebRequest.Get(url);
            await request.SendWebRequest();
            if (request.responseCode == 404)
                throw new FileNotFoundException($"Missing campaign content at '{url}'.", url);
            if (request.result != UnityWebRequest.Result.Success)
                throw new IOException($"Cannot load campaign '{url}' ({request.result}): {request.error}");
            return request.downloadHandler.data;
        }
    }
}

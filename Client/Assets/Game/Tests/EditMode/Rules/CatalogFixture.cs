using System;
using Game.Adapters;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Rules.Tests
{
    internal static class CatalogFixture
    {
        public static JObject Json(string file = "Battle-Catalog.json")
        {
#if UNITY_EDITOR
            string path = Path.Combine(UnityEngine.Application.dataPath, "..", "..", "Content", file);
#else
            string path = Path.Combine(AppContext.BaseDirectory, file);
#endif
            return JObject.Parse(File.ReadAllText(path), new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
        }

        public static TutorialConfig ReadTutorial(JObject root) => BattleJson.ReadTutorial(root);
        public static (BattleCatalog Catalog, StarterTeam Team) Read(JObject root) => BattleJson.Read(root);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Game.App;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Adapters
{
    public sealed class CampaignContent
    {
        private readonly Dictionary<string, CampaignField> fields = new(StringComparer.Ordinal);
        public int Version { get; }

        public CampaignField Field(string id) => fields.TryGetValue(id, out var field)
            ? field : throw new KeyNotFoundException($"Unknown battlefield '{id}'.");

        public static CampaignContent Parse(byte[] bytes)
        {
            if (bytes == null) throw new InvalidDataException("Missing campaign content.");
            try
            {
                string json = new UTF8Encoding(false, true).GetString(bytes);
                if (json.StartsWith("\uFEFF", StringComparison.Ordinal)) json = json.Substring(1);
                if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Campaign content is empty.");

                // Read tokens directly, without reflection-based DTO construction or type coercion.
                using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
                var root = JObject.Load(reader, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                });
                if (reader.Read()) throw new InvalidDataException("Unexpected data after campaign JSON.");
                return new CampaignContent(root);
            }
            catch (Exception error) when (error is JsonException || error is DecoderFallbackException)
            {
                throw new InvalidDataException($"Malformed campaign JSON: {error.Message}", error);
            }
        }

        private CampaignContent(JObject root)
        {
            Version = Integer(root, "version");
            if (Version != 1)
                throw new InvalidDataException($"Unsupported campaign version {Version}. Expected 1.");

            var regions = Object(root, "regions");
            var units = Object(root, "units");
            var tiles = Object(root, "tiles");
            var layouts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var map in Items(root, "fields"))
            {
                var id = Identifier(map, "id");
                try
                {
                    var field = ReadField(map, id, regions, units, tiles);
                    if (!fields.TryAdd(id, field)) throw new InvalidDataException("Duplicate battlefield ID.");
                    if (!layouts.Add(field.LayoutId))
                        throw new InvalidDataException($"Duplicate layout '{field.LayoutId}'.");
                }
                catch (InvalidDataException error)
                {
                    throw new InvalidDataException($"Battlefield '{id}': {error.Message}", error);
                }
            }
        }

        private static CampaignField ReadField(JToken map, string id, JObject regions, JObject units, JObject tiles)
        {
            var layout = Identifier(map, "layout");
            var region = Reference(map, "region", regions);
            int columns = Positive(map, "columns");
            int rows = Positive(map, "rows");
            // Version 1 labels use a single column letter, as in Tools/check_fields.py.
            if (columns > 'Z' - 'A' + 1)
                throw new InvalidDataException($"Invalid columns value {columns}. Version 1 uses A-Z.");
            var terrain = ReadTerrain(Object(map, "tiles"), tiles, columns, rows);

            // Check the layout before a roster exists, including during build preparation.
            var occupied = new HashSet<CellPosition>();
            CellPosition Start(JToken label)
            {
                var cell = Position(label, columns, rows);
                if (terrain.TryGetValue(cell, out var tile) && (!tile.Walkable || tile.Id == "fire"))
                    throw new InvalidDataException($"Invalid start {label} on '{tile.Id}' ({label.Path}).");
                if (!occupied.Add(cell))
                    throw new InvalidDataException($"Duplicate start {label} ({label.Path}).");
                return cell;
            }

            var starts = Items(map, "starts").Select(Start).ToList();
            var initial = new List<EnemySpawn>();
            var enemyIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var enemy in Items(map, "initial"))
            {
                var enemyId = Identifier(enemy, "id");
                if (!enemyIds.Add(enemyId))
                    throw new InvalidDataException($"Duplicate enemy ID '{enemyId}' ({enemy.Path}).");
                initial.Add(new EnemySpawn(enemyId, Reference(enemy, "role", units), Reference(enemy, "unit", units),
                    Start(Required(enemy, "cell", JTokenType.String))));
            }

            var (objective, target, until) = ReadObjective(map, enemyIds);
            var difficulty = Text(map, "diff") switch
            {
                "آسان" => MissionDifficulty.Easy,
                "متوسط" => MissionDifficulty.Medium,
                "سخت" => MissionDifficulty.Hard,
                var value => throw new InvalidDataException($"Unsupported diff '{value}'.")
            };
            return new CampaignField(id, layout, region, objective, difficulty, target, until,
                columns, rows, starts, initial, terrain.Values.ToList());
        }

        private static Dictionary<CellPosition, TerrainTile> ReadTerrain(
            JObject groups, JObject definitions, int columns, int rows)
        {
            var terrain = new Dictionary<CellPosition, TerrainTile>();
            foreach (var group in groups.Properties())
            {
                if (string.IsNullOrWhiteSpace(group.Name) || definitions[group.Name] == null)
                    throw new InvalidDataException($"Missing terrain definition for '{group.Name}'.");
                var spec = Object(definitions, group.Name);
                bool walkable = (bool)Required(spec, "walkable", JTokenType.Boolean);
                bool transparent = (bool)Required(spec, "transparent", JTokenType.Boolean);
                foreach (var label in RequireType(group.Value, JTokenType.Array))
                {
                    var cell = Position(label, columns, rows);
                    if (!terrain.TryAdd(cell, new TerrainTile(cell, group.Name, walkable, transparent)))
                        throw new InvalidDataException($"Duplicate terrain at {label} ({label.Path}).");
                }
            }
            return terrain;
        }

        private static (MissionObjective, string, int?) ReadObjective(JToken map, HashSet<string> enemyIds)
        {
            var objective = Text(map, "goal") switch
            {
                "نابودی دشمنان" => MissionObjective.EliminateEnemies,
                "حذف هدف مشخص" => MissionObjective.EliminateTarget,
                "بقا" => MissionObjective.Survive,
                var value => throw new InvalidDataException($"Unsupported goal '{value}'.")
            };
            string target = objective == MissionObjective.EliminateTarget ? Identifier(map, "target") : null;
            if (target != null && !enemyIds.Contains(target))
                throw new InvalidDataException($"Unknown target '{target}'.");
            int? until = objective == MissionObjective.Survive ? Positive(Object(map, "survival"), "until") : null;
            if ((map["target"] != null) != (target != null) || (map["survival"] != null) != until.HasValue)
                throw new InvalidDataException("Unexpected target or survival data for this goal.");

            return (objective, target, until);
        }

        private static CellPosition Position(JToken token, int columns, int rows)
        {
            string label = (string)RequireType(token, JTokenType.String);
            if (label.Length < 2 || label[0] < 'A' || label[0] > 'Z' || label[1] == '0' || label.Contains('\0') ||
                !int.TryParse(label.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int row))
                throw new InvalidDataException($"Invalid coordinate '{label}' at {token.Path}.");
            int x = label[0] - 'A';
            if (x >= columns || row > rows)
                throw new InvalidDataException($"Coordinate '{label}' at {token.Path} is outside {columns}x{rows}.");
            return new CellPosition(x, row - 1);
        }

        private static JToken RequireType(JToken value, JTokenType type) => value.Type == type ? value :
            throw new InvalidDataException($"Expected {type} at '{value.Path}', found {value.Type}.");

        private static JToken Required(JToken parent, string name, JTokenType type)
        {
            var value = RequireType(parent, JTokenType.Object)[name];
            if (value == null) throw new InvalidDataException($"Missing '{name}' in '{parent.Path}'.");
            return RequireType(value, type);
        }

        private static JObject Object(JToken parent, string name) => (JObject)Required(parent, name, JTokenType.Object);
        private static string Text(JToken parent, string name) => (string)Required(parent, name, JTokenType.String);

        private static JArray Items(JToken parent, string name)
        {
            var items = (JArray)Required(parent, name, JTokenType.Array);
            return items.Count > 0 ? items : throw new InvalidDataException($"Empty '{items.Path}'.");
        }

        private static int Integer(JToken parent, string name)
        {
            var token = Required(parent, name, JTokenType.Integer);
            try { return (int)token; }
            catch (OverflowException error)
            {
                throw new InvalidDataException($"Integer out of range at '{token.Path}': {token}.", error);
            }
        }

        private static int Positive(JToken parent, string name)
        {
            int value = Integer(parent, name);
            return value > 0 ? value :
                throw new InvalidDataException($"Expected positive '{parent.Path}.{name}', found {value}.");
        }

        private static string Identifier(JToken parent, string name)
        {
            var id = Text(parent, name);
            if (id.Length == 0 || id.Any(char.IsWhiteSpace))
                throw new InvalidDataException($"Invalid identifier '{id}' at '{parent.Path}.{name}'.");
            return id;
        }

        private static string Reference(JToken parent, string name, JObject definitions)
        {
            var id = Identifier(parent, name);
            if (definitions[id] == null)
                throw new InvalidDataException($"Unknown {name} '{id}' at '{parent.Path}.{name}'.");
            RequireType(definitions[id], JTokenType.String);
            return id;
        }
    }
}

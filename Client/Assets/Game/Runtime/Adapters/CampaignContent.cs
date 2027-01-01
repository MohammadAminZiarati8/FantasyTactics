using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Game.App;
using Newtonsoft.Json.Linq;

namespace Game.Adapters
{
    public sealed class CampaignContent
    {
        private readonly Dictionary<string, CampaignField> fields = new(StringComparer.Ordinal);
        public int Version { get; }

        public CampaignField Field(string id) => fields.TryGetValue(id, out var field)
            ? field : throw new KeyNotFoundException($"Unknown battlefield '{id}'.");

        public static CampaignContent Parse(byte[] bytes) =>
            ContentJson.Read(bytes, "Campaign-Fields.json", root => new CampaignContent(root));

        private static void Fields(JToken token, params string[] names)
        {
            foreach (var field in ((JObject)RequireType(token, JTokenType.Object)).Properties())
                if (!names.Contains(field.Name)) throw new InvalidDataException($"Unknown field '{field.Path}'.");
        }

        private CampaignContent(JObject root)
        {
            Version = Integer(root, "version");
            if (Version != 1)
                throw new InvalidDataException($"Unsupported campaign version {Version}. Expected 1.");

            Fields(root, "version", "regions", "units", "tiles", "fields", "preview");
            var regions = Object(root, "regions");
            var units = Object(root, "units");
            var tiles = Object(root, "tiles");
            foreach (var group in new[] { regions, units })
                foreach (var item in group.Properties())
                    if (string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(Text(group, item.Name)))
                        throw new InvalidDataException($"Missing definition at '{item.Path}'.");
            foreach (var item in tiles.Properties())
            {
                Fields(item.Value, "name", "walkable", "transparent");
                Text(item.Value, "name");
                Required(item.Value, "walkable", JTokenType.Boolean);
                Required(item.Value, "transparent", JTokenType.Boolean);
            }
            if (root["preview"] != null)
            {
                var preview = Object(root, "preview");
                Fields(preview, "teamSize", "move", "range", "delay");
                foreach (var value in preview.Properties()) Integer(preview, value.Name);
            }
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
            foreach (var map in Items(root, "fields"))
                if (map["prev"] != null && map["prev"].Type != JTokenType.Null && !fields.ContainsKey(Identifier(map, "prev")))
                    throw new InvalidDataException($"Unknown preceding mission in '{map.Path}'.");
        }

        private static CampaignField ReadField(JToken map, string id, JObject regions, JObject units, JObject tiles)
        {
            Fields(map, "id", "layout", "decision", "region", "title", "task", "prev", "goal", "diff",
                "tip", "columns", "rows", "starts", "tiles", "initial", "study", "target", "survival", "effects", "boss",
                "fixedDeployment");
            bool fixedDeployment = map["fixedDeployment"] != null &&
                (bool)Required(map, "fixedDeployment", JTokenType.Boolean);
            if (map["decision"] != null) Positive(map, "decision");
            foreach (var name in new[] { "title", "task", "tip", "study" })
                if (map[name] != null) Text(map, name);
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
                Fields(enemy, "id", "role", "unit", "cell");
                var enemyId = Identifier(enemy, "id");
                if (!enemyIds.Add(enemyId))
                    throw new InvalidDataException($"Duplicate enemy ID '{enemyId}' ({enemy.Path}).");
                initial.Add(new EnemySpawn(enemyId, Reference(enemy, "role", units), Reference(enemy, "unit", units),
                    Start(Required(enemy, "cell", JTokenType.String))));
            }

            var (objective, target, until) = ReadObjective(map, enemyIds);
            var revealed = ReadExtensions(map, units, enemyIds, columns, rows);
            var difficulty = Text(map, "diff") switch
            {
                "آسان" => MissionDifficulty.Easy,
                "متوسط" => MissionDifficulty.Medium,
                "سخت" => MissionDifficulty.Hard,
                var value => throw new InvalidDataException($"Unsupported diff '{value}'.")
            };
            return new CampaignField(id, layout, region, objective, difficulty, target, until,
                columns, rows, starts, initial, terrain.Values.ToList(), fixedDeployment, revealed);
        }

        // Validate the other version-one fields without assuming their roles are playable in P10.
        private static List<WaveInspection> ReadExtensions(JToken map, JObject units, HashSet<string> ids, int columns, int rows)
        {
            if (map["boss"] != null)
            {
                var boss = Object(map, "boss");
                Fields(boss, "phases", "attack", "aggressiveAtPercent");
                Positive(boss, "phases");
                Identifier(boss, "attack");
                if (boss["aggressiveAtPercent"] != null) Positive(boss, "aggressiveAtPercent");
            }
            if (map["effects"] != null)
                foreach (var effect in Object(map, "effects").Properties())
                {
                    Position(new JValue(effect.Name), columns, rows);
                    Fields(effect.Value, "mode", "amount", "uses", "bypassShield");
                    Identifier(effect.Value, "mode");
                    Positive(effect.Value, "amount");
                    if (effect.Value["uses"] != null) Positive(effect.Value, "uses");
                    if (effect.Value["bypassShield"] != null) Required(effect.Value, "bypassShield", JTokenType.Boolean);
                }
            var revealed = new List<WaveInspection>();
            if (map["survival"] == null) return revealed;
            var survival = Object(map, "survival");
            Fields(survival, "until", "cap", "waves");
            Positive(survival, "cap");
            foreach (var wave in Items(survival, "waves"))
            {
                Fields(wave, "time", "enemies", "reveal");
                int time = Positive(wave, "time");
                var enemies = Items(wave, "enemies");
                var types = new List<string>();
                var cells = new List<CellPosition>();
                foreach (var enemy in enemies)
                {
                    Fields(enemy, "id", "role", "unit", "cell");
                    if (!ids.Add(Identifier(enemy, "id"))) throw new InvalidDataException($"Duplicate ID at '{enemy.Path}'.");
                    Reference(enemy, "role", units);
                    types.Add(Reference(enemy, "unit", units));
                    cells.Add(Position(Required(enemy, "cell", JTokenType.String), columns, rows));
                }
                // Omit undisclosed waves entirely, including the number of hidden waves.
                if (wave["reveal"] == null) continue;
                var fields = Required(wave, "reveal", JTokenType.Array)
                    .Select(v => (string)RequireType(v, JTokenType.String)).ToArray();
                if (fields.Length == 0) continue;
                if (fields.Except(new[] { "time", "count", "units", "cells" }).Any())
                    throw new InvalidDataException($"Unknown wave disclosure at '{wave.Path}'.");
                revealed.Add(new WaveInspection(fields.Contains("time") ? time : null,
                    fields.Contains("count") ? enemies.Count : null,
                    fields.Contains("units") ? types : Array.Empty<string>(),
                    fields.Contains("cells") ? cells : Array.Empty<CellPosition>()));
            }
            return revealed;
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

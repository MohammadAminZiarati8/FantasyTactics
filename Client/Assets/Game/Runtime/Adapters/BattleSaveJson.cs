using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Game.App;
using Game.Rules;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace Game.Adapters
{
    public sealed class BattleSaveJson : IBattleSaveCodec
    {
        private static readonly UTF8Encoding Utf8 = new(false, true);

        internal static JsonSerializer Serializer() => new()
        {
            Culture = CultureInfo.InvariantCulture,
            TypeNameHandling = TypeNameHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Error,
            DateParseHandling = DateParseHandling.None,
            Converters = { new StringEnumConverter { AllowIntegerValues = false }, new ExactValues(), new ValueObjects() }
        };

        public byte[] Serialize(StoredBattle battle, PendingBattleResult pending = null)
        {
            if (battle == null) throw new ArgumentNullException(nameof(battle));
            pending ??= battle.PendingResult;
            if (pending != null && !pending.SameAs(battle.PendingResult) &&
                (battle.PendingResult != null || pending.BattleId == battle.BattleId || battle.Receipt != null ||
                    battle.PreviousReceipt != null))
                throw new ArgumentException("Cannot replace a committed result or attach one to a live attempt.");
            return Encode(JObject.FromObject(BattleSave.Capture(battle, pending), Serializer()));
        }

        private static byte[] Encode(JObject data) => Utf8.GetBytes(data.ToString(Formatting.None));

        public BattleSaveRead Deserialize(byte[] bytes)
        {
            PendingBattleResult pending = null;
            PendingBattleResult previous = null;
            try
            {
                var root = ContentJson.Read(bytes, "battle save", data => data);
                var serializer = Serializer();
                // Read this independent envelope even if the body is damaged or from a newer release.
                PendingBattleResult ReadEnvelope(JToken token)
                {
                    if (token is not JObject result) return null;
                    var item = result.ToObject<PendingBattleResult>(serializer);
                    var envelope = JObject.FromObject(item, serializer);
                    if (result["GameDayId"] == null && result["Conclusion"] == null)
                    {
                        envelope.Remove("GameDayId");
                        envelope.Remove("Conclusion");
                    }
                    Verify(result, envelope);
                    return item;
                }
                pending = ReadEnvelope(root["PendingResult"]);
                previous = ReadEnvelope(root["PreviousResult"]);
                int schema = Version(root, "SaveSchema");
                if (schema > BattleSave.CurrentSchema)
                    return Unsupported(root, pending, previous, "SaveSchema", schema);
                if (root["PendingResult"]?.Type is not (JTokenType.Object or JTokenType.Null))
                    throw new FormatException("Invalid or missing result envelope.");
                if (root["Start"] is not JObject start || root["State"] is not JObject state)
                    throw new FormatException("Missing start or state.");
                foreach (var (source, key, expected) in new[]
                {
                    (root, "RulesVersion", BattleSave.CurrentRules), (root, "ContentVersion", 1),
                    (root, "AiVersion", BattleSave.CurrentAi), (root, "RngVersion", BattleRandom.AlgorithmVersion),
                    (root, "ApiVersion", BattleStartRequest.CurrentVersion),
                    (start, "SeedDerivationVersion", BattleRandom.SeedDerivationVersion),
                    (start, "CatalogVersion", 1)
                })
                {
                    int version = Version(source, key);
                    if (version != expected) return Unsupported(root, pending, previous, key, version);
                }
                if (start["Tutorial"] is JObject tutorial && Version(tutorial, "Version") != 1)
                    return Unsupported(root, pending, previous, "TutorialVersion", (int)tutorial["Version"]);
                if (root["ApplicationVersion"]?.Type == JTokenType.String) root.Remove("ApplicationVersion");

                if (schema == 1) MigrateFirstSchema(root, state);
                if (root.Descendants().Any(v => v.Type == JTokenType.Null && v.Parent is JArray))
                    throw new FormatException("Null item in saved list.");
                var save = root.ToObject<BattleSave>(serializer);
                bool migrate = schema < BattleSave.CurrentSchema;
                if (migrate) MigrateSettlement(root, save, serializer);
                var stored = save.Restore();
                // Reproject from the actual playable state. This also rejects coercions, omitted
                // defaults, extra members and lossy migrations, independent of JSON property order.
                var validated = JObject.FromObject(BattleSave.Capture(stored, stored.PendingResult), serializer);
                Verify(root, validated);
                return migrate
                    ? new BattleSaveRead(SaveCompatibility.Migratable, $"Validated schema {schema} to 3.",
                        stored.PendingResult, stored, Encode(validated))
                    : new BattleSaveRead(SaveCompatibility.Compatible, null, pending, stored);
            }
            catch (Exception e) when (e is InvalidDataException || e is JsonException || e is ArgumentException ||
                e is FormatException || e is ArithmeticException || e is InvalidOperationException ||
                e is KeyNotFoundException || e is InvalidCastException || e is NotSupportedException)
            {
                return new BattleSaveRead(SaveCompatibility.Corrupted, e.Message, pending, previousResult: previous);
            }
        }

        private static void Verify(JObject input, JObject validated)
        {
            if (!JToken.DeepEquals(input, validated))
                throw new FormatException("Incomplete, non-canonical or inconsistent save data.");
        }

        private static int Version(JObject source, string key) =>
            source[key]?.Type == JTokenType.Integer && (int)source[key] > 0
                ? (int)source[key] : throw new FormatException($"Missing or invalid {key}.");

        private static BattleSaveRead Unsupported(JObject root, PendingBattleResult pending,
            PendingBattleResult previous, string key, int version)
        {
            var start = root["Start"] as JObject;
            var request = start?["Request"] as JObject;
            static string Id(JToken token) => token?.Type == JTokenType.String ? (string)token : null;
            return new BattleSaveRead(SaveCompatibility.Incompatible,
                $"Unsupported {key} {version}. A compatible reader is required.", pending,
                accountId: Id(request?["AccountId"]), battleId: Id(start?["BattleId"]), missionId: Id(request?["MissionId"]),
                completed: root["Receipt"] is JObject || root["Completion"]?.Type == JTokenType.String ||
                    Id((root["State"] as JObject)?["Phase"]) == "Completed", previousResult: previous);
        }

        // Schema 1 stored the last issued number, including registrations of defeated units.
        // Work only on this private parse tree. The caller retains the original byte array.
        private static void MigrateFirstSchema(JObject root, JObject state)
        {
            if (state["NextRegistration"] != null || state["LastRegistration"]?.Type != JTokenType.String)
                throw new FormatException("Ambiguous or missing legacy registration counter.");
            var text = (string)state["LastRegistration"];
            long last = long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
            if (text != last.ToString(CultureInfo.InvariantCulture)) throw new FormatException("Non-canonical counter.");
            state.Remove("LastRegistration");
            state.Add("NextRegistration", ((ulong)last + 1).ToString(CultureInfo.InvariantCulture));
            root["SaveSchema"] = 2;
        }

        private static void MigrateSettlement(JObject root, BattleSave save, JsonSerializer serializer)
        {
            if (root["Completion"] != null || root["Receipt"] != null || root["PreviousResult"] != null ||
                root["PreviousReceipt"] != null ||
                (root["PendingResult"] is JObject old && (old["GameDayId"] != null || old["Conclusion"] != null)))
                throw new FormatException("Ambiguous legacy result.");
            if (save.State.Phase == App.BattlePhase.Completed)
            {
                var start = save.Start.Restore();
                var battle = save.State.Restore(start, null, null, null);
                var submission = new BattleResultSubmission(battle);
                save.Completion = submission.Conclusion;
                var original = save.PendingResult;
                if (original?.BattleId == start.BattleId)
                {
                    // Preserve opaque P29 bytes and identity even if the protocol is unknown.
                    save.PendingResult = new PendingBattleResult(original.AccountId, original.BattleId,
                        original.OperationId, original.Payload, start.GameDayId, submission.Conclusion);
                }
                else
                {
                    save.PreviousResult = original;
                    save.PendingResult = submission.Prepare(BattleResultJson.Instance);
                }
            }
            root["SaveSchema"] = BattleSave.CurrentSchema;
            root["Completion"] = save.Completion.HasValue ? new JValue(save.Completion.ToString()) : JValue.CreateNull();
            root["Receipt"] = null;
            root["PreviousReceipt"] = null;
            root["PreviousResult"] = save.PreviousResult == null ? null : JObject.FromObject(save.PreviousResult, serializer);
            root["PendingResult"] = save.PendingResult == null ? null : JObject.FromObject(save.PendingResult, serializer);
        }

        // Exact integers above JavaScript's safe range and reduced rationals are always strings.
        private sealed class ExactValues : JsonConverter
        {
            public override bool CanConvert(Type type)
            {
                type = Nullable.GetUnderlyingType(type) ?? type;
                return type == typeof(Ratio) || type == typeof(BattleTime) || type == typeof(long) ||
                    type == typeof(ulong) || type == typeof(DateTimeOffset);
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
                writer.WriteValue(value is DateTimeOffset utc ? utc.ToString("O", CultureInfo.InvariantCulture) :
                    Convert.ToString(value, CultureInfo.InvariantCulture));

            public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null && Nullable.GetUnderlyingType(type) != null) return null;
                if (reader.TokenType != JsonToken.String) throw new FormatException($"Expected string at {reader.Path}.");
                string text = (string)reader.Value;
                var culture = CultureInfo.InvariantCulture;
                type = Nullable.GetUnderlyingType(type) ?? type;
                if (type == typeof(DateTimeOffset)) return DateTimeOffset.ParseExact(text, "O", culture);
                if (type == typeof(ulong)) return ulong.Parse(text, NumberStyles.None, culture);
                if (type == typeof(long)) return long.Parse(text, NumberStyles.None, culture);
                var parts = text.Split('/');
                if (parts.Length > 2) throw new FormatException("Invalid rational.");
                var n = BigInteger.Parse(parts[0], NumberStyles.None, culture);
                var d = parts.Length == 1 ? BigInteger.One : BigInteger.Parse(parts[1], NumberStyles.None, culture);
                if (type == typeof(Ratio)) return new Ratio(n, d);
                return new BattleTime(n, d);
            }
        }

        // The default constructor of a readonly struct cannot populate its members.
        private sealed class ValueObjects : JsonConverter
        {
            public override bool CanWrite => false;
            public override bool CanConvert(Type t) => t == typeof(Cell) || t == typeof(Cell?) ||
                t == typeof(CellPosition) || t == typeof(OwnedCard) || t == typeof(CardLevel);

            public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer)
            {
                if (type == typeof(Cell?) && reader.TokenType == JsonToken.Null) return null;
                var o = JObject.Load(reader);
                if (type == typeof(OwnedCard)) return new OwnedCard((string)o["CopyId"], (string)o["BaseId"], (int)o["Level"]);
                if (type == typeof(CardLevel)) return new CardLevel((int)o["TimeCost"], (int)o["Amount"],
                    o["Directional"]?.ToObject<DirectionalEffect>(serializer));
                if (type == typeof(CellPosition)) return new CellPosition((int)o["X"], (int)o["Y"]);
                return new Cell((int)o["X"], (int)o["Y"]);
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
                throw new NotSupportedException();
        }
    }
}

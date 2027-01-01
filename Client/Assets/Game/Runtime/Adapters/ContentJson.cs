using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Adapters
{
    internal static class ContentJson
    {
        // Newtonsoft accepts comments, single quotes, octal numbers and trailing commas.
        // Version 1 permits only JSON strings, decimal integers, booleans and null as scalars.
        private static readonly Regex Token = new(
            "\\G(?:[ \\t\\r\\n]+|\"(?:[^\"\\\\\\x00-\\x1f]|\\\\(?:[\"\\\\/bfnrt]|u[0-9a-fA-F]{4}))*\"|" +
            "-?(?:0|[1-9][0-9]*)(?![0-9])|true|false|null|[,{}\\[\\]:])");

        public static T Read<T>(byte[] bytes, string name, Func<JObject, T> convert)
        {
            if (bytes == null) throw new InvalidDataException($"Missing {name} content.");
            try
            {
                string json = new UTF8Encoding(false, true).GetString(bytes);
                if (json.StartsWith("\uFEFF", StringComparison.Ordinal)) json = json.Substring(1);
                if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Content is empty.");
                char last = default;
                for (int i = 0; i < json.Length;)
                {
                    var token = Token.Match(json, i);
                    if (!token.Success || (last == ',' && (json[i] == '}' || json[i] == ']')))
                        throw new JsonReaderException($"Invalid JSON token at offset {i}.");
                    if (!char.IsWhiteSpace(json[i])) last = json[i];
                    i += token.Length;
                }
                using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
                var root = JObject.Load(reader, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                });
                if (reader.Read()) throw new InvalidDataException("Unexpected data after JSON.");
                return convert(root);
            }
            catch (Exception error) when (error is JsonException || error is ArgumentException ||
                error is OverflowException || error is InvalidDataException || error is FormatException)
            {
                throw new InvalidDataException($"Invalid {name} JSON: {error.Message}", error);
            }
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Ois.Rooms.Scanning
{
    public static class ScanCaptureJson
    {
        public const int MaxBytes = 1024 * 1024;
        static JsonSerializerSettings Settings => new()
        {
            TypeNameHandling = TypeNameHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Error,
            MaxDepth = 32,
            DateParseHandling = DateParseHandling.None,
            FloatFormatHandling = FloatFormatHandling.Symbol,
            NullValueHandling = NullValueHandling.Ignore,
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            Converters = { new StringEnumConverter { AllowIntegerValues = false } }
        };

        public static string Write(ScanCapture capture) => JsonConvert.SerializeObject(capture, Settings);

        public static bool TryRead(string json, out ScanCapture capture, out string error)
        {
            capture = null;
            error = "The scan capture JSON is invalid.";
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBytes || Encoding.UTF8.GetByteCount(json) > MaxBytes)
            {
                error = "The scan capture must be nonempty and at most 1 MiB.";
                return false;
            }
            try
            {
                using var input = new StringReader(json);
                using var reader = new JsonTextReader(input) { MaxDepth = 32, DateParseHandling = DateParseHandling.None };
                var token = JToken.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (token is not JObject root || reader.Read() ||
                    root.Descendants().OfType<JProperty>().Any(p => p.Name.StartsWith("$", StringComparison.Ordinal)) ||
                    root.Descendants().OfType<JValue>().Any(v => v.Type == JTokenType.Float && !double.IsFinite(v.Value<double>())))
                    return false;
                var candidate = root.ToObject<ScanCapture>(JsonSerializer.Create(Settings));
                if (candidate == null || candidate.SchemaVersion != ScanCapture.CurrentVersion)
                {
                    error = "The scan capture schema version is unsupported.";
                    return false;
                }
                capture = candidate;
                error = null;
                return true;
            }
            catch (Exception exception) when (exception is JsonException || exception is ArgumentException || exception is OverflowException)
            {
                return false;
            }
        }

        internal static bool TrySnapshot(ScanCapture input, out ScanCapture capture, out string error)
        {
            capture = null;
            error = "The scan capture is missing or invalid.";
            if (input == null) return false;
            try { return TryRead(Write(input), out capture, out error); }
            catch (Exception exception) when (exception is JsonException || exception is ArgumentException)
            { return false; }
        }

        internal static string WriteProvenance(object value) => JsonConvert.SerializeObject(value, Settings);
    }
}

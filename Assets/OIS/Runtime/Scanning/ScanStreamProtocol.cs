using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ois.RoomPreview.Scanning
{
    public sealed class ScanPacket
    {
        public string Type { get; }
        public string SessionId { get; }
        public int Generation { get; }
        public long Sequence { get; }
        public double Timestamp { get; }
        public JObject Payload { get; }

        internal ScanPacket(JObject json)
        {
            Type = (string)json["type"];
            SessionId = (string)json["sessionId"];
            Generation = (int)json["generation"];
            Sequence = (long)json["sequence"];
            Timestamp = (double)json["timestamp"];
            Payload = (JObject)json["payload"];
        }
    }

    /// <summary>The same bounded, ordered protocol validator is used by TCP and file replay.</summary>
    public sealed class ScanStreamProtocol
    {
        public const int MaxLineBytes = 4 * 1024 * 1024;
        public const int MaxResultBytes = 1024 * 1024;
        public const int MaxPreviewBytes = 512 * 1024;
        public const int MaxReplayBytes = 64 * 1024 * 1024;
        public const int MaxEvents = 10000;
        public const int DefaultPort = 18743;
        static readonly UTF8Encoding Utf8 = new(false, true);
        readonly string token;
        readonly Dictionary<long, bool> frames = new();
        string session;
        int generation, events;
        long sequence = -1;
        double timestamp;
        bool ended, hasResult;

        public ScanStreamProtocol(string pairingToken)
        {
            if (string.IsNullOrEmpty(pairingToken)) throw new ArgumentException("Pair this scan session.");
            token = pairingToken;
        }

        public ScanPacket Accept(string line)
        {
            try { return AcceptCore(line); }
            catch (Exception problem) when (problem is ArgumentException or OverflowException or FormatException or JsonException)
            { throw Invalid("Invalid scan packet data."); }
        }

        ScanPacket AcceptCore(string line)
        {
            if (ended || ++events > MaxEvents) throw Invalid("Scan stream has ended or exceeded its event limit.");
            if (string.IsNullOrWhiteSpace(line) || line.Length > MaxLineBytes || Utf8.GetByteCount(line) > MaxLineBytes)
                throw Invalid("Scan packet exceeds its size limit.");
            JObject json;
            try
            {
                using var input = new StringReader(line);
                using var reader = new JsonTextReader(input) { MaxDepth = 48, DateParseHandling = DateParseHandling.None };
                json = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw Invalid("Unexpected data after scan packet.");
            }
            catch (JsonException) { throw Invalid("Invalid scan JSON."); }
            if (!Finite(json)) throw Invalid("Scan data contains a non-finite number.");
            if (!OneOf(json["protocol"], "ois.scan.stream") || !Integer(json["version"], 1, 1) ||
                json["type"]?.Type != JTokenType.String || json["sessionId"]?.Type != JTokenType.String ||
                !Guid.TryParse((string)json["sessionId"], out _) || !Integer(json["generation"], 0, int.MaxValue) ||
                !Integer(json["sequence"], 0, long.MaxValue) || !Number(json["timestamp"], 0) || json["payload"] is not JObject)
                throw Invalid("Unsupported scan packet envelope.");
            var packet = new ScanPacket(json);
            if (session == null)
            {
                if (packet.Type != "hello" || packet.Generation != 0 || packet.Sequence != 0 ||
                    packet.Payload["token"]?.Type != JTokenType.String || !TokenMatches((string)packet.Payload["token"]))
                    throw Invalid("Scan pairing failed.");
                session = packet.SessionId;
            }
            else
            {
                if (packet.SessionId != session || packet.Sequence <= sequence || packet.Type == "hello")
                    throw Invalid("Stale or out-of-order scan packet.");
                if (packet.Type == "reset")
                {
                    if (generation == int.MaxValue || packet.Generation != generation + 1) throw Invalid("Invalid scan generation reset.");
                    generation++;
                    timestamp = 0;
                    frames.Clear();
                    hasResult = false;
                }
                else if (packet.Generation != generation) throw Invalid("Stale scan generation.");
                if (packet.Timestamp < timestamp) throw Invalid("Scan timestamps moved backwards.");
            }
            if (hasResult && packet.Type is not ("end" or "reset" or "error"))
                throw Invalid("A completed result must end or reset before more capture data.");
            switch (packet.Type)
            {
                case "hello": break;
                case "frame": ValidateFrame(packet); break;
                case "corner":
                    if (!Text(packet.Payload["cornerId"], 128) || !Vector(packet.Payload["position"], 3) ||
                        !Vector(packet.Payload["raycastPosition"], 3) || !Integer(packet.Payload["frameSequence"], 0, sequence) ||
                        !frames.TryGetValue((long)packet.Payload["frameSequence"], out bool normal) || !normal ||
                        !OneOf(packet.Payload["raycastSource"], "existingPlane", "estimatedPlane"))
                        throw Invalid("A corner requires synchronized normal tracking and raycast evidence.");
                    break;
                case "result":
                    if (Utf8.GetByteCount(packet.Payload.ToString(Formatting.None)) > MaxResultBytes ||
                        !OneOf(packet.Payload["sessionId"], session) ||
                        !Integer(packet.Payload["generation"], generation, generation) ||
                        !Integer(packet.Payload["sequence"], packet.Sequence, packet.Sequence) ||
                        !Number(packet.Payload["timestamp"], 0) || (double)packet.Payload["timestamp"] != packet.Timestamp)
                        throw Invalid("Scan result does not match its stream session.");
                    hasResult = true;
                    break;
                case "reset": if (packet.Payload.Count != 0) throw Invalid("Invalid reset payload."); break;
                case "end":
                    if (packet.Payload.Count != 0) throw Invalid("Invalid end payload.");
                    ended = true;
                    break;
                case "error":
                    if (!Text(packet.Payload["message"], 256)) throw Invalid("Invalid capture error.");
                    ended = true;
                    break;
                default: throw Invalid("Unsupported scan packet type.");
            }
            sequence = packet.Sequence;
            timestamp = packet.Timestamp;
            return packet;
        }

        void ValidateFrame(ScanPacket packet)
        {
            var p = packet.Payload;
            if (!Vector(p["cameraTransform"], 16) || !Vector(p["intrinsics"], 9) || !Vector(p["displayTransform"], 9) ||
                !OneOf(p["tracking"], "normal", "limited", "unavailable") ||
                !OneOf(p["orientation"], "portrait", "portraitUpsideDown", "landscapeLeft", "landscapeRight") ||
                !Integer(p["imageWidth"], 1, 8192) || !Integer(p["imageHeight"], 1, 8192) ||
                !Integer(p["viewportWidth"], 1, 8192) || !Integer(p["viewportHeight"], 1, 8192))
                throw Invalid("Incomplete synchronized camera evidence.");
            if (p["jpegBase64"] != null)
            {
                if (p["jpegBase64"].Type != JTokenType.String || ((string)p["jpegBase64"]).Length > (MaxPreviewBytes + 2) / 3 * 4 ||
                    !OneOf(p["previewOrientation"], "upright")) throw Invalid("Preview exceeds its limit or lacks orientation.");
                try
                {
                    var bytes = Convert.FromBase64String((string)p["jpegBase64"]);
                    if (bytes.Length < 4 || bytes.Length > MaxPreviewBytes || bytes[0] != 0xff || bytes[1] != 0xd8 ||
                        bytes[bytes.Length - 2] != 0xff || bytes[bytes.Length - 1] != 0xd9) throw Invalid("Invalid preview JPEG.");
                    ValidateJpegDimensions(bytes);
                }
                catch (FormatException) { throw Invalid("Invalid preview encoding."); }
            }
            if (frames.Count >= 256) frames.Remove(frames.Keys.Min());
            frames.Add(packet.Sequence, (string)p["tracking"] == "normal");
        }

        static void ValidateJpegDimensions(byte[] jpeg)
        {
            int at = 2;
            while (at + 3 < jpeg.Length)
            {
                if (jpeg[at++] != 0xff) throw Invalid("Invalid JPEG marker.");
                while (at < jpeg.Length && jpeg[at] == 0xff) at++;
                if (at + 2 >= jpeg.Length) break;
                int marker = jpeg[at++];
                if (marker is 0xd8 or 0x01 || marker is >= 0xd0 and <= 0xd7) continue;
                if (marker is 0xd9 or 0xda) break;
                int length = jpeg[at] * 256 + jpeg[at + 1];
                if (length < 2 || at + length > jpeg.Length) break;
                if (marker is >= 0xc0 and <= 0xcf && marker is not (0xc4 or 0xc8 or 0xcc))
                {
                    if (length < 8) break;
                    int height = jpeg[at + 3] * 256 + jpeg[at + 4], width = jpeg[at + 5] * 256 + jpeg[at + 6];
                    if (width is < 1 or > 2048 || height is < 1 or > 2048) throw Invalid("Preview dimensions exceed 2048 pixels.");
                    return;
                }
                at += length;
            }
            throw Invalid("Preview JPEG dimensions are missing.");
        }

        bool TokenMatches(string candidate)
        {
            if (candidate == null || candidate.Length != token.Length) return false;
            int difference = 0;
            for (int i = 0; i < token.Length; i++) difference |= token[i] ^ candidate[i];
            return difference == 0;
        }

        static bool Finite(JToken value) => value is JContainer container ? container.Children().All(Finite) :
            value.Type != JTokenType.Float || !(double.IsNaN((double)value) || double.IsInfinity((double)value));
        static bool Integer(JToken value, long min, long max) => value?.Type == JTokenType.Integer &&
            long.TryParse(value.ToString(), out long number) && number >= min && number <= max;
        static bool Number(JToken value, double min) => value != null && (value.Type is JTokenType.Integer or JTokenType.Float) &&
            (double)value >= min && !double.IsInfinity((double)value);
        static bool Vector(JToken value, int count) => value is JArray array && array.Count == count &&
            array.All(item => Number(item, -1000000) && (double)item <= 1000000);
        static bool Text(JToken value, int max) => value?.Type == JTokenType.String &&
            !string.IsNullOrWhiteSpace((string)value) && ((string)value).Length <= max && !((string)value).Any(char.IsControl);
        static bool OneOf(JToken value, params string[] choices) => value?.Type == JTokenType.String && choices.Contains((string)value);
        static InvalidDataException Invalid(string message) => new(message);
    }
}

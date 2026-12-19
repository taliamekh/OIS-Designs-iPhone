using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    // Project metadata has its own atomic file; a title never changes room names,
    // folder identities, save revisions or object/room Undo history.
    public sealed partial class RoomSaveStore
    {
        sealed class ProjectMetadata
        {
            [JsonProperty(Required = Required.Always)] public int Version = 1;
            [JsonProperty(Required = Required.Always)] public string Title;
        }

        public static string NormalizeProjectTitle(string title)
        {
            if (title == null) return null;
            title = title.Trim();
            return title.Length is >= 1 and <= 80 && !title.Any(char.IsControl) ? title : null;
        }

        public string ReadProjectTitle(string fallback)
        {
            foreach (string name in new[] { "project.json", "project.previous.json" })
            {
                try
                {
                    string path = Path.Combine(directory, name);
                    if (!File.Exists(path)) continue;
                    if (new FileInfo(path).Length > 2048) continue;
                    var metadata = JsonConvert.DeserializeObject<ProjectMetadata>(File.ReadAllText(path, Utf8), Settings);
                    if (metadata?.Version == 1 && NormalizeProjectTitle(metadata.Title) is string title) return title;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or System.Text.DecoderFallbackException) { }
            }
            // The imported-house title file predates independent project metadata.
            try
            {
                string legacy = Path.Combine(directory, "title.txt");
                if (File.Exists(legacy) && new FileInfo(legacy).Length <= 1024 &&
                    NormalizeProjectTitle(File.ReadAllText(legacy, Utf8)) is string title) return title;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException) { }
            return NormalizeProjectTitle(fallback) ?? "Untitled project";
        }

        public void SaveProjectTitle(string title)
        {
            title = NormalizeProjectTitle(title) ?? throw new ArgumentException("Use a project name with 1 to 80 characters on one line.", nameof(title));
            using var gate = Lock();
            string pending = Path.Combine(directory, "project.pending.json");
            Write(pending, new ProjectMetadata { Title = title });
            Publish(pending, Path.Combine(directory, "project.json"), Path.Combine(directory, "project.previous.json"));
        }
    }
}

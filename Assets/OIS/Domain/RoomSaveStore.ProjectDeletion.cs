using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public sealed partial class RoomSaveStore
    {
        const string DeletedProjectFile = "project.deleted.json";

        internal sealed class DeletedProject
        {
            [JsonProperty(Required = Required.Always)] public int Version = 1;
            [JsonProperty(Required = Required.AllowNull)] public string ProjectId;
            [JsonProperty(Required = Required.Always)] public string Token;
            [JsonProperty(Required = Required.Always)] public long DeletedUtcTicks;
        }

        public sealed class ArchivedProject
        {
            internal readonly string Root;
            public string ProjectId { get; }
            public string Token { get; }
            public DateTime DeletedUtc { get; }
            internal ArchivedProject(string root, DeletedProject value)
            {
                Root = root; ProjectId = value.ProjectId; Token = value.Token;
                DeletedUtc = new DateTime(value.DeletedUtcTicks, DateTimeKind.Utc);
            }
        }

        // Recoverable deletion keeps every save/reference byte in its existing slot. In
        // particular, deleting the legacy home project never moves its shared store root.
        public bool IsProjectArchived => ReadDeletion(directory) != null;

        public ArchivedProject ArchiveProject(string projectId)
        {
            string root = ArchiveRoot();
            string slot = ArchiveSlot(root, projectId);
            var target = new RoomSaveStore(slot);
            if (!Directory.Exists(slot) || (!target.HasSave && !target.HasDraft))
                throw new IOException("This project is no longer available.");
            string marker = Path.Combine(slot, DeletedProjectFile);
            CheckLocalPath(root, marker);
            CheckLocalPath(root, Path.Combine(slot, "room.lock"));
            if (File.Exists(marker)) throw new IOException("This project already has a deletion record.");
            using var gate = target.Lock();
            if (File.Exists(marker)) throw new IOException("This project already has a deletion record.");
            var value = new DeletedProject { ProjectId = projectId, Token = Guid.NewGuid().ToString("N"),
                DeletedUtcTicks = DateTime.UtcNow.Ticks };
            string pending = Path.Combine(slot, "project.delete-" + value.Token + ".pending.json");
            CheckLocalPath(root, pending);
            Write(pending, value);
            File.Move(pending, marker);
            return new ArchivedProject(root, value);
        }

        public void RestoreProject(ArchivedProject archived)
        {
            if (archived == null) throw new ArgumentNullException(nameof(archived));
            string root = ArchiveRoot();
            if (!string.Equals(root, archived.Root, PathComparison))
                throw new ArgumentException("The deleted project belongs to a different store.", nameof(archived));
            string slot = ArchiveSlot(root, archived.ProjectId);
            string marker = Path.Combine(slot, DeletedProjectFile), gatePath = Path.Combine(slot, "room.lock");
            CheckLocalPath(root, marker); CheckLocalPath(root, gatePath);
            if (!Directory.Exists(slot)) throw new IOException("The deleted project is no longer available.");
            using var gate = new FileStream(gatePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var current = ReadDeletion(slot);
            if (current == null || current.ProjectId != archived.ProjectId || current.Token != archived.Token)
                throw new IOException("The deleted project changed. Refresh Projects before trying again.");
            string restored = Path.Combine(slot, "project.restored-" + archived.Token + ".json");
            CheckLocalPath(root, restored);
            File.Move(marker, restored);
        }

        // A single Undo action can recover the latest deletion even after restarting the app.
        public ArchivedProject LastArchivedProject()
        {
            string root = ArchiveRoot();
            if (!Directory.Exists(root)) return null;
            var candidates = new List<DeletedProject>();
            var home = ReadDeletion(root);
            if (home?.ProjectId == null && home != null) candidates.Add(home);
            string projects = Path.Combine(root, "projects");
            CheckLocalPath(root, projects);
            if (Directory.Exists(projects))
                foreach (string slot in Directory.EnumerateDirectories(projects))
                {
                    string name = Path.GetFileName(slot);
                    if (!name.StartsWith("p-", StringComparison.Ordinal) || !UserProjectId(name.Substring(2))) continue;
                    CheckLocalPath(root, slot);
                    CheckLocalPath(root, Path.Combine(slot, DeletedProjectFile));
                    var value = ReadDeletion(slot);
                    if (value?.ProjectId == name.Substring(2)) candidates.Add(value);
                }
            var last = candidates.OrderByDescending(value => value.DeletedUtcTicks).FirstOrDefault();
            return last == null ? null : new ArchivedProject(root, last);
        }

        static DeletedProject ReadDeletion(string slot)
        {
            try
            {
                string path = Path.Combine(slot, DeletedProjectFile);
                if (!File.Exists(path) || new FileInfo(path).Length > 2048) return null;
                var value = JsonConvert.DeserializeObject<DeletedProject>(File.ReadAllText(path, Utf8), Settings);
                return value?.Version == 1 && Guid.TryParseExact(value.Token, "N", out _) &&
                    (value.ProjectId == null || UserProjectId(value.ProjectId)) &&
                    value.DeletedUtcTicks > 0 && value.DeletedUtcTicks <= DateTime.MaxValue.Ticks ? value : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or System.Text.DecoderFallbackException) { return null; }
        }

        static bool UserProjectId(string id) => id != null && id.Length == 37 &&
            (id.StartsWith("room-", StringComparison.Ordinal) || id.StartsWith("plan-", StringComparison.Ordinal)) &&
            id.Skip(5).All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') && Guid.TryParseExact(id.Substring(5), "N", out _);

        static StringComparison PathComparison => Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        string ArchiveRoot()
        {
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
                throw new ArgumentException("Project deletion requires an absolute store directory.");
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (root == Path.GetPathRoot(root)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                throw new ArgumentException("A filesystem root cannot be a project store.");
            CheckLocalPath(root, root);
            return root;
        }

        static string ArchiveSlot(string root, string id)
        {
            if (id != null && !UserProjectId(id)) throw new ArgumentException("Choose a saved user project.", nameof(id));
            string slot = id == null ? root : Path.GetFullPath(Path.Combine(root, "projects", "p-" + id));
            CheckLocalPath(root, slot);
            return slot;
        }

        static void CheckLocalPath(string root, string path)
        {
            path = Path.GetFullPath(path);
            if (!string.Equals(path, root, PathComparison) && !path.StartsWith(root + Path.DirectorySeparatorChar, PathComparison))
                throw new ArgumentException("The project path is outside its store.");
            string current = root;
            Check(current);
            foreach (string part in Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                if (part == ".") continue;
                current = Path.Combine(current, part); Check(current);
            }
            static void Check(string candidate)
            {
                try
                {
                    if ((File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Project deletion cannot follow a linked storage path.");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
    }
}

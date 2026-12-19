using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ois.Rooms
{
    public sealed partial class RoomSaveStore
    {
        const int MeasuredVersion = 1, PlanVersion = 2, OpeningsVersion = 3, FurnitureVersion = 4,
            SurfacesVersion = 5, FurnitureSizeVersion = 7, FurnitureSupportVersion = 8, DraftVersion = 2,
            LevelDraftVersion = 3, MaxBytes = 8 * 1024 * 1024;
        static readonly UTF8Encoding Utf8 = new(false, true);
        static readonly JsonSerializerSettings Settings = new()
        {
            TypeNameHandling = TypeNameHandling.None,
            MaxDepth = 16
        };

        readonly string directory;
        readonly string primary, backup, temporary, lockPath, draftPath, draftTemporary;
        public bool HasSave => !IsProjectArchived && (File.Exists(primary) || File.Exists(backup));
        public bool HasDraft => !IsProjectArchived && File.Exists(draftPath);

        public RoomSaveStore(string directory)
        {
            this.directory = directory;
            primary = Path.Combine(directory, "room.json");
            backup = Path.Combine(directory, "room.previous.json");
            temporary = Path.Combine(directory, "room.pending.json");
            lockPath = Path.Combine(directory, "room.lock");
            draftPath = Path.Combine(directory, "draft.json");
            draftTemporary = Path.Combine(directory, "draft.pending.json");
        }

        public sealed class Opened
        {
            public RoomHistory History { get; }
            public FloorHistory Floor { get; }
            public IReadOnlyList<LevelHistory> Levels { get; }
            public string ActiveLevelId { get; }
            public long Revision { get; }
            public bool Recovered { get; }
            internal bool IsHouse { get; }

            internal Opened(FloorHistory floor, long revision, bool recovered, RoomHistory legacy = null,
                IReadOnlyList<LevelHistory> levels = null, string activeLevelId = MeasuredLevel.GroundId)
            {
                Floor = floor;
                IsHouse = levels != null;
                Levels = levels ?? new[] { LevelHistory.FromFloor(floor) };
                ActiveLevelId = activeLevelId;
                History = legacy;
                Revision = revision;
                Recovered = recovered;
            }
        }

        public sealed class DraftSession
        {
            public RoomDraft Draft { get; }
            public FloorHistory Floor { get; }
            public string ActiveRoom { get; }
            public long Revision { get; }
            public bool Dirty { get; }
            public long Generation { get; }
            public LevelPlacement NewLevel { get; }
            public IReadOnlyList<LevelHistory> Levels { get; }
            public string ActiveLevelId { get; }

            public DraftSession(RoomDraft draft, FloorHistory floor, string activeRoom, long revision, bool dirty, long generation = 0,
                IReadOnlyList<LevelHistory> levels = null, string activeLevelId = null, LevelPlacement newLevel = null)
            {
                Draft = draft;
                Floor = floor;
                ActiveRoom = activeRoom;
                Revision = revision;
                Dirty = dirty;
                Generation = generation;
                NewLevel = newLevel;
                Levels = levels;
                ActiveLevelId = activeLevelId;
            }
        }

        sealed class SaveFile<T>
        {
            [JsonProperty(Required = Required.Always)] public int Version;
            [JsonProperty(Required = Required.Always)] public long Revision;
            [JsonProperty(Required = Required.Always)] public T Current;
            [JsonProperty(Required = Required.Always)] public T[] Undo;
            [JsonProperty(Required = Required.Always)] public T[] Redo;
        }

        sealed class DraftFile
        {
            [JsonProperty(Required = Required.Always)] public int Version;
            [JsonProperty(Required = Required.Always)] public long Revision;
            [JsonProperty(Required = Required.Always)] public RoomDraft Draft;
            [JsonProperty(Required = Required.Always)] public bool Dirty;
            [JsonProperty(Required = Required.Always)] public long Generation;
            public SaveFile<FloorPlan> Floor;
            public HouseFile House;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public LevelPlacement NewLevel;
            public string ActiveRoom;
        }

        /// <summary>Resolve a separate local project slot. Does not create files or directories.</summary>
        public RoomSaveStore ForProject(string id)
        {
            if (id == null || id.Length is < 1 or > 64 ||
                id.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
                throw new ArgumentException("Use a lowercase project ID containing letters, numbers or hyphens.", nameof(id));
            // Prefix prevents Windows reserved device names from becoming directory names.
            return new RoomSaveStore(Path.Combine(directory, "projects", "p-" + id));
        }

        public string PreviewPath => Path.Combine(directory, "project.cover");
        public string ReferenceDirectory => Path.Combine(Path.GetDirectoryName(primary), "references");

        public Opened Load()
        {
            using var gate = Lock();
            return LoadCommitted();
        }

        public long Save(RoomHistory history, long expectedRevision) => Save(history, expectedRevision, MeasuredVersion);
        public long Save(FloorHistory history, long expectedRevision) => Save(history, expectedRevision, VersionFor(history));

        static int VersionFor(FloorHistory history)
        {
            var plans = history.UndoEntries.Concat(history.RedoEntries).Append(history.Current);
            if (plans.Any(HasFurnitureSupport)) return FurnitureSupportVersion;
            if (plans.Any(HasFurnitureSize)) return FurnitureSizeVersion;
            if (plans.Any(plan => plan.Rooms.Any(room => room.Surfaces != null || (int)room.Interior.Finish > (int)FloorFinish.Walnut)))
                return SurfacesVersion;
            if (plans.Any(plan => plan.Rooms.Any(room => room.Furniture.Count > 0))) return FurnitureVersion;
            return plans.Any(plan => plan.Openings.Count > 0) ? OpeningsVersion : PlanVersion;
        }

        static bool HasFurnitureSize(FloorPlan plan) =>
            plan.Rooms.Any(room => room.Furniture.Any(item => item.Size != null));

        static bool HasFurnitureSupport(FloorPlan plan) =>
            plan.Rooms.Any(room => room.WallGaps.Count > 0 || room.Furniture.Any(item => item.Support != null || item.BottomHeight != 0));

        long Save<T>(ProjectHistory<T> history, long expectedRevision, int version) where T : class
        {
            using var gate = Lock();
            if (CheckWritableRevision(expectedRevision)?.IsHouse == true)
                throw new InvalidDataException("Use the house save command to preserve all levels.");
            var file = Snapshot(history, checked(expectedRevision + 1), version);
            Write(temporary, file);
            ReadSave(temporary, false);
            Publish(temporary, primary, backup);
            return file.Revision;
        }

        public DraftSession LoadDraft()
        {
            using var gate = Lock();
            if (!HasDraft) return null;
            var file = ReadDraft(draftPath);
            CheckWritableRevision(file.Revision);
            var levels = file.House == null ? null : OpenLevels(file.House, 0);
            var floor = file.Floor == null
                ? levels?.First(level => level.Current.Id == file.House.ActiveLevel).FloorHistory()
                : OpenFloor(file.Floor);
            return new DraftSession(file.Draft, floor, file.ActiveRoom, file.Revision, file.Dirty, file.Generation,
                levels, file.House?.ActiveLevel, file.NewLevel);
        }

        public long SaveDraft(DraftSession session)
        {
            using var gate = Lock();
            CheckWritableRevision(session.Revision);
            if (HasDraft)
            {
                var current = ReadDraft(draftPath);
                if (current.Draft.Id != session.Draft.Id || current.Generation != session.Generation)
                    throw new IOException("The room draft changed in another window.");
            }
            else if (session.Generation != 0) throw new IOException("The room draft was closed in another window.");
            var file = new DraftFile
            {
                // Older readers must never apply a new floor's rooms to the active floor.
                Version = session.NewLevel != null ? LevelDraftVersion : session.Levels == null ? 1 : DraftVersion,
                NewLevel = session.NewLevel,
                Revision = session.Revision,
                Generation = checked(session.Generation + 1),
                Draft = session.Draft,
                ActiveRoom = session.ActiveRoom,
                Dirty = session.Dirty,
                Floor = session.Floor == null ? null : Snapshot(session.Floor, session.Revision, VersionFor(session.Floor)),
                House = session.Levels == null ? null : SnapshotHouse(session.Levels, session.ActiveLevelId, session.Revision)
            };
            Write(draftTemporary, file);
            ReadDraft(draftTemporary);
            Publish(draftTemporary, draftPath);
            return file.Generation;
        }

        public void ClearDraft(string id, long expectedRevision, long generation)
        {
            using var gate = Lock();
            CheckWritableRevision(expectedRevision);
            if (!HasDraft) throw new IOException("The room draft was closed in another window.");
            var current = ReadDraft(draftPath);
            if (current.Draft.Id != id || current.Generation != generation)
                throw new IOException("The room draft changed in another window.");
            File.Delete(draftPath);
        }

        public void ArchiveDraft()
        {
            using var gate = Lock();
            if (HasDraft) File.Move(draftPath, Path.Combine(Path.GetDirectoryName(draftPath), $"draft.archived-{Guid.NewGuid():N}.json"));
        }

        Opened CheckWritableRevision(long expected)
        {
            var previous = LoadCommitted();
            if (previous?.Recovered == true)
                throw new InvalidDataException("The previous save is open for recovery. The original files are protected.");
            if ((previous?.Revision ?? 0) != expected)
                throw new IOException("This save changed in another window. Reopen the project before saving.");
            return previous;
        }

        Opened LoadCommitted()
        {
            string failure = null;
            if (File.Exists(primary))
            {
                try { return ReadSave(primary, false); }
                catch (InvalidDataException error) { failure = error.Message; }
                catch (IOException error) { failure = error.Message; }
            }
            if (File.Exists(backup)) return ReadSave(backup, true);
            if (failure != null) throw new InvalidDataException(failure);
            return null;
        }

        FileStream Lock()
        {
            if (IsProjectArchived) throw new IOException("This project has been deleted. Undo its deletion before opening it.");
            Directory.CreateDirectory(Path.GetDirectoryName(primary));
            var gate = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (!IsProjectArchived) return gate;
            gate.Dispose();
            throw new IOException("This project has been deleted. Undo its deletion before opening it.");
        }

        static SaveFile<T> Snapshot<T>(ProjectHistory<T> history, long revision, int version) where T : class =>
            new() { Version = version, Revision = revision, Current = history.Current,
                Undo = history.UndoEntries.ToArray(), Redo = history.RedoEntries.ToArray() };

        static void Write<T>(string path, T file)
        {
            byte[] bytes = Utf8.GetBytes(JsonConvert.SerializeObject(file, Settings));
            if (bytes.Length > MaxBytes) throw new InvalidDataException("The room save exceeds its supported size.");
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }

        static void Publish(string pending, string destination, string previous = null)
        {
            if (File.Exists(destination)) File.Replace(pending, destination, previous);
            else File.Move(pending, destination);
        }

        static Opened ReadSave(string path, bool recovered) => Read(path, FurnitureSupportVersion, (json, version) =>
        {
            if (version == HouseVersion || version is FurnitureSizeVersion or FurnitureSupportVersion && json["Levels"] != null)
                return ReadHouse(json, recovered);
            if (version == MeasuredVersion)
            {
                var file = json.ToObject<SaveFile<RoomState>>(JsonSerializer.Create(Settings));
                Validate(file, room => room.Validate());
                var history = new RoomHistory(file.Current, file.Undo, file.Redo);
                return new Opened(FloorHistory.FromMeasured(history), file.Revision, recovered, history);
            }
            var plan = json.ToObject<SaveFile<FloorPlan>>(JsonSerializer.Create(Settings));
            return new Opened(OpenFloor(plan, 1), plan.Revision, recovered);
        });

        static DraftFile ReadDraft(string path) => Read(path, LevelDraftVersion, (json, version) =>
        {
            var file = json.ToObject<DraftFile>(JsonSerializer.Create(Settings));
            if (file.Draft == null || !file.Draft.IsValid() || file.Revision < 0 || file.Generation < 1 ||
                (file.Floor == null && file.House == null && (file.Revision != 0 || file.ActiveRoom != null || file.Dirty)) ||
                (version >= DraftVersion ? file.House == null || file.Floor != null : file.House != null) ||
                (version == LevelDraftVersion) != (file.NewLevel != null) || file.NewLevel?.Validate() != null)
                throw new InvalidDataException("The saved draft contains invalid data.");
            if (file.Floor != null)
            {
                Validate(file.Floor, plan => plan.Validate(), minimumRevision: 0);
                if ((file.Floor.Version is not (FurnitureSizeVersion or FurnitureSupportVersion) &&
                    (file.Floor.Version < PlanVersion || file.Floor.Version > SurfacesVersion)) ||
                    file.Floor.Revision != file.Revision ||
                    !file.Floor.Current.Rooms.Any(room => room.Id == file.ActiveRoom) ||
                    file.Floor.Current.Rooms.Any(room => room.Id == file.Draft.Id))
                    throw new InvalidDataException("The saved draft has a different floor plan.");
            }
            if (file.House != null)
            {
                var levels = OpenLevels(file.House, 0);
                if (file.NewLevel != null && levels.Length >= MeasuredLevel.MaxLevels)
                    throw new InvalidDataException("The saved house has no room for another level.");
                var plan = levels.First(level => level.Current.Id == file.House.ActiveLevel).Current.Plan;
                if (file.House.Revision != file.Revision || !plan.Rooms.Any(room => room.Id == file.ActiveRoom) ||
                    plan.Rooms.Any(room => room.Id == file.Draft.Id))
                    throw new InvalidDataException("The saved draft has a different house or level.");
            }
            return file;
        });

        static FloorHistory OpenFloor(SaveFile<FloorPlan> file, long minimumRevision = 0)
        {
            Validate(file, plan => plan.Validate(), minimumRevision);
            return new FloorHistory(file.Current, file.Undo, file.Redo);
        }

        static T Read<T>(string path, int supported, Func<JObject, int, T> decode)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= 0 || stream.Length > MaxBytes) throw new InvalidDataException("Invalid room save size.");
            using var reader = new StreamReader(stream, Utf8, false);
            try
            {
                var json = JsonConvert.DeserializeObject<JObject>(reader.ReadToEnd(), Settings);
                if (json?["Version"]?.Type != JTokenType.Integer)
                    throw new InvalidDataException("The save format is invalid.");
                long version = json["Version"].Value<long>();
                if (version > supported) throw new NotSupportedException("This file was saved in a newer app version.");
                if (version < 1) throw new InvalidDataException("The save format is invalid.");
                return decode(json, (int)version);
            }
            catch (Exception error) when (error is JsonException or DecoderFallbackException or OverflowException)
            {
                throw new InvalidDataException("The room save could not be read.", error);
            }
        }

        static void Validate<T>(SaveFile<T> file, Func<T, string> validate, long minimumRevision = 1) where T : class
        {
            if (file == null || file.Revision < minimumRevision ||
                file.Current == null || file.Undo == null || file.Redo == null ||
                file.Undo.Length > ProjectHistory<T>.Limit || file.Redo.Length > ProjectHistory<T>.Limit ||
                validate(file.Current) != null ||
                file.Undo.Concat(file.Redo).Any(state => state == null || validate(state) != null))
                throw new InvalidDataException("The room save contains unsupported or invalid data.");
        }
    }
}

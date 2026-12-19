using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Ois.Rooms
{
    public sealed partial class RoomSaveStore
    {
        const int HouseVersion = 6;

        sealed class HouseFile
        {
            [JsonProperty(Required = Required.Always)] public int Version;
            [JsonProperty(Required = Required.Always)] public long Revision;
            [JsonProperty(Required = Required.Always)] public string ActiveLevel;
            [JsonProperty(Required = Required.Always)] public SaveFile<MeasuredLevel>[] Levels;
        }

        public long SaveHouse(IReadOnlyList<LevelHistory> levels, string activeLevelId, long expectedRevision)
        {
            using var gate = Lock();
            var previous = CheckWritableRevision(expectedRevision);
            long nextRevision = checked(expectedRevision + 1);
            if (previous?.IsHouse != true && activeLevelId == MeasuredLevel.GroundId && levels.Count == 1 &&
                levels[0].UndoEntries.Concat(levels[0].RedoEntries).Append(levels[0].Current).All(IsLegacyGround))
            {
                var floor = levels[0].FloorHistory();
                Write(temporary, Snapshot(floor, nextRevision, VersionFor(floor)));
            }
            else Write(temporary, SnapshotHouse(levels, activeLevelId, nextRevision));
            ReadSave(temporary, false);
            Publish(temporary, primary, backup);
            return nextRevision;
        }

        static bool IsLegacyGround(MeasuredLevel level) =>
            level.Id == MeasuredLevel.GroundId && level.Name == "Ground floor" && level.Elevation == 0 &&
            level.Alignment.X == 0 && level.Alignment.Z == 0 && level.SourceTag == null;

        static HouseFile SnapshotHouse(IReadOnlyList<LevelHistory> levels, string activeLevelId, long revision)
        {
            var plans = levels.SelectMany(level => level.UndoEntries.Concat(level.RedoEntries).Append(level.Current))
                .Select(state => state.Plan).ToArray();
            int version = plans.Any(HasFurnitureSupport) ? FurnitureSupportVersion :
                plans.Any(HasFurnitureSize) ? FurnitureSizeVersion : HouseVersion;
            return new HouseFile { Version = version, Revision = revision, ActiveLevel = activeLevelId,
                Levels = levels.Select(level => Snapshot(level, revision, version)).ToArray() };
        }

        static Opened ReadHouse(JObject json, bool recovered)
        {
            var house = json.ToObject<HouseFile>(JsonSerializer.Create(Settings));
            var levels = OpenLevels(house, 1);
            return new Opened(levels.First(level => level.Current.Id == house.ActiveLevel).FloorHistory(),
                house.Revision, recovered, levels: levels, activeLevelId: house.ActiveLevel);
        }

        static LevelHistory[] OpenLevels(HouseFile file, long minimumRevision)
        {
            if (file == null || file.Version is not (HouseVersion or FurnitureSizeVersion or FurnitureSupportVersion) || file.Revision < minimumRevision ||
                file.Levels == null || file.Levels.Length is < 1 or > MeasuredLevel.MaxLevels)
                throw new InvalidDataException("The saved house is invalid.");
            foreach (var level in file.Levels)
            {
                Validate(level, state => state.Validate(), minimumRevision);
                if (level.Revision != file.Revision || level.Version != file.Version ||
                    level.Undo.Concat(level.Redo).Any(state => state.Id != level.Current.Id))
                    throw new InvalidDataException("A saved level history is invalid.");
            }
            if (MeasuredLevel.ValidateHouse(file.Levels.Select(level => level.Current).ToArray()) != null ||
                !file.Levels.Any(level => level.Current.Id == file.ActiveLevel))
                throw new InvalidDataException("The saved house levels are invalid.");
            return file.Levels.Select(level => new LevelHistory(level.Current, level.Undo, level.Redo)).ToArray();
        }
    }
}

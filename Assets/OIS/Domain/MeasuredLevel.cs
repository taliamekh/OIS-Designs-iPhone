using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    // A level being designed has placement but no committed floor plan yet.
    public sealed class LevelPlacement
    {
        [JsonProperty(Required = Required.Always)] public string Name { get; }
        [JsonProperty(Required = Required.Always)] public double Elevation { get; }
        [JsonProperty(Required = Required.Always)] public PlanPoint Alignment { get; }

        [JsonConstructor]
        public LevelPlacement(string name, double elevation, PlanPoint alignment) =>
            (Name, Elevation, Alignment) = (name, elevation, alignment);

        public string Validate() => Validate(Name, Elevation, Alignment);

        internal static string Validate(string name, double elevation, PlanPoint alignment)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 32 || name.Any(char.IsControl))
                return "Enter a level name with 1 to 32 characters.";
            if (!(Math.Abs(elevation) <= MeasuredLevel.MaxElevation) || !alignment.IsValid)
                return "Enter valid elevation and alignment measurements.";
            return null;
        }
    }

    /// <summary>One measured plan in house order. Alignment translates X/Z; elevation translates Y.
    /// Plans, openings and furniture use floor-local coordinates, in metres.</summary>
    public sealed class MeasuredLevel
    {
        public const string GroundId = "ground";
        public const int MaxLevels = 12;
        public const double MaxElevation = 100;

        [JsonProperty(Required = Required.Always)] public string Id { get; }
        [JsonProperty(Required = Required.Always)] public string Name { get; }
        [JsonProperty(Required = Required.Always)] public double Elevation { get; }
        [JsonProperty(Required = Required.Always)] public PlanPoint Alignment { get; }
        [JsonProperty(Required = Required.Always)] public FloorPlan Plan { get; }
        // An opaque source identifier. Storage for PDFs/images belongs to the importer.
        public string SourceTag { get; }

        [JsonConstructor]
        public MeasuredLevel(string id, string name, double elevation, PlanPoint alignment, FloorPlan plan, string sourceTag = null)
        {
            (Id, Name, Elevation, Alignment, Plan, SourceTag) = (id, name, elevation, alignment, plan, sourceTag);
        }

        public PlanPoint ToWorld(PlanPoint local) => local + Alignment;
        public PlanPoint ToLocal(PlanPoint world) => world - Alignment;
        public MeasuredLevel WithPlan(FloorPlan plan) => new(Id, Name, Elevation, Alignment, plan, SourceTag);
        public MeasuredLevel WithPlacement(string name, double elevation, PlanPoint alignment) =>
            new(Id, name, elevation, alignment, Plan, SourceTag);

        public string Validate()
        {
            if (string.IsNullOrWhiteSpace(Id) || Id.Length > 64 ||
                Id.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.')))
                return "Enter a valid level ID.";
            if (LevelPlacement.Validate(Name, Elevation, Alignment) is string error) return error;
            if (SourceTag != null && (string.IsNullOrWhiteSpace(SourceTag) || SourceTag.Length > 240 || SourceTag.Any(char.IsControl)))
                return "The level source identifier is invalid.";
            return Plan == null ? "Each level needs a measured floor plan." : Plan.Validate();
        }

        public static string ValidateHouse(IReadOnlyList<MeasuredLevel> levels)
        {
            if (levels == null || levels.Count is < 1 or > MaxLevels)
                return $"A house needs between 1 and {MaxLevels} levels.";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var level in levels)
            {
                if (level == null) return "The house is missing a measured level.";
                if (level.Validate() is string error) return error;
                if (!ids.Add(level.Id)) return "Level IDs must be unique.";
            }
            return null;
        }

        public static MeasuredLevel Ground(FloorPlan plan) => new(GroundId, "Ground floor", 0, default, plan);
    }

    public sealed class LevelHistory : ProjectHistory<MeasuredLevel>
    {
        public LevelHistory(MeasuredLevel current, IEnumerable<MeasuredLevel> previous = null,
            IEnumerable<MeasuredLevel> next = null) : base(current, previous, next) { }

        public static LevelHistory FromFloor(FloorHistory floor) => new(MeasuredLevel.Ground(floor.Current),
            floor.UndoEntries.Select(MeasuredLevel.Ground), floor.RedoEntries.Select(MeasuredLevel.Ground));

        internal FloorHistory FloorHistory() => new(Current.Plan, UndoEntries.Select(level => level.Plan),
            RedoEntries.Select(level => level.Plan));

        public bool Apply(FloorPlan plan, out string error) => Apply(Current.WithPlan(plan), out error);

        protected override string Validate(MeasuredLevel state) =>
            state.Id != Current.Id ? "A level ID cannot change." : state.Validate();

        protected override bool Same(MeasuredLevel a, MeasuredLevel b) =>
            a.Id == b.Id && a.Name == b.Name && a.Elevation == b.Elevation &&
            a.Alignment.X == b.Alignment.X && a.Alignment.Z == b.Alignment.Z && a.Plan == b.Plan &&
            a.SourceTag == b.SourceTag;
    }
}

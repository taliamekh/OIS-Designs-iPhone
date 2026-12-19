using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public sealed class FurnitureAsset
    {
        public string Revision { get; }
        public string Name { get; }
        public string Category { get; }
        public double Width { get; }
        public double Depth { get; }
        public double Height { get; }
        public double MinX { get; }
        public double MaxX { get; }
        public double MinZ { get; }
        public double MaxZ { get; }
        public CatalogueEntry Entry { get; }
        public string CatalogueId => Entry?.Id ?? Revision;
        static readonly string[] LegacySlots = { "finish" };
        public string[] Slots => Entry?.Slots ?? LegacySlots;

        FurnitureAsset(string revision, string name, string category, double width, double depth, double height)
        {
            (Revision, Name, Category, Width, Depth, Height) = (revision, name, category, width, depth, height);
            (MinX, MaxX, MinZ, MaxZ) = (-width / 2, width / 2, -depth / 2, depth / 2);
        }

        FurnitureAsset(CatalogueEntry entry)
        {
            Entry = entry;
            (Revision, Name, Category, Width, Depth, Height) =
                (entry.Revision, entry.Name, entry.Category, entry.Width, entry.Depth, entry.Height);
            (MinX, MaxX, MinZ, MaxZ) = (entry.MinX, entry.MaxX, entry.MinZ, entry.MaxZ);
        }

        public static FurnitureAsset Partition { get; } = new("ois.partition@1", "Partition", "Build", 1.5, .10, 1.8);
        public static FurnitureAsset Bench { get; } = new(RoomState.BenchRevision, "Oak bench", "Seating",
            RoomState.BenchWidth, RoomState.BenchDepth, RoomState.BenchHeight);
        public static FurnitureAsset Table { get; } = new("ois.side-table@1", "Side table", "Tables", .55, .46, .52);
        public static FurnitureAsset Stool { get; } = new("ois.stool@1", "Oak stool", "Seating", .40, .38, .44);
        public static IReadOnlyList<FurnitureAsset> All { get; } = Array.AsReadOnly(new[] { Bench, Table, Stool });
        public static IReadOnlyList<FurnitureAsset> Browse { get; private set; } = All;
        static IReadOnlyDictionary<string, FurnitureAsset> catalogue = All.ToDictionary(asset => asset.Revision);
        public static FurnitureAsset Find(string revision) =>
            revision == Partition.Revision ? Partition :
            revision != null && catalogue.TryGetValue(revision, out var asset) ? asset : null;

        public static void InstallCatalogue(IEnumerable<CatalogueEntry> entries, IEnumerable<CatalogueEntry> archived = null)
        {
            var combined = All.Concat(entries.OrderByDescending(entry => entry.CountEligible)
                .ThenBy(entry => entry.Name, StringComparer.Ordinal).Select(entry => new FurnitureAsset(entry))).ToArray();
            catalogue = combined.Concat((archived ?? Array.Empty<CatalogueEntry>()).Select(entry => new FurnitureAsset(entry)))
                .GroupBy(asset => asset.Revision, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            Browse = Array.AsReadOnly(combined);
        }
    }

    // Instance dimensions are in metres. The catalogue's authored dimensions and revision stay unchanged.
    public sealed class FurnitureSize
    {
        public const double MinimumDimension = .01, MaximumDimension = 100;
        [JsonProperty(Required = Required.Always)] public double Width { get; }
        [JsonProperty(Required = Required.Always)] public double Depth { get; }
        [JsonProperty(Required = Required.Always)] public double Height { get; }

        [JsonConstructor]
        public FurnitureSize(double width, double depth, double height) =>
            (Width, Depth, Height) = (width, depth, height);

        public bool IsValid() => Valid(Width) && Valid(Depth) && Valid(Height);
        internal bool SameAs(FurnitureSize other) => other != null &&
            Width == other.Width && Depth == other.Depth && Height == other.Height;
        static bool Valid(double dimension) => double.IsFinite(dimension) &&
            dimension >= MinimumDimension && dimension <= MaximumDimension;
    }

    // Centre is the authored floor pivot, relative to the room centre in metres.
    // Positive yaw follows the Unity Y axis.
    public sealed class FurnitureItem
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; }
        [JsonProperty(Required = Required.Always)] public string Revision { get; }
        [JsonProperty(Required = Required.Always)] public PlanPoint Center { get; }
        [JsonProperty(Required = Required.Always)] public double Yaw { get; }
        [JsonProperty(Required = Required.Always)] public bool Locked { get; }
        [JsonProperty] public IReadOnlyDictionary<string, string> SlotColours { get; }
        [JsonProperty] public FurnitureMount Mount { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FurnitureSize Size { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FurnitureSupport Support { get; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public double BottomHeight { get; }
        [JsonIgnore] public double Elevation => Mount?.Elevation ?? Support?.Elevation ?? BottomHeight;
        [JsonIgnore] public double Width => Size?.Width ?? Asset.Width;
        [JsonIgnore] public double Depth => Size?.Depth ?? Asset.Depth;
        [JsonIgnore] public double Height => Size?.Height ?? Asset.Height;
        [JsonIgnore] public double ScaleX => Width / Asset.Width;
        [JsonIgnore] public double ScaleY => Height / Asset.Height;
        [JsonIgnore] public double ScaleZ => Depth / Asset.Depth;
        [JsonIgnore] public double MountHeightReference => (Asset.Entry?.MountHeightReference ?? 0) * ScaleY;
        [JsonIgnore] public double MinX => Asset.MinX * ScaleX;
        [JsonIgnore] public double MaxX => Asset.MaxX * ScaleX;
        [JsonIgnore] public double MinZ => Asset.MinZ * ScaleZ;
        [JsonIgnore] public double MaxZ => Asset.MaxZ * ScaleZ;
        [JsonIgnore] public double Top => Elevation + Height;
        [JsonIgnore] public FurnitureAsset Asset => FurnitureAsset.Find(Revision);

        static readonly IReadOnlyDictionary<string, string> NoColours =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());

        [JsonConstructor]
        public FurnitureItem(string id, string revision, PlanPoint center, double yaw, bool locked = false,
            IReadOnlyDictionary<string, string> slotColours = null, FurnitureMount mount = null, FurnitureSize size = null,
            FurnitureSupport support = null, double bottomHeight = 0)
        {
            (Id, Revision, Center, Yaw, Locked, Mount) = (id, revision, center, yaw, locked, mount);
            (Support, BottomHeight) = (support, bottomHeight);
            var asset = FurnitureAsset.Find(revision);
            Size = asset != null && size != null && size.Width == asset.Width &&
                size.Depth == asset.Depth && size.Height == asset.Height ? null : size;
            SlotColours = slotColours == null || slotColours.Count == 0 ? NoColours :
                new ReadOnlyDictionary<string, string>(new SortedDictionary<string, string>(
                    slotColours.ToDictionary(pair => pair.Key, pair => pair.Value), StringComparer.Ordinal));
        }

        public bool ShouldSerializeMount() => Mount != null;
        public bool ShouldSerializeSlotColours() => SlotColours.Count != 0;
        public static string LegacyId(string roomId) => "legacy:bench:" + roomId;

        public FurnitureItem Pose(PlanPoint center, double yaw) =>
            new(Id, Revision, center, ((yaw % 360) + 360) % 360, Locked, SlotColours, Mount, Size, Support, BottomHeight);

        public FurnitureItem ToggleLock() => new(Id, Revision, Center, Yaw, !Locked, SlotColours, Mount, Size, Support, BottomHeight);

        // Keep the authored pivot fixed. Wall attachments must be reposed with FurnitureMount.OnFace.
        public FurnitureItem WithSize(FurnitureSize size) =>
            new(Id, Revision, Center, Yaw, Locked, SlotColours, Mount, size, Support, BottomHeight);

        public FurnitureItem AtHeight(double elevation, FurnitureSupport support = null) =>
            new(Id, Revision, Center, Yaw, Locked, SlotColours, Mount, Size, support, support == null ? elevation : 0);

        public FurnitureItem WithColour(string slot, string colour)
        {
            var next = SlotColours.ToDictionary(pair => pair.Key, pair => pair.Value);
            if (colour == null) next.Remove(slot);
            else next[slot] = colour;
            return new(Id, Revision, Center, Yaw, Locked, next, Mount, Size, Support, BottomHeight);
        }

        public bool SameAs(FurnitureItem other) => other != null && Id == other.Id && Revision == other.Revision &&
            (Center - other.Center).Length <= PlanGeometry.Epsilon &&
            (Math.Abs(Yaw - other.Yaw) <= 1e-6 || Math.Abs(Yaw - other.Yaw) >= 360 - 1e-6) && Locked == other.Locked &&
            SlotColours.SequenceEqual(other.SlotColours) &&
            (Mount == null ? other.Mount == null : Mount.SameAs(other.Mount)) &&
            (Size == null ? other.Size == null : Size.SameAs(other.Size)) && BottomHeight == other.BottomHeight &&
            (Support == null ? other.Support == null : Support.SameAs(other.Support));

        public PlanPoint[] Footprint(PlanPoint origin)
        {
            var pivot = origin + Center;
            double angle = Yaw * Math.PI / 180;
            var right = new PlanPoint(Math.Cos(angle), -Math.Sin(angle));
            var forward = new PlanPoint(Math.Sin(angle), Math.Cos(angle));
            return new[] { Corner(MinX, MinZ), Corner(MaxX, MinZ),
                Corner(MaxX, MaxZ), Corner(MinX, MaxZ) };

            PlanPoint Corner(double x, double z) => pivot + right * x + forward * z;
        }

        internal string Validate()
        {
            if (string.IsNullOrWhiteSpace(Id) || Id.Length > 64 || !Center.IsValid || !(Yaw >= 0 && Yaw < 360))
                return "The saved furniture pose is invalid.";
            var asset = Asset;
            if (asset == null) return "The saved furniture revision is unavailable.";
            if (Size != null && !Size.IsValid())
                return "Furniture dimensions must be between 0.01 and 100 m.";
            if (!double.IsFinite(BottomHeight) || BottomHeight < 0 ||
                Support != null && (!Support.IsValid() || Mount != null || BottomHeight != 0) ||
                Mount != null && BottomHeight != 0)
                return "The saved furniture support or height is invalid.";
            if ((asset.Entry?.WallMounted == true) != (Mount != null))
                return "This model requires its specified support.";
            if (SlotColours.Any(pair => !asset.Slots.Contains(pair.Key) ||
                pair.Value == null || pair.Value.Length != 6 || !pair.Value.All(Uri.IsHexDigit)))
                return "The saved furniture colour is invalid.";
            return null;
        }
    }
}

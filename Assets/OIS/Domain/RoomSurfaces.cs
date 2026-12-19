using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public enum WallMaterial { SmoothPaint, Plaster, Limewash, Brick, Slats, Wallpaper, Tile,
        BoardAndBatten, Shiplap, Beadboard, WainscotPanels, FlutedWood, Concrete, Stucco, Sandstone,
        Limestone, Travertine, Slate, StackedStone, Terrazzo, Zellige, Mosaic, Grasscloth, AcousticFelt }
    public enum FinishSheen { Matte, Eggshell, Satin, SemiGloss, Gloss }
    public enum TrimProfile { None, Flat, Bevelled, Ogee, Stepped }

    public sealed class WallCoating
    {
        public static WallCoating Default { get; } = new(WallMaterial.SmoothPaint, "D9D3C7", FinishSheen.Eggshell);
        [JsonProperty(Required = Required.Always)] public WallMaterial Material { get; }
        [JsonProperty(Required = Required.Always)] public string Colour { get; }
        [JsonProperty(Required = Required.Always)] public FinishSheen Sheen { get; }

        [JsonConstructor]
        public WallCoating(WallMaterial material, string colour, FinishSheen sheen) =>
            (Material, Colour, Sheen) = (material, colour?.ToUpperInvariant(), sheen);

        public static bool IsHex(string value, int length) => value != null && value.Length == length && value.All(Uri.IsHexDigit);
        public bool SameAs(WallCoating other) => other != null && Material == other.Material &&
            Colour == other.Colour && Sheen == other.Sheen;
        internal bool IsValid => Enum.IsDefined(typeof(WallMaterial), Material) && Enum.IsDefined(typeof(FinishSheen), Sheen) &&
            IsHex(Colour, 6);
    }

    public sealed class TrimPhoto
    {
        [JsonProperty(Required = Required.Always)] public string Sha256 { get; }
        [JsonProperty(Required = Required.Always)] public double ReferenceMetres { get; }
        [JsonProperty(Required = Required.Always)] public int ReferencePixels { get; }

        [JsonConstructor]
        public TrimPhoto(string sha256, double referenceMetres, int referencePixels) =>
            (Sha256, ReferenceMetres, ReferencePixels) = (sha256?.ToLowerInvariant(), referenceMetres, referencePixels);
        public bool SameAs(TrimPhoto other) => other != null && Sha256 == other.Sha256 &&
            ReferenceMetres == other.ReferenceMetres && ReferencePixels == other.ReferencePixels;
        internal bool IsValid => WallCoating.IsHex(Sha256, 64) && ReferenceMetres > 0 && ReferenceMetres <= 5 &&
            ReferencePixels is >= 1 and <= 8192;
    }

    public sealed class TrimSpec
    {
        public static TrimSpec Default { get; } = new(TrimProfile.None, .10, .015, "F2EFE9", FinishSheen.Satin);
        [JsonProperty(Required = Required.Always)] public TrimProfile Profile { get; }
        [JsonProperty(Required = Required.Always)] public double Height { get; }
        [JsonProperty(Required = Required.Always)] public double Projection { get; }
        [JsonProperty(Required = Required.Always)] public string Colour { get; }
        [JsonProperty(Required = Required.Always)] public FinishSheen Sheen { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public TrimPhoto Photo { get; }

        [JsonConstructor]
        public TrimSpec(TrimProfile profile, double height, double projection, string colour, FinishSheen sheen, TrimPhoto photo = null) =>
            (Profile, Height, Projection, Colour, Sheen, Photo) = (profile, height, projection, colour?.ToUpperInvariant(), sheen, photo);

        public bool SameSection(TrimSpec other) => other != null && Profile == other.Profile &&
            Height == other.Height && Projection == other.Projection;
        public bool SameAs(TrimSpec other) => SameSection(other) && Colour == other.Colour && Sheen == other.Sheen &&
            (ReferenceEquals(Photo, other.Photo) || Photo?.SameAs(other.Photo) == true);

        internal bool IsValid => Enum.IsDefined(typeof(TrimProfile), Profile) && Height is >= .02 and <= .35 &&
            Projection is >= .003 and <= .08 && WallCoating.IsHex(Colour, 6) &&
            Enum.IsDefined(typeof(FinishSheen), Sheen) && (Photo == null || Photo.IsValid);

        public IReadOnlyList<PlanPoint> Section() => Profile switch
        {
            TrimProfile.Flat => new PlanPoint[] { new(0, 0), new(1, 0), new(1, 1), new(0, 1) },
            TrimProfile.Bevelled => new PlanPoint[] { new(0, 0), new(1, 0), new(1, .82), new(.38, 1), new(0, 1) },
            TrimProfile.Ogee => new PlanPoint[] { new(0, 0), new(1, 0), new(1, .69), new(.98, .78),
                new(.84, .83), new(.58, .86), new(.42, .91), new(.39, .96), new(.48, 1), new(0, 1) },
            TrimProfile.Stepped => new PlanPoint[] { new(0, 0), new(1, 0), new(1, .63), new(.78, .63),
                new(.78, .84), new(.52, .84), new(.52, 1), new(0, 1) },
            _ => Array.Empty<PlanPoint>()
        };
    }

    public sealed class WallDecoration
    {
        [JsonProperty(Required = Required.Always)] public int Edge { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public WallCoating Wall { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public TrimSpec Trim { get; }

        [JsonConstructor]
        public WallDecoration(int edge, WallCoating wall = null, TrimSpec trim = null) => (Edge, Wall, Trim) = (edge, wall, trim);
    }

    public sealed class RoomSurfaces
    {
        public static RoomSurfaces Default { get; } = new();
        [JsonProperty(Required = Required.Always)] public double Repeat { get; }
        [JsonProperty(Required = Required.Always)] public double Angle { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public TrimSpec TrimDefault { get; }
        [JsonProperty] public IReadOnlyList<WallDecoration> Faces { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public WallCoating Ceiling { get; }

        [JsonConstructor]
        public RoomSurfaces(double repeat = 2, double angle = 0, TrimSpec trimDefault = null, IReadOnlyList<WallDecoration> faces = null,
            WallCoating ceiling = null)
        {
            (Repeat, Angle, TrimDefault) = (repeat, angle, trimDefault);
            Ceiling = ceiling;
            Faces = Array.AsReadOnly(faces?.OrderBy(f => f?.Edge ?? -1).ToArray() ?? Array.Empty<WallDecoration>());
        }

        public WallCoating Wall(int edge) => Faces.FirstOrDefault(face => face.Edge == edge)?.Wall;
        public TrimSpec Trim(int edge) => Faces.FirstOrDefault(face => face.Edge == edge)?.Trim ?? TrimDefault ?? TrimSpec.Default;
        public RoomSurfaces WithFloor(double repeat, double angle) => new(repeat, angle, TrimDefault, Faces, Ceiling);
        public RoomSurfaces WithCeiling(WallCoating coating) => new(Repeat, Angle, TrimDefault, Faces, coating);
        public RoomSurfaces WithWall(int edge, WallCoating coating) => WithFace(edge, coating, Faces.FirstOrDefault(f => f.Edge == edge)?.Trim);
        public RoomSurfaces WithTrim(int? edge, TrimSpec trim) => edge.HasValue ? WithFace(edge.Value, Wall(edge.Value), trim)
            : new RoomSurfaces(Repeat, Angle, trim, Faces, Ceiling);

        // Compare stored values, including inheritance and photo calibration. Reapplying
        // an unchanged form must preserve both history branches and the exact doubles.
        public bool SameAs(RoomSurfaces other)
        {
            other ??= Default;
            if (Repeat != other.Repeat || Angle != other.Angle ||
                !(ReferenceEquals(Ceiling, other.Ceiling) || Ceiling?.SameAs(other.Ceiling) == true) ||
                !(ReferenceEquals(TrimDefault, other.TrimDefault) || TrimDefault?.SameAs(other.TrimDefault) == true) ||
                Faces.Count != other.Faces.Count) return false;
            for (int i = 0; i < Faces.Count; i++)
            {
                var a = Faces[i];
                var b = other.Faces[i];
                if (a == null || b == null || a.Edge != b.Edge ||
                    !(ReferenceEquals(a.Wall, b.Wall) || a.Wall?.SameAs(b.Wall) == true) ||
                    !(ReferenceEquals(a.Trim, b.Trim) || a.Trim?.SameAs(b.Trim) == true)) return false;
            }
            return true;
        }

        RoomSurfaces WithFace(int edge, WallCoating wall, TrimSpec trim) =>
            new(Repeat, Angle, TrimDefault, Faces.Where(face => face.Edge != edge)
                .Append(new WallDecoration(edge, wall, trim)).ToArray(), Ceiling);

        internal bool IsValid(int edges) => Repeat is >= .25 and <= 8 && Angle is >= 0 and < 360 &&
            (Ceiling == null || Ceiling.IsValid) &&
            (TrimDefault == null || TrimDefault.IsValid) && Faces.Count <= edges &&
            Faces.All(face => face != null && face.Edge >= 0 && face.Edge < edges &&
                (face.Wall == null || face.Wall.IsValid) && (face.Trim == null || face.Trim.IsValid)) &&
            Faces.Select(face => face.Edge).Distinct().Count() == Faces.Count;
    }

    public readonly struct TrimRun
    {
        public readonly PlanPoint A, Axis;
        public readonly double Start, End, Length;
        public TrimRun(PlanPoint a, PlanPoint axis, double start, double end, double length) =>
            (A, Axis, Start, End, Length) = (a, axis, start, end, length);

        public PlanPoint[] Strip(double projection)
        {
            var a = A + Axis * Start;
            var b = A + Axis * End;
            var outward = Axis.Left * projection;
            return new[] { a, b, b + outward, a + outward };
        }

        internal static string ValidateProjection(PlanRoom room, IReadOnlyList<PlanWall> walls)
        {
            var inside = room.Inside();
            var specs = Enumerable.Range(0, inside.Length).Select(edge => room.Surfaces.Trim(edge)).ToArray();
            var runs = Enumerable.Range(0, inside.Length).Select(edge => Along(room, edge, specs[edge], walls).ToArray()).ToArray();
            var offsets = new Dictionary<double, PlanPoint[]>();
            var footprints = new List<PlanPoint[]>();
            for (int edge = 0; edge < inside.Length; edge++)
            {
                int previous = (edge + inside.Length - 1) % inside.Length, next = (edge + 1) % inside.Length;
                double projection = specs[edge].Projection;
                foreach (var run in runs[edge])
                {
                    // Use the same corner bisectors as the swept profile. Rectangular
                    // strips overlap at ordinary corners even when their mitres fit.
                    bool joinA = run.Start <= PlanGeometry.Epsilon && runs[previous].Any(other => other.End >= other.Length - PlanGeometry.Epsilon);
                    bool joinB = run.End >= run.Length - PlanGeometry.Epsilon && runs[next].Any(other => other.Start <= PlanGeometry.Epsilon);
                    if ((joinA || joinB) && !offsets.ContainsKey(projection)) offsets.Add(projection, PlanGeometry.Offset(inside, projection));
                    var a = run.A + run.Axis * run.Start;
                    var b = run.A + run.Axis * run.End;
                    var innerA = joinA ? offsets[projection][edge] : a + run.Axis.Left * projection;
                    var innerB = joinB ? offsets[projection][next] : b + run.Axis.Left * projection;
                    var footprint = new[] { a, b, innerB, innerA };
                    if (!PlanGeometry.ValidLoop(footprint, PlanGeometry.Epsilon, 1e-12) ||
                        PlanGeometry.Area(footprint) <= 0 || !PlanGeometry.ContainsLoop(inside, footprint))
                        return "Reduce trim projection so it stays inside the room at narrow corners.";
                    // Rooms have at most 32 edges and plans at most 128 openings. Only
                    // run footprints whose bounds intersect enter the polygon overlap test.
                    if (footprints.Any(other => FloorPlan.Intersects(footprint, other)))
                        return "Reduce trim projection where opposing wall trims overlap.";
                    footprints.Add(footprint);
                }
            }
            return null;
        }

        public static IEnumerable<TrimRun> Along(PlanRoom room, int edge, TrimSpec trim, IEnumerable<PlanWall> walls)
        {
            if (trim.Profile == TrimProfile.None) yield break;
            var inside = room.Inside();
            var a = inside[edge];
            var length = (inside[(edge + 1) % inside.Length] - a).Length;
            var axis = (inside[(edge + 1) % inside.Length] - a) * (1 / length);
            var gaps = walls.Where(wall => wall.Faces.Any(face => face.Room.Id == room.Id && face.Edge == edge))
                .SelectMany(wall => wall.Cuts.Select(cut => (cut,
                    face: wall.Faces.First(face => face.Room.Id == room.Id && face.Edge == edge))))
                .Where(entry => entry.cut.Bottom < trim.Height)
                .Select(entry =>
                {
                    var cut = entry.cut;
                    double from = cut.Start - WallOpening.FrameExtent, to = cut.End + WallOpening.FrameExtent;
                    // Surface sliders travel in front of one face. Keep projecting trim
                    // out of that leaf's complete travel, while retaining the opposite face.
                    if (cut.Slides && !cut.Pocket && cut.Side == (entry.face.Forward ? 1 : -1) &&
                        trim.Projection > cut.PanelWallClearance - PlanGeometry.Epsilon)
                    {
                        from = Math.Min(from, cut.TravelStart - .005);
                        to = Math.Max(to, cut.TravelEnd + .005);
                    }
                    double start = PlanGeometry.Along(cut.Point(from), a, axis);
                    double end = PlanGeometry.Along(cut.Point(to), a, axis);
                    return (start: Math.Max(0, Math.Min(start, end)), end: Math.Min(length, Math.Max(start, end)));
                }).Concat(walls.Where(wall => wall.Removed && wall.Faces.Any(face => face.Room.Id == room.Id && face.Edge == edge))
                    .Select(wall => (start: Math.Clamp(Math.Min(PlanGeometry.Along(wall.A, a, axis), PlanGeometry.Along(wall.B, a, axis)), 0, length),
                        end: Math.Clamp(Math.Max(PlanGeometry.Along(wall.A, a, axis), PlanGeometry.Along(wall.B, a, axis)), 0, length))))
                .OrderBy(gap => gap.start);
            double cursor = 0;
            foreach (var gap in gaps)
            {
                if (gap.start > cursor + PlanGeometry.Epsilon) yield return new TrimRun(a, axis, cursor, gap.start, length);
                cursor = Math.Max(cursor, gap.end);
            }
            if (length - cursor > PlanGeometry.Epsilon) yield return new TrimRun(a, axis, cursor, length, length);
        }
    }
}

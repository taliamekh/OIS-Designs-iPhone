
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public enum OpeningKind { SingleSwing, DoubleSwing, SurfaceSliding, PocketSliding, Doorway, Window }
    public enum OpeningCasingStyle { None, Flat, Bevel }

    public sealed class PlanOpening
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; }
        [JsonProperty(Required = Required.Always)] public string RoomId { get; }
        [JsonProperty(Required = Required.Always)] public int Edge { get; }
        [JsonProperty] public string OtherRoomId { get; }
        [JsonProperty] public int OtherEdge { get; }
        [JsonProperty(Required = Required.Always)] public OpeningKind Kind { get; }
        [JsonProperty(Required = Required.Always)] public double Offset { get; }
        [JsonProperty(Required = Required.Always)] public double Width { get; }
        [JsonProperty(Required = Required.Always)] public double Height { get; }
        [JsonProperty(Required = Required.Always)] public double Sill { get; }
        [JsonProperty(Required = Required.Always)] public bool AtStart { get; }
        [JsonProperty(Required = Required.Always)] public bool IntoAnchorRoom { get; }
        [DefaultValue(OpeningCasingStyle.Flat)]
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Populate)] public OpeningCasingStyle Casing { get; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string VisualStyleId { get; }

        [JsonConstructor]
        public PlanOpening(string id, string roomId, int edge, string otherRoomId, int otherEdge, OpeningKind kind,
            double offset, double width, double height, double sill, bool atStart, bool intoAnchorRoom,
            OpeningCasingStyle casing = OpeningCasingStyle.Flat, string visualStyleId = null)
        {
            Id = id;
            RoomId = roomId;
            Edge = edge;
            OtherRoomId = otherRoomId;
            OtherEdge = otherEdge;
            Kind = kind;
            Offset = offset;
            Width = width;
            Height = height;
            Sill = sill;
            AtStart = atStart;
            IntoAnchorRoom = intoAnchorRoom;
            Casing = casing;
            VisualStyleId = string.IsNullOrEmpty(visualStyleId) ? null : visualStyleId;
        }

        public static PlanOpening OnWall(string id, PlanWall wall, WallFace face, OpeningKind kind, double offset,
            double width, double height, double sill = 0, bool atStart = true, bool intoAnchorRoom = true,
            OpeningCasingStyle casing = OpeningCasingStyle.Flat, string visualStyleId = null)
        {
            var other = wall.Faces.FirstOrDefault(item => item.Room.Id != face.Room.Id);
            return new PlanOpening(id, face.Room.Id, face.Edge, other.Room?.Id, other.Edge,
                kind, offset, width, height, sill, atStart, intoAnchorRoom, casing, visualStyleId);
        }

        public PlanOpening WithOffset(double offset) =>
            new(Id, RoomId, Edge, OtherRoomId, OtherEdge, Kind, offset, Width, Height, Sill, AtStart, IntoAnchorRoom, Casing, VisualStyleId);

        public PlanOpening WithCasing(OpeningCasingStyle casing) =>
            new(Id, RoomId, Edge, OtherRoomId, OtherEdge, Kind, Offset, Width, Height, Sill, AtStart, IntoAnchorRoom, casing, VisualStyleId);

        public PlanOpening WithSize(double width, double height, double sill = 0) =>
            new(Id, RoomId, Edge, OtherRoomId, OtherEdge, Kind, Offset, width, height, sill, AtStart, IntoAnchorRoom, Casing, VisualStyleId);

        public PlanOpening WithHanding(bool atStart, bool intoAnchorRoom) =>
            new(Id, RoomId, Edge, OtherRoomId, OtherEdge, Kind, Offset, Width, Height, Sill, atStart, intoAnchorRoom, Casing, VisualStyleId);

        public PlanOpening WithVisualStyle(string visualStyleId) =>
            new(Id, RoomId, Edge, OtherRoomId, OtherEdge, Kind, Offset, Width, Height, Sill, AtStart, IntoAnchorRoom, Casing, visualStyleId);

        public static bool SupportsVisualStyle(OpeningKind kind, string visualStyleId)
        {
            if (!Enum.IsDefined(typeof(OpeningKind), kind)) return false;
            if (string.IsNullOrEmpty(visualStyleId)) return true;
            return kind == OpeningKind.Window
                ? visualStyleId is "window.fixed" or "window.casement" or "window.sliding" or "window.grid"
                : kind != OpeningKind.Doorway && (visualStyleId is "door.plain" or "door.panel" or "door.glazed");
        }

        internal bool SameAs(PlanOpening other) => other != null && Id == other.Id && RoomId == other.RoomId &&
            Edge == other.Edge && OtherRoomId == other.OtherRoomId && OtherEdge == other.OtherEdge &&
            Kind == other.Kind && Offset == other.Offset && Width == other.Width && Height == other.Height &&
            Sill == other.Sill && AtStart == other.AtStart && IntoAnchorRoom == other.IntoAnchorRoom && Casing == other.Casing &&
            VisualStyleId == other.VisualStyleId;

        public string CheckData()
        {
            if (string.IsNullOrWhiteSpace(Id) || Id.Length > 48 || string.IsNullOrWhiteSpace(RoomId) ||
                RoomId == OtherRoomId || !Enum.IsDefined(typeof(OpeningKind), Kind) || !Enum.IsDefined(typeof(OpeningCasingStyle), Casing))
                return "The opening data is invalid.";
            if (!SupportsVisualStyle(Kind, VisualStyleId)) return "Choose a visual style that matches this door or window.";
            if (!(Width >= .30 && Width <= RoomState.MaximumSpan && Height >= .30 && Height <= RoomState.MaximumHeight &&
                Offset >= 0 && Offset <= RoomState.MaximumSpan * 2 && Sill >= 0 && Sill <= RoomState.MaximumHeight) ||
                (Kind != OpeningKind.Window && Sill != 0))
                return "Enter a width and height of at least 30 cm and a valid corner offset and sill.";
            return null;
        }
    }

    // A projection into the coordinates of a physical wall segment. The saved offset
    // stays relative to the room's directed inside edge, even when a join splits the edge.
    public sealed class WallOpening
    {
        public const double EndClearance = .10;
        public const double FrameExtent = .0475;
        public const double FrameTop = .05;
        public const double LeafThickness = .035;
        public const double PocketHalf = .025;
        const double HingeOffset = PlanGeometry.HalfWall + LeafThickness / 2;
        const double SurfaceOffset = PlanGeometry.HalfWall + .030;

        public PlanOpening Opening { get; }
        public PlanWall Wall { get; }
        public WallFace Anchor { get; }
        public bool Legacy { get; }
        public double Start { get; }
        public double End => Start + Opening.Width;
        public double Bottom => Opening.Sill;
        public double Top => Bottom + Opening.Height;
        public int Side => Anchor.Forward == Opening.IntoAnchorRoom ? 1 : -1;
        public bool TowardA => Anchor.Forward == Opening.AtStart;
        public bool Slides => Opening.Kind is OpeningKind.SurfaceSliding or OpeningKind.PocketSliding;
        public bool Pocket => Opening.Kind == OpeningKind.PocketSliding;
        public bool Swing => Opening.Kind is OpeningKind.SingleSwing or OpeningKind.DoubleSwing;
        public double TravelStart => TowardA ? Start - Opening.Width : End;
        public double TravelEnd => TravelStart + Opening.Width;
        public double PanelNormal => Pocket ? 0 : Side * SurfaceOffset;
        public double PanelWallClearance => Math.Abs(PanelNormal) - PlanGeometry.HalfWall - LeafThickness / 2;
        public bool WalkPortal => Opening.Kind != OpeningKind.Window && Opening.Height >= 1.95;

        public WallOpening(PlanOpening opening, PlanWall wall, WallFace anchor, bool legacy = false)
        {
            Opening = opening;
            Wall = wall;
            Anchor = anchor;
            Legacy = legacy;
            var (low, high) = Span(wall, anchor);
            Start = anchor.Forward ? low + opening.Offset : high - opening.Offset - opening.Width;
        }

        public static (double low, double high) Span(PlanWall wall, WallFace face)
        {
            var inside = face.Room.Inside();
            var a = PlanGeometry.Along(inside[face.Edge], wall.A, wall.Axis);
            var b = PlanGeometry.Along(inside[(face.Edge + 1) % inside.Length], wall.A, wall.Axis);
            return (Math.Min(a, b), Math.Max(a, b));
        }

        public (double before, double after) Offsets(WallFace face)
        {
            var (low, high) = Span(Wall, face);
            double before = Start - low, after = high - End;
            if (!face.Forward) (before, after) = (after, before);
            return (face.Room.Id == Anchor.Room.Id ? Opening.Offset : before, after);
        }

        public PlanPoint Point(double along, double normal = 0) =>
            Wall.A + Wall.Axis * along + Wall.Axis.Left * normal;

        public PlanPoint[] Band(double start, double end, double low, double high) =>
            new[] { Point(start, low), Point(end, low), Point(end, high), Point(start, high) };

        IEnumerable<(double hinge, int direction, double width)> Hinges()
        {
            double width = Opening.Width;
            if (Opening.Kind == OpeningKind.DoubleSwing)
            {
                yield return (Start, 1, width / 2);
                yield return (End, -1, width / 2);
            }
            else if (Swing) yield return TowardA ? (Start, 1, width) : (End, -1, width);
        }

        public IEnumerable<PlanPoint[]> Panels()
        {
            double half = LeafThickness / 2;
            foreach (var (hinge, _, width) in Hinges())
                yield return Band(hinge - half, hinge + half, Math.Min(Side * HingeOffset, Side * (HingeOffset + width)),
                    Math.Max(Side * HingeOffset, Side * (HingeOffset + width)));
            if (Slides) yield return Band(TravelStart, TravelEnd, PanelNormal - half, PanelNormal + half);
        }

        public IEnumerable<PlanPoint[]> Motion()
        {
            if (Slides)
                yield return Band(Math.Min(TravelStart, Start), Math.Max(TravelEnd, End),
                    PanelNormal - LeafThickness / 2, PanelNormal + LeafThickness / 2);

            // Cover the leaf thickness and the full quarter turn with an outside polygon.
            const int steps = 20;
            double half = LeafThickness / 2;
            foreach (var (hinge, direction, width) in Hinges())
            {
                double delta = Math.Atan2(half, width);
                double step = (Math.PI / 2 + delta) / steps;
                double radius = Math.Sqrt(width * width + half * half) / Math.Cos(step / 2);
                var points = new PlanPoint[steps + 4];
                points[0] = Point(hinge - direction * half, Side * PlanGeometry.HalfWall);
                points[1] = Point(hinge + direction * radius, Side * PlanGeometry.HalfWall);
                for (int i = 0; i <= steps; i++)
                {
                    double angle = i * step;
                    points[i + 2] = Point(hinge + direction * radius * Math.Cos(angle),
                        Side * (HingeOffset + radius * Math.Sin(angle)));
                }
                // At full opening the leaf projects to its hinge offset plus its width.
                points[^1] = Point(hinge - direction * half, Side * (HingeOffset + radius));
                yield return points;
            }
        }

        public string CheckFit()
        {
            if (Start < EndClearance - PlanGeometry.Epsilon ||
                End > Wall.Length - EndClearance + PlanGeometry.Epsilon)
                return "Leave at least 10 cm between the opening and a wall corner or join.";
            if (Top + FrameTop > Wall.Faces.Min(face => face.Room.Interior.Height) + PlanGeometry.Epsilon)
                return "The opening and frame exceed the lowest ceiling on this wall.";
            if (Slides && (TravelStart < EndClearance - PlanGeometry.Epsilon ||
                TravelEnd > Wall.Length - EndClearance + PlanGeometry.Epsilon))
                return Pocket ? "Leave a full panel width for the pocket beside the door."
                    : "Leave a full panel width for the door to slide.";
            foreach (var face in Wall.Faces)
            {
                var (low, high) = Span(Wall, face);
                if (Start - FrameExtent < low - PlanGeometry.Epsilon || End + FrameExtent > high + PlanGeometry.Epsilon ||
                    (Slides && (TravelStart < low - PlanGeometry.Epsilon || TravelEnd > high + PlanGeometry.Epsilon)))
                    return "Move the opening so the frame and any panel travel fit between both inside corners.";
            }
            var motionRoom = Wall.Faces.FirstOrDefault(face => face.Forward == (Side > 0)).Room;
            if (motionRoom != null && !Pocket && Motion().Any(sweep => !PlanGeometry.ContainsLoop(motionRoom.Inside(), sweep)))
                return Swing ? "The door swing crosses an inside wall." : "The sliding panel crosses an inside wall.";
            return null;
        }
    }
}

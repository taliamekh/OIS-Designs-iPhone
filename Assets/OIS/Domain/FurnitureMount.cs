using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public sealed class FurnitureMount
    {
        const double EndClearance = .025;
        const double WallGap = .001;
        [JsonProperty(Required = Required.Always)] public int Edge { get; }
        [JsonProperty(Required = Required.Always)] public double Offset { get; }
        [JsonProperty(Required = Required.Always)] public double Elevation { get; }

        [JsonConstructor]
        public FurnitureMount(int edge, double offset, double elevation) =>
            (Edge, Offset, Elevation) = (edge, offset, elevation);

        internal bool SameAs(FurnitureMount other) => other != null && Edge == other.Edge &&
            Math.Abs(Offset - other.Offset) < PlanGeometry.Epsilon && Math.Abs(Elevation - other.Elevation) < PlanGeometry.Epsilon;

        public static FurnitureItem OnFace(FurnitureItem item, PlanRoom room, int edge, double offset, double elevation)
        {
            var mount = new FurnitureMount(edge, offset, elevation);
            return mount.TryPose(item, room, out var center, out double yaw)
                ? new FurnitureItem(item.Id, item.Revision, center, yaw, item.Locked, item.SlotColours, mount, item.Size)
                : null;
        }

        public static IEnumerable<FurnitureItem> Near(FurnitureItem item, PlanRoom room, PlanPoint world, double elevation)
        {
            if (item.Asset == null || item.Size != null && !item.Size.IsValid()) yield break;
            var inside = room.Inside();
            for (int i = 0; i < inside.Length; i++)
            {
                var a = inside[i];
                var edge = inside[(i + 1) % inside.Length] - a;
                double min = EndClearance + item.MaxX;
                double max = edge.Length - EndClearance + item.MinX;
                if (min > max) continue;
                double offset = Math.Clamp(PlanGeometry.Along(world, a, edge * (1 / edge.Length)), min, max);
                var candidate = OnFace(item, room, i, offset, elevation);
                if (candidate != null) yield return candidate;
            }
        }

        internal bool TryPose(FurnitureItem item, PlanRoom room, out PlanPoint center, out double yaw)
        {
            center = default;
            yaw = 0;
            var inside = room.Inside();
            if (item.Asset == null || item.Size != null && !item.Size.IsValid() ||
                Edge < 0 || Edge >= inside.Length || !double.IsFinite(Offset) ||
                !double.IsFinite(Elevation) || Elevation < 0) return false;
            var a = inside[Edge];
            var edge = inside[(Edge + 1) % inside.Length] - a;
            if (Offset - item.MaxX < EndClearance - PlanGeometry.Epsilon ||
                Offset - item.MinX > edge.Length - EndClearance + PlanGeometry.Epsilon) return false;
            var axis = edge * (1 / edge.Length);
            center = a + axis * Offset + axis.Left * (item.MaxZ + WallGap) - room.Center;
            // An attachment needs a present wall under its complete horizontal span.
            var reference = room.Reference();
            var wallA = reference[Edge];
            var wallEdge = reference[(Edge + 1) % reference.Length] - wallA;
            double start = PlanPoint.Dot(a + axis * (Offset - item.MaxX) - wallA, wallEdge) / PlanPoint.Dot(wallEdge, wallEdge);
            double end = PlanPoint.Dot(a + axis * (Offset - item.MinX) - wallA, wallEdge) / PlanPoint.Dot(wallEdge, wallEdge);
            if (room.WallGaps.Any(gap => gap.Edge == Edge && Math.Max(start, gap.Start) < Math.Min(end, gap.End))) return false;
            var back = axis.Left * -1;
            yaw = (Math.Atan2(back.X, back.Z) * 180 / Math.PI + 360) % 360;
            return true;
        }

        internal bool MatchesPose(FurnitureItem item, PlanRoom room)
        {
            if (!TryPose(item, room, out var center, out var yaw)) return false;
            return (center - item.Center).Length <= PlanGeometry.Epsilon &&
                Math.Abs((item.Yaw - yaw + 540) % 360 - 180) <= PlanGeometry.Epsilon;
        }
    }
}

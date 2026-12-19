using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public sealed class FurnitureSupport
    {
        [JsonProperty(Required = Required.Always)] public string ItemId { get; }
        [JsonProperty(Required = Required.Always)] public int SurfaceIndex { get; }
        [JsonProperty(Required = Required.Always)] public double Elevation { get; }
        [JsonConstructor]
        public FurnitureSupport(string itemId, int surfaceIndex, double elevation) =>
            (ItemId, SurfaceIndex, Elevation) = (itemId, surfaceIndex, elevation);
        internal bool IsValid() => !string.IsNullOrWhiteSpace(ItemId) && ItemId.Length <= 64 &&
            SurfaceIndex >= 0 && double.IsFinite(Elevation) && Elevation > 0;
        internal bool SameAs(FurnitureSupport other) => other != null && ItemId == other.ItemId &&
            SurfaceIndex == other.SurfaceIndex && Math.Abs(Elevation - other.Elevation) < PlanGeometry.Epsilon;
    }

    // Authored local metres, scaled with the model. Explicit shelf planes and solid
    // panels make empty shelf space usable without treating the whole model as air.
    public sealed class FurnitureSupportSurface
    {
        public double MinX, MaxX, MinZ, MaxZ, Height;
    }
    public sealed class FurnitureSolid
    {
        public double MinX, MaxX, MinZ, MaxZ, Bottom, Top;
    }

    public static class FurnitureSupports
    {
        static readonly Dictionary<IReadOnlyList<AuthoredSupportPatch>, FurnitureSupportSurface[]> ProxySurfaces = new();
        static readonly Dictionary<OccupancyGeometry, OccupancyRegion[]> ContactRegions = new();
        public static IReadOnlyList<FurnitureSupportSurface> Surfaces(FurnitureItem item)
        {
            if (item.Asset.Entry?.SupportSurfaces is { } authored) return authored;
            if (item.Asset.Entry == null) FurnitureOccupancyGeometry.Resolve(item);
            if (FurnitureSupportProxy.TryGet(item.Revision, out var patches) && patches.Count > 0)
            {
                if (!ProxySurfaces.TryGetValue(patches, out var surfaces))
                    ProxySurfaces[patches] = surfaces = patches.Select(patch =>
                    {
                        var bounds = FurnitureSupportCoverage.TryBounds(item, patch.Height, out var coverage) ? coverage : patch;
                        return new FurnitureSupportSurface { MinX = bounds.MinX, MaxX = bounds.MaxX,
                            MinZ = bounds.MinZ, MaxZ = bounds.MaxZ, Height = patch.Height };
                    }).ToArray();
                return surfaces;
            }
            string category = item.Asset.Category.ToLowerInvariant();
            if (item.Asset.Entry != null && category is not ("tables" or "desks" or "cabinets"))
                return Array.Empty<FurnitureSupportSurface>();
            return new[] { new FurnitureSupportSurface { MinX = item.Asset.MinX + .01,
                MaxX = item.Asset.MaxX - .01, MinZ = item.Asset.MinZ + .01,
                MaxZ = item.Asset.MaxZ - .01, Height = item.Asset.Height } };
        }

        public static double Height(FurnitureItem item, int index) =>
            item.Elevation + Surfaces(item)[index].Height * item.ScaleY;

        public static PlanPoint[] SurfaceFootprint(FurnitureItem item, PlanPoint origin, int index)
        {
            var surface = Surfaces(item)[index];
            return Rectangle(item, origin, surface.MinX, surface.MaxX, surface.MinZ, surface.MaxZ);
        }

        static PlanPoint[] Rectangle(FurnitureItem item, PlanPoint origin, double minX, double maxX, double minZ, double maxZ)
        {
            double angle = item.Yaw * Math.PI / 180;
            var right = new PlanPoint(Math.Cos(angle), -Math.Sin(angle));
            var forward = new PlanPoint(Math.Sin(angle), Math.Cos(angle));
            PlanPoint P(double x, double z) => origin + item.Center + right * (x * item.ScaleX) + forward * (z * item.ScaleZ);
            return new[] { P(minX, minZ), P(maxX, minZ), P(maxX, maxZ), P(minX, maxZ) };
        }

        public static bool Contains(FurnitureItem support, int index, FurnitureItem item, PlanPoint origin)
        {
            var surfaces = Surfaces(support);
            if (index < 0 || index >= surfaces.Count || support.Id == item.Id) return false;
            var plane = surfaces[index];
            if (!ValidBox(plane.MinX, plane.MaxX, plane.MinZ, plane.MaxZ) ||
                !double.IsFinite(plane.Height) || plane.Height <= 0 || plane.Height > support.Asset.Height + PlanGeometry.Epsilon)
                return false;
            if (support.Asset.Entry?.SupportSurfaces == null &&
                FurnitureSupportProxy.TryGet(support.Revision, out var generated) && generated.Count > 0)
                return FurnitureSupportCoverage.Contains(support, plane.Height, item, origin);
            var occupied = FurnitureOccupancyGeometry.Pose(item, origin);
            if (!ContactRegions.TryGetValue(occupied.Geometry, out var contact))
            {
                double bottom = occupied.Geometry.Bounds.Bottom + Math.Max(PlanGeometry.Epsilon, occupied.Geometry.VerticalTolerance);
                ContactRegions[occupied.Geometry] = contact = occupied.Geometry.Regions.Where(region => region.Bottom <= bottom).ToArray();
            }
            var footprint = SurfaceFootprint(support, origin, index);
            return contact.Length > 0 && contact.All(region => PlanGeometry.ContainsLoop(footprint, occupied.Footprint(region)));
        }

        public static string Validate(PlanRoom room, FurnitureItem item)
        {
            var asset = item.Asset;
            if (asset.Entry?.Solids is { } solids && (solids.Length is < 1 or > 64 || solids.Any(box => box == null ||
                !ValidBox(box.MinX, box.MaxX, box.MinZ, box.MaxZ) || !double.IsFinite(box.Bottom) || !double.IsFinite(box.Top) ||
                box.Bottom < 0 || box.Top <= box.Bottom || box.Top > asset.Height + PlanGeometry.Epsilon ||
                box.MinX < asset.MinX - PlanGeometry.Epsilon || box.MaxX > asset.MaxX + PlanGeometry.Epsilon ||
                box.MinZ < asset.MinZ - PlanGeometry.Epsilon || box.MaxZ > asset.MaxZ + PlanGeometry.Epsilon)))
                return "The model's solid placement geometry is invalid.";
            if (item.Support == null) return item.Mount == null && item.Elevation > PlanGeometry.Epsilon
                ? "Set the object on the floor or a supporting surface." : null;
            var support = room.Furnishings.FirstOrDefault(other => other.Id == item.Support.ItemId);
            if (support == null || !Contains(support, item.Support.SurfaceIndex, item, room.Center) ||
                Math.Abs(Height(support, item.Support.SurfaceIndex) - item.Elevation) > PlanGeometry.Epsilon)
                return "The object needs a valid supporting surface.";
            var visited = new HashSet<string> { item.Id };
            while (support != null)
            {
                if (!visited.Add(support.Id)) return "Furniture supports cannot form a cycle.";
                support = support.Support == null ? null : room.Furnishings.FirstOrDefault(other => other.Id == support.Support.ItemId);
            }
            return null;
        }

        public static IEnumerable<FurnitureItem> Candidates(PlanRoom room, FurnitureItem item, double? requestedHeight = null)
        {
            var excluded = new HashSet<string> { item.Id };
            int count;
            do
            {
                count = excluded.Count;
                foreach (var child in room.Furnishings.Where(other => other.Support != null && excluded.Contains(other.Support.ItemId)))
                    excluded.Add(child.Id);
            } while (count != excluded.Count);
            foreach (var support in room.Furnishings.Where(other => !excluded.Contains(other.Id)))
            for (int i = 0; i < Surfaces(support).Count; i++)
            {
                if (!Contains(support, i, item, room.Center)) continue;
                double height = Height(support, i);
                if (requestedHeight.HasValue && Math.Abs(requestedHeight.Value - height) > .005) continue;
                yield return item.AtHeight(height, new FurnitureSupport(support.Id, i, height));
            }
            if (!requestedHeight.HasValue || Math.Abs(requestedHeight.Value) <= .005) yield return item.AtHeight(0);
        }

        public static bool Intersects(FurnitureItem first, FurnitureItem second, PlanPoint origin)
            => FurnitureOccupancyGeometry.Intersects(FurnitureOccupancyGeometry.Pose(first, origin),
                FurnitureOccupancyGeometry.Pose(second, origin));

        static bool ValidBox(double minX, double maxX, double minZ, double maxZ) =>
            double.IsFinite(minX) && double.IsFinite(maxX) && double.IsFinite(minZ) && double.IsFinite(maxZ) && minX < maxX && minZ < maxZ;

        // A support's descendants move together and retain identity. Invalid resulting
        // fit/collision (including a locked child) rejects the complete transaction.
        internal static PlanRoom MoveTree(PlanRoom room, FurnitureItem before, FurnitureItem after, HashSet<string> visited = null)
        {
            var result = room.WithFurniture(after);
            visited ??= new HashSet<string>();
            if (!visited.Add(after.Id)) return result;
            if (before == null) return result;
            foreach (var child in room.Furnishings.Where(item => item.Support?.ItemId == before.Id))
            {
                double angle = (after.Yaw - before.Yaw) * Math.PI / 180;
                var delta = child.Center - before.Center;
                var center = after.Center + new PlanPoint(delta.X * Math.Cos(angle) + delta.Z * Math.Sin(angle),
                    -delta.X * Math.Sin(angle) + delta.Z * Math.Cos(angle));
                int index = child.Support.SurfaceIndex;
                if (index >= Surfaces(after).Count) continue; // Full validation reports the missing plane.
                double height = Height(after, index);
                var next = child.Pose(center, child.Yaw + after.Yaw - before.Yaw)
                    .AtHeight(height, new FurnitureSupport(after.Id, index, height));
                result = MoveTree(result, child, next, visited);
            }
            return result;
        }
    }
}

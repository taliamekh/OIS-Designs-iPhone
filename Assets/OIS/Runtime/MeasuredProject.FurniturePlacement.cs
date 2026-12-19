using System;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        FurniturePoseEdit activeFurniturePose;
        public FurnitureItem FurniturePosePreview { get; private set; }

        internal FurnitureItem ResolveFurnitureSupport(FurnitureItem item, double? requestedHeight = null)
        {
            if (item?.Asset == null || item.Mount != null) return item;
            return FurnitureSupports.Candidates(ActiveRoom, item, requestedHeight)
                .OrderBy(candidate => item.Support != null && candidate.Support?.ItemId == item.Support.ItemId &&
                    candidate.Support?.SurfaceIndex == item.Support.SurfaceIndex ? 0 : 1)
                .ThenBy(candidate => !requestedHeight.HasValue && candidate.Support == null ? 0 : 1)
                .ThenBy(candidate => Math.Abs(candidate.Elevation - (requestedHeight ?? item.Elevation)))
                .ThenBy(candidate => candidate.Support?.ItemId,StringComparer.Ordinal)
                .ThenBy(candidate => candidate.Support?.SurfaceIndex ?? -1)
                .FirstOrDefault(candidate => PreviewFurniture(candidate) == null);
        }

        public FurniturePoseEdit BeginFurniturePose(string id)
        {
            var item = Furniture(id);
            if (!Editable || Draft != null || item == null || item.Locked) return null;
            CancelFurniturePose(activeFurniturePose);
            CancelFurnitureResize(activeFurnitureResize);
            return activeFurniturePose = new FurniturePoseEdit(Floor, ActiveLevel.Id, activeRoom, item);
        }

        string PosedFurniture(FurniturePoseEdit edit, PlanPoint center, double yaw, double elevation, out FurnitureItem candidate)
        {
            candidate = null;
            if (edit == null || edit.Closed || !Editable || Draft != null || Floor != edit.Before ||
                ActiveLevel.Id != edit.LevelId || activeRoom != edit.RoomId)
                return "The project changed. Open Position & Rotation again.";
            if (!center.IsValid || !double.IsFinite(yaw) || !double.IsFinite(elevation) || elevation < 0)
                return "Enter a valid position, angle and height above the floor.";
            var current = Furniture(edit.Item.Id);
            if (current == null || current.Locked) return "This object is unavailable or locked.";
            if (current.Mount != null)
            {
                // A wall model keeps its authored wall orientation. Plan movement
                // projects to that wall and validates clearance/frames centrally.
                if (Math.Abs((yaw - current.Yaw + 540) % 360 - 180) > PlanGeometry.Epsilon)
                    return "Wall-mounted objects keep their supporting wall orientation.";
                var inside = ActiveRoom.Inside();
                var a = inside[current.Mount.Edge];
                var edge = inside[(current.Mount.Edge + 1) % inside.Length] - a;
                double offset = PlanGeometry.Along(ActiveRoom.Center + center, a, edge * (1 / edge.Length));
                candidate = FurnitureMount.OnFace(current, ActiveRoom, current.Mount.Edge, offset, elevation);
            }
            else
            {
                var requested = current.Pose(center, yaw);
                candidate = ResolveFurnitureSupport(requested, elevation) ?? requested.AtHeight(elevation);
            }
            candidate = FurnitureConstraints.Constrain(Floor, activeRoom, current, candidate) ?? current;
            return PreviewFurniture(candidate);
        }

        public string ShowFurniturePosePreview(FurniturePoseEdit edit, PlanPoint center, double yaw, double elevation)
        {
            if (PosedFurniture(edit, center, yaw, elevation, out var candidate) is string error) return error;
            // Preview every descendant as the same atomic candidate, using existing
            // instances/model leases. Committed history stays untouched until Apply.
            var room = Floor.WithFurniture(activeRoom, candidate).Rooms.First(room => room.Id == activeRoom);
            foreach (var item in room.Furnishings)
                if (!geometry.PreviewFurnitureSize(room, item)) return "This object is still loading.";
            FurniturePosePreview = candidate;
            return null;
        }

        public bool ApplyFurniturePose(FurniturePoseEdit edit, PlanPoint center, double yaw, double elevation)
        {
            if (PosedFurniture(edit, center, yaw, elevation, out var candidate) is string error) return Report(error);
            if (!candidate.SameAs(edit.Item) && !SetFurniture(edit.Before, candidate)) return false;
            CancelFurniturePose(edit);
            return true;
        }

        public void CancelFurniturePose(FurniturePoseEdit edit, bool restore = true)
        {
            if (edit == null) return;
            edit.Closed = true;
            if (edit != activeFurniturePose) return;
            activeFurniturePose = null;
            bool shown = FurniturePosePreview != null;
            FurniturePosePreview = null;
            if (shown && restore && IsOpen && geometry) geometry.ShowFurniture(Floor);
        }

        void ClearStaleFurniturePosePreview()
        {
            var edit = activeFurniturePose;
            if (edit != null && (edit.Closed || !Editable || Draft != null || Floor != edit.Before ||
                ActiveLevel.Id != edit.LevelId || activeRoom != edit.RoomId)) CancelFurniturePose(edit);
        }

        internal bool DuplicateFurniture(string id, out string duplicateId)
        {
            duplicateId = null;
            var original = Furniture(id);
            if (!Editable || Draft != null || original == null || original.Locked) return false;
            string copyId = Guid.NewGuid().ToString("N");
            for (int ring = 1; ring <= 15; ring++)
            for (int step = 0; step < 16; step++)
            {
                double angle = step * Math.PI / 8;
                var center = original.Center + new PlanPoint(Math.Cos(angle), Math.Sin(angle)) * (ring * .15);
                var item = new FurnitureItem(copyId, original.Revision, center, original.Yaw,
                    slotColours: original.SlotColours, size: original.Size);
                if (original.Mount != null)
                    item = FurnitureMount.Near(item, ActiveRoom, ActiveRoom.Center + center, original.Elevation)
                        .OrderBy(candidate => (candidate.Center - center).Length)
                        .FirstOrDefault(candidate => PreviewFurniture(candidate) == null);
                else item = ResolveFurnitureSupport(item);
                if (item == null || PreviewFurniture(item) != null) continue;
                if (!SetFurniture(Floor, item)) return false;
                duplicateId = copyId;
                return true;
            }
            return Report("There is no clear space for a duplicate in this room.");
        }

        public bool ApplyWallEdit(FloorPlan before, FloorPlan next)
        {
            if (!Editable || Draft != null || Floor != before || next == null) return false;
            if (!history.Apply(next, out var error)) return error == null || Report(error);
            Publish();
            return true;
        }

        public bool CorrectDraft(RoomDraft before, RoomDraft next)
        {
            if (before == null || Draft != before || next == null || next.Id != before.Id || !next.IsValid() ||
                IsOpen && !Editable) return false;
            return KeepDraft(next);
        }

        public sealed class FurniturePoseEdit
        {
            public FloorPlan Before { get; }
            public string LevelId { get; }
            public string RoomId { get; }
            public FurnitureItem Item { get; }
            internal bool Closed { get; set; }
            internal FurniturePoseEdit(FloorPlan before, string levelId, string roomId, FurnitureItem item) =>
                (Before, LevelId, RoomId, Item) = (before, levelId, roomId, item);
        }
    }
}

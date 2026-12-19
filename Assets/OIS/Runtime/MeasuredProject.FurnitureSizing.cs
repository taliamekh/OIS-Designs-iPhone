using System;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        FurnitureResize activeFurnitureResize;
        public FurnitureItem FurnitureResizePreview { get; private set; }

        // Sizing stays outside history until Apply. The captured context prevents a
        // stale sheet from changing another room, level, or a newly edited object.
        public FurnitureResize BeginFurnitureResize(string id)
        {
            var item = Furniture(id);
            if (!Editable || Draft != null || item == null || item.Locked) return null;
            CancelFurniturePose(activeFurniturePose);
            CancelFurnitureResize(activeFurnitureResize);
            return activeFurnitureResize = new FurnitureResize(Floor, ActiveLevel.Id, activeRoom, item);
        }

        public string PreviewFurnitureResize(FurnitureResize edit, FurnitureSize size) =>
            SizedFurniture(edit, size, out _);

        public string ShowFurnitureResizePreview(FurnitureResize edit, FurnitureSize size)
        {
            if (SizedFurniture(edit, size, out var candidate) is string error)
            {
                ClearStaleFurnitureResizePreview();
                return error;
            }
            if (candidate.SameAs(FurnitureResizePreview)) return null;
            var nextRoom = Floor.WithFurniture(activeRoom, candidate).Rooms.First(room => room.Id == activeRoom);
            foreach (var item in nextRoom.Furnishings)
                if (!geometry.PreviewFurnitureSize(nextRoom, item))
                    return "This object is still loading. Try the size again in a moment.";
            FurnitureResizePreview = candidate;
            return null;
        }

        public bool ResizeFurniture(FurnitureResize edit, FurnitureSize size)
        {
            if (SizedFurniture(edit, size, out var candidate) is string error) return Report(error);
            if (candidate.SameAs(edit.Item))
            {
                CancelFurnitureResize(edit);
                Status = "No changes";
                Notify();
                return true;
            }
            if (!ApplyFurniture(Floor.WithFurniture(activeRoom, candidate))) return false;
            CancelFurnitureResize(edit);
            return true;
        }

        public void CancelFurnitureResize(FurnitureResize edit, bool restore = true)
        {
            edit?.Close();
            if (edit == null || edit != activeFurnitureResize) return;
            activeFurnitureResize = null;
            bool hadPreview = FurnitureResizePreview != null;
            FurnitureResizePreview = null;
            if (restore && hadPreview && IsOpen && geometry) geometry.ShowFurniture(Floor);
        }

        void ClearStaleFurnitureResizePreview()
        {
            var edit = activeFurnitureResize;
            if (edit != null && (edit.Closed || !Editable || Draft != null || Floor != edit.Before ||
                ActiveLevel.Id != edit.LevelId || activeRoom != edit.RoomId)) CancelFurnitureResize(edit);
        }

        string SizedFurniture(FurnitureResize edit, FurnitureSize size, out FurnitureItem candidate)
        {
            candidate = null;
            if (edit == null || edit.Closed) return "Open Size again to edit this object.";
            if (!Editable || Draft != null) return "Return to the room editor to change object size.";
            if (Floor != edit.Before || ActiveLevel.Id != edit.LevelId || activeRoom != edit.RoomId)
                return "The project changed. Cancel and open Size again.";
            var current = Furniture(edit.Item.Id);
            if (current == null) return "This object is no longer in the room.";
            if (current.Locked) return "Unlock this object before changing its size.";
            if (size != null && !size.IsValid())
                return "Enter width, depth and height between 0.01 m and 100 m.";
            candidate = current.WithSize(size);
            // Keep the authored wall offset and bottom elevation. Recompute only
            // the pivot's distance from the wall for the new depth.
            if (current.Mount != null)
            {
                candidate = FurnitureMount.OnFace(candidate, ActiveRoom, current.Mount.Edge,
                    current.Mount.Offset, current.Elevation) ?? candidate;
            }
            candidate = FurnitureConstraints.Constrain(Floor, activeRoom, current, candidate) ?? current;
            return PreviewFurniture(candidate);
        }

        public sealed class FurnitureResize
        {
            public FloorPlan Before { get; }
            public string LevelId { get; }
            public string RoomId { get; }
            public FurnitureItem Item { get; }
            internal bool Closed { get; private set; }

            internal FurnitureResize(FloorPlan before, string levelId, string roomId, FurnitureItem item) =>
                (Before, LevelId, RoomId, Item) = (before, levelId, roomId, item);

            internal void Close() => Closed = true;
        }
    }
}

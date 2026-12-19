using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        SurfacePreview activeSurfacePreview;
        internal SurfacePreview BeginSurfacePreview()
        {
            CancelSurfacePreview(activeSurfacePreview);
            if (!Editable || Draft != null) return null;
            return activeSurfacePreview = new SurfacePreview(Floor, ActiveLevel.Id, activeRoom,
                ActiveRoom.Surfaces ?? RoomSurfaces.Default, State.Finish);
        }
        internal bool PreviewSurfaces(SurfacePreview edit, RoomSurfaces surfaces, FloorFinish finish)
        {
            if (!SurfaceContextValid(edit)) return false;
            var original = edit.Before.Rooms.First(room => room.Id == edit.RoomId);
            bool sameSurfaces = (surfaces ?? RoomSurfaces.Default).SameAs(original.Surfaces);
            var changed = sameSurfaces ? original : original.WithSurfaces(surfaces);
            if (finish != original.Interior.Finish) changed = changed.Edit(changed.Interior.WithFinish(finish));
            return ShowSurfaceDraft(edit, ReferenceEquals(changed, original) ? edit.Before : edit.Before.Edit(changed));
        }
        internal bool PreviewSurfaceWalls(SurfacePreview edit, IEnumerable<SurfaceWallTarget> targets, WallCoating coating)
        {
            if (!SurfaceContextValid(edit) || targets == null || coating == null) return false;
            var selected = targets.Distinct().ToArray();
            var present = new HashSet<SurfaceWallTarget>((Walls ?? edit.Before.Walls()).Where(wall => !wall.Removed)
                .SelectMany(wall => wall.Faces.Select(face => new SurfaceWallTarget(face.Room.Id, face.Edge))));
            var next = edit.Before;
            foreach (var group in selected.GroupBy(target => target.RoomId))
            {
                var original = edit.Before.Rooms.FirstOrDefault(room => room.Id == group.Key);
                if (original == null) return false;
                var surfaces = original.Surfaces ?? RoomSurfaces.Default;
                bool changed = false;
                foreach (var target in group)
                {
                    if (target.Edge < 0 || target.Edge >= original.Inside().Length || !present.Contains(target)) return false;
                    // Do not materialize an inherited default or change a face's
                    // trim/repeat representation when its coating is unchanged.
                    if ((surfaces.Wall(target.Edge) ?? WallCoating.Default).SameAs(coating)) continue;
                    surfaces = surfaces.WithWall(target.Edge, coating); changed = true;
                }
                if (changed) next = next.Edit(original.WithSurfaces(surfaces));
            }
            return ShowSurfaceDraft(edit, next);
        }
        bool ShowSurfaceDraft(SurfacePreview edit, FloorPlan next)
        {
            if (next.Validate() != null) return false;
            edit.DraftFloor = next;
            var origin = next.Rooms.First(room => room.Id == edit.RoomId);
            edit.Surfaces = origin.Surfaces ?? RoomSurfaces.Default; edit.Finish = origin.Interior.Finish;
            geometry.Show(next, next.Rooms.First(room => room.Id == activeRoom)); geometry.SetView(preview.View);
            return true;
        }
        internal bool CommitSurfacePreview(SurfacePreview edit)
        {
            if (!SurfaceContextValid(edit)) return false;
            var next = edit.DraftFloor;
            if (next.Validate() is string invalid) return Report(invalid);
            activeSurfacePreview = null;
            edit.Closed = true;
            if (ReferenceEquals(next, edit.Before))
            {
                geometry.Show(Floor, ActiveRoom); geometry.SetView(preview.View);
                Status = "No changes"; Notify(); return true;
            }
            // A whole selection, even across room sides of shared walls, is one
            // central level-history operation and one publication.
            if (!history.Apply(next, out var error)) return error == null || Report(error);
            Publish(); return true;
        }
        internal void CancelSurfacePreview(SurfacePreview edit, bool restore = true)
        {
            if (edit == null || activeSurfacePreview != edit) return;
            activeSurfacePreview = null; edit.Closed = true;
            if (restore && IsOpen && geometry) { geometry.Show(Floor, ActiveRoom); geometry.SetView(preview.View); }
        }
        bool SurfaceContextValid(SurfacePreview edit) => edit != null && !edit.Closed && activeSurfacePreview == edit &&
            Editable && Draft == null && Floor == edit.Before && ActiveLevel.Id == edit.LevelId &&
            Floor.Rooms.Any(room => room.Id == edit.RoomId);
        void ClearStaleSurfacePreview()
        {
            if (activeSurfacePreview != null && !SurfaceContextValid(activeSurfacePreview)) CancelSurfacePreview(activeSurfacePreview);
        }
        internal sealed class SurfacePreview
        {
            internal readonly FloorPlan Before;
            internal readonly string LevelId, RoomId;
            internal FloorPlan DraftFloor { get; set; }
            internal RoomSurfaces Surfaces;
            internal FloorFinish Finish;
            internal bool Closed;
            internal SurfacePreview(FloorPlan before, string level, string room, RoomSurfaces surfaces, FloorFinish finish) =>
                (Before, DraftFloor, LevelId, RoomId, Surfaces, Finish) = (before, before, level, room, surfaces, finish);
        }
    }

    internal readonly struct SurfaceWallTarget : IEquatable<SurfaceWallTarget>
    {
        internal readonly string RoomId;
        internal readonly int Edge;
        internal string StableId => RoomId + ":wall:" + Edge;
        internal SurfaceWallTarget(string roomId, int edge) => (RoomId, Edge) = (roomId, edge);
        public bool Equals(SurfaceWallTarget other) => RoomId == other.RoomId && Edge == other.Edge;
        public override bool Equals(object other) => other is SurfaceWallTarget target && Equals(target);
        public override int GetHashCode() => HashCode.Combine(RoomId, Edge);
    }
}

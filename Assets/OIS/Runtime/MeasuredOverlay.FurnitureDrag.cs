using System;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        FurnitureDragSurfaces dragSurfaces;
        FurnitureDragSurfaces.Surface dragSurface;
        PlanPoint dragPlaneGrab;
        WallDragCapture wallFurnitureGrab;
        WallDragCapture proposedWallFurnitureGrab;
        readonly WallRemountAcquisition wallRemount = new();
        double wallFurnitureLength;
        double rotationIntent;
        float rotationPointerAngle;
        CardinalRotationState rotationMagnet;

        PointerRay3 FurnitureRay(Vector2 point)
        {
            var ray = preview.Camera.ScreenPointToRay(point);
            ray.origin -= project.LevelOffset;
            return new PointerRay3(new GeometryPoint3(ray.origin.x,ray.origin.y,ray.origin.z),
                new GeometryPoint3(ray.direction.x,ray.direction.y,ray.direction.z));
        }
        bool CaptureFurniturePointer(FurnitureItem item,Vector2 point,bool rotate)
        {
            ReleaseFurniturePointer();
            var ray = FurnitureRay(point); var room = project.ActiveRoom;
            if (item.Mount != null)
            {
                var inside = room.Inside(); int edge = item.Mount.Edge;
                if (edge < 0 || edge >= inside.Length) return false;
                var plane = new WallDragPlane(room.Id,edge,inside[edge],inside[(edge + 1) % inside.Length] - inside[edge]);
                wallFurnitureLength = (inside[(edge + 1) % inside.Length] - inside[edge]).Length;
                wallFurnitureGrab = WallPointerSolver.Capture(ray,plane,item.Mount.Offset,item.Elevation);
                return wallFurnitureGrab != null;
            }
            dragSurfaces = new FurnitureDragSurfaces(room,item);
            if (dragSurfaces.LockedDescendant) { ReleaseFurniturePointer(); return false; }
            dragSurface = dragSurfaces.Current(item.Support);
            if (dragSurface == null || !FurnitureDragSurfaces.Intersect(ray,item.Elevation,out var hit,out _))
            { ReleaseFurniturePointer(); return false; }
            dragPlaneGrab = hit - (room.Center + item.Center);
            rotationPointerAngle = (float)(Math.Atan2(dragPlaneGrab.X,dragPlaneGrab.Z) * 180 / Math.PI);
            rotationIntent = item.Yaw;
            rotationMagnet = CardinalRotationSnap.Step(rotationIntent);
            return true;
        }
        FurnitureItem FurniturePointerPose(Vector2 point,out FurnitureDragSurfaces.Surface requestedSurface,out PlanPoint grab)
        {
            requestedSurface = dragSurface; grab = dragPlaneGrab;
            var ray = FurnitureRay(point); var room = project.ActiveRoom;
            if (wallFurnitureGrab != null)
            {
                proposedWallFurnitureGrab = null;
                if (WallFacePicking.TryPick(project, preview, point, out var pointed) && pointed.RoomId == room.Id &&
                    pointed.Edge != wallFurnitureGrab.Plane.Edge)
                {
                    var inside = room.Inside();
                    var delta = inside[(pointed.Edge + 1) % inside.Length] - inside[pointed.Edge];
                    if (!wallRemount.Observe(wallFurnitureGrab.Plane.Edge, pointed.Edge, pointed.Offset,
                        delta.Length, point, scale, Time.unscaledTime)) return dragPose;
                    var plane = new WallDragPlane(room.Id, pointed.Edge, inside[pointed.Edge], delta);
                    var candidate = MountedPose(pointed.Edge, delta.Length,
                        pointed.Offset - wallFurnitureGrab.AlongGrabOffset,
                        pointed.Elevation - wallFurnitureGrab.HeightGrabOffset);
                    if (candidate != null)
                        proposedWallFurnitureGrab = WallPointerSolver.Capture(ray, plane, candidate.Mount.Offset, candidate.Elevation);
                    return candidate ?? dragPose;
                }
                wallRemount.Reset();
                var hit = WallPointerSolver.Resolve(ray,wallFurnitureGrab);
                if (hit == null) return null;
                return MountedPose(wallFurnitureGrab.Plane.Edge, wallFurnitureLength, hit.Offset, hit.Elevation);

                FurnitureItem MountedPose(int edge, double length, double along, double height)
                {
                double low = .025 + dragStart.MaxX,high = length - .025 + dragStart.MinX;
                if (low > high || dragStart.Height > room.Interior.Height) return null;
                double offset = Math.Clamp(along,low,high),elevation = Math.Clamp(height,0,room.Interior.Height - dragStart.Height);
                return FurnitureMount.OnFace(dragStart,room,edge,offset,elevation) ?? new FurnitureItem(dragStart.Id,
                    dragStart.Revision,dragStart.Center,dragStart.Yaw,dragStart.Locked,dragStart.SlotColours,
                    new FurnitureMount(edge,offset,elevation),dragStart.Size);
                }
            }
            if (rotating)
            {
                if (!FurnitureDragSurfaces.Intersect(ray,dragStart.Elevation,out var hit,out _)) return null;
                var delta = hit - (room.Center + dragStart.Center);
                if (delta.Length < .04) return null;
                float angle = (float)(Math.Atan2(delta.X,delta.Z) * 180 / Math.PI);
                rotationIntent += Mathf.DeltaAngle(rotationPointerAngle,angle);
                rotationPointerAngle = angle;
                rotationMagnet = CardinalRotationSnap.Step(rotationIntent,rotationMagnet);
                return dragStart.Pose(dragStart.Center,rotationMagnet.Angle);
            }
            double wallDistance = WallFacePicking.TryPick(project,preview,point,out var wall) ? wall.Distance : double.PositiveInfinity;
            if (dragSurfaces == null) return null;
            requestedSurface = dragSurfaces.Resolve(ray, dragSurface, wallDistance,
                room.Center + dragPose.Center, grab, out var target);
            if (requestedSurface == null) return null;
            // A new plane has a different projection. Magnet the base to the hit once, then keep
            // that plane's precise offset. Reusing the floor-derived offset misses real tabletops.
            if (requestedSurface != dragSurface) grab = default;
            var center = target - room.Center - grab;
            // Grid preferences do not turn a valid precise support contact into an overhang.
            if (requestedSurface.Floor) center = Snap(center);
            return requestedSurface.Contact(dragStart.Pose(center,dragStart.Yaw));
        }
        void ReleaseFurniturePointer()
        {
            dragSurfaces = null; dragSurface = null; wallFurnitureGrab = null;
            dragPlaneGrab = default; rotationMagnet = default;
            proposedWallFurnitureGrab = null; wallRemount.Reset();
        }

        void AcceptMountedPointer(FurnitureItem item)
        {
            if (proposedWallFurnitureGrab == null || item.Mount?.Edge != proposedWallFurnitureGrab.Plane.Edge) return;
            wallFurnitureGrab = proposedWallFurnitureGrab; proposedWallFurnitureGrab = null;
            var inside = project.ActiveRoom.Inside(); int edge = wallFurnitureGrab.Plane.Edge;
            wallFurnitureLength = (inside[(edge + 1) % inside.Length] - inside[edge]).Length;
            wallRemount.Reset();
        }
    }
}

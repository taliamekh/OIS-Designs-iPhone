using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public enum RoomView { Plan, Orbit, Walk, House }
    public enum RoomFit { Room, Floor, House }

    public sealed class RoomPreview : MonoBehaviour
    {
        [SerializeField] Camera roomCamera;
        [SerializeField] Transform bench;
        [SerializeField] GameObject frontWalls;
        [SerializeField] GameObject backWalls;
        [SerializeField] MeasuredProject project;

        const float MinimumZoom = .55f, MaximumZoom = 12f;
        float MaximumViewZoom => View == RoomView.Orbit ? MaximumZoom : 2.25f;
        const float EyeHeight = 1.62f, WalkingClearance = .17f;
        const float WalkHorizontalFieldOfView = 46f, WalkNearClip = .035f;
        Vector3 LevelOffset => project ? project.LevelOffset : Vector3.zero;
        Plane Floor => new(Vector3.up, LevelOffset);
        Bounds? fittedBounds;
        float originalFarClip;
        RoomLighting lighting;

        Vector3 target;
        Vector3 eye;
        Vector3? walkingLevelOffset;
        float orbitYaw = -37f;
        float orbitPitch = 41f;
        float walkYaw;
        float walkPitch;
        float zoom = 1f;
        Rect measuredFrame, measuredStage;
        float measuredScale;
        PlanBounds? toolBounds;
        (RoomView view, Vector3 target, float yaw, float pitch, float zoom, string selected, bool legacySelection,
            MeasuredProject owner, FloorPlan floor, string levelId, string roomId, Bounds? fit)? beforeWalk;
        (float fieldOfView, float near, float far)? editingLens;
        FloorPlan walkFloor;
        WalkSpace walkSpace;

        public Camera Camera => roomCamera;
        public Transform Bench => project
            ? project.FurnitureTransform(project.ActiveRoom?.Furnishings.FirstOrDefault(item => item.Asset == FurnitureAsset.Bench)?.Id) ?? bench
            : bench;
        public RoomView View { get; private set; } = RoomView.Orbit;
        bool benchSelected;
        public bool BenchSelected => project ? SelectedFurniture?.Asset == FurnitureAsset.Bench : benchSelected;
        internal string FurnitureId { get; private set; }
        internal (string furniture, bool bench) SelectionState
        {
            get => (FurnitureId, benchSelected);
            set => (FurnitureId, benchSelected) = value;
        }
        internal FurnitureItem SelectedFurniture => project?.Furniture(FurnitureId);
        public float Zoom => zoom;
        internal MeasuredOverlay Overlay { get; set; }
        PlanBounds? FloorBounds => project?.Bounds;
        PlanBounds? ViewBounds => toolBounds ?? FloorBounds;
        float Width => fittedBounds?.size.x ?? (float)(ViewBounds?.Width ?? project?.State?.Width ?? 4);
        float Depth => fittedBounds?.size.z ?? (float)(ViewBounds?.Depth ?? project?.State?.Depth ?? 3);
        float Height => fittedBounds?.size.y ?? (float)(project?.TallestRoom ?? 2.6);

        void Awake() => ResetView();
        void LateUpdate() => UpdateCamera();

        public void Configure(Camera camera, Transform furniture, GameObject front, GameObject back)
        {
            roomCamera = camera;
            bench = furniture;
            frontWalls = front;
            backWalls = back;
        }

        public void UseProject(MeasuredProject measuredProject)
        {
            if (project != measuredProject) InvalidateWalkContext();
            project = measuredProject;
        }

        internal void SetMeasuredViewport(Rect window, Rect frame, Rect stage, float scale)
        {
            var cameraRect = new Rect(frame.x / window.width, frame.y / window.height,
                frame.width / window.width, frame.height / window.height);
            if (roomCamera.rect != cameraRect) roomCamera.rect = cameraRect;
            if (frame == measuredFrame && stage == measuredStage && scale == measuredScale) return;
            (measuredFrame, measuredStage, measuredScale) = (frame, stage, scale);
            UpdateCamera();
        }

        public void SetView(RoomView mode)
        {
            if (mode == View || (mode is RoomView.House or RoomView.Walk && project && project.Draft != null) ||
                (mode == RoomView.House && (!project || !project.IsOpen))) return;
            Vector3? preparedWalkStart = null;
            float preparedWalkHeading = 0;
            if (mode == RoomView.Walk)
            {
                if (!TryWalkStart(project?.Floor, project?.ActiveRoom, out var start, out preparedWalkHeading))
                {
                    project?.Report("There is no clear walking space in this room. Choose another room or move furniture first.");
                    return;
                }
                preparedWalkStart = start;
                beforeWalk = (View, target, orbitYaw, orbitPitch, zoom, FurnitureId, benchSelected,
                    project, project?.Floor, project?.ActiveLevel?.Id, project?.ActiveRoom?.Id, fittedBounds);
                editingLens = (roomCamera.fieldOfView, roomCamera.nearClipPlane, roomCamera.farClipPlane);
            }
            var saved = beforeWalk;
            bool leavingWalk = View == RoomView.Walk;
            if (leavingWalk && editingLens is { } lens)
            {
                roomCamera.fieldOfView = lens.fieldOfView;
                roomCamera.nearClipPlane = lens.near;
                roomCamera.farClipPlane = lens.far;
                editingLens = null;
            }
            View = mode;
            project?.OnViewChanged(mode);
            benchSelected = false;
            ResetViewWithWalkStart(preparedWalkStart, preparedWalkHeading);
            if (mode == RoomView.Walk)
            {
                ClearSelection();
                return;
            }
            beforeWalk = null;
            if (saved is { } restore && restore.view == mode && restore.owner == project &&
                (!project || project.IsOpen &&
                    project.ActiveLevel.Id == restore.levelId && project.ActiveRoom.Id == restore.roomId))
            {
                (target, orbitYaw, orbitPitch, zoom, FurnitureId, benchSelected) =
                    (restore.target, restore.yaw, restore.pitch, restore.zoom, restore.selected, restore.legacySelection);
                if (project && project.Furniture(FurnitureId) == null) ClearSelection();
                fittedBounds = restore.fit;
                UpdateCamera();
            }
            else if (leavingWalk && mode == RoomView.Orbit) ResetEditingCamera();
        }

        // Explicit successful room/level navigation ends this return context, even
        // if the user subsequently chooses the original room again. Keep the lens
        // separately so the editor never inherits the Walk projection on exit.
        internal void InvalidateWalkContext() => beforeWalk = null;

        // Walk is an editable camera mode. Edits and history can invalidate the
        // occupied space without invalidating the saved Free camera context.
        internal void ReconcileWalkingSpace()
        {
            if (View != RoomView.Walk || !project || !project.IsOpen) return;
            if (walkingLevelOffset is Vector3 previousOffset) eye += LevelOffset-previousOffset;
            walkingLevelOffset=LevelOffset;
            eye.y=LevelOffset.y+EyeHeight;
            if (CanWalk(eye-LevelOffset)) return;
            if (TryWalkStart(project.Floor, project.ActiveRoom, out var clear, out _)) eye = LevelOffset+clear;
        }

        internal bool CanEnterWalk(FloorPlan floor, PlanRoom room) =>
            TryWalkStart(floor, room, out _, out _);

        public void Fit(RoomFit scope)
        {
            if (!project || !project.IsOpen || View == RoomView.Walk) return;
            if (scope == RoomFit.House && View != RoomView.House) SetView(RoomView.House);
            if (View == RoomView.House && scope != RoomFit.House) return;
            fittedBounds = project.FitBounds(scope);
            target = fittedBounds.Value.center;
            zoom = 1;
            UpdateCamera();
        }

        internal void ResetForProject()
        {
            InvalidateWalkContext();
            toolBounds = null;
            ClearSelection();
            if (View != RoomView.Orbit) SetView(RoomView.Orbit);
            ResetEditingCamera();
        }

        internal void ResetEditingCamera()
        {
            ResetView();
            if (View is not (RoomView.Orbit or RoomView.Walk) || !project || !project.IsOpen) return;
            var room = project.ActiveRoom;
            Vector3 centre = LevelOffset + MeasuredGeometry.World(room.Center);
            Vector3 furnishings = Vector3.zero;
            int furnitureCount = 0;
            foreach (var item in room.Furnishings)
            {
                furnishings += MeasuredGeometry.World(item.Center);
                furnitureCount++;
            }
            if (furnitureCount > 0) centre += .62f * furnishings / furnitureCount;
            if (View != RoomView.Walk)
            {
                orbitPitch = 36f;
                orbitYaw = -28f;
                zoom = project.Floor.Rooms.Count == 1 ? 1.88f : 1.18f;
                target = centre;
            }
            UpdateCamera();
        }

        internal void SetToolBounds(PlanBounds? bounds) => toolBounds = bounds;
        internal void ClearSelection() => SelectFurniture(null);
        internal void SelectFurniture(string id)
        {
            FurnitureId = id;
            benchSelected = false;
        }

        internal FurnitureItem HitFurniture(Vector2 point)
        {
            if (!project || !project.Editable) return null;
            var ray = roomCamera.ScreenPointToRay(point);
            ray.origin -= LevelOffset;
            double nearest = roomCamera.farClipPlane;
            if (WallFacePicking.TryPick(project, this, point, out var wall)) nearest = System.Math.Min(nearest, wall.Distance);
            FurnitureItem selected = null;
            var origin = new GeometryPoint3(ray.origin.x, ray.origin.y, ray.origin.z);
            var direction = new GeometryPoint3(ray.direction.x, ray.direction.y, ray.direction.z);
            foreach (var item in project.ActiveRoom.Furnishings)
            {
                var root = project.FurnitureTransform(item.Id);
                if (!root || !root.gameObject.activeInHierarchy) continue;
                if (FurnitureOccupancyGeometry.Raycast(FurnitureOccupancyGeometry.Pose(item, project.ActiveRoom.Center),
                    origin, direction, out double distance) && distance < nearest)
                { nearest = distance; selected = item; }
            }
            return selected;
        }

        public void ResetView() => ResetViewWithWalkStart(null, 0);

        void ResetViewWithWalkStart(Vector3? preparedWalkStart, float preparedWalkHeading)
        {
            fittedBounds = View == RoomView.House && project && project.IsOpen ? project.FitBounds(RoomFit.House) : null;
            target = fittedBounds?.center ?? (LevelOffset + MeasuredGeometry.World(ViewBounds?.Center ?? project?.ActiveRoom?.Center ?? default));
            zoom = 1f;
            orbitYaw = -37f;
            orbitPitch = 41f;
            if (View == RoomView.Walk)
            {
                var start = preparedWalkStart.GetValueOrDefault();
                float heading = preparedWalkHeading;
                if (preparedWalkStart.HasValue || TryWalkStart(project?.Floor, project?.ActiveRoom, out start, out heading))
                {
                    eye = LevelOffset + start;
                    walkingLevelOffset=LevelOffset;
                    walkYaw = heading;
                    walkPitch = 4f;
                }
            }
            else eye = project?.ActiveRoom is PlanRoom room
                ? LevelOffset + MeasuredGeometry.World(room.Center, EyeHeight)
                : new(Width * .5f - .35f, EyeHeight, -.5f * Depth + .40f);
            UpdateCamera();
        }

        bool TryWalkStart(FloorPlan floor, PlanRoom room, out Vector3 start, out float heading)
        {
            start = default;
            heading = 0;
            var inside = room?.Inside();
            var bounds = inside == null ? new PlanBounds(new[]
            {
                new PlanPoint(-Width * .5, -Depth * .5), new PlanPoint(Width * .5, Depth * .5)
            }) : new PlanBounds(inside);
            var candidates = new List<PlanPoint> { room?.Center ?? default };
            // A fixed-size grid and triangle centroids bound the work for large or
            // concave rooms. A search miss fails explicitly; it never uses an
            // unchecked centre point inside furniture or outside a drawn outline.
            for (int z = 0; z <= 8; z++)
            for (int x = 0; x <= 8; x++)
                candidates.Add(new PlanPoint(bounds.Min.X + .22 + (bounds.Width - .44) * x / 8,
                    bounds.Min.Z + .22 + (bounds.Depth - .44) * z / 8));
            if (inside != null)
            {
                var triangles = PlanGeometry.Triangulate(inside);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                    candidates.Add((inside[triangles[i]] + inside[triangles[i + 1]] + inside[triangles[i + 2]]) * (1.0 / 3));
            }
            var space = floor == null ? null : SpaceFor(floor);
            bool Clear(Vector3 point) => space?.Allows(point) ?? LegacyWalkClear(point);
            float best = -1;
            var reach = new float[16];
            foreach (var candidate in candidates)
            {
                if (inside != null && !PlanGeometry.Contains(inside, candidate, WalkingClearance)) continue;
                var position = MeasuredGeometry.World(candidate, EyeHeight);
                if (!Clear(position)) continue;
                System.Array.Clear(reach, 0, reach.Length);
                for (int angle = 0; angle < reach.Length; angle++)
                {
                    var direction = Quaternion.Euler(0, angle * 22.5f, 0) * Vector3.forward;
                    for (int step = 1; step <= 20; step++)
                    {
                        float distance = step * .2f;
                        if (!Clear(position + direction * distance)) break;
                        reach[angle] = distance;
                    }
                }
                for (int angle = 0; angle < reach.Length; angle++)
                {
                    // Prefer a view with room in front and on both sides, rather
                    // than a long narrow gap that looks straight into furniture.
                    float score = reach[angle] + .3f * (reach[(angle + 1) % 16] + reach[(angle + 15) % 16]);
                    if (score <= best) continue;
                    best = score;
                    start = position;
                    heading = NormalizeYaw(angle * 22.5f);
                }
            }
            return best >= 0;
        }

        public bool SelectBench(Vector2 screenPoint)
        {
            if (project)
            {
                var item = HitFurniture(screenPoint);
                SelectFurniture(item?.Id);
                return item?.Asset == FurnitureAsset.Bench;
            }
            if (View != RoomView.Walk) Physics.SyncTransforms();
            benchSelected = View != RoomView.Walk &&
                Physics.Raycast(roomCamera.ScreenPointToRay(screenPoint), out var hit, 25f) &&
                hit.transform.IsChildOf(bench);
            return BenchSelected;
        }

        public bool TryFloorPoint(Vector2 screenPoint, out Vector3 point)
        {
            var ray = roomCamera.ScreenPointToRay(screenPoint);
            if (Floor.Raycast(ray, out float distance))
            {
                point = ray.GetPoint(distance) - LevelOffset;
                return true;
            }
            point = default;
            return false;
        }

        public void MoveBench(Vector3 position)
        {
            if (View == RoomView.Walk || !BenchSelected) return;
            if (project) return;
            var halfSize = bench.GetComponent<BoxCollider>().size * .5f;
            var right = bench.right;
            var forward = bench.forward;
            float limitX = 1.98f - Mathf.Abs(right.x) * halfSize.x - Mathf.Abs(forward.x) * halfSize.z;
            float limitZ = 1.48f - Mathf.Abs(right.z) * halfSize.x - Mathf.Abs(forward.z) * halfSize.z;
            bench.position = new(
                Mathf.Clamp(position.x, -limitX, limitX), 0f,
                Mathf.Clamp(position.z, -limitZ, limitZ));
        }

        public void RestoreBenchPosition(Vector3 position) => bench.position = position;

        public void RotateBench()
        {
            if (project)
            {
                Overlay?.RotateFurniture();
                return;
            }
            if (!benchSelected || View == RoomView.Walk) return;
            bench.Rotate(Vector3.up, 15f, Space.World);
            MoveBench(bench.position);
        }

        public void Navigate(Vector2 delta, bool pan)
        {
            if (!Finite(delta.x) || !Finite(delta.y)) return;
            if (View == RoomView.Walk)
            {
                walkYaw = NormalizeYaw(walkYaw + delta.x * .16f);
                walkPitch = Mathf.Clamp(walkPitch - delta.y * .14f, -60f, 60f);
            }
            else if (View == RoomView.Plan || pan)
            {
                float scale = .006f / zoom;
                Vector3 right = roomCamera.transform.right;
                Vector3 forward = Vector3.Cross(right, Vector3.up);
                target -= (right * delta.x + forward * delta.y) * scale;
            }
            else
            {
                orbitYaw = NormalizeYaw(orbitYaw + delta.x * .25f);
                orbitPitch = Mathf.Clamp(orbitPitch - delta.y * .2f, 19f, 73f);
            }
            UpdateCamera();
        }

        public void SetZoom(float value)
        {
            if (View == RoomView.Walk || !Finite(value)) return;
            zoom = Mathf.Clamp(value, MinimumZoom, MaximumViewZoom);
            UpdateCamera();
        }

        internal void PanScene(Vector2 from, Vector2 to) => ZoomScene(zoom, from, to);

        internal void ZoomScene(float value, Vector2 from, Vector2 to)
        {
            if (View == RoomView.Walk) return;
            float nextZoom = Mathf.Clamp(value, MinimumZoom, MaximumViewZoom);
            if (nextZoom == zoom && from == to) return;

            var before = roomCamera.ScreenPointToRay(from);
            var viewPlane = new Plane(roomCamera.transform.forward, Focus);
            if (nextZoom != zoom) SetZoom(nextZoom);
            var after = roomCamera.ScreenPointToRay(to);
            // The floor is stable below the horizon. At grazing angles its intersection is too distant to anchor a gesture.
            bool floorAnchor = View == RoomView.Plan || (before.direction.y < -.2f && after.direction.y < -.2f);
            if (!(floorAnchor && TryAnchorDelta(before, after, Floor, out var delta)) &&
                !TryAnchorDelta(before, after, viewPlane, out delta)) return;
            target += delta;
            UpdateCamera();
        }

        static bool TryAnchorDelta(Ray before, Ray after, Plane plane, out Vector3 delta)
        {
            delta = default;
            if (!plane.Raycast(before, out float start) || !plane.Raycast(after, out float end)) return false;
            delta = before.GetPoint(start) - after.GetPoint(end);
            return true;
        }

        public void Step(float direction) => MoveWalk(new Vector2(0, direction), .24f);

        internal void MoveWalk(Vector2 direction, float distance)
        {
            if (View != RoomView.Walk || !Finite(direction.x) || !Finite(direction.y) || !Finite(distance)) return;
            direction = Vector2.ClampMagnitude(direction, 1);
            Vector3 next = eye + Quaternion.Euler(0, walkYaw, 0) *
                new Vector3(direction.x, 0, direction.y) * Mathf.Clamp(distance, 0, .24f);
            if (project?.ActiveRoom != null)
            {
                // Short increments keep a step from jumping through a wall or a bench.
                for (int i = 1; i <= 4; i++)
                {
                    var probe = Vector3.Lerp(eye, next, i / 4f);
                    if (!CanWalk(probe - LevelOffset)) return;
                }
                eye = next;
                UpdateCamera();
                return;
            }
            next.x = Mathf.Clamp(next.x, .17f - Width * .5f, Width * .5f - .17f);
            next.z = Mathf.Clamp(next.z, .17f - Depth * .5f, Depth * .5f - .17f);
            if (!bench.gameObject.activeInHierarchy)
            {
                eye = next;
                UpdateCamera();
                return;
            }
            var collider = bench.GetComponent<BoxCollider>();
            var clearance = collider.bounds;
            clearance.Expand(.38f);
            if (!clearance.Contains(new Vector3(next.x, clearance.center.y, next.z))) eye = next;
            UpdateCamera();
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static float NormalizeYaw(float angle) => (angle % 360f + 540f) % 360f - 180f;

        WalkSpace SpaceFor(FloorPlan floor)
        {
            if (walkFloor != floor)
            {
                walkFloor = floor;
                walkSpace = new WalkSpace(floor);
            }
            return walkSpace;
        }

        bool CanWalk(Vector3 point) => project?.Floor != null && SpaceFor(project.Floor).Allows(point);

        bool LegacyWalkClear(Vector3 point)
        {
            if (Mathf.Abs(point.x) > Width * .5f - WalkingClearance ||
                Mathf.Abs(point.z) > Depth * .5f - WalkingClearance) return false;
            if (!bench || !bench.gameObject.activeInHierarchy) return true;
            var collider = bench.GetComponent<BoxCollider>();
            if (!collider) return true;
            var clearance = collider.bounds;
            clearance.Expand(.38f);
            return !clearance.Contains(new Vector3(point.x, clearance.center.y, point.z));
        }

        // Floor plans are immutable. Cache only their collision polygons, using
        // the same 0.17 m body and existing height/door policies as movement.
        sealed class WalkSpace
        {
            readonly PlanPoint[][] interiors, blockers;
            readonly (PlanWall wall, WallOpening opening)[] portals;
            readonly PlanWall[] openBoundaries;

            public WalkSpace(FloorPlan floor)
            {
                interiors = floor.Rooms.Select(room => room.Inside()).ToArray();
                var walls = floor.Walls();
                openBoundaries = walls.Where(wall => wall.Removed && wall.Shared).ToArray();
                portals = walls.Where(wall => wall.Shared).SelectMany(wall => wall.Cuts
                    .Where(opening => opening.WalkPortal).Select(opening => (wall, opening))).ToArray();
                blockers = floor.Rooms.SelectMany(room => room.Furnishings
                    .Where(item => item.Elevation <= 1.79 && item.Top >= .05)
                    .Select(item => item.Footprint(room.Center)))
                    .Concat(walls.SelectMany(wall => wall.Cuts)
                        .Where(cut => !cut.Pocket && (cut.Swing || cut.Slides))
                        .SelectMany(cut => cut.Panels())).ToArray();
            }

            public bool Allows(Vector3 location)
            {
                if (!Finite(location.x) || !Finite(location.y) || !Finite(location.z)) return false;
                var point = new PlanPoint(location.x, location.z);
                bool inside = false;
                foreach (var room in interiors)
                    if (PlanGeometry.Contains(room, point, WalkingClearance)) { inside = true; break; }
                if (!inside)
                    foreach (var (wall, opening) in portals)
                    {
                        if (PlanGeometry.DistanceToSegment(point, wall.A, wall.B) > .24) continue;
                        double along = PlanGeometry.Along(point, wall.A, wall.Axis);
                        if (along >= opening.Start + WalkingClearance && along <= opening.End - WalkingClearance)
                        { inside = true; break; }
                    }
                if (!inside)
                    foreach (var wall in openBoundaries)
                    {
                        double along = PlanGeometry.Along(point, wall.A, wall.Axis);
                        if (PlanGeometry.DistanceToSegment(point, wall.A, wall.B) <= .24 &&
                            along >= WalkingClearance && along <= wall.Length - WalkingClearance)
                        { inside = true; break; }
                    }
                if (!inside) return false;
                foreach (var footprint in blockers)
                {
                    if (PlanGeometry.Contains(footprint, point)) return false;
                    for (int i = 0; i < footprint.Length; i++)
                        if (PlanGeometry.DistanceToSegment(point, footprint[i], footprint[(i + 1) % footprint.Length]) < WalkingClearance)
                            return false;
                }
                return true;
            }
        }

        Vector3 Focus => fittedBounds.HasValue ? target : target + Vector3.up * (Height * .5f);

        void UpdateCamera()
        {
            if (!roomCamera) return;
            // A temporary plan projection keeps the angle scale true in Free
            // and Walk without changing the user's view, pose or zoom.
            if (Overlay && Overlay.FrameRotationGuide(roomCamera))
            {
                project.UpdateShell(RoomView.Plan, roomCamera.transform.position);
                return;
            }
            float aspect = Mathf.Max(.1f, roomCamera.aspect);
            roomCamera.orthographic = View == RoomView.Plan;
            if (View == RoomView.Walk)
            {
                // Keep the useful horizontal view on portrait phones. A vertical
                // bound avoids a fisheye on tall screens; landscape keeps at
                // least 50 degrees vertically until its 90-degree horizontal cap.
                float vertical = Mathf.Clamp(UnityEngine.Camera.HorizontalToVerticalFieldOfView(WalkHorizontalFieldOfView, aspect), 50f, 95f);
                roomCamera.fieldOfView = Mathf.Min(vertical, UnityEngine.Camera.HorizontalToVerticalFieldOfView(90f, aspect));
                roomCamera.nearClipPlane = WalkNearClip;
            }
            if (originalFarClip == 0) originalFarClip = roomCamera.farClipPlane;
            roomCamera.farClipPlane = Mathf.Max(originalFarClip, Mathf.Max(Mathf.Max(Width, Depth), Height) * 8 / Mathf.Min(1, aspect));
            if (!project || !project.IsOpen)
            {
                frontWalls.SetActive(View == RoomView.Walk);
                backWalls.SetActive(View != RoomView.Plan);
            }
            switch (View)
            {
                case RoomView.Plan:
                    var plan = Quaternion.Euler(90f, 0f, 0f);
                    var planEye = target + Vector3.up * (Height + 6);
                    float size = Mathf.Max(Depth * .68f, Width * .59f / aspect) / zoom;
                    if (measuredFrame.width > 0)
                    {
                        var (visible, shift) = MeasuredViewport(new Vector2(29, 31));
                        size = Mathf.Max((Depth * .5f + .14f) / visible.y, (Width * .5f + .14f) / (aspect * visible.x)) / zoom;
                        planEye -= plan * new Vector3(shift.x * aspect, shift.y, 0) * size;
                    }
                    roomCamera.orthographicSize = size;
                    roomCamera.transform.SetPositionAndRotation(planEye, plan);
                    break;
                case RoomView.House:
                case RoomView.Orbit:
                    var orbit = Quaternion.Euler(orbitPitch, orbitYaw, 0f);
                    var focus = Focus;
                    var (orbitVisible, orbitShift) = measuredFrame.width > 0
                        ? MeasuredViewport(new Vector2(12, 12)) : (Vector2.one * .9f, Vector2.zero);
                    float tangent = Mathf.Tan(.5f * roomCamera.fieldOfView * Mathf.Deg2Rad);
                    // Fit the actual room bounds in the unobscured stage. Account for depth
                    // and the stage's off-centre projection instead of multiplying two fit margins.
                    float distance = .5f;
                    var inverse = Quaternion.Inverse(orbit);
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var local = inverse * new Vector3(((corner & 1) == 0 ? -1 : 1) * (Width * .5f + .12f),
                            ((corner & 2) == 0 ? -1 : 1) * (Height * .5f + .12f),
                            ((corner & 4) == 0 ? -1 : 1) * (Depth * .5f + .12f));
                        distance = Mathf.Max(distance, .1f - local.z);
                        distance = Mathf.Max(distance,
                            (Mathf.Abs(local.x / (aspect * tangent) - orbitShift.x * local.z) - orbitVisible.x * local.z) / orbitVisible.x);
                        distance = Mathf.Max(distance,
                            (Mathf.Abs(local.y / tangent - orbitShift.y * local.z) - orbitVisible.y * local.z) / orbitVisible.y);
                    }
                    distance = Mathf.Max(.12f, distance / zoom);
                    focus -= orbit * new Vector3(orbitShift.x * aspect, orbitShift.y, 0) * (distance * tangent);
                    roomCamera.transform.SetPositionAndRotation(focus - orbit * Vector3.forward * distance, orbit);
                    break;
                case RoomView.Walk:
                    roomCamera.transform.SetPositionAndRotation(eye, Quaternion.Euler(walkPitch, walkYaw, 0));
                    break;
            }
            if (project) project.UpdateShell(View, roomCamera.transform.position);
            if (project && project.IsOpen)
            {
                if (!lighting) lighting = roomCamera.GetComponent<RoomLighting>() ?? roomCamera.gameObject.AddComponent<RoomLighting>();
                if (!lighting.enabled) lighting.enabled = true;
                var centre = LevelOffset + MeasuredGeometry.World(ViewBounds?.Center ?? project.ActiveRoom.Center, Height * .5f);
                lighting.Refresh(roomCamera, fittedBounds ?? new Bounds(centre, new Vector3(Width, Height, Depth)));
            }
            else if (lighting && lighting.enabled) lighting.enabled = false;
        }

        (Vector2 visible, Vector2 shift) MeasuredViewport(Vector2 margins)
        {
            Vector2 visible = measuredStage.size - 2 * measuredScale * margins;
            visible = Vector2.Max(new Vector2(.16f, .08f), new Vector2(
                visible.x / measuredFrame.width, visible.y / measuredFrame.height));
            Vector2 offset = measuredStage.center - measuredFrame.center;
            var shift = 2 * new Vector2(offset.x / measuredFrame.width, offset.y / measuredFrame.height);
            return (visible, shift);
        }
    }
}

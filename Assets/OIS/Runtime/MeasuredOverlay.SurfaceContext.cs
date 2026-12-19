using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        RectTransform surfaceToolbar;
        FloorPlan surfaceContextFloor;
        string surfaceContextRoom;
        int surfaceContextEdge = -1;
        double surfaceContextAlong;

        internal bool TryOpenSurfaceContext(Vector2 point)
        {
            if (page != Page.Editor || !project.Editable || project.Draft != null ||
                NumericKeypadOpen || MaterialPickerOpen || !stage.Contains(point)) return false;
            var room = project.ActiveRoom;
            var inside = room.Inside();
            var ray = preview.Camera.ScreenPointToRay(point);
            Vector3 offset = project.LevelOffset;
            double best = double.PositiveInfinity;
            int chosen = -2;
            if (preview.View == RoomView.Walk)
            {
                var ceiling = new Plane(Vector3.down, offset + Vector3.up * (float)room.Interior.Height);
                if (ceiling.Raycast(ray, out float ceilingDistance))
                {
                    var hit = ray.GetPoint(ceilingDistance) - offset;
                    if (PlanGeometry.Contains(inside, new PlanPoint(hit.x, hit.z))) { best = ceilingDistance; chosen = -3; }
                }
            }
            var floor = new Plane(Vector3.up, offset);
            if (floor.Raycast(ray, out float floorDistance))
            {
                Vector3 hit = ray.GetPoint(floorDistance) - offset;
                if (floorDistance < best && PlanGeometry.Contains(inside, new PlanPoint(hit.x, hit.z))) { best = floorDistance; chosen = -1; }
            }
            foreach (var wall in project.Walls)
            {
                if (wall.Removed) continue;
                if (preview.View != RoomView.Plan && !project.SurfaceWallVisible(wall)) continue;
                foreach (var face in wall.Faces)
                {
                    if (face.Room.Id != room.Id) continue;
                    var a = inside[face.Edge]; var b = inside[(face.Edge + 1) % inside.Length];
                    if (preview.View == RoomView.Plan)
                    {
                        if (floorDistance <= 0) continue;
                        Vector3 floorHit = ray.GetPoint(floorDistance) - offset;
                        if (PlanGeometry.DistanceToSegment(new PlanPoint(floorHit.x, floorHit.z), a, b) > .14) continue;
                        chosen = face.Edge; best = floorDistance;
                        surfaceContextAlong = PlanGeometry.Along(new PlanPoint(floorHit.x, floorHit.z), wall.A, wall.Axis); break;
                    }
                    var normal = new Vector3((float)(b.Z - a.Z), 0, (float)(a.X - b.X)).normalized;
                    var plane = new Plane(normal, offset + new Vector3((float)a.X, 0, (float)a.Z));
                    if (!plane.Raycast(ray, out float distance) || distance >= best) continue;
                    Vector3 hit = ray.GetPoint(distance) - offset;
                    var planHit = new PlanPoint(hit.x, hit.z);
                    if (hit.y < 0 || hit.y > room.Interior.Height || PlanGeometry.DistanceToSegment(planHit, a, b) > .01) continue;
                    double along = PlanGeometry.Along(planHit, wall.A, wall.Axis);
                    if (wall.Cuts.Any(cut => along >= cut.Start && along <= cut.End && hit.y > cut.Bottom && hit.y < cut.Top)) continue;
                    chosen = face.Edge; best = distance; surfaceContextAlong = along;
                }
            }
            if (chosen == -2) { ClearSurfaceContext(); return false; }
            double retainedAlong = surfaceContextAlong;
            ClearSurfaceContext();
            surfaceContextAlong = retainedAlong;
            surfaceContextFloor = project.Floor; surfaceContextRoom = room.Id; surfaceContextEdge = chosen;
            surfaceToolbar = Place(layout, "Surface toolbar", Vector2.up, Vector2.up, Vector2.zero, Vector2.zero);
            Color current = Surface;
            if (chosen >= 0)
            {
                var coating = Decorations.Wall(chosen) ?? WallCoating.Default;
                ColorUtility.TryParseHtmlString("#" + coating.Colour, out current);
            }
            else if (chosen == -3)
            {
                var coating = Decorations.Ceiling;
                current = project.DefaultCeilingColour;
                if (coating != null) ColorUtility.TryParseHtmlString("#" + coating.Colour, out current);
            }
            else
            {
                var material = SurfaceLibrary.Load(SurfaceLibrary.Id(project.State.Finish));
                if (material) current = material.color;
            }
            BuildSurfaceToolbar(surfaceToolbar, current, OpenSurfaceMaterial, OpenSurfaceMaterial, ClearSurfaceContext,
                chosen >= 0 ? OpenWallOpeningOptions : null);
            UpdateSurfaceContext();
            return true;
        }

        void OpenSurfaceMaterial()
        {
            int edge = surfaceContextEdge;
            if (edge == -3) { StartCeilingFinish(); return; }
            if (edge < 0) { Show(Page.Flooring); return; }
            surfaceEdge = edge; ReadWallFinish(); Show(Page.WallSurface);
        }

        void OpenWallMaterialPicker()
        {
            EnsureSurfacePreview();
            if (!wallFinishActive || surfacePreview == null) return;
            if (!ColorUtility.TryParseHtmlString("#" + wallHex, out var current)) current = Color.white;
            var choices = Enum.GetValues(typeof(WallMaterial)).Cast<WallMaterial>().Select(value =>
                new GlassMaterialChoice(value.ToString(), SurfaceLibrary.Name(value),
                    value is WallMaterial.SmoothPaint or WallMaterial.Limewash or WallMaterial.Plaster ? "Paint" : "Materials",
                    SurfaceLibrary.Load(SurfaceLibrary.Id(value))?.mainTexture)).ToArray();
            OpenMaterialColourSheet("Wall material & colour", current, choices, wallMaterial.ToString(), null,
                previewChoice:(colour,id) =>
            {
                wallHex = ColorUtility.ToHtmlStringRGB(colour);
                if (Enum.TryParse(id, out WallMaterial material)) wallMaterial = material;
                PreviewWall();
            }, cancelPreview:() => CancelSurfaceEdit(), wallFinish: new WallFinishSheetControls
            {
                BuildTargets = host =>
                {
                    finishTargetPanel = FinishTargetPanel.Attach(host, font, ToggleFinishTarget, SelectWholeFinishRoom,
                        () => CommitWallFinish(false), () => CommitWallFinish(true), CancelWallFinish);
                    RefreshFinishTargets();
                },
                SheenCaption = () => "Sheen: " + DisplayValue(wallSheen.ToString()),
                NextSheen = () => { wallSheen = NextEnum(wallSheen); PreviewWall(); }
            });
        }

        void OpenFloorMaterialPicker()
        {
            EnsureSurfacePreview();
            var original = Decorations; var originalFinish = PreviewFloorFinish;
            var choices = Enum.GetValues(typeof(FloorFinish)).Cast<FloorFinish>().Select(value =>
                new GlassMaterialChoice(value.ToString(), SurfaceLibrary.Name(value), "Flooring",
                    SurfaceLibrary.Load(SurfaceLibrary.Id(value))?.mainTexture)).ToArray();
            void Choose(Color colour, string id)
            {
                if (!Enum.TryParse(id, out FloorFinish finish)) return;
                if (finish == originalFinish) PreviewSurface(original, originalFinish);
                else PreviewSurface(Decorations.WithFloor(finish == PreviewFloorFinish ? Decorations.Repeat : SurfaceLibrary.Repeat(finish), Decorations.Angle), finish);
            }
            OpenMaterialColourSheet("Floor material", Color.white, choices, PreviewFloorFinish.ToString(),
                (colour,id) => { Choose(colour,id); Show(Page.Flooring); }, false, Choose,
                () => PreviewSurface(original, originalFinish), compactSurface: true);
        }

        void OpenWallOpeningOptions()
        {
            int edge = surfaceContextEdge; double along = surfaceContextAlong;
            if (edge < 0) return;
            var wall = project.Walls.FirstOrDefault(w => !w.Removed && w.Faces.Any(f => f.Room.Id == project.ActiveRoom.Id && f.Edge == edge));
            if (wall == null) return;
            CloseFurnitureMore();
            furnitureMore = Place(layout, "Wall opening options", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Control(Place(furnitureMore, "Dismiss opening options", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), CloseFurnitureMore, bare:true);
            float half = Mathf.Min(300, safePixels.width/scale - 28) / 2;
            var panel = Place(furnitureMore, "Add door or window", new(.5f,.5f), new(.5f,.5f), new(-half,-103), new(half,103));
            PanelSurface(panel);
            Label(panel, "Add to this wall", 5, 35, 15, Ink, true, 14);
            ActionAt(panel, "Add door", 44, () => Start(false), inset:12);
            ActionAt(panel, "Add window", 96, () => Start(true), inset:12);
            ActionAt(panel, "Cancel", 148, CloseFurnitureMore, inset:12);
            void Start(bool window)
            {
                CloseFurnitureMore();
                paletteAnchorFloor=project.Floor; paletteAnchorWall=wall;
                paletteAnchorFace=wall.Faces.First(f=>f.Room.Id==project.ActiveRoom.Id && f.Edge==edge);
                paletteAnchorAlong=along;
                OpenOpeningChoices(window, anchored: true);
            }
        }

        void UpdateSurfaceContext()
        {
            if (!surfaceToolbar) return;
            if (page != Page.Editor || project.Floor != surfaceContextFloor || project.ActiveRoom?.Id != surfaceContextRoom)
            { ClearSurfaceContext(); return; }
            float width = safePixels.width / scale;
            float barWidth = Mathf.Min(surfaceContextEdge >= 0 ? 280 : 210, width - 28);
            ApplyFrame(surfaceToolbar, new Rect((width - barWidth) / 2, FloatMargin + 2 * chromeHeight + 16, barWidth, 58));
        }

        void ClearSurfaceContext()
        {
            Clear(surfaceToolbar); surfaceToolbar = null;
            surfaceContextFloor = null; surfaceContextRoom = null; surfaceContextEdge = -1;
        }

        internal bool TryPickFinishTarget(Vector2 screen)
        {
            if (!FinishEditorOpen || !TryFinishTargetAt(screen, out var target)) return false;
            ToggleFinishTarget(target.StableId);
            return true;
        }

        bool TryFinishTargetAt(Vector2 screen, out SurfaceWallTarget target)
        {
            target = default;
            if (!project.Editable || project.Draft != null || !frame.Contains(screen)) return false;
            if (EventSystem.current)
            {
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screen }, hits);
                if (hits.Any(hit => hit.gameObject.GetComponentInParent<Canvas>())) return false;
            }
            if (preview.View == RoomView.Plan)
            {
                int edge = SurfaceWallAt(screen);
                if (edge < 0) return false;
                target = new SurfaceWallTarget(project.ActiveRoom.Id, edge); return true;
            }
            if (!WallFacePicking.TryPick(project, preview, screen, out var wallHit)) return false;
            target = new SurfaceWallTarget(wallHit.RoomId, wallHit.Edge); return true;
        }
    }
}

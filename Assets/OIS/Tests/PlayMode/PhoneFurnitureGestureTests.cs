using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class PhoneFurnitureGestureTests : CataloguePreferenceFixture
    {
        string folder;
        Touchscreen touch;
        MeasuredProject project;
        RoomPreview preview;
        InputSettings.UpdateMode update;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editor;
        bool runInBackground;
        int grid,quick,nextTouch = 6200;

        [UnitySetUp]
        public IEnumerator Open()
        {
            var settings = InputSystem.settings;
            (update,background,editor) = (settings.updateMode,settings.backgroundBehavior,settings.editorInputBehaviorInPlayMode);
            runInBackground = Application.runInBackground;
            grid = PlayerPrefs.GetInt(MeasuredOverlay.FurnitureGridKey,-1); quick = PlayerPrefs.GetInt(MeasuredOverlay.QuickMoveKey,-1);
            PlayerPrefs.SetInt(MeasuredOverlay.FurnitureGridKey,0); PlayerPrefs.SetInt(MeasuredOverlay.QuickMoveKey,1);
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(),"ois-physics-gestures-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(8,8,3))),0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>(); preview = Object.FindAnyObjectByType<RoomPreview>();
            project.UseStore(store); preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            preview.SetView(RoomView.Orbit); preview.ResetView();
            yield return null; yield return null;
        }
        [TearDown]
        public void Cleanup()
        {
            if (preview && preview.Overlay) preview.Overlay.enabled = false;
            var input = Object.FindAnyObjectByType<RoomInput>(); if (input) input.enabled = false;
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            var settings = InputSystem.settings;
            (settings.updateMode,settings.backgroundBehavior,settings.editorInputBehaviorInPlayMode) = (update,background,editor);
            Application.runInBackground = runInBackground;
            Restore(MeasuredOverlay.FurnitureGridKey,grid); Restore(MeasuredOverlay.QuickMoveKey,quick); PlayerPrefs.Save();
            if (folder != null && Directory.Exists(folder) && Path.GetFullPath(folder).StartsWith(
                Path.Combine(Path.GetTempPath(),"ois-physics-gestures-"),StringComparison.OrdinalIgnoreCase)) Directory.Delete(folder,true);
        }
        static void Restore(string key,int value) { if (value < 0) PlayerPrefs.DeleteKey(key); else PlayerPrefs.SetInt(key,value); }
        static FurnitureItem Small(string id,PlanPoint center,double height = .06) =>
            new(id,FurnitureAsset.Stool.Revision,center,0,size:new FurnitureSize(.08,.08,height));

        [UnityTest]
        public IEnumerator ActualTabletopAcquisitionRebasesGrabAndLeavingTheTableDropsOntoVisibleFloor()
        {
            var table = new FurnitureItem("table",FurnitureAsset.Table.Revision,default,0);
            var item = Small("object",new(-1.2,0),.10);
            Assert.That(project.SetFurniture(project.Floor,table),Is.True);
            Assert.That(project.SetFurniture(project.Floor,item),Is.True);
            preview.SelectFurniture(item.Id); yield return null; yield return null;
            yield return Drag(VisiblePoint(item),Screen(default,table.Height));
            var supported = project.Furniture(item.Id);
            Assert.That(supported.Support?.ItemId,Is.EqualTo(table.Id));
            Assert.That((supported.Center - table.Center).Length,Is.LessThan(.015),"The acquired plane must not retain the old floor projection's grab offset.");
            Assert.That(supported.Elevation,Is.EqualTo(table.Height).Within(1e-6));
            project.Undo(false); Assert.That(project.Furniture(item.Id).SameAs(item),Is.True);
            project.Undo(true); yield return null; yield return null;
            yield return Drag(VisiblePoint(supported),Screen(new(.8,-.6),0));
            Assert.That(project.Furniture(item.Id).Support,Is.Null);
            Assert.That(project.Furniture(item.Id).Elevation,Is.Zero);
            Assert.That(project.Floor.Validate(),Is.Null);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(),Is.True);
            Assert.That(project.Furniture(item.Id).Support,Is.Null);
        }

        [UnityTest]
        public IEnumerator HighGrabOnOpenTowelShelfReachesWallSlidesAndReverses([Values(false, true)] bool snap)
        {
            if (snap)
            {
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Grid Snap");
                yield return PhoneLayoutTests.Press("Done");
            }
            Assert.That(preview.Overlay.FurnitureGrid, Is.EqualTo(snap));
            var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.bath-open-towel-shelf");
            var shelf = new FurnitureItem("towel", asset.Revision, default, 0);
            Assert.That(project.SetFurniture(project.Floor, shelf), Is.True, project.Status);
            yield return CatalogueImportTests.Until(() => project.FurnitureReady(shelf.Id));
            preview.ResetView();
            preview.Navigate(new Vector2(148, 0), false);
            yield return null; yield return null;
            Vector2 start = Screen(default, shelf.Height - .01);
            Assert.That(preview.HitFurniture(start)?.Id, Is.EqualTo(shelf.Id));
            Assert.That(preview.TryFloorPoint(start, out var grab), Is.True);
            Assert.That(grab.z, Is.GreaterThan(.3f), "The upper board must project behind the base.");
            Vector2 Target(float x, float z) => preview.Camera.WorldToScreenPoint(project.LevelOffset + grab + new Vector3(x, 0, z));
            var end = Target(0, 3.97f);
            Assert.That(WallFacePicking.TryPick(project, preview, end, out var hit), Is.True);
            Assert.That(hit.Edge, Is.EqualTo(2));
            int id = nextTouch++;
            Queue(id, TouchPhase.Began, start); yield return null; yield return null;
            double flush = 4 - shelf.MaxZ;
            foreach (var (target, expected) in new[] { (end, flush), (Target(.5f, 3.97f), flush),
                (Target(.5f, 3.3f), 3.3), (Target(.5f, 3.97f), flush) })
            {
                Assert.That(preview.Overlay.IsInStage(target), Is.True);
                Queue(id, TouchPhase.Moved, target); yield return null; yield return null;
                var position = project.FurnitureTransform(shelf.Id).localPosition;
                Assert.That(position.z, Is.EqualTo(expected).Within(.002));
            }
            Queue(id, TouchPhase.Ended, Target(.5f, 3.97f)); yield return null; yield return null;
            var moved = project.Furniture(shelf.Id);
            Assert.That(moved.Center.X, Is.EqualTo(.5).Within(.002));
            Assert.That(moved.Center.Z + moved.MaxZ, Is.EqualTo(4).Within(.0001));
            Assert.That(project.Floor.Validate(), Is.Null);
            Assert.That(project.PreviewFurniture(moved.Pose(moved.Center + new PlanPoint(0, .001), 0)), Is.Not.Null);
            project.Undo(false);
            Assert.That(project.Furniture(shelf.Id).SameAs(shelf), Is.True);
        }

        [UnityTest]
        public IEnumerator ActualLowMiddleHighShelfDragsSelectTheVisibleBoardAndEachUndoIsOneGesture()
        {
            var asset = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design.bath-open-towel-shelf");
            var shelf = new FurnitureItem("shelf",asset.Revision,default,0);
            Assert.That(project.SetFurniture(project.Floor,shelf),Is.True);
            yield return CatalogueImportTests.Until(() => project.FurnitureReady(shelf.Id));
            preview.ResetView(); preview.Navigate(new Vector2(148,110),false);
            yield return null; yield return null;
            var surfaces = FurnitureSupports.Surfaces(shelf);
            foreach (int index in new[] { 0,surfaces.Count / 2,surfaces.Count - 1 })
            {
                var item = Small("object-" + index,new(-.9,0));
                Assert.That(project.SetFurniture(project.Floor,item),Is.True);
                preview.SelectFurniture(item.Id); yield return null; yield return null;
                var patch = FurnitureSupports.SurfaceFootprint(shelf,project.ActiveRoom.Center,index);
                var center = patch.Aggregate(default(PlanPoint),(sum,p) => sum + p) * (1d / patch.Length);
                double height = FurnitureSupports.Height(shelf,index);
                yield return Drag(VisiblePoint(item),Screen(center,height));
                var placed = project.Furniture(item.Id);
                Assert.That(placed.Support?.ItemId,Is.EqualTo(shelf.Id),"Board " + index);
                Assert.That(placed.Support.SurfaceIndex,Is.EqualTo(index),"A low/middle board must not be replaced by the highest shelf.");
                Assert.That(placed.Elevation,Is.EqualTo(height).Within(1e-6));
                Assert.That(FurnitureSupports.Contains(shelf,index,placed,project.ActiveRoom.Center),Is.True);
                project.Undo(false); Assert.That(project.Furniture(item.Id).SameAs(item),Is.True);
                project.Undo(true); Assert.That(project.Furniture(item.Id).SameAs(placed),Is.True);
                Assert.That(project.RemoveFurniture(item.Id),Is.True);
            }
        }

        [UnityTest]
        public IEnumerator PointerAtTableEdgeCannotCommitAnUnsupportedOverhang()
        {
            var table = new FurnitureItem("table",FurnitureAsset.Table.Revision,default,0);
            var item = new FurnitureItem("object",FurnitureAsset.Stool.Revision,new(-1.2,0),0,size:new FurnitureSize(.18,.18,.1));
            Assert.That(project.SetFurniture(project.Floor,table),Is.True);
            Assert.That(project.SetFurniture(project.Floor,item),Is.True);
            preview.SelectFurniture(item.Id); yield return null; yield return null;
            yield return Drag(VisiblePoint(item),Screen(new(.25,0),table.Height));
            var actual = project.Furniture(item.Id);
            Assert.That(project.Floor.Validate(),Is.Null);
            if (actual.Support != null) Assert.That(FurnitureSupports.Contains(table,actual.Support.SurfaceIndex,actual,project.ActiveRoom.Center),Is.True);
            Assert.That(actual.Center.X,Is.LessThan(.20),"The pointed overhang cannot be silently committed.");
        }

        [UnityTest]
        public IEnumerator MountedClockDraggedDownIntoFurnitureStopsLocallyAndCanReverse()
        {
            var room = project.ActiveRoom;
            var asset = FurnitureAsset.Browse.Single(value => value.CatalogueId == "ois.decor.wall-clock");
            var clock = FurnitureMount.OnFace(new FurnitureItem("blocked-clock",asset.Revision,default,0),room,2,4,1.8);
            var inside = room.Inside(); var axis = (inside[3] - inside[2]) * (1 / (inside[3] - inside[2]).Length);
            var center = inside[2] + axis * 4 + axis.Left * .36;
            var table = new FurnitureItem("wall-obstacle",FurnitureAsset.Table.Revision,center - room.Center,clock.Yaw,
                size:new FurnitureSize(2,.7,1.2));
            Assert.That(project.SetFurniture(project.Floor,table),Is.True,project.Status);
            Assert.That(project.SetFurniture(project.Floor,clock),Is.True,project.Status);
            yield return CatalogueImportTests.Until(() => project.FurnitureReady(clock.Id));
            preview.SelectFurniture(clock.Id); yield return null; yield return null;
            preview.enabled = false; // Fixed camera for exact wall-plane pointer comparisons.
            Vector2 from = VisiblePoint(clock);
            var ray = preview.Camera.ScreenPointToRay(from); ray.origin -= project.LevelOffset;
            var plane = new WallDragPlane(room.Id,2,inside[2],inside[3] - inside[2]);
            var start = WallPointerSolver.Intersect(new PointerRay3(new(ray.origin.x,ray.origin.y,ray.origin.z),
                new(ray.direction.x,ray.direction.y,ray.direction.z)),plane);
            Assert.That(start,Is.Not.Null);
            Vector2 below = preview.Camera.WorldToScreenPoint(project.LevelOffset + new Vector3((float)start.Point.X,
                (float)(start.Point.Y - 1.2),(float)start.Point.Z));
            yield return Drag(from,below);
            var stopped = project.Furniture(clock.Id);
            Assert.That(stopped.Mount.Edge,Is.EqualTo(clock.Mount.Edge));
            Assert.That(stopped.Mount.Offset,Is.EqualTo(clock.Mount.Offset).Within(.005),"Blocked downward movement must not search elsewhere along the wall.");
            Assert.That(stopped.Elevation,Is.GreaterThanOrEqualTo(table.Top - .002),"The clock must stop above the physical tabletop, including when the endpoint lies below it.");
            Assert.That(stopped.Elevation,Is.LessThan(clock.Elevation));
            Assert.That(project.Floor.Validate(),Is.Null);
            var reverseStart = VisiblePoint(stopped);
            var reverseRay = preview.Camera.ScreenPointToRay(reverseStart); reverseRay.origin -= project.LevelOffset;
            var reverseGrab = WallPointerSolver.Intersect(new PointerRay3(new(reverseRay.origin.x,reverseRay.origin.y,reverseRay.origin.z),
                new(reverseRay.direction.x,reverseRay.direction.y,reverseRay.direction.z)),plane);
            Assert.That(reverseGrab, Is.Not.Null);
            var up = preview.Camera.WorldToScreenPoint(project.LevelOffset + new Vector3((float)reverseGrab.Point.X,
                (float)(reverseGrab.Point.Y + .6),(float)reverseGrab.Point.Z));
            yield return Drag(reverseStart,up);
            Assert.That(project.Furniture(clock.Id).Mount.Offset,Is.EqualTo(clock.Mount.Offset).Within(.005));
            Assert.That(project.Furniture(clock.Id).Elevation,Is.GreaterThan(stopped.Elevation));
            project.Undo(false); Assert.That(project.Furniture(clock.Id).SameAs(stopped),Is.True);
            project.Undo(false); Assert.That(project.Furniture(clock.Id).SameAs(clock),Is.True);
            project.Undo(true); Assert.That(project.Furniture(clock.Id).SameAs(stopped),Is.True);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(),Is.True);
            Assert.That(project.Furniture(clock.Id).SameAs(stopped),Is.True);
        }

        [UnityTest]
        public IEnumerator WallDragChangesAlongPositionAndElevationOnItsOriginalFaceAndShowsVerticalGuides()
        {
            var asset = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.decor.floating-shelf");
            var item = FurnitureMount.OnFace(new FurnitureItem("mounted",asset.Revision,default,0),project.ActiveRoom,2,4,.9);
            Assert.That(project.SetFurniture(project.Floor,item),Is.True);
            yield return CatalogueImportTests.Until(() => project.FurnitureReady(item.Id));
            preview.SelectFurniture(item.Id); yield return null; yield return null;
            var from = VisiblePoint(item); var ray = preview.Camera.ScreenPointToRay(from); ray.origin -= project.LevelOffset;
            var inside = project.ActiveRoom.Inside(); var vector = inside[3] - inside[2];
            var plane = new WallDragPlane(project.ActiveRoom.Id,2,inside[2],vector);
            var start = WallPointerSolver.Intersect(new PointerRay3(new(ray.origin.x,ray.origin.y,ray.origin.z),new(ray.direction.x,ray.direction.y,ray.direction.z)),plane);
            Assert.That(start,Is.Not.Null);
            var axis = vector * (1 / vector.Length);
            var target = start.Point + new GeometryPoint3(axis.X * .45,.35,axis.Z * .45);
            yield return Drag(from,preview.Camera.WorldToScreenPoint(project.LevelOffset + new Vector3((float)target.X,(float)target.Y,(float)target.Z)));
            var moved = project.Furniture(item.Id);
            Assert.That(moved.Mount.Edge,Is.EqualTo(2));
            Assert.That(moved.Mount.Offset,Is.EqualTo(item.Mount.Offset + .45).Within(.015));
            Assert.That(moved.Elevation,Is.EqualTo(item.Elevation + .35).Within(.015));
            yield return null; yield return null;
            var captions = Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                .Where(label => label.name.StartsWith("Placement distance",StringComparison.Ordinal)).Select(label => label.text).ToArray();
            Assert.That(captions.Length,Is.GreaterThanOrEqualTo(2));
            Assert.That(captions.All(text => !text.Contains(" · ") && !text.Contains("Floor") && !text.Contains("Ceiling") && !text.Contains("Along")),Is.True);
            var guides = FurniturePlacementGuides.WallSegments(project.ActiveRoom,moved,project.Walls);
            Assert.That(guides.Select(guide => guide.Caption),Is.EqualTo(new[] { "Floor","Ceiling","Along wall","Along wall" }));
            Assert.That(guides[0].Distance,Is.EqualTo(moved.Elevation));
            Assert.That(guides[1].Distance,Is.EqualTo(project.State.Height - moved.Top));
            project.Undo(false); Assert.That(project.Furniture(item.Id).SameAs(item),Is.True);
        }

        [UnityTest]
        public IEnumerator ActualMountedDragRemountsToPointedWallWithIdentityAndOneUndo(
            [Values("ois.decor.wall-clock", "ois.decor.floating-shelf")] string catalogueId, [Values(0, 3)] int targetEdge)
        {
            var room = project.ActiveRoom;
            var asset = FurnitureAsset.Browse.Single(value => value.CatalogueId == catalogueId);
            var item = FurnitureMount.OnFace(new FurnitureItem("remount", asset.Revision, default, 0), room, 2, 4, 1.15);
            Assert.That(project.SetFurniture(project.Floor, item), Is.True, project.Status);
            FurnitureItem child = null;
            if (catalogueId.EndsWith("shelf", StringComparison.Ordinal))
            {
                child = project.ResolveFurnitureSupport(Small("shelf-decor", item.Center, .05), FurnitureSupports.Height(item, 0));
                Assert.That(child.Support?.ItemId, Is.EqualTo(item.Id));
                Assert.That(project.SetFurniture(project.Floor, child), Is.True, project.Status);
            }
            yield return CatalogueImportTests.Until(() => project.FurnitureReady(item.Id));
            preview.SetView(RoomView.Orbit); preview.ResetView(); preview.SelectFurniture(item.Id);
            preview.Navigate(new Vector2(targetEdge == 0 ? 720 : 0, -50), false);
            yield return null; yield return null; yield return null;
            preview.enabled = false;
            var before = project.Floor;
            Vector2 from = VisiblePoint(item);
            var inside = room.Inside();
            var ray = preview.Camera.ScreenPointToRay(from); ray.origin -= project.LevelOffset;
            var source = new WallDragPlane(room.Id, 2, inside[2], inside[3] - inside[2]);
            var grab = WallPointerSolver.Capture(new PointerRay3(new(ray.origin.x, ray.origin.y, ray.origin.z),
                new(ray.direction.x, ray.direction.y, ray.direction.z)), source, item.Mount.Offset, item.Elevation);
            Assert.That(grab, Is.Not.Null);
            var axis = inside[(targetEdge + 1) % inside.Length] - inside[targetEdge]; axis *= 1 / axis.Length;
            var target = inside[targetEdge] + axis * (4 + grab.AlongGrabOffset);
            Vector2 to = Screen(target, item.Elevation + grab.HeightGrabOffset);
            Assert.That(WallFacePicking.TryPick(project, preview, to, out var hit), Is.True);
            Assert.That(hit.Edge, Is.EqualTo(targetEdge), "The target must be the actual finite visible wall under the pointer.");
            yield return Drag(from, to);
            var moved = project.Furniture(item.Id);
            Assert.That(moved.Mount.Edge, Is.EqualTo(targetEdge));
            Assert.That(moved.Mount.Offset, Is.EqualTo(4).Within(.025));
            Assert.That(moved.Elevation, Is.EqualTo(item.Elevation).Within(.025));
            Assert.That(moved.Revision, Is.EqualTo(item.Revision));
            Assert.That(moved.Width, Is.EqualTo(item.Width));
            Assert.That(project.Floor.Validate(), Is.Null);
            if (child != null)
            {
                var decor = project.Furniture(child.Id);
                Assert.That(decor.Support.ItemId, Is.EqualTo(item.Id));
                Assert.That((decor.Center - moved.Center).Length, Is.EqualTo((child.Center - item.Center).Length).Within(1e-5));
                Assert.That(decor.Elevation - moved.Elevation, Is.EqualTo(child.Elevation - item.Elevation).Within(1e-5));
            }
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before), "The complete remount/support tree is one transaction.");
            project.Undo(true); Assert.That(project.Furniture(item.Id).SameAs(moved), Is.True);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(), Is.True);
            Assert.That(project.Furniture(item.Id).SameAs(moved), Is.True);
            if (child != null) Assert.That(project.Furniture(child.Id).Support.ItemId, Is.EqualTo(item.Id));
        }

        [Test]
        public void RemountAcquisitionRejectsCornerJitterAndRequiresDeliberateDifferentFaceEntry()
        {
            var intent = new WallRemountAcquisition();
            Assert.That(intent.Observe(2, 3, .02, 8, Vector2.zero, 3, 0), Is.False);
            Assert.That(intent.Observe(2, 3, .02, 8, Vector2.one * 100, 3, 1), Is.False);
            Assert.That(intent.Observe(2, 3, 2, 8, Vector2.zero, 3, 2), Is.False);
            Assert.That(intent.Observe(2, 0, 2, 8, Vector2.one * 100, 3, 2.01f), Is.False, "A different candidate starts a new acquisition.");
            Assert.That(intent.Observe(2, 0, 2, 8, Vector2.one * 101, 3, 2.02f), Is.False);
            Assert.That(intent.Observe(2, 0, 2, 8, Vector2.one * 101, 3, 2.08f), Is.True);
            Assert.That(intent.Observe(2, 2, 2, 8, Vector2.zero, 3, 3), Is.False);
            Assert.That(intent.Observe(2, 0, 2, 8, Vector2.one * 101, 3, 3.01f), Is.False, "Reversing back to the current wall clears pending intent.");
        }

        [UnityTest]
        public IEnumerator RealRotationHandleAcquiresAcrossZeroHoldsReleasesAndCommitsOneHistoryStep()
        {
            var item = new FurnitureItem("rotation",FurnitureAsset.Table.Revision,default,350,size:new FurnitureSize(1.2,.8,.52));
            Assert.That(project.SetFurniture(project.Floor,item),Is.True);
            preview.SetView(RoomView.Plan); preview.SelectFurniture(item.Id);
            yield return null; yield return null; yield return null;
            Assert.That(preview.Overlay.RotationHandlePoint.HasValue,Is.True);
            Vector2 from = preview.Overlay.RotationHandlePoint.Value;
            Assert.That(preview.TryFloorPoint(from,out var ground),Is.True);
            var pivot = MeasuredGeometry.World(project.ActiveRoom.Center + item.Center);
            int id = nextTouch++; Queue(id,TouchPhase.Began,from); yield return null; yield return null;
            foreach (var sample in new[] { (delta:8f,yaw:0f),(delta:15f,yaw:0f),(delta:20f,yaw:10f),(delta:40f,yaw:30f) })
            {
                Vector2 point = preview.Camera.WorldToScreenPoint(project.LevelOffset + pivot + Quaternion.Euler(0,sample.delta,0) * (ground - pivot));
                Queue(id,TouchPhase.Moved,point); yield return null; yield return null;
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(project.FurnitureTransform(item.Id).localEulerAngles.y,sample.yaw)),Is.LessThan(.1),"Sample " + sample.delta);
            }
            Vector2 end = preview.Camera.WorldToScreenPoint(project.LevelOffset + pivot + Quaternion.Euler(0,40,0) * (ground - pivot));
            Queue(id,TouchPhase.Ended,end); yield return null; yield return null;
            Assert.That(project.Furniture(item.Id).Yaw,Is.EqualTo(30).Within(.1));
            project.Undo(false); Assert.That(project.Furniture(item.Id).SameAs(item),Is.True);
            project.Undo(false); Assert.That(project.Furniture(item.Id),Is.Null,"One rotation gesture must add exactly one history step.");
        }

        [UnityTest]
        public IEnumerator SupportTreeMovesTogetherLockedChildPreventsDragAndPinchOrWalkNeverCommitsFurniture()
        {
            var table = new FurnitureItem("parent",FurnitureAsset.Table.Revision,default,0);
            var child = Small("child",default).AtHeight(table.Height,new FurnitureSupport(table.Id,0,table.Height));
            Assert.That(project.SetFurniture(project.Floor,table),Is.True);
            Assert.That(project.SetFurniture(project.Floor,child),Is.True);
            preview.SelectFurniture(table.Id); yield return null; yield return null;
            var from = VisiblePoint(table); var ray = preview.Camera.ScreenPointToRay(from);
            Assert.That(preview.TryFloorPoint(from,out var floor),Is.True);
            Vector2 target = preview.Camera.WorldToScreenPoint(project.LevelOffset + floor + new Vector3(.5f,0,0));
            yield return Drag(from,target);
            var moved = project.Furniture(table.Id); var movedChild = project.Furniture(child.Id);
            Assert.That(moved.Center.X,Is.EqualTo(.5).Within(.015));
            Assert.That((movedChild.Center - moved.Center).Length,Is.LessThan(1e-6));
            project.Undo(false); Assert.That(project.Furniture(table.Id).SameAs(table),Is.True); Assert.That(project.Furniture(child.Id).SameAs(child),Is.True);
            preview.SelectFurniture(table.Id); yield return null; yield return null;
            var beforePinch = project.Floor; from = VisiblePoint(table);
            int first = nextTouch++,second = nextTouch++;
            Queue(first,TouchPhase.Began,from); yield return null;
            Queue(first,TouchPhase.Moved,from + Vector2.right * 20 * preview.Overlay.SceneScale); yield return null;
            Vector2 other = from + Vector2.left * 35 * preview.Overlay.SceneScale;
            Queue(second,TouchPhase.Began,other); yield return null;
            Queue(first,TouchPhase.Moved,from + Vector2.right * 35 * preview.Overlay.SceneScale);
            Queue(second,TouchPhase.Moved,other - Vector2.right * 10 * preview.Overlay.SceneScale); yield return null;
            Queue(first,TouchPhase.Ended,from); Queue(second,TouchPhase.Ended,other); yield return null; yield return null;
            Assert.That(project.Floor,Is.SameAs(beforePinch));
            Assert.That(project.Furniture(table.Id).SameAs(table),Is.True); Assert.That(project.Furniture(child.Id).SameAs(child),Is.True);
            Assert.That(project.ToggleFurnitureLock(child.Id),Is.True);
            preview.SelectFurniture(table.Id); yield return null; yield return null;
            var beforeLocked = project.Floor;
            from = VisiblePoint(table); yield return Drag(from,from + Vector2.right * 50 * preview.Overlay.SceneScale);
            Assert.That(project.Floor,Is.SameAs(beforeLocked));
            project.Undo(false); Assert.That(project.Furniture(child.Id).Locked,Is.False,"Rejected drag adds no history step.");
            preview.SetView(RoomView.Walk); yield return null; yield return null;
            Assert.That(preview.View,Is.EqualTo(RoomView.Walk));
            var beforeWalk = project.Floor; Vector2 scene = preview.Camera.pixelRect.center;
            yield return Drag(scene,scene + Vector2.right * 25 * preview.Overlay.SceneScale);
            Assert.That(project.Floor,Is.SameAs(beforeWalk));
            preview.SetView(RoomView.Orbit);
        }

        [UnityTest]
        public IEnumerator GenericPlacementPrefersExistingSupportOrRequestedHeightThenValidFloor()
        {
            var table = new FurnitureItem("table",FurnitureAsset.Table.Revision,default,0);
            Assert.That(project.SetFurniture(project.Floor,table),Is.True);
            var item = Small("tiny",default,.05);
            var floor = project.ResolveFurnitureSupport(item);
            Assert.That(floor.Support,Is.Null,"A valid floor pose under the lower shelf must beat arbitrary highest-shelf placement.");
            var top = project.ResolveFurnitureSupport(item,table.Height);
            Assert.That(top.Support?.ItemId,Is.EqualTo(table.Id));
            Assert.That(project.ResolveFurnitureSupport(top).Support?.SurfaceIndex,Is.EqualTo(top.Support.SurfaceIndex));
            yield return null;
        }

        Vector2 Screen(PlanPoint point,double height) => preview.Camera.WorldToScreenPoint(project.LevelOffset + MeasuredGeometry.World(point,height));

        [UnityTest]
        public IEnumerator WalkPointerSelectsDragsAndUndoesWithoutChangingCameraMode()
        {
            var item = new FurnitureItem("walk-pointer-table", FurnitureAsset.Table.Revision, default, 0);
            Assert.That(project.SetFurniture(project.Floor, item), Is.True);
            preview.SetView(RoomView.Walk); yield return null; yield return null;
            var look = Quaternion.LookRotation(project.LevelOffset + new Vector3(0, .3f, 0) - preview.Camera.transform.position).eulerAngles;
            var angles = preview.Camera.transform.eulerAngles;
            preview.Navigate(new Vector2(Mathf.DeltaAngle(angles.y, look.y) / .16f,
                -Mathf.DeltaAngle(angles.x, look.x) / .14f), false);
            yield return null; yield return null;
            var cameraPosition = preview.Camera.transform.position; var cameraRotation = preview.Camera.transform.rotation;
            Vector2 press = VisiblePoint(item);
            int id = nextTouch++;
            Queue(id, TouchPhase.Began, press); yield return null; yield return null;
            Queue(id, TouchPhase.Ended, press); yield return null; yield return null;
            Assert.That(preview.FurnitureId, Is.EqualTo(item.Id), "Walk must allow actual pointer selection, not only programmatic selection.");
            var before = project.Floor;
            press = VisiblePoint(item);
            Assert.That(preview.TryFloorPoint(press, out var floor), Is.True);
            Vector2 end = preview.Camera.WorldToScreenPoint(project.LevelOffset + floor + new Vector3(.3f, 0, 0));
            yield return Drag(press, end);
            Assert.That(project.Furniture(item.Id).Center.X, Is.EqualTo(.3).Within(.015));
            Assert.That(project.Floor.Validate(), Is.Null);
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            Assert.That(preview.Camera.transform.position, Is.EqualTo(cameraPosition));
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, cameraRotation), Is.LessThan(.001));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
        }

        Vector2 VisiblePoint(FurnitureItem item)
        {
            var pose = FurnitureOccupancyGeometry.Pose(item,project.ActiveRoom.Center);
            foreach (var region in pose.Geometry.Regions.OrderByDescending(region => (region.MaxX - region.MinX) * (region.MaxZ - region.MinZ)))
            {
                // A supported decoration can occlude the shelf's central ray.
                // Test actual exposed occupied samples rather than forcing a
                // click through the child or treating one centre as the mesh.
                foreach (double u in new[] { .5, .2, .8 })
                foreach (double v in new[] { .5, .2, .8 })
                foreach (double height in new[] { .5, .25, .75 })
                {
                    var center = pose.WorldPoint(region.MinX + (region.MaxX - region.MinX) * u,
                        region.MinZ + (region.MaxZ - region.MinZ) * v);
                    var point = Screen(center,pose.Elevation + (region.Bottom + (region.Top - region.Bottom) * height) * pose.ScaleY);
                    if (preview.Overlay.IsInStage(point) && preview.HitFurniture(point)?.Id == item.Id) return point;
                }
            }
            Assert.Fail("No visible physical hit for " + item.Id); return default;
        }
        IEnumerator Drag(Vector2 from,Vector2 to)
        {
            Assert.That(preview.Overlay.IsInStage(from) && preview.Overlay.IsInStage(to),Is.True,"The actual gesture must remain inside the scene stage.");
            int id = nextTouch++; Queue(id,TouchPhase.Began,from); yield return null; yield return null;
            for (int step = 1; step <= 12; step++) { Queue(id,TouchPhase.Moved,Vector2.Lerp(from,to,step / 12f)); yield return null; }
            Queue(id,TouchPhase.Ended,to); yield return null; yield return null;
        }
        void Queue(int id,TouchPhase phase,Vector2 point) => InputSystem.QueueStateEvent(touch,new TouchState { touchId = id,phase = phase,position = point });
    }
}

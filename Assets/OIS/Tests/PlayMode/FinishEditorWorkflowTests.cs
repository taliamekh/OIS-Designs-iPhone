using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Ois.RoomPreview.Tests
{
    public sealed class FinishEditorWorkflowTests : CataloguePreferenceFixture
    {
        const string A = "finish-a", B = "finish-b";
        string folder;
        RoomSaveStore store;
        MeasuredProject project;
        RoomPreview preview;
        MeasuredOverlay overlay;
        Touchscreen touch;
        int touchId;

        [UnitySetUp] public IEnumerator OpenFinishWorkspace()
        {
            var settings = InputSystem.settings;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(), "ois-finish-editor-" + Guid.NewGuid().ToString("N"));
            store = new RoomSaveStore(folder);
            var trim = new TrimSpec(TrimProfile.Flat, .1, .015, "F2EBDD", FinishSheen.Matte);
            var precise = new RoomSurfaces(1.23456789, 23.456789, faces: new[] { new WallDecoration(3, trim: trim) });
            var roomA = new PlanRoom(A, "Kitchen", RoomShape.Rectangle, default, new RoomState(4, 4, 3), surfaces: precise);
            var roomB = new PlanRoom(B, "Living room", RoomShape.Rectangle, new(4 + RoomState.WallThickness, 0), new RoomState(4, 4, 3));
            var floor = new FloorPlan(new[] { roomA, roomB });
            Assert.That(floor.Validate(), Is.Null);
            Assert.That(floor.Walls().Single(wall => wall.Shared).Faces.Select(face => face.Room.Id), Is.EquivalentTo(new[] { A, B }));
            store.Save(new FloorHistory(floor), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview = Object.FindAnyObjectByType<RoomPreview>(); overlay = preview.Overlay;
            project.UseStore(store); overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return null;
            yield return Tap("Settings"); yield return Tap("Done"); yield return Tap("Open saved room");
        }

        [TearDown] public void CleanupFinishWorkspace()
        {
            if (overlay) overlay.enabled = false;
            var input = Object.FindAnyObjectByType<RoomInput>(); if (input) input.enabled = false;
            if (preview) preview.enabled = true;
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            if (project && project.IsOpen) project.Close(true);
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator MultipleTargetsKeepChoiceApplyStaysAndCancelRestoresOnlySinceLastCommit()
        {
            var before = project.Floor; var original = before.Rooms.Single(room => room.Id == A).Surfaces;
            yield return OpenWalls();
            yield return Tap("Colour C68E78");
            yield return Tap(Target(A, 1)); yield return Tap(Target(A, 2));
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
            Assert.That(overlay.IsFinishFaceSelected(A, 0) && overlay.IsFinishFaceSelected(A, 1) && overlay.IsFinishFaceSelected(A, 2), Is.True);
            yield return Tap("Finish Apply");
            Assert.That(overlay.FinishEditorOpen, Is.True, "Apply retains the coherent finish editor.");
            var committed = project.Floor;
            foreach (int edge in new[] { 0, 1, 2 }) Assert.That(Room(A).Surfaces.Wall(edge).Colour, Is.EqualTo("C68E78"));
            Assert.That(Room(A).Surfaces.Repeat, Is.EqualTo(original.Repeat)); Assert.That(Room(A).Surfaces.Angle, Is.EqualTo(original.Angle));
            Assert.That(Room(A).Surfaces.Faces.Single(face => face.Edge == 3).Wall, Is.Null);
            Assert.That(Room(B).Surfaces, Is.Null);
            yield return Tap("Colour 7395A1"); yield return Tap(Target(B, 3));
            Assert.That(project.Floor, Is.SameAs(committed), "A second preview must not publish early.");
            yield return Tap("Finish Cancel");
            Assert.That(overlay.FinishEditorOpen, Is.False); Assert.That(project.Floor, Is.SameAs(committed));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False, "All selected faces were one history step.");
            project.Undo(true); Assert.That(project.Floor, Is.SameAs(committed));
            Assert.That(project.Save(), Is.True); string saved = File.ReadAllText(Path.Combine(folder, "room.json"));
            Assert.That(project.Close() && project.OpenSaved(), Is.True);
            Assert.That(Room(A).Surfaces.Wall(1).Colour, Is.EqualTo("C68E78")); Assert.That(Room(B).Surfaces, Is.Null);
            Assert.That(File.ReadAllText(Path.Combine(folder, "room.json")), Is.EqualTo(saved));
        }

        [UnityTest]
        public IEnumerator WholeRoomDoneCommitsOnceClosesAndRemovesLegacyUnderlyingPaintTargets()
        {
            var before = project.Floor;
            yield return OpenWalls();
            foreach (string obsolete in new[] { "Wall colour wheel", "Wall HEX", "Choose wall face", "Choose wall material",
                "Next wall sheen", "Apply to this wall", "Apply to room" })
                Assert.That(GameObject.Find(obsolete), Is.Null, obsolete + " must not remain an active underlying hit target.");
            Assert.That(Object.FindObjectsByType<Button>().Any(button => button.name.StartsWith("Recent #", StringComparison.Ordinal)), Is.False);
            var root = GameObject.Find("Material colour picker");
            Assert.That(root.GetComponent<Graphic>(), Is.Null, "The full-safe-area picker root must not block scene picking.");
            var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
            var sheet = GameObject.Find("Material sheet").GetComponent<RectTransform>();
            Assert.That(sheet.rect.height, Is.LessThanOrEqualTo(safe.rect.height * .70f + .1f));
            Assert.That(overlay.TryPickFinishTarget(PhoneLayoutTests.BoundsInWindow(Button("Finish Apply").transform).center), Is.False,
                "A real sheet control must block wall picking underneath it.");
            yield return Tap("Category Paint"); yield return Tap(SurfaceLibrary.Name(WallMaterial.Limewash));
            yield return Tap("Finish whole room"); yield return Tap("Finish Done");
            Assert.That(overlay.FinishEditorOpen, Is.False);
            for (int edge = 0; edge < 4; edge++) Assert.That(Room(A).Surfaces.Wall(edge).Material, Is.EqualTo(WallMaterial.Limewash));
            Assert.That(Room(B).Surfaces, Is.Null, "Whole room has explicit room-side scope; a shared opposite face is independent.");
            Assert.That(Room(A).Interior.Finish, Is.EqualTo(before.Rooms[0].Interior.Finish));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
        }

        [UnityTest]
        public IEnumerator WholeRoomFinishScopePreservesCutawayAndCameraPose()
        {
            preview.SetView(RoomView.Orbit); preview.ResetView(); project.SetCutaway(true);
            yield return null; yield return null;
            yield return OpenWalls(); yield return null; yield return null;
            bool[] visible = project.Walls.Select(project.SurfaceWallVisible).ToArray();
            Assert.That(visible.Any(value => !value),Is.True,"The reproduction needs a real cut-away wall.");
            var position = preview.Camera.transform.position; var rotation = preview.Camera.transform.rotation;
            float fov = preview.Camera.fieldOfView;
            yield return Tap("Finish whole room"); yield return null; yield return null;
            Assert.That(project.Walls.Select(project.SurfaceWallVisible).ToArray(),Is.EqualTo(visible),
                "Whole room targets coating faces and must not raise cut-away walls.");
            Assert.That(Vector3.Distance(preview.Camera.transform.position,position),Is.LessThan(1e-5));
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation,rotation),Is.LessThan(.001));
            Assert.That(preview.Camera.fieldOfView,Is.EqualTo(fov));
            yield return Tap("Finish Cancel");
        }

        [UnityTest]
        public IEnumerator UnchangedDoneAndCancelledChoicePreserveExactBytesAndInheritedFaceRepresentation()
        {
            var before = project.Floor; byte[] bytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return OpenWalls(); yield return Tap("Finish Done");
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.Dirty, Is.False); Assert.That(project.CanUndo, Is.False);
            yield return OpenWalls(); yield return Tap("Colour EBC968"); yield return Tap(Target(A, 3));
            yield return Tap("Finish Cancel");
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.Dirty, Is.False);
            Assert.That(Room(A).Surfaces.Faces.Single().Wall, Is.Null);
            Assert.That(Room(A).Surfaces.Repeat, Is.EqualTo(1.23456789)); Assert.That(Room(A).Surfaces.Angle, Is.EqualTo(23.456789));
            Assert.That(project.Save(), Is.True);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(bytes));
        }

        // This is deliberately the real RoomInput/InputSystem route. The Core
        // integration hook must select before the generic material camera route.
        [UnityTest]
        public IEnumerator Actual3DTouchSelectsBothReversedSharedFacesWithoutChangingRoomOrCamera()
        {
            var before = project.Floor; string active = project.ActiveRoom.Id;
            if (preview.View != RoomView.Orbit) yield return Tap("3D");
            project.SetCutaway(false);
            yield return OpenWalls(); yield return Tap("Colour EBC968");
            preview.enabled = false;
            var shared = project.Walls.Single(wall => wall.Shared);
            var faceA = shared.Faces.Single(face => face.Room.Id == A);
            var faceB = shared.Faces.Single(face => face.Room.Id == B);
            Assert.That(faceA.Forward, Is.Not.EqualTo(faceB.Forward));
            foreach (var face in new[] { faceA, faceB })
            {
                Vector2 point = PoseToFace(face.Room, face.Edge);
                Assert.That(WallFacePicking.TryPick(project, preview, point, out var picked), Is.True);
                Assert.That(picked.RoomId, Is.EqualTo(face.Room.Id)); Assert.That(picked.Edge, Is.EqualTo(face.Edge));
                Assert.That(UiHits(point), Is.Empty, "The exposed stage must remain available beside the finish sheet.");
                Vector3 position = preview.Camera.transform.position; Quaternion rotation = preview.Camera.transform.rotation;
                yield return TouchAt(point);
                Assert.That(overlay.IsFinishFaceSelected(face.Room.Id, face.Edge), Is.True, "The real touch route must toggle this exact room-side identity.");
                Assert.That(preview.Camera.transform.position, Is.EqualTo(position)); Assert.That(preview.Camera.transform.rotation, Is.EqualTo(rotation));
                Assert.That(project.ActiveRoom.Id, Is.EqualTo(active), "Finish selection does not borrow room/geometric-wall selection.");
                Assert.That(project.Floor, Is.SameAs(before));
            }
            yield return Tap("Finish Done");
            Assert.That(Room(A).Surfaces.Wall(faceA.Edge).Colour, Is.EqualTo("EBC968"));
            Assert.That(Room(B).Surfaces.Wall(faceB.Edge).Colour, Is.EqualTo("EBC968"));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
        }

        [UnityTest]
        public IEnumerator PreviewBasisSurvivesRoomFocusButRejectsDifferentLevelWithoutPublishing()
        {
            var before = project.Floor; var edit = project.BeginSurfacePreview();
            var targets = new[] { new SurfaceWallTarget(A, 1), new SurfaceWallTarget(B, 3) };
            var coating = new WallCoating(WallMaterial.Brick, "C68E78", FinishSheen.Matte);
            Assert.That(project.PreviewSurfaceWalls(edit, targets, coating), Is.True);
            Assert.That(project.SelectRoom(B), Is.True);
            Assert.That(project.PreviewSurfaceWalls(edit, targets, coating), Is.True, "The transaction is keyed to level/floor, not mutable active-room focus.");
            Assert.That(edit.DraftFloor.Rooms.Single(room => room.Id == A).Surfaces.Wall(1).SameAs(coating), Is.True);
            project.CancelSurfacePreview(edit);
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
            edit = project.BeginSurfacePreview();
            Assert.That(project.PreviewSurfaceWalls(edit, targets, coating), Is.True);
            Assert.That(project.AddLevel("Upper", 3.5, default, FloorPlan.FromMeasured(new RoomState(4, 4, 3))), Is.True);
            var upper = project.Floor;
            Assert.That(edit.Closed, Is.True);
            Assert.That(project.PreviewSurfaceWalls(edit, targets, coating), Is.False);
            Assert.That(project.CommitSurfacePreview(edit), Is.False); Assert.That(project.Floor, Is.SameAs(upper));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FloorMaterialPreviewRemainsIndependentAndUsesItsExistingCommitRoute()
        {
            var before = project.Floor;
            yield return Tap("More"); yield return Tap("Surfaces"); yield return Tap("Flooring");
            yield return Tap("Choose floor material"); yield return Tap(SurfaceLibrary.Name(FloorFinish.Cork));
            yield return Tap("Done");
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
            yield return Tap("Apply floor layout");
            Assert.That(Room(A).Interior.Finish, Is.EqualTo(FloorFinish.Cork));
            Assert.That(Room(A).Surfaces.Angle, Is.EqualTo(before.Rooms[0].Surfaces.Angle));
            Assert.That(Room(A).Surfaces.Repeat, Is.EqualTo(SurfaceLibrary.Repeat(FloorFinish.Cork)));
            Assert.That(Room(A).Surfaces.Faces.Single().Trim.SameAs(before.Rooms[0].Surfaces.Faces.Single().Trim), Is.True);
            Assert.That(Room(A).Surfaces.Faces.Single().Wall, Is.Null);
            Assert.That(Room(B).Surfaces, Is.Null); Assert.That(overlay.FinishEditorOpen, Is.False);
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
        }

        IEnumerator OpenWalls()
        {
            yield return Tap("More"); yield return Tap("Surfaces"); yield return Tap("Walls");
            Assert.That(overlay.FinishEditorOpen, Is.True);
            Assert.That(Button("Finish Apply") && Button("Finish Done") && Button("Finish Cancel"), Is.True);
        }
        PlanRoom Room(string id) => project.Floor.Rooms.Single(room => room.Id == id);
        static string Target(string room, int edge) => "Finish target " + new SurfaceWallTarget(room, edge).StableId;
        static Button Button(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(button => button.name == name);
        IEnumerator Tap(string name)
        {
            var target = Button(name); Assert.That(target, Is.Not.Null, name); Assert.That(target.IsInteractable(), Is.True, name);
            var scrolling = target.GetComponentsInParent<ScrollRect>().Reverse().ToArray();
            for (int i = 0; i < scrolling.Length; i++)
            {
                Canvas.ForceUpdateCanvases();
                PhoneLayout.Reveal(scrolling[i], i + 1 < scrolling.Length ? scrolling[i + 1].viewport : target.GetComponent<RectTransform>());
                if (scrolling[i].horizontal)
                {
                    var view = scrolling[i].viewport;
                    var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(view, target.transform);
                    float overflow = scrolling[i].content.rect.width - view.rect.width;
                    if (overflow > 0)
                    {
                        float shift = bounds.min.x < view.rect.xMin + 4 ? view.rect.xMin + 4 - bounds.min.x :
                            Mathf.Min(0, view.rect.xMax - 4 - bounds.max.x);
                        scrolling[i].StopMovement();
                        scrolling[i].horizontalNormalizedPosition = Mathf.Clamp01(scrolling[i].horizontalNormalizedPosition - shift / overflow);
                    }
                }
            }
            yield return null; Canvas.ForceUpdateCanvases();
            Vector2 point = PhoneLayoutTests.BoundsInWindow(target.transform).center;
            var hit = UiHits(point).FirstOrDefault().gameObject;
            Assert.That(hit && (hit == target.gameObject || hit.transform.IsChildOf(target.transform)), Is.True, name + " must receive the actual top raycast.");
            yield return TouchAt(point);
        }
        IEnumerator TouchAt(Vector2 point)
        {
            int id = ++touchId;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = TouchPhase.Began, position = point });
            yield return null; yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = TouchPhase.Ended, position = point });
            yield return null; yield return null;
        }
        static List<RaycastResult> UiHits(Vector2 point)
        {
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits); return hits;
        }
        Vector2 PoseToFace(PlanRoom room, int edge)
        {
            var inside = room.Inside(); var a = inside[edge]; var b = inside[(edge + 1) % inside.Length];
            var axis = (b - a) * (1 / (b - a).Length); var normal = axis.Left;
            var point = (a + b) * .5;
            Vector3 target = project.LevelOffset + new Vector3((float)point.X, 1.5f, (float)point.Z);
            Vector3 eye = target + new Vector3((float)normal.X * 1.2f, 0, (float)normal.Z * 1.2f);
            var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, safe.TransformPoint(new Vector3(safe.rect.center.x, safe.rect.yMax - 140)));
            var camera = preview.Camera; camera.orthographic = false; camera.fieldOfView = 60; camera.nearClipPlane = .02f;
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
            var ray = camera.ScreenPointToRay(screen);
            camera.transform.rotation = Quaternion.FromToRotation(ray.direction, (target - eye).normalized) * camera.transform.rotation;
            project.UpdateShell(RoomView.Orbit, eye);
            return screen;
        }
    }
}

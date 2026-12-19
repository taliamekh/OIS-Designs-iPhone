using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Ois.Rooms;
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
    // Core owns execution. This scene fixture uses only an isolated house store
    // and real queued UI/scene touches; it never connects a Remote session.
    public sealed class CeilingAndOpeningCancelWorkflowTests : CataloguePreferenceFixture
    {
        const string Upper = "ceiling-upper", Ground = "ceiling-ground", A = "ceiling-a", B = "ceiling-b";
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        string folder;
        RoomSaveStore store;
        MeasuredProject project;
        RoomPreview preview;
        MeasuredOverlay overlay;
        Touchscreen touch;
        int touchId = 24000;
        string SavePath => Path.Combine(folder, "room.json");

        [UnitySetUp]
        public IEnumerator OpenIsolatedHouse()
        {
            var settings = InputSystem.settings;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            touch = InputSystem.AddDevice<Touchscreen>();
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            folder = Path.Combine(Path.GetTempPath(), "ois-ceiling-opening-cancel-" + Guid.NewGuid().ToString("N"));
            store = new RoomSaveStore(folder);
            var trim = new TrimSpec(TrimProfile.Flat, .10, .015, "F2EBDD", FinishSheen.Matte);
            var wall = new WallCoating(WallMaterial.Brick, "AEB9A0", FinishSheen.Matte);
            var precise = new RoomSurfaces(1.23456789, 23.456789, trim, new[] { new WallDecoration(1, wall) });
            var roomA = new PlanRoom(A, "Ceiling kitchen", RoomShape.Rectangle, default,
                new RoomState(5, 5, 3).WithFinish(FloorFinish.Walnut), surfaces: precise);
            var roomB = new PlanRoom(B, "Ceiling living room", RoomShape.Rectangle, new(5 + RoomState.WallThickness, 0),
                new RoomState(5, 5, 3), surfaces: new RoomSurfaces(ceiling: new WallCoating(WallMaterial.Plaster, "7395A1", FinishSheen.Matte)));
            var upper = new FloorPlan(new[] { roomA, roomB });
            var ground = new FloorPlan(new[]
            {
                new PlanRoom("ceiling-ground-a", "Ground study", RoomShape.Rectangle, default, new RoomState(4, 4, 2.8),
                    surfaces: new RoomSurfaces(ceiling: new WallCoating(WallMaterial.Limewash, "EBC968", FinishSheen.Satin))),
                new PlanRoom("ceiling-ground-b", "Ground hall", RoomShape.Rectangle, new(4 + RoomState.WallThickness, 0), new RoomState(4, 4, 2.8))
            });
            Assert.That(upper.Validate(), Is.Null); Assert.That(ground.Validate(), Is.Null);
            store.SaveHouse(new[]
            {
                new LevelHistory(new MeasuredLevel(Ground, "Ground", 0, new(-.7, .4), ground)),
                new LevelHistory(new MeasuredLevel(Upper, "Upper", 3.15, new(1.4, -.6), upper))
            }, Upper, 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview = Object.FindAnyObjectByType<RoomPreview>(); overlay = preview.Overlay;
            project.UseStore(store); overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return null;
            yield return Tap("Settings"); yield return Tap("Done"); yield return Tap("Open saved room");
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(Upper));
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(A));
            Assert.That(project.CanUndo || project.CanRedo || project.Dirty, Is.False);
        }

        [TearDown]
        public void ReleaseIsolatedHouse()
        {
            if (overlay) overlay.enabled = false;
            var input = Object.FindAnyObjectByType<RoomInput>(); if (input) input.enabled = false;
            if (preview) preview.enabled = true;
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            if (project && project.IsOpen) project.Close(true);
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator CeilingPreviewCancelApplyDoneUndoRedoAndExactReopenStayRoomAndLevelScoped()
        {
            var before = project.Floor; var original = Room(A).Surfaces;
            var other = Room(B); var ground = Level(Ground).Plan;
            byte[] originalBytes = File.ReadAllBytes(SavePath);
            Assert.That(original.Ceiling, Is.Null, "A legacy inherited ceiling must remain optional until intentionally changed.");
            yield return OpenCeiling(); yield return Tap("Ceiling Done");
            AssertClean(before); CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(SavePath));

            yield return OpenCeiling();
            yield return ChooseCeiling("C68E78", WallMaterial.Limewash, changeSheen: true);
            var edit = (MeasuredProject.SurfacePreview)typeof(MeasuredOverlay).GetField("surfacePreview", Private).GetValue(overlay);
            Assert.That(edit.Surfaces.Ceiling.SameAs(new WallCoating(WallMaterial.Limewash, "C68E78", FinishSheen.Satin)), Is.True);
            Assert.That(CeilingRenderer(A).sharedMaterial.name, Does.Contain("C68E78"), "The geometry must actually show the uncommitted preview.");
            AssertClean(before);
            Assert.That(Room(B), Is.SameAs(other)); Assert.That(Level(Ground).Plan, Is.SameAs(ground));
            yield return Tap("Ceiling Cancel");
            Assert.That(overlay.MaterialPickerOpen, Is.False); AssertClean(before);
            Assert.That(Room(A).Surfaces.Ceiling, Is.Null);
            Assert.That(CeilingRenderer(A).sharedMaterial.name, Does.Not.Contain("C68E78"));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(SavePath));

            yield return OpenCeiling(); yield return ChooseCeiling("C68E78", WallMaterial.Limewash, changeSheen: true);
            yield return Tap("Ceiling Apply");
            var committed = project.Floor;
            var coating = new WallCoating(WallMaterial.Limewash, "C68E78", FinishSheen.Satin);
            Assert.That(committed, Is.Not.SameAs(before)); Assert.That(project.Dirty && project.CanUndo, Is.True);
            Assert.That(overlay.MaterialPickerOpen, Is.True, "Apply retains the current compact editor.");
            Assert.That(Room(A).Surfaces.Ceiling.SameAs(coating), Is.True);
            AssertOtherSurfacesUnchanged(original);
            Assert.That(Room(B), Is.SameAs(other)); Assert.That(Level(Ground).Plan, Is.SameAs(ground));
            yield return Tap("Ceiling Apply");
            Assert.That(project.Floor, Is.SameAs(committed), "An unchanged Apply cannot add a second history entry.");
            yield return Tap("Colour 7395A1"); yield return Tap("Ceiling Cancel");
            Assert.That(project.Floor, Is.SameAs(committed), "Cancel rolls back only the preview since the last Apply.");
            Assert.That(Room(A).Surfaces.Ceiling.SameAs(coating), Is.True);
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
            project.Undo(true); Assert.That(project.Floor, Is.SameAs(committed)); Assert.That(project.CanRedo, Is.False);
            Assert.That(project.Save(), Is.True, project.Status);
            byte[] saved = File.ReadAllBytes(SavePath);
            Assert.That(project.Close() && project.OpenSaved(), Is.True, project.Status);
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(Upper)); Assert.That(Room(A).Surfaces.Ceiling.SameAs(coating), Is.True);
            Assert.That(Room(B).Surfaces.Ceiling.Colour, Is.EqualTo("7395A1"));
            Assert.That(Level(Ground).Plan.Rooms[0].Surfaces.Ceiling.Colour, Is.EqualTo("EBC968"));
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(SavePath));
            var reopened = project.Floor;
            yield return OpenCeiling(); yield return Tap("Ceiling Done");
            Assert.That(project.Floor, Is.SameAs(reopened)); Assert.That(project.Dirty, Is.False);
            Assert.That(project.CanUndo && !project.CanRedo, Is.True, "No-op Done preserves the existing history branch.");
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(SavePath));

            yield return Tap("More"); yield return Tap("Surfaces"); yield return Tap("Walls");
            yield return Tap("Colour EBC968"); yield return Tap("Finish whole room"); yield return Tap("Finish Done");
            Assert.That(Room(A).Surfaces.Ceiling.SameAs(coating), Is.True, "Whole-room WALL scope must not repaint the ceiling.");
            Assert.That(Room(A).Interior.Finish, Is.EqualTo(FloorFinish.Walnut));
            Assert.That(Room(A).Surfaces.Repeat, Is.EqualTo(original.Repeat)); Assert.That(Room(A).Surfaces.Angle, Is.EqualTo(original.Angle));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(reopened));
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(SavePath));
        }

        [UnityTest]
        public IEnumerator ExplicitRoomAndLevelChangesRetainIndependentCeilingFinishes()
        {
            var upperBefore = project.Floor; var a = Room(A);
            Assert.That(project.SelectRoom(B), Is.True);
            yield return OpenCeiling(); yield return Tap("Colour C68E78"); yield return Tap("Ceiling Done");
            var upperAfter = project.Floor;
            Assert.That(Room(B).Surfaces.Ceiling.Colour, Is.EqualTo("C68E78")); Assert.That(Room(A), Is.SameAs(a));
            Assert.That(project.SelectLevel(Ground), Is.True);
            var groundBefore = project.Floor; string groundRoom = project.ActiveRoom.Id;
            yield return OpenCeiling(); yield return Tap("Colour AEB9A0"); yield return Tap("Ceiling Done");
            Assert.That(project.ActiveRoom.Id, Is.EqualTo(groundRoom));
            Assert.That(project.ActiveRoom.Surfaces.Ceiling.Colour, Is.EqualTo("AEB9A0"));
            Assert.That(project.Floor.Rooms.Single(room => room.Id == "ceiling-ground-b").Surfaces, Is.Null);
            Assert.That(Level(Upper).Plan, Is.SameAs(upperAfter));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(groundBefore)); Assert.That(project.CanUndo, Is.False);
            project.Undo(true);
            Assert.That(project.ActiveRoom.Surfaces.Ceiling.Colour, Is.EqualTo("AEB9A0"));
            Assert.That(project.SelectLevel(Upper), Is.True);
            Assert.That(project.Floor, Is.SameAs(upperAfter));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(upperBefore)); Assert.That(project.CanUndo, Is.False);
            project.Undo(true);
            Assert.That(Room(B).Surfaces.Ceiling.Colour, Is.EqualTo("C68E78"));
            Assert.That(Level(Ground).Plan.Rooms[0].Surfaces.Ceiling.Colour, Is.EqualTo("AEB9A0"));
            Assert.That(project.Save(), Is.True, project.Status);
            byte[] saved = File.ReadAllBytes(SavePath);
            Assert.That(project.Close() && project.OpenSaved(), Is.True, project.Status);
            Assert.That(Room(B).Surfaces.Ceiling.Colour, Is.EqualTo("C68E78"));
            Assert.That(Level(Ground).Plan.Rooms[0].Surfaces.Ceiling.Colour, Is.EqualTo("AEB9A0"));
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(SavePath));
        }

        [UnityTest]
        public IEnumerator HiddenCeilingMenuKeepsFreeOrPlanCameraAndCutaways([Values(RoomView.Orbit, RoomView.Plan)] RoomView view)
        {
            preview.SetView(view); project.SetCutaway(true); yield return null; yield return null;
            var before = project.Floor;
            var pose = CaptureCamera();
            bool[] visible = project.Walls.Select(project.SurfaceWallVisible).ToArray();
            Assert.That(CeilingRenderer(A).gameObject.activeInHierarchy, Is.False);
            yield return OpenCeiling();
            Assert.That(overlay.MaterialPickerOpen, Is.True);
            AssertCamera(pose);
            CollectionAssert.AreEqual(visible, project.Walls.Select(project.SurfaceWallVisible).ToArray());
            Assert.That(CeilingRenderer(A).gameObject.activeInHierarchy, Is.False, "An accessible menu target must not raise the hidden roof.");
            yield return Tap("Colour AEB9A0");
            AssertCamera(pose); AssertClean(before);
            CollectionAssert.AreEqual(visible, project.Walls.Select(project.SurfaceWallVisible).ToArray());
            yield return Tap("Ceiling Cancel"); AssertCamera(pose); AssertClean(before);
        }

        [UnityTest]
        public IEnumerator RealVisibleWalkCeilingTouchOpensTheCeilingMaterialWorkflow()
        {
            preview.SetView(RoomView.Walk); yield return null; yield return null;
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk), project.Status);
            preview.enabled = false; // Hold a real inside inspection ray, as in existing wall-pick fixtures.
            var room = Room(A); var before = project.Floor;
            var target = new Vector3((float)room.Center.X, (float)room.Interior.Height, (float)room.Center.Z);
            var eye = target + new Vector3(0, -1.45f, -.35f);
            Vector2 point = PoseStageRay(target, eye);
            var ceiling = CeilingRenderer(A);
            Assert.That(ceiling.enabled && ceiling.gameObject.activeInHierarchy, Is.True);
            Assert.That(GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(preview.Camera), ceiling.bounds), Is.True);
            var ray = preview.Camera.ScreenPointToRay(point);
            var plane = new Plane(Vector3.down, project.LevelOffset + target);
            Assert.That(plane.Raycast(ray, out float distance), Is.True);
            Assert.That(Vector3.Distance(ray.GetPoint(distance), project.LevelOffset + target), Is.LessThan(.001f));
            Assert.That(UiHits(point), Is.Empty);
            var pose = CaptureCamera();
            yield return TouchAt(point);
            Assert.That(GameObject.Find("Surface toolbar"), Is.Not.Null, "The actual scene touch must open the surface context.");
            Assert.That((int)typeof(MeasuredOverlay).GetField("surfaceContextEdge", Private).GetValue(overlay), Is.EqualTo(-3),
                "An upward inside ray must select the ceiling rather than the floor or a wall.");
            yield return Tap("Material & colour");
            Assert.That(Button("Ceiling Apply") && Button("Ceiling Done") && Button("Ceiling Cancel"), Is.True);
            AssertCamera(pose); AssertClean(before);
            yield return Tap("Colour AEB9A0");
            Assert.That(CeilingRenderer(A).sharedMaterial.name, Does.Contain("AEB9A0")); AssertClean(before);
            yield return Tap("Ceiling Cancel"); AssertCamera(pose); AssertClean(before);
        }

        [UnityTest]
        public IEnumerator VisibleCancelDiscardsOnlyProvisionalOpeningAndKeepsAHistoryAndExactReopen([Values(false, true)] bool window)
        {
            preview.SetView(RoomView.Orbit); project.SetCutaway(false); yield return null; yield return null;
            preview.enabled = false;
            var initial = project.Floor; var ground = Level(Ground).Plan;
            byte[] initialBytes = File.ReadAllBytes(SavePath); string initialGeometry = GeometrySignature();
            yield return OpenAddition(window, -1.2f);
            string abandoned = overlay.OpeningProposal.Id;
            AssertClean(initial); CheckCancelReachable();
            yield return Tap("Cancel opening addition");
            AssertNoOpeningPreview(abandoned); AssertClean(initial);
            Assert.That(GeometrySignature(), Is.EqualTo(initialGeometry), "Untouched cancel restores the real wall mesh, pane/frame and cut geometry.");
            CollectionAssert.AreEqual(initialBytes, File.ReadAllBytes(SavePath));

            yield return OpenAddition(window, -1.2f);
            string a = overlay.OpeningProposal.Id;
            yield return Tap("Commit opening");
            var withA = project.Floor;
            Assert.That(withA.Openings.Single().Id, Is.EqualTo(a));
            Assert.That(project.CanUndo, Is.True); Assert.That(project.Save(), Is.True, project.Status);
            byte[] savedA = File.ReadAllBytes(SavePath); string withAGeometry = GeometrySignature();
            yield return OpenAddition(window, 1.2f);
            string b = overlay.OpeningProposal.Id;
            Assert.That(b, Is.Not.EqualTo(a)); Assert.That(project.Floor, Is.SameAs(withA));
            Assert.That(project.Dirty, Is.False, "Starting B must not dirty already saved A.");
            CheckCancelReachable(); yield return Tap("Cancel opening addition");
            AssertNoOpeningPreview(b); Assert.That(project.Floor, Is.SameAs(withA), "Cancel must not perform a blind Undo of A.");
            Assert.That(project.Floor.Openings.Select(opening => opening.Id), Is.EqualTo(new[] { a }));
            Assert.That(project.Dirty, Is.False); Assert.That(project.CanUndo && !project.CanRedo, Is.True);
            Assert.That(GeometrySignature(), Is.EqualTo(withAGeometry), "No transient B hole, leaf, glazing or frame may remain.");
            Assert.That(Level(Ground).Plan, Is.SameAs(ground));
            CollectionAssert.AreEqual(savedA, File.ReadAllBytes(SavePath));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(initial));
            Assert.That(project.CanUndo, Is.False, "Untouched additions cannot add history steps.");
            project.Undo(true); Assert.That(project.Floor, Is.SameAs(withA)); Assert.That(project.CanRedo, Is.False);
            Assert.That(project.Save(), Is.True, project.Status);
            byte[] saved = File.ReadAllBytes(SavePath);
            Assert.That(project.Close() && project.OpenSaved(), Is.True, project.Status);
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(Upper));
            Assert.That(project.Floor.Openings.Select(opening => opening.Id), Is.EqualTo(new[] { a }));
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(SavePath));
            Assert.That(Level(Ground).Plan.Openings, Is.Empty);
        }

        IEnumerator OpenCeiling()
        {
            yield return Tap("More"); yield return Tap("Surfaces"); yield return Tap("Ceiling");
            Assert.That(Button("Ceiling Apply") && Button("Ceiling Done") && Button("Ceiling Cancel"), Is.True);
            var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
            var sheet = GameObject.Find("Material sheet").GetComponent<RectTransform>();
            Assert.That(sheet.rect.height, Is.LessThanOrEqualTo(safe.rect.height * .70f + .1f));
            Assert.That(GameObject.Find("Material colour picker").GetComponent<Graphic>(), Is.Null);
        }
        IEnumerator ChooseCeiling(string hex, WallMaterial material, bool changeSheen)
        {
            yield return Tap("Category Paint"); yield return Tap(SurfaceLibrary.Name(material));
            if (changeSheen) yield return Tap("Wall finish sheen");
            yield return Tap("Category Colours"); yield return Tap("Colour " + hex);
        }
        IEnumerator OpenAddition(bool window, float x)
        {
            Vector2 point = PoseStageRay(new Vector3(x, 1.45f, 2.5f), new Vector3(0, 1.45f, -.5f));
            Assert.That(UiHits(point), Is.Empty); yield return TouchAt(point);
            yield return Tap("Opening"); yield return Tap(window ? "Add window" : "Add door");
            yield return Tap(window ? "Opening choice Window window.fixed" : "Opening choice SingleSwing door.plain");
            Assert.That(overlay.OpeningProposal, Is.Not.Null); Assert.That(Button("Commit opening").IsInteractable(), Is.True);
            Assert.That(overlay.OpeningProposal.RoomId, Is.EqualTo(A));
        }
        void CheckCancelReachable()
        {
            var button = Button("Cancel opening addition"); Assert.That(button && button.IsInteractable(), Is.True);
            Rect bounds = PhoneLayoutTests.BoundsInWindow(button.transform);
            Rect safe = PhoneLayoutTests.BoundsInWindow(GameObject.Find("Safe area").transform);
            Assert.That(bounds.width, Is.GreaterThanOrEqualTo(44 * overlay.SceneScale - .1f));
            Assert.That(bounds.height, Is.GreaterThanOrEqualTo(44 * overlay.SceneScale - .1f));
            Assert.That(safe.Contains(bounds.min + Vector2.one) && safe.Contains(bounds.max - Vector2.one), Is.True);
        }
        void AssertNoOpeningPreview(string id)
        {
            Assert.That(overlay.OpeningProposal, Is.Null); Assert.That(overlay.OpeningEditorActive, Is.False);
            Assert.That(typeof(MeasuredProject).GetField("activeOpeningPreview", Private).GetValue(project), Is.Null);
            Assert.That(GameObject.Find("Invalid opening proposal " + id), Is.Null);
            Assert.That(project.Walls.SelectMany(wall => wall.Cuts).Any(cut => cut.Opening.Id == id), Is.False);
        }
        void AssertClean(FloorPlan before)
        {
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.Dirty || project.CanUndo || project.CanRedo, Is.False);
        }
        void AssertOtherSurfacesUnchanged(RoomSurfaces original)
        {
            var now = Room(A).Surfaces;
            Assert.That(now.Repeat, Is.EqualTo(original.Repeat)); Assert.That(now.Angle, Is.EqualTo(original.Angle));
            Assert.That(now.TrimDefault.SameAs(original.TrimDefault), Is.True);
            Assert.That(now.Faces.Single().Wall.SameAs(original.Faces.Single().Wall), Is.True);
            Assert.That(Room(A).Interior.Finish, Is.EqualTo(FloorFinish.Walnut));
        }
        PlanRoom Room(string id) => project.Floor.Rooms.Single(room => room.Id == id);
        MeasuredLevel Level(string id) => project.Levels.Single(level => level.Id == id);
        MeshRenderer CeilingRenderer(string roomId) => Object.FindAnyObjectByType<MeasuredGeometry>()
            .GetComponentsInChildren<MeshRenderer>(true).Single(renderer => renderer.name == Room(roomId).Name + " ceiling");

        (RoomView view, Vector3 position, Quaternion rotation, float fov, float zoom, bool orthographic, float size) CaptureCamera() =>
            (preview.View, preview.Camera.transform.position, preview.Camera.transform.rotation, preview.Camera.fieldOfView,
                preview.Zoom, preview.Camera.orthographic, preview.Camera.orthographicSize);
        void AssertCamera((RoomView view, Vector3 position, Quaternion rotation, float fov, float zoom, bool orthographic, float size) expected)
        {
            Assert.That(preview.View, Is.EqualTo(expected.view));
            Assert.That(Vector3.Distance(preview.Camera.transform.position, expected.position), Is.LessThan(.0001f));
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, expected.rotation), Is.LessThan(.001f));
            Assert.That(preview.Camera.fieldOfView, Is.EqualTo(expected.fov)); Assert.That(preview.Zoom, Is.EqualTo(expected.zoom));
            Assert.That(preview.Camera.orthographic, Is.EqualTo(expected.orthographic)); Assert.That(preview.Camera.orthographicSize, Is.EqualTo(expected.size));
        }
        Vector2 PoseStageRay(Vector3 target, Vector3 eye)
        {
            var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null,
                safe.TransformPoint(new Vector3(safe.rect.center.x, safe.rect.yMax - 155)));
            var camera = preview.Camera; camera.orthographic = false; camera.fieldOfView = 60; camera.nearClipPlane = .02f;
            camera.transform.SetPositionAndRotation(project.LevelOffset + eye, Quaternion.LookRotation(target - eye, Vector3.up));
            var ray = camera.ScreenPointToRay(screen);
            camera.transform.rotation = Quaternion.FromToRotation(ray.direction, (target - eye).normalized) * camera.transform.rotation;
            project.UpdateShell(preview.View, camera.transform.position);
            return screen;
        }
        static Button Button(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(button => button.name == name);
        IEnumerator Tap(string name)
        {
            var target = Button(name); Assert.That(target && target.IsInteractable(), Is.True, name);
            var scrolling = target.GetComponentsInParent<ScrollRect>().Reverse().ToArray();
            for (int i = 0; i < scrolling.Length; i++)
            {
                Canvas.ForceUpdateCanvases();
                PhoneLayout.Reveal(scrolling[i], i + 1 < scrolling.Length ? scrolling[i + 1].viewport : target.GetComponent<RectTransform>());
            }
            yield return null; Canvas.ForceUpdateCanvases();
            Vector2 point = PhoneLayoutTests.BoundsInWindow(target.transform).center;
            var hit = UiHits(point).FirstOrDefault().gameObject;
            Assert.That(hit && (hit == target.gameObject || hit.transform.IsChildOf(target.transform)), Is.True,
                name + " must receive the actual top UI hit.");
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
        string GeometrySignature()
        {
            var geometry = Object.FindAnyObjectByType<MeasuredGeometry>();
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true))
                foreach (var filter in geometry.GetComponentsInChildren<MeshFilter>(true).OrderBy(filter => PathInGeometry(filter.transform), StringComparer.Ordinal))
                {
                    writer.Write(PathInGeometry(filter.transform));
                    var mesh = filter.sharedMesh; writer.Write(mesh ? mesh.vertexCount : 0);
                    if (!mesh) continue;
                    var transform = filter.transform;
                    var position = transform.localPosition; var rotation = transform.localRotation; var scale = transform.localScale;
                    writer.Write(position.x); writer.Write(position.y); writer.Write(position.z);
                    writer.Write(rotation.x); writer.Write(rotation.y); writer.Write(rotation.z); writer.Write(rotation.w);
                    writer.Write(scale.x); writer.Write(scale.y); writer.Write(scale.z);
                    foreach (var vertex in mesh.vertices) { writer.Write(vertex.x); writer.Write(vertex.y); writer.Write(vertex.z); }
                    int[] triangles = mesh.triangles; writer.Write(triangles.Length);
                    foreach (int index in triangles) writer.Write(index);
                }
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes.ToArray()));
            string PathInGeometry(Transform item) => item == geometry.transform ? "" : PathInGeometry(item.parent) + "/" + item.name;
        }
    }
}

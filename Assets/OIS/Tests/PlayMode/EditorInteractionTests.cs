using System;
using System.Collections;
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
    public sealed class EditorInteractionTests : CataloguePreferenceFixture
    {
        string folder;
        Touchscreen touch;
        MeasuredProject project;
        RoomPreview preview;
        InputSettings.UpdateMode update;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editor;
        bool runInBackground;
        int unit, grid, quick, nextTouch = 100;

        [UnitySetUp]
        public IEnumerator Open()
        {
            var settings = InputSystem.settings;
            (update, background, editor) = (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode);
            runInBackground = Application.runInBackground;
            unit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            grid = PlayerPrefs.GetInt(MeasuredOverlay.FurnitureGridKey, -1);
            quick = PlayerPrefs.GetInt(MeasuredOverlay.QuickMoveKey, -1);
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            PlayerPrefs.SetInt(MeasuredOverlay.FurnitureGridKey, 0);
            PlayerPrefs.SetInt(MeasuredOverlay.QuickMoveKey, 1);
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(), "ois-editor-interaction-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(6, 6, 3))), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview = Object.FindAnyObjectByType<RoomPreview>();
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            yield return Tap("Open saved room");
            yield return Tap("2D");
            preview.ResetView();
            yield return null; yield return null;
        }

        [TearDown]
        public void Cleanup()
        {
            if (preview && preview.Overlay) preview.Overlay.enabled = false;
            var input = Object.FindAnyObjectByType<RoomInput>(); if (input) input.enabled = false;
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            var settings = InputSystem.settings;
            (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode) = (update, background, editor);
            Application.runInBackground = runInBackground;
            Restore(MeasuredOverlay.UnitKey, unit); Restore(MeasuredOverlay.FurnitureGridKey, grid); Restore(MeasuredOverlay.QuickMoveKey, quick);
            PlayerPrefs.Save();
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        static void Restore(string key, int value) { if (value < 0) PlayerPrefs.DeleteKey(key); else PlayerPrefs.SetInt(key, value); }

        [UnityTest]
        public IEnumerator ActualTouchTapAwayKeepsIdentityWhilePanAndPinchPreservePendingLease()
        {
            var before = project.Floor;
            yield return Tap("Add");
            Assert.That(GameObject.Find("Search furniture"), Is.Not.Null, "Add opens Furniture directly.");
            GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Side table";
            yield return null;
            yield return Tap("Preview Side table");
            var pending = preview.Overlay.PendingFurniture;
            var inserted = project.Floor;
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That(project.CanUndo, Is.True);
            for (int i = 0; i < 300 && !project.FurnitureReady(pending.Id); i++) yield return null;
            Assert.That(project.FurnitureReady(pending.Id), Is.True);
            Assert.That(GameObject.Find("Place item"), Is.Null);
            Vector2 scene = preview.Camera.WorldToScreenPoint(new Vector3(1.4f, 0, 1.4f));
            Assert.That(preview.Overlay.IsInStage(scene), Is.True);
            yield return Drag(scene, scene + Vector2.right * 35 * preview.Overlay.SceneScale);
            Assert.That(project.Furniture(pending.Id).Id, Is.EqualTo(pending.Id));
            Assert.That(project.Floor, Is.SameAs(inserted), "Pan cannot add or reinsert the already committed item.");
            Vector2 a = scene + Vector2.left * 18, b = scene + Vector2.right * 18;
            int first = nextTouch++, second = nextTouch++;
            Queue(first, TouchPhase.Began, a); yield return null;
            Queue(second, TouchPhase.Began, b); yield return null;
            Queue(first, TouchPhase.Moved, a - Vector2.right * 12); Queue(second, TouchPhase.Moved, b + Vector2.right * 12); yield return null;
            Queue(first, TouchPhase.Ended, a); Queue(second, TouchPhase.Ended, b); yield return null; yield return null;
            Assert.That(project.Furniture(pending.Id).SameAs(pending), Is.True);
            Assert.That(project.FurnitureReady(pending.Id), Is.True);
            preview.ResetView(); yield return null;
            scene = preview.Camera.WorldToScreenPoint(new Vector3(1.4f, 0, 1.4f));
            yield return TouchAt(scene);
            Assert.That(preview.Overlay.PendingFurniture, Is.Null);
            Assert.That(project.ActiveRoom.Furniture.Single().SameAs(pending), Is.True);
            Assert.That(project.Floor, Is.SameAs(inserted), "Tap-away has no insertion history boundary.");
            Assert.That(preview.FurnitureId, Is.Null, "Placement ends without opening the selected-object menu.");
            Assert.That(GameObject.Find("Selected furniture toolbar"), Is.Null);
            Assert.That(project.CanUndo, Is.True);
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
            project.Undo(true);
            Assert.That(project.Save(), Is.True); Assert.That(project.Close(), Is.True); Assert.That(project.OpenSaved(), Is.True);
            Assert.That(project.ActiveRoom.Furniture.Single().SameAs(pending), Is.True);
        }

        [UnityTest]
        public IEnumerator PosePreviewSupportUndoAndStaleContextPreserveCommittedState()
        {
            var table = new FurnitureItem("table", FurnitureAsset.Table.Revision, default, 0);
            Assert.That(project.SetFurniture(project.Floor, table), Is.True);
            var decor = new FurnitureItem("decor", FurnitureAsset.Stool.Revision, default, 0).WithSize(new FurnitureSize(.15,.15,.2));
            decor = project.ResolveFurnitureSupport(decor);
            Assert.That(decor.Support.ItemId, Is.EqualTo(table.Id));
            Assert.That(project.SetFurniture(project.Floor, decor), Is.True);
            var before = project.Floor;
            var edit = project.BeginFurniturePose(table.Id);
            Assert.That(project.ShowFurniturePosePreview(edit, new(.5,.5), 90, 0), Is.Null);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.FurnitureTransform(decor.Id).position.y, Is.EqualTo((float)(project.LevelOffset.y + decor.Elevation)).Within(1e-5),
                "The preview preserves the actual selected support plane, including the lower shelf.");
            Assert.That(project.ShowFurniturePosePreview(edit, new(6,6), 90, 0), Is.Null);
            Assert.That(project.Floor.WithFurniture(project.ActiveRoom.Id, project.FurniturePosePreview).Validate(), Is.Null,
                "Out-of-room input stops at a valid room boundary.");
            Assert.That(project.ApplyFurniturePose(edit, new(.5,.5), 90, 0), Is.True);
            Assert.That(project.Furniture(decor.Id).Center, Is.EqualTo(new PlanPoint(.5,.5)));
            project.Undo(false); Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.RemoveFurniture(table.Id), Is.False, "A support cannot silently discard its decor.");
            var stale = project.BeginFurniturePose(table.Id);
            project.Undo(false);
            Assert.That(project.ApplyFurniturePose(stale, default, 0, 0), Is.False);
            project.CancelFurniturePose(stale);
            yield return null;
        }

        IEnumerator Tap(string name)
        {
            yield return null;
            var button = Object.FindObjectsByType<Button>().SingleOrDefault(value=>value.name==name);
            Assert.That(button, Is.Not.Null,name); Assert.That(button.IsInteractable(), Is.True, name);
            var target = button.gameObject;
            if (name.StartsWith("Search key ", StringComparison.Ordinal))
            {
                Canvas.ForceUpdateCanvases();
                var bounds = PhoneLayoutTests.BoundsInWindow(button.transform);
                float logicalHeight = bounds.height / button.GetComponentInParent<Canvas>().scaleFactor;
                Assert.That(logicalHeight, Is.GreaterThanOrEqualTo(43.95f));
                Assert.That(button.GetComponent<RectTransform>().rect.width, Is.GreaterThanOrEqualTo(25), name);
                var hits = new System.Collections.Generic.List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = bounds.center }, hits);
                Assert.That(hits.First().gameObject, Is.SameAs(target), name);
                yield return TouchAt(bounds.center);
            }
            else yield return TouchAt(PhoneLayoutTests.CheckTarget(button).position);
        }

        [UnityTest]
        public IEnumerator WalkEditsUseCompactGlassControlsAndKeepFreeCameraAfterHistory()
        {
            yield return Tap("3D");
            var item = new FurnitureItem("walk-edit", FurnitureAsset.Table.Revision, default, 0);
            Assert.That(project.SetFurniture(project.Floor,item), Is.True);
            preview.SetZoom(5);
            Vector3 freeCamera = preview.Camera.transform.position;
            float lens = preview.Camera.fieldOfView;
            yield return Tap("Camera ball");
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            Assert.That(project.Editable, Is.True);
            Assert.That(GameObject.Find("Add").GetComponent<Button>().IsInteractable(), Is.True);
            preview.SelectFurniture(item.Id); yield return null;
            Assert.That(GameObject.Find("Selection details"), Is.Null);
            var toolbar = GameObject.Find("Selected furniture toolbar").GetComponent<RectTransform>();
            Assert.That(toolbar.rect.height, Is.EqualTo(48));
            yield return Tap("Furniture More"); yield return Tap("Object details");
            Assert.That(GameObject.Find("Object details sheet"), Is.Not.Null);
            yield return Tap("Done");
            var pose = project.BeginFurniturePose(item.Id);
            Assert.That(project.ApplyFurniturePose(pose,new PlanPoint(.8,.5),90,0), Is.True);
            yield return Tap("Undo");
            Assert.That(project.Furniture(item.Id).Center, Is.EqualTo(item.Center));
            yield return Tap("Redo");
            Assert.That(project.Furniture(item.Id).Yaw, Is.EqualTo(90));
            preview.ClearSelection(); yield return null;
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            Assert.That(project.Save(), Is.True);
            // Compare camera poses with equal viewport framing; the transient
            // Saved status line otherwise reserves additional scene space.
            project.ClearStatus(); yield return null;
            yield return Tap("Camera ball");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            Assert.That(preview.Zoom, Is.EqualTo(5));
            Assert.That(Vector3.Distance(preview.Camera.transform.position,freeCamera), Is.LessThan(.001f));
            Assert.That(preview.Camera.fieldOfView, Is.EqualTo(lens));
            Assert.That(project.Close(), Is.True); Assert.That(project.OpenSaved(), Is.True);
            Assert.That(project.Furniture(item.Id).Yaw, Is.EqualTo(90));
        }

        [UnityTest]
        public IEnumerator WalkKeepsLevelEditingRoutesAvailable()
        {
            yield return Tap("3D"); yield return Tap("Camera ball"); yield return Tap("All rooms");
            Assert.That(preview.View,Is.EqualTo(RoomView.Walk));
            var add=Object.FindObjectsByType<Button>().Single(button=>button.name=="Add level");
            var alignment=Object.FindObjectsByType<Button>().Single(button=>button.name=="Edit alignment");
            Assert.That(add.IsInteractable()&&alignment.IsInteractable(),Is.True);
            yield return Tap("Edit alignment");
            Assert.That(GameObject.Find("LevelDetails"),Is.Not.Null);
            Assert.That(preview.View,Is.EqualTo(RoomView.Walk));
        }

        [UnityTest]
        public IEnumerator WallContextAddsOpeningAndTrimInThreeDimensionsAndReopensExactly()
        {
            yield return Tap("3D");
            Vector2 point=preview.Camera.WorldToScreenPoint(new Vector3(.3f,1.5f,3));
            yield return TouchAt(point); yield return Tap("Opening");
            Assert.That(Object.FindObjectsByType<Button>().Any(button=>button.name=="Add door"),Is.True);
            yield return Tap("Add window");
            Assert.That(preview.View,Is.EqualTo(RoomView.Orbit));
            yield return Tap("Opening choice Window window.grid");
            Assert.That(preview.Overlay.OpeningProposal, Is.Not.Null);
            Assert.That(preview.Overlay.OpeningProposal.VisualStyleId, Is.EqualTo("window.grid"));
            Assert.That(GameObject.Find("Width input"), Is.Null, "Precision fields are optional.");
            yield return null;
            var guides = Object.FindObjectsByType<TextMeshProUGUI>().Where(label => label.name.StartsWith("Opening distance ")).ToArray();
            Assert.That(guides.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(guides.All(label => label.text.EndsWith(" m") && !label.text.Contains(" · ")), Is.True);
            yield return Tap("Advanced opening dimensions");
            yield return Tap("Door trim style"); yield return Tap("Commit opening");
            var opening=project.Floor.Openings.Single();
            Assert.That(opening.Kind,Is.EqualTo(OpeningKind.Window)); Assert.That(opening.Casing,Is.EqualTo(OpeningCasingStyle.Bevel));
            Assert.That(project.Floor.Validate(),Is.Null);
            yield return Tap("Undo"); Assert.That(project.Floor.Openings,Is.Empty);
            yield return Tap("Redo"); Assert.That(project.Floor.Openings.Single().Id,Is.EqualTo(opening.Id));
            Assert.That(project.Save(),Is.True); Assert.That(project.Close(),Is.True); Assert.That(project.OpenSaved(),Is.True);
            Assert.That(project.Floor.Openings.Single().Casing,Is.EqualTo(OpeningCasingStyle.Bevel));
        }

        [UnityTest]
        public IEnumerator SurfacePreviewCancelAndApplyKeepSingleHistoryAndExactReopen()
        {
            var before = project.Floor;
            var edit = project.BeginSurfacePreview();
            Assert.That(project.PreviewSurfaces(edit,RoomSurfaces.Default.WithWall(2,
                new WallCoating(WallMaterial.Brick,"EBC968",FinishSheen.Matte)),FloorFinish.Travertine),Is.True);
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo,Is.False);
            project.CancelSurfacePreview(edit);
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo,Is.False);
            edit = project.BeginSurfacePreview();
            Assert.That(project.PreviewSurfaces(edit,RoomSurfaces.Default,FloorFinish.Cork),Is.True);
            Assert.That(project.PreviewSurfaces(edit,RoomSurfaces.Default,FloorFinish.Tatami),Is.True);
            Assert.That(project.CommitSurfacePreview(edit),Is.True);
            Assert.That(project.State.Finish,Is.EqualTo(FloorFinish.Tatami));
            project.Undo(false); Assert.That(project.Floor,Is.SameAs(before)); Assert.That(project.CanUndo,Is.False);
            project.Undo(true); Assert.That(project.Save(),Is.True); Assert.That(project.Close(),Is.True);
            Assert.That(project.OpenSaved(),Is.True); Assert.That(project.State.Finish,Is.EqualTo(FloorFinish.Tatami));
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnchangedMaterialPickersPreserveExactLayoutInheritanceAndSavedBytes()
        {
            Assert.That(project.ApplySurfaces(RoomSurfaces.Default.WithFloor(1.23456789,23.456789)),Is.True);
            Assert.That(project.Save(),Is.True); project.ClearStatus();
            var before=project.Floor;
            byte[] bytes=File.ReadAllBytes(Path.Combine(folder,"room.json"));
            yield return Tap("More"); yield return Tap("Surfaces"); yield return Tap("Flooring");
            yield return Tap("Choose floor material"); yield return Tap("Done"); yield return Tap("Apply floor layout");
            Assert.That(project.Floor,Is.SameAs(before)); Assert.That(project.Dirty,Is.False);
            yield return Tap("More"); yield return Tap("Surfaces"); yield return Tap("Walls");
            yield return Tap("Finish Done");
            Assert.That(project.Floor,Is.SameAs(before)); Assert.That(project.ActiveRoom.Surfaces.Faces,Is.Empty);
            Assert.That(project.Dirty,Is.False); Assert.That(project.Save(),Is.True);
            Assert.That(File.ReadAllBytes(Path.Combine(folder,"room.json")),Is.EqualTo(bytes));
        }

        [UnityTest]
        public IEnumerator SurfaceContextCannotInterceptOverflowMenuAndSearchTypesThroughVisibleKeys()
        {
            Vector2 wall=preview.Camera.WorldToScreenPoint(new Vector3(.4f,0,2.98f));
            yield return TouchAt(wall);
            Assert.That(GameObject.Find("Surface toolbar"),Is.Not.Null);
            yield return Tap("More");
            Assert.That(GameObject.Find("Surface toolbar"),Is.Null);
            var share=Object.FindObjectsByType<Button>().Single(button=>button.name=="Share").gameObject;
            var hits=new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position=PhoneLayoutTests.BoundsInWindow(share.transform).center },hits);
            Assert.That(hits[0].gameObject.transform.IsChildOf(share.transform),Is.True,
                "Share="+PhoneLayoutTests.BoundsInWindow(share.transform)+" hits="+string.Join(",",hits.Select(hit=>hit.gameObject.name)));
            yield return Tap("More"); yield return Tap("Add");
            var field=GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            yield return TouchAt(PhoneLayoutTests.BoundsInWindow(field.transform).center);
            if (!TouchScreenKeyboard.isSupported)
            {
                Assert.That(GameObject.Find("Furniture search keyboard"),Is.Not.Null);
                foreach (string key in new[]{"S","I","D","E"}) yield return Tap("Search key "+key);
                Assert.That(field.text,Is.EqualTo("side"));
                yield return Tap("Search key Backspace"); Assert.That(field.text,Is.EqualTo("sid"));
                yield return Tap("Search key E"); yield return Tap("Search key Done");
                Assert.That(GameObject.Find("Furniture search keyboard"),Is.Null);
                Assert.That(Object.FindObjectsByType<Button>().Any(button=>button.name.StartsWith("Preview ")),Is.True,
                    "Filtered results remain available after closing the keyboard.");
            }
        }

        [UnityTest]
        public IEnumerator SceneGestureReleasedOverCameraControlCannotSwitchToWalk()
        {
            yield return Tap("3D");
            var item=new FurnitureItem("scene-owner",FurnitureAsset.Table.Revision,default,0);
            Assert.That(project.SetFurniture(project.Floor,item),Is.True); preview.SelectFurniture(item.Id); yield return null;
            Vector2 scene=preview.Camera.WorldToScreenPoint(new Vector3(1.4f,0,1.4f));
            var ball=Object.FindObjectsByType<Button>().Single(button=>button.name=="Camera ball");
            Vector2 destination=PhoneLayoutTests.BoundsInWindow(ball.transform).center;
            int id=nextTouch++; Queue(id,TouchPhase.Began,scene); yield return null;
            Queue(id,TouchPhase.Moved,destination); yield return null;
            Queue(id,TouchPhase.Ended,destination); yield return null; yield return null;
            Assert.That(preview.View,Is.EqualTo(RoomView.Orbit)); Assert.That(project.Furniture(item.Id).SameAs(item),Is.True);
        }

        [UnityTest]
        public IEnumerator SelectedObjectTapAwayNeverChangesModeAndFreeZoomGetsCloser()
        {
            var item = new FurnitureItem("tap-away",FurnitureAsset.Table.Revision,default,0);
            Assert.That(project.SetFurniture(project.Floor,item),Is.True);
            yield return Tap("3D");
            preview.SetZoom(2.25f); yield return null;
            float far = Vector3.Distance(preview.Camera.transform.position,project.FurnitureTransform(item.Id).position);
            preview.ZoomScene(8, preview.Camera.pixelRect.center, preview.Camera.pixelRect.center); yield return null;
            Assert.That(preview.Zoom,Is.EqualTo(8));
            float near = Vector3.Distance(preview.Camera.transform.position,project.FurnitureTransform(item.Id).position);
            Assert.That(near,Is.LessThan(far*.7f));
            Assert.That(project.Furniture(item.Id).Size,Is.Null,"Camera zoom preserves furniture dimensions.");
            preview.SetZoom(1.4f); preview.SelectFurniture(item.Id); yield return null;
            var away = preview.Camera.WorldToScreenPoint(new Vector3(1.8f,0,1.4f));
            yield return TouchAt(away);
            Assert.That(preview.FurnitureId,Is.Null); Assert.That(preview.View,Is.EqualTo(RoomView.Orbit));
            Assert.That(project.Furniture(item.Id).SameAs(item),Is.True);
        }

        [UnityTest]
        public IEnumerator DuplicateDeleteAndWallMaterialUseRealTouchTargetsAndUndo()
        {
            var item = new FurnitureItem("selected", FurnitureAsset.Table.Revision, default, 0);
            Assert.That(project.SetFurniture(project.Floor, item), Is.True);
            preview.SelectFurniture(item.Id); yield return null;
            yield return Tap("Duplicate");
            Assert.That(project.ActiveRoom.Furniture.Count, Is.EqualTo(2));
            string copy = preview.FurnitureId;
            Assert.That(copy, Is.Not.EqualTo(item.Id));
            yield return Tap("Delete");
            Assert.That(project.Furniture(copy), Is.Null);
            project.Undo(false); Assert.That(project.Furniture(copy), Is.Not.Null);
            project.Undo(false); Assert.That(project.ActiveRoom.Furniture.Count, Is.EqualTo(1));
            preview.ClearSelection(); yield return null;
            Vector2 wall = preview.Camera.WorldToScreenPoint(new Vector3(.4f, 0, 2.98f));
            Assert.That(preview.Overlay.IsInStage(wall), Is.True);
            yield return TouchAt(wall);
            Assert.That(GameObject.Find("Surface toolbar"), Is.Not.Null);
            yield return Tap("Material & colour");
            Assert.That(GameObject.Find("Material colour picker"), Is.Not.Null);
            yield return Tap("Colour AEB9A0");
            yield return Tap("Finish Done");
            Assert.That(project.ActiveRoom.Surfaces.Wall(2).Colour, Is.EqualTo("AEB9A0"));
            project.Undo(false);
            Assert.That(project.ActiveRoom.Surfaces?.Wall(2), Is.Null);
        }

        [UnityTest]
        public IEnumerator NumericModalBlocksHardwareSceneCommandsAndEscapeOnlyClosesModal()
        {
            var item = new FurnitureItem("keyboard-selected", FurnitureAsset.Table.Revision, default, 0);
            Assert.That(project.SetFurniture(project.Floor, item), Is.True);
            preview.SelectFurniture(item.Id); yield return null;
            yield return Tap("Scale");
            var field = GameObject.Find("Width input");
            ExecuteEvents.Execute(field, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
            Assert.That(preview.Overlay.EditorModalOpen, Is.True);
            var floor = project.Floor; var camera = preview.Camera.transform.position;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.R));
                yield return null; yield return null;
                Assert.That(project.Floor, Is.SameAs(floor));
                Assert.That(preview.Camera.transform.position, Is.EqualTo(camera));
                Assert.That(preview.Overlay.EditorModalOpen, Is.True);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState()); yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape)); yield return null; yield return null;
                Assert.That(preview.Overlay.EditorModalOpen, Is.False);
                Assert.That(GameObject.Find("FurnitureSize"), Is.Not.Null);
                Assert.That(project.Floor, Is.SameAs(floor));
            }
            finally { InputSystem.RemoveDevice(keyboard); InputSystem.RemoveDevice(mouse); }
        }
        IEnumerator TouchAt(Vector2 point)
        {
            int id = nextTouch++; Queue(id, TouchPhase.Began, point); yield return null; yield return null;
            Queue(id, TouchPhase.Ended, point); yield return null; yield return null;
        }
        IEnumerator Drag(Vector2 from, Vector2 to)
        {
            int id = nextTouch++; Queue(id, TouchPhase.Began, from); yield return null;
            Queue(id, TouchPhase.Moved, to); yield return null;
            Queue(id, TouchPhase.Ended, to); yield return null; yield return null;
        }
        void Queue(int id, TouchPhase phase, Vector2 point) => InputSystem.QueueStateEvent(touch,
            new TouchState { touchId = id, phase = phase, position = point });
    }
}

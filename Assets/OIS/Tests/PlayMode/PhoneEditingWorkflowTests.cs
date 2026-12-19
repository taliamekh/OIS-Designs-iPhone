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

namespace Ois.RoomPreview.Tests
{
    public sealed class PhoneEditingWorkflowTests : CataloguePreferenceFixture
    {
        string folder;
        Touchscreen touch;
        MeasuredProject project;
        RoomPreview preview;
        InputSettings.UpdateMode update;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode editor;
        bool runInBackground;
        int touchId = 2000;

        [UnitySetUp]
        public IEnumerator Open()
        {
            var settings = InputSystem.settings;
            (update, background, editor) = (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode);
            runInBackground = Application.runInBackground;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            touch = InputSystem.AddDevice<Touchscreen>();
            folder = Path.Combine(Path.GetTempPath(), "ois-phone-editing-routes-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(8, 8, 3))), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview = Object.FindAnyObjectByType<RoomPreview>();
            project.UseStore(store);
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            yield return Tap("Open saved room");
        }

        [TearDown]
        public void Cleanup()
        {
            if (preview && preview.Overlay) preview.Overlay.enabled = false;
            var roomInput = Object.FindAnyObjectByType<RoomInput>(); if (roomInput) roomInput.enabled = false;
            if (touch?.added == true) InputSystem.RemoveDevice(touch);
            var settings = InputSystem.settings;
            (settings.updateMode, settings.backgroundBehavior, settings.editorInputBehaviorInPlayMode) = (update, background, editor);
            Application.runInBackground = runInBackground;
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator CatalogueAddsImmediatelyAndBackRetainsCommittedIdentity()
        {
            yield return Tap("Add");
            GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "Side table";
            yield return null;
            yield return Tap("Preview Side table");
            for (int frame = 0; frame < 6; frame++) yield return null;
            Assert.That(project.ActiveRoom.Furniture.Count, Is.EqualTo(1), "A valid catalogue choice must be committed before any tap-away or confirmation.");
            string first = project.ActiveRoom.Furniture.Single().Id;
            yield return Tap("Back to furniture");
            Assert.That(project.Furniture(first), Is.Not.Null);
            yield return Tap("Preview Side table");
            for (int frame = 0; frame < 6; frame++) yield return null;
            Assert.That(project.ActiveRoom.Furniture.Count, Is.EqualTo(2));
            Assert.That(project.ActiveRoom.Furniture.Select(item => item.Id).Distinct().Count(), Is.EqualTo(2));
            yield return Tap("Delete");
            Assert.That(project.ActiveRoom.Furniture.Single().Id, Is.EqualTo(first));
            project.Undo(false);
            Assert.That(project.ActiveRoom.Furniture.Count, Is.EqualTo(2));
            project.Undo(false);
            Assert.That(project.ActiveRoom.Furniture.Single().Id, Is.EqualTo(first));
            project.Undo(true);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(), Is.True);
            Assert.That(project.ActiveRoom.Furniture.Count, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator OverviewBackLabelChangesAndSecondTapReturnsToProjects()
        {
            yield return Tap("All rooms");
            Assert.That(GameObject.Find("Levels"), Is.Not.Null);
            yield return Tap("All projects");
            Assert.That(GameObject.Find("Projects"), Is.Not.Null);
            Assert.That(project.IsOpen, Is.False);
            Assert.That(project.HomeStore.HasSave, Is.True);
        }

        [UnityTest]
        public IEnumerator ActualDragOntoTableUsesTheTabletopInsteadOfTheFloorProjection()
        {
            var table = new FurnitureItem("gesture-table", FurnitureAsset.Table.Revision, default, 0);
            var objectOnFloor = new FurnitureItem("gesture-object", FurnitureAsset.Stool.Revision,
                new PlanPoint(-1.3, 0), 0, size: new FurnitureSize(.18, .18, .10));
            Assert.That(project.SetFurniture(project.Floor, table), Is.True);
            Assert.That(project.SetFurniture(project.Floor, objectOnFloor), Is.True);
            preview.SetView(RoomView.Orbit); preview.ResetView();
            preview.SelectFurniture(objectOnFloor.Id);
            yield return null; yield return null; yield return null;
            Vector2 from = preview.Camera.WorldToScreenPoint(new Vector3(-1.3f, .098f, 0));
            Vector2 target = preview.Camera.WorldToScreenPoint(new Vector3(0, (float)table.Height, 0));
            Assert.That(preview.HitFurniture(from)?.Id, Is.EqualTo(objectOnFloor.Id), "The real pointer begins on the visible object's seat, not its empty bounds centre.");
            int id = touchId++;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Began, position = from });
            yield return null; yield return null;
            for (int step = 1; step <= 12; step++)
            {
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Moved,
                    position = Vector2.Lerp(from, target, step / 12f) });
                yield return null;
            }
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = target });
            yield return null; yield return null;
            var placed = project.Furniture(objectOnFloor.Id);
            Assert.That(placed.Support?.ItemId, Is.EqualTo(table.Id), "A pointer over the real tabletop must use its support plane rather than the floor behind it.");
            Assert.That(placed.Elevation, Is.EqualTo(table.Height).Within(1e-6));
            Assert.That(FurnitureSupports.Contains(table, placed.Support.SurfaceIndex, placed, project.ActiveRoom.Center), Is.True);
            project.Undo(false);
            Assert.That(project.Furniture(objectOnFloor.Id).SameAs(objectOnFloor), Is.True);
            project.Undo(true);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(), Is.True);
            Assert.That(project.Furniture(objectOnFloor.Id).Support.ItemId, Is.EqualTo(table.Id));
        }

        IEnumerator Tap(string name)
        {
            var matches = Object.FindObjectsByType<Button>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(button => button.name == name && button.interactable).ToArray();
            Assert.That(matches.Length, Is.EqualTo(1), name);
            var rect = (RectTransform)matches[0].transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            int id = touchId++;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
            yield return null; yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            yield return null; yield return null;
        }
    }
}

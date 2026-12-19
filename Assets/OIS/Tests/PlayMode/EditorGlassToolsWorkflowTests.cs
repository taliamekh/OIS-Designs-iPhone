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
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class EditorGlassToolsWorkflowTests
    {
        string folder;
        int? previousUnit;
        [SetUp] public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-glass-tools-" + Guid.NewGuid().ToString("N"));
            previousUnit = PlayerPrefs.HasKey(MeasuredOverlay.UnitKey) ? PlayerPrefs.GetInt(MeasuredOverlay.UnitKey) : (int?)null;
        }
        [TearDown] public void TearDown()
        {
            if (previousUnit.HasValue) PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, previousUnit.Value);
            else PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator KeypadPointerRoutesValidateCommitAndCancelWithoutNativeKeyboard()
        {
            yield return Open(MeasurementUnit.Metres);
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var original = project.Furniture("ui-edited");
            yield return Click("Scale");
            var width = Field("Width input");
            Assert.That(width.readOnly && width.shouldHideSoftKeyboard, Is.True);
            yield return Click(width.gameObject);
            Assert.That(GameObject.Find("Numeric keypad"), Is.Not.Null);
            yield return Click("Key 1"); yield return Click("Key ."); yield return Click("Key 2");
            yield return Click("Key ⌫"); yield return Click("Key 5");
            yield return Click("Keypad Done");
            Assert.That(width.text, Is.EqualTo("1.50"));
            Assert.That(project.Furniture("ui-edited"), Is.SameAs(original), "Size stays a preview until Apply.");
            yield return Click(width.gameObject); yield return Click("Key 2"); yield return Click("Keypad Cancel");
            Assert.That(width.text, Is.EqualTo("1.50"));
            yield return Click(width.gameObject); yield return Click("Key 0");
            Assert.That(FindButton("Keypad Done").interactable, Is.False);
            yield return Click("Keypad Cancel");
            yield return Click(width.gameObject);
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress"); yield return null;
            var keypadArea = GameObject.Find("Numeric keypad").GetComponent<RectTransform>();
            var keypadSheet = GameObject.Find("Keypad sheet").GetComponent<RectTransform>();
            Assert.That(keypadSheet.rect.width, Is.LessThanOrEqualTo(keypadArea.rect.width - 20 + .01f));
            Assert.That(keypadSheet.rect.height, Is.LessThanOrEqualTo(keypadArea.rect.height - 16 + .01f));
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13"); yield return null;
            yield return Click("Keypad Cancel");
            Assert.That(GameObject.Find("Object scale handles").GetComponentsInChildren<FurnitureHandleDrag>(true).Length, Is.EqualTo(9));
            var handle = GameObject.Find("Object scale handles").GetComponentsInChildren<FurnitureHandleDrag>()
                .First(value => value.name != "Scale handle 8");
            var handleRect = handle.GetComponent<RectTransform>();
            Vector2 handlePoint = RectTransformUtility.WorldToScreenPoint(null, handleRect.TransformPoint(handleRect.rect.center));
            var drag = new PointerEventData(EventSystem.current) { position = handlePoint, pressPosition = handlePoint };
            ExecuteEvents.Execute(handle.gameObject, drag, ExecuteEvents.beginDragHandler);
            drag.position += new Vector2(12, 12);
            ExecuteEvents.Execute(handle.gameObject, drag, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(handle.gameObject, drag, ExecuteEvents.endDragHandler);
            Assert.That(project.Furniture("ui-edited"), Is.SameAs(original), "A grip drag stays in the resize transaction.");
            yield return Click("Reset to catalogue size");
            Assert.That(width.text, Is.EqualTo(Measurement.Format(original.Asset.Width, MeasurementUnit.Metres)));
            yield return Click("Cancel");
            Assert.That(project.Furniture("ui-edited"), Is.SameAs(original));
            Assert.That(project.CanUndo, Is.False);
        }

        [UnityTest]
        public IEnumerator ImperialKeypadRejectsTwelveInchesAndCancelKeepsExactStoredSize()
        {
            yield return Open(MeasurementUnit.FeetAndInches);
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var original = project.Furniture("ui-edited");
            yield return Click("Scale");
            var width = Field("Width input"); string before = width.text;
            StringAssert.Contains("'", before); StringAssert.Contains("\"", before);
            yield return Click(width.gameObject); yield return Click("Keypad inches");
            yield return Click("Key 1"); yield return Click("Key 2");
            Assert.That(FindButton("Keypad Done").interactable, Is.False);
            yield return Click("Key ⌫");
            Assert.That(FindButton("Keypad Done").interactable, Is.True);
            yield return Click("Keypad Cancel");
            Assert.That(width.text, Is.EqualTo(before));
            yield return Click(width.gameObject); yield return Click("Keypad Done");
            yield return Click("Apply");
            Assert.That(project.Furniture("ui-edited").Width, Is.EqualTo(original.Width));
            Assert.That(project.CanUndo, Is.False, "Unchanged rounded imperial display must not create history.");
        }

        [UnityTest]
        public IEnumerator PositionToolbarAndRotationKeypadStayTransactional()
        {
            yield return Open(MeasurementUnit.Metres);
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var original = project.Furniture("ui-edited");
            foreach (string name in new[] { "Material & colour", "Scale", "Duplicate", "Delete", "Position", "Furniture More" })
                Assert.That(FindButton(name), Is.Not.Null, name);
            yield return Click("Position");
            yield return Click(Field("Rotation degrees").gameObject);
            yield return Click("Key 9"); yield return Click("Key 0"); yield return Click("Keypad Done");
            Assert.That(project.Furniture("ui-edited").Yaw, Is.EqualTo(original.Yaw));
            yield return Click("Apply");
            Assert.That(project.Furniture("ui-edited").Yaw, Is.EqualTo(90));
            project.Undo(false); yield return null;
            Assert.That(project.Furniture("ui-edited").Yaw, Is.EqualTo(original.Yaw));
        }

        [Test]
        public void ProjectedTriangleUnionKeepsConcaveEmptySpaceAndDisconnectedParts()
        {
            var raster = new FurnitureSilhouetteCoverage();
            raster.Reset(new Rect(0, 0, 4, 4));
            Rectangle(0, 0, 1, 3); Rectangle(1, 0, 3, 1); Rectangle(3.2f, 3.2f, 3.8f, 3.8f);
            raster.Trace();
            Assert.That(raster.Contains(new Vector2(.5f, 2)), Is.True);
            Assert.That(raster.Contains(new Vector2(2, .5f)), Is.True);
            Assert.That(raster.Contains(new Vector2(2, 2)), Is.False, "No bounding-box or convex-hull selection.");
            Assert.That(raster.Contains(new Vector2(3.5f, 3.5f)), Is.True);
            Assert.That(raster.Edges.Count, Is.GreaterThan(8));
            void Rectangle(float x, float y, float right, float top)
            {
                raster.AddTriangle(new(x, y), new(right, y), new(right, top));
                raster.AddTriangle(new(x, y), new(right, top), new(x, top));
            }
        }

        IEnumerator Open(MeasurementUnit unit)
        {
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, unit == MeasurementUnit.Metres ? 0 : 1);
            var room = PlanRoom.FromMeasured(new RoomState(8, 8, 3));
            var item = new FurnitureItem("ui-edited", FurnitureAsset.Table.Revision, new(-1.5, 0), 0,
                size: new FurnitureSize(1.23456789123, .6, .7));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(new FloorPlan(new[] { room }).WithFurniture(room.Id, item)), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>(); project.UseStore(store);
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>(); overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            Object.FindAnyObjectByType<RoomPreview>().SelectFurniture(item.Id); yield return null;
        }

        static TMP_InputField Field(string name) => Object.FindObjectsByType<TMP_InputField>().Single(value => value.name == name);
        static Button FindButton(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(value => value.name == name);
        static IEnumerator Click(string name) => Click(FindButton(name)?.gameObject);
        static IEnumerator Click(GameObject target)
        {
            Assert.That(target, Is.Not.Null);
            Canvas.ForceUpdateCanvases();
            var rect = target.GetComponent<RectTransform>();
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var data = new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            var hit = hits[0].gameObject;
            Assert.That(hit == target || hit.transform.IsChildOf(target.transform), Is.True, "Target must receive the actual top UI raycast.");
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }
    }
}

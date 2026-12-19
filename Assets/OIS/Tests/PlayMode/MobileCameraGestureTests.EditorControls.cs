using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;
using static Ois.RoomPreview.Tests.PhoneLayoutTests;

namespace Ois.RoomPreview.Tests
{
    public sealed partial class MobileCameraGestureTests
    {
        static Rect ControlBounds(string name) => BoundsInWindow(GameObject.Find(name).transform);

        IEnumerator ToggleViewing()
        {
            bool wasViewing = overlay.ViewOnly;
            yield return Press("More");
            var labels = GameObject.Find("View only").GetComponentsInChildren<TMP_Text>();
            Assert.That(labels.Any(label => label.text == (wasViewing ? "On" : "Off")), Is.True);
            yield return Press("View only");
            Assert.That(overlay.ViewOnly, Is.EqualTo(!wasViewing));
        }

        [UnityTest]
        public IEnumerator ViewOnlyBlocksPicksAndHistoryButKeepsNavigationAndDirtySave()
        {
            yield return OpenFurnishedPlan();
            const string id = "gesture-bench";
            var item = project.Furniture(id);
            Assert.That(project.SetFurniture(project.Floor, item.Pose(item.Center, 15)), Is.True);
            var before = project.Floor;
            preview.SelectFurniture(id);
            yield return null;
            Assert.That(GameObject.Find("Selected furniture toolbar"), Is.Not.Null);
            yield return ToggleViewing();
            Assert.That(overlay.ViewOnly, Is.True);
            Assert.That(project.Editable, Is.False);
            foreach (string name in new[] { "Add", "Build", "Edit dimension", "Selected furniture toolbar", "Undo", "Redo" })
                Assert.That(GameObject.Find(name), Is.Null, name);
            Vector2 point = preview.Camera.WorldToScreenPoint(preview.Bench.position + .25f * Vector3.up);
            Vector2 offset = new Vector2(28, 12) * overlay.SceneScale;
            yield return Drag(point, point);
            Assert.That(preview.FurnitureId, Is.Null);
            Assert.That(GameObject.Find("Surface toolbar"), Is.Null);
            Assert.That(preview.TryFloorPoint(point, out var anchor), Is.True);
            yield return Drag(point, point + offset);
            AssertScreenPoint(anchor, point + offset);
            project.Undo(false);
            Assert.That(project.RemoveFurniture(id), Is.False);
            Assert.That(project.BeginFurniturePose(id), Is.Null);
            Assert.That(project.BeginSurfacePreview(), Is.Null);
            yield return Press("More");
            Assert.That(GameObject.Find("Surfaces"), Is.Null);
            yield return Press("Settings");
            Assert.That(GameObject.Find("Undo"), Is.Null);
            yield return Press("Done");
            yield return Press("3D");
            yield return Press("Camera ball");
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            yield return Press("All rooms");
            Assert.That(GameObject.Find("Add level"), Is.Null);
            Assert.That(GameObject.Find("Edit alignment"), Is.Null);
            yield return Press("Close All rooms");
            yield return Press("Camera ball");
            Assert.That(overlay.ViewOnly, Is.True);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.CanUndo && project.Dirty && !project.CanRedo, Is.True);
            yield return Press("Projects");
            yield return Press("Save and close");
            yield return Press("Open saved room");
            Assert.That(project.Furniture(id).Yaw, Is.EqualTo(15));
            Assert.That(overlay.ViewOnly, Is.False);
            Assert.That(GameObject.Find("Add"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator ViewOnlyCancelsPositionPreviewAndRestoresEditingWhenDisabled()
        {
            yield return OpenFurnishedPlan();
            preview.SelectFurniture("gesture-bench");
            yield return null;
            yield return Press("Position");
            GameObject.Find("Rotation degrees").GetComponent<TMP_InputField>().text = "90";
            yield return null;
            Assert.That(project.FurniturePosePreview.Yaw, Is.EqualTo(90));
            yield return ToggleViewing();
            Assert.That(project.FurniturePosePreview, Is.Null);
            Assert.That(preview.FurnitureId, Is.Null);
            Assert.That(overlay.RotationHandlePoint, Is.Null);
            yield return ToggleViewing();
            Assert.That(project.Editable, Is.True);
            Assert.That(GameObject.Find("Edit dimension"), Is.Not.Null);
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator WalkSeparatesStickAndSceneInEitherOrder([Values(true, false)] bool stickFirst)
        {
            yield return Choose(RoomView.Orbit);
            if (stickFirst) yield return ToggleViewing();
            yield return Press("Camera ball");
            var before = CameraPose();
            Vector2 stick = ControlBounds("Camera ball").center;
            Vector2 look = overlay.FramingStage.center;
            Vector2 travel = Vector2.up * (22 * overlay.SceneScale);
            Vector2 turn = Vector2.right * (46 * overlay.SceneScale);
            if (!stickFirst) { SendTouch(2, TouchPhase.Began, look); yield return null; }
            SendTouch(1, TouchPhase.Began, stick);
            yield return null;
            SendTouch(1, TouchPhase.Moved, stick + travel);
            yield return null;
            if (stickFirst) { SendTouch(2, TouchPhase.Began, look); yield return null; }
            SendTouch(2, TouchPhase.Moved, look + turn);
            yield return null; yield return null;
            var moving = CameraPose();
            Assert.That(Vector3.Distance(before.position, moving.position), Is.GreaterThan(.0001f));
            Assert.That(Quaternion.Angle(before.rotation, moving.rotation), Is.GreaterThan(5));
            SendTouch(2, TouchPhase.Ended, look + turn);
            yield return null;
            SendTouch(3, TouchPhase.Began, look);
            yield return null;
            SendTouch(3, TouchPhase.Moved, look - turn);
            yield return null;
            Assert.That(Quaternion.Angle(before.rotation, CameraPose().rotation), Is.LessThan(.1f));
            Assert.That(Vector3.Distance(moving.position, CameraPose().position), Is.GreaterThan(.0001f));
            SendTouch(1, TouchPhase.Ended, stick + travel);
            yield return null; yield return null;
            var stopped = CameraPose();
            SendTouch(3, TouchPhase.Moved, look);
            yield return null;
            SendTouch(3, TouchPhase.Ended, look);
            yield return null;
            Assert.That(CameraPose().position, Is.EqualTo(stopped.position));
            Assert.That(Quaternion.Angle(stopped.rotation, CameraPose().rotation), Is.GreaterThan(5));
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            Assert.That(GameObject.Find("Surface toolbar"), Is.Null);
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator PhoneBottomActionsUseSafeInsetAndClearPlanControlsAndSheets()
        {
            foreach (var profile in new[] { ProfileFor("13"), new PhoneLayout.Profile(844, 390, 0, 21, 47, 47),
                ProfileFor("320 stress") })
            {
                overlay.PreviewProfile = profile;
                yield return null; yield return null;
                foreach (string view in new[] { "3D", "2D" })
                {
                    yield return Press(view);
                    var safe = ControlBounds("Safe area");
                    var controls = GameObject.Find("Floating editor controls").GetComponentsInChildren<Button>();
                    foreach (var button in controls)
                    {
                        CheckTarget(button);
                        var rect = BoundsInWindow(button.transform);
                        if (button.name is "2D" or "3D" or "Add")
                            Assert.That((rect.yMin - safe.yMin) / overlay.SceneScale, Is.InRange(12f, 16f));
                        foreach (var other in controls.Where(b => b != button))
                            Assert.That(rect.Overlaps(BoundsInWindow(other.transform)), Is.False, button.name + " / " + other.name);
                    }
                }
            }
            yield return Press("Add");
            Assert.That(ControlBounds("Context").Overlaps(ControlBounds("3D")), Is.False);
        }

        [UnityTest]
        public IEnumerator OnlyNumericYawFramesObjectWithReadableDialAndRestoresCamera()
        {
            yield return OpenFurnishedPlan();
            preview.SelectFurniture("gesture-bench");
            yield return null; yield return null;
            Assert.That(overlay.RotationHandlePoint.HasValue, Is.True);
            var handle = overlay.RotationHandlePoint.Value;
            SendTouch(1, TouchPhase.Began, handle);
            yield return null;
            SendTouch(1, TouchPhase.Moved, handle + Vector2.right * 25 * overlay.SceneScale);
            yield return null;
            Assert.That(GameObject.Find("Numeric rotation ring"), Is.Null);
            SendTouch(1, TouchPhase.Canceled, handle);
            yield return null;
            yield return Press("3D");
            preview.SelectFurniture("gesture-bench");
            yield return null;
            yield return Press("Position");
            var before = CameraPose();
            yield return OpenField("Position X");
            Assert.That(GameObject.Find("Numeric rotation ring"), Is.Null);
            yield return Press("Keypad Cancel");
            yield return OpenField("Rotation degrees");
            yield return Press("Key 9"); yield return Press("Key 0");
            Assert.That(project.FurniturePosePreview.Yaw, Is.EqualTo(90));
            foreach (var profile in new[] { ProfileFor("13"), new PhoneLayout.Profile(844, 390, 0, 21, 47, 47),
                ProfileFor("320 stress"), ProfileFor("13") })
            {
                overlay.PreviewProfile = profile;
                yield return null; yield return null;
                Canvas.ForceUpdateCanvases();
                var ring = GameObject.Find("Numeric rotation ring").GetComponent<FurnitureRotationRing>();
                var dial = BoundsInWindow(ring.transform);
                var keypad = ControlBounds("Keypad sheet");
                var safe = ControlBounds("Safe area");
                Assert.That(dial.Overlaps(keypad), Is.False);
                Assert.That(project.SelectionBox("gesture-bench", false, out var root, out var box), Is.True);
                AssertScreenPoint(root.TransformPoint(box.center), dial.center);
                var labels = ring.GetComponentsInChildren<TextMeshProUGUI>();
                foreach (string angle in new[] { "0°", "90°", "180°", "270°" })
                    Assert.That(labels.Any(label => label.text == angle), Is.True, angle);
                Assert.That(ControlBounds("Angle 0").center.y, Is.GreaterThan(dial.yMax));
                Assert.That(ControlBounds("Angle 90").center.x, Is.GreaterThan(dial.xMax));
                Assert.That(ControlBounds("Angle 180").center.y, Is.LessThan(dial.yMin));
                Assert.That(ControlBounds("Angle 270").center.x, Is.LessThan(dial.xMin));
                if (profile.Width == 390) Assert.That(labels.Length, Is.EqualTo(8));
                foreach (var label in labels)
                {
                    var rect = BoundsInWindow(label.transform);
                    Assert.That(label.isTextOverflowing || label.raycastTarget, Is.False);
                    Assert.That(safe.Contains(rect.min) && safe.Contains(rect.max), Is.True, label.text);
                    Assert.That(rect.Overlaps(keypad), Is.False);
                    Assert.That(labels.Any(other => other != label && rect.Overlaps(BoundsInWindow(other.transform))), Is.False);
                }
                AssertProjectUnchanged();
            }
            yield return Press("Keypad Cancel");
            yield return null;
            Assert.That(GameObject.Find("Numeric rotation ring"), Is.Null);
            Assert.That(project.FurniturePosePreview.Yaw, Is.EqualTo(0));
            Assert.That(preview.Camera.orthographic, Is.False);
            Assert.That(Vector3.Distance(before.position, CameraPose().position), Is.LessThan(.001f));
            yield return OpenField("Rotation degrees");
            yield return Press("Key 4"); yield return Press("Key 5"); yield return Press("Keypad Done");
            Assert.That(GameObject.Find("Numeric rotation ring"), Is.Null);
            Assert.That(project.FurniturePosePreview.Yaw, Is.EqualTo(45));
            AssertProjectUnchanged();
        }

        [UnityTest]
        public IEnumerator NumericYawArrowStaysOnFloorBetweenLongFurnitureAndRing()
        {
            yield return OpenFurnishedPlan();
            preview.SelectFurniture("gesture-bench");
            yield return null;
            yield return Press("Position");
            yield return OpenField("Rotation degrees");
            yield return Press("Key 3"); yield return Press("Key 7");
            yield return null;
            var ring = GameObject.Find("Numeric rotation ring").GetComponent<FurnitureRotationRing>();
            Assert.That(project.SelectionBox("gesture-bench", false, out var root, out _), Is.True);
            Assert.That(root.eulerAngles.y, Is.EqualTo(37).Within(.01f));
            // Stress the narrowest floor gap with a long, off-centre footprint.
            var box = new Bounds(new Vector3(.04f, .3f, .05f), new Vector3(.1f, .6f, 2));
            ring.Frame(preview.Camera, root, box);
            Canvas.ForceUpdateCanvases();
            Vector2 edge = preview.Camera.WorldToScreenPoint(root.TransformPoint(box.center + Vector3.forward * box.extents.z));
            edge = (edge - BoundsInWindow(ring.transform).center) / ring.canvas.scaleFactor;
            float radius = ring.rectTransform.rect.width * .5f;
            var vertices = ring.canvasRenderer.GetMesh().vertices.Select(v => (Vector2)v).ToArray();
            var inside = vertices.Where(v => v.magnitude < radius - 2).ToArray();
            Assert.That(inside, Is.Not.Empty);
            float start = inside.Min(v => Vector2.Dot(v, edge.normalized));
            Assert.That(start - edge.magnitude, Is.InRange(1f, 5f));
            Assert.That(radius - start, Is.GreaterThanOrEqualTo(10));
            var tip = vertices.Skip(vertices.Length - 3).ToArray();
            Assert.That(tip.All(v => v.magnitude <= radius + .01f), Is.True);
            Assert.That(tip.Any(v => Vector2.Distance(v, edge.normalized * radius) < .1f), Is.True);
            var tipScreen = BoundsInWindow(ring.transform).center + edge.normalized * radius * ring.canvas.scaleFactor;
            Assert.That(preview.TryFloorPoint(tipScreen, out var floor), Is.True);
            Assert.That(Mathf.Abs(floor.x), Is.LessThan(2f));
            Assert.That(Mathf.Abs(floor.z), Is.LessThan(1.8f));
            var sideways = Vector2.Perpendicular(edge.normalized);
            Assert.That(tip.Max(v => Vector2.Dot(v, sideways)), Is.GreaterThan(3));
            Assert.That(tip.Min(v => Vector2.Dot(v, sideways)), Is.LessThan(-3));
            yield return Press("Keypad Cancel");
        }

        static IEnumerator OpenField(string name)
        {
            var input = GameObject.Find(name).GetComponent<TMP_InputField>();
            ExecuteEvents.Execute(input.gameObject, CheckTarget(input), ExecuteEvents.pointerClickHandler);
            yield return null;
            Assert.That(GameObject.Find("Numeric keypad"), Is.Not.Null);
        }
    }
}

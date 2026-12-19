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

namespace Ois.RoomPreview.Tests
{
    public sealed class PhoneLayoutTests : CataloguePreferenceFixture
    {
        static readonly string[] Phones = { "SE", "13 mini", "13", "15 Pro", "13 Pro Max", "320 stress" };

        internal static PhoneLayout.Profile ProfileFor(string phone) => phone switch
        {
            "SE" => new PhoneLayout.Profile(375, 667, 0, 0),
            "13 mini" => new PhoneLayout.Profile(375, 812, 50, 34),
            "13" => new PhoneLayout.Profile(390, 844, 47, 34),
            "15 Pro" => new PhoneLayout.Profile(393, 852, 59, 34),
            "13 Pro Max" => new PhoneLayout.Profile(428, 926, 47, 34),
            _ => new PhoneLayout.Profile(320, 568, 0, 0)
        };

        [Test]
        public void UIKitPointsMapToUnityPixelsAcrossOrientationChanges()
        {
            var portrait = new Rect(0, 0, 1170, 2532);
            Assert.That(PhoneLayout.TryAppleFrame(portrait, new(390, 844), new(0, 34, 0, 47),
                out var portraitSafe, out var scale));
            Assert.That(scale, Is.EqualTo(3));
            Assert.That(portraitSafe, Is.EqualTo(new Rect(0, 102, 1170, 2289)));
            var landscape = new Rect(0, 0, 2532, 1170);
            Assert.That(PhoneLayout.TryAppleFrame(landscape, new(390, 844), new(0, 34, 0, 47),
                out _, out _), Is.False, "Reject stale portrait metrics during rotation.");
            Assert.That(PhoneLayout.TryAppleFrame(landscape, new(844, 390), new(47, 21, 47, 0),
                out var landscapeSafe, out scale));
            Assert.That(scale, Is.EqualTo(3));
            Assert.That(landscapeSafe, Is.EqualTo(new Rect(141, 63, 2250, 1107)));
            Assert.That(PhoneLayout.AboveKeyboard(landscapeSafe, 530).yMin, Is.EqualTo(530));
        }

        [UnityTest]
        public IEnumerator FinishOptionsRetainScrolledPosition([Values("Walls", "Trim", "Furniture")] string sheet)
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-finish-scroll-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(folder);
                var room = PlanRoom.FromMeasured(new RoomState(4, 3, 2.6));
                var floor = new FloorPlan(new[] { room }).WithFurniture(room.Id,
                    new FurnitureItem("stool", FurnitureAsset.Stool.Revision, default, 0));
                store.Save(new FloorHistory(floor), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = ProfileFor("320 stress");
                project.UseStore(store);
                yield return Press("Settings");
                yield return Press("Done");
                yield return Press("Open saved room");
                if (sheet == "Walls")
                {
                    yield return Press("Surfaces");
                    yield return Press("Walls");
                    yield return Press("Custom colour");
                    yield return CheckScroll("Wall finish sheen", 65);
                }
                else if (sheet == "Trim")
                {
                    yield return Press("Build");
                    yield return Press("Trim");
                    yield return CheckScroll("Next trim sheen", 95);
                }
                else
                {
                    preview.SelectFurniture("stool");
                    yield return null;
                    yield return Press("Material & colour");
                    // A short landscape window makes the single-slot palette scrollable.
                    preview.Overlay.PreviewProfile = new PhoneLayout.Profile(568, 270, 0, 0);
                    yield return null;
                    yield return CheckScroll("Sage", 30);
                    Assert.That(project.Furniture("stool").SlotColours["finish"], Is.EqualTo("80947B"));
                    yield return CheckScroll("Restore original", 60);
                    Assert.That(project.Furniture("stool").SlotColours.ContainsKey("finish"), Is.False);
                }
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

            static IEnumerator CheckScroll(string action, float offset)
            {
                var button = FindButton(action);
                var list = button.GetComponentInParent<ScrollRect>();
                list.content.anchoredPosition = Vector2.up * offset;
                yield return null;
                var click = CheckTarget(button);
                float before = list.content.anchoredPosition.y;
                Assert.That(before, Is.GreaterThan(5), action);
                ExecuteEvents.Execute(button.gameObject, click, ExecuteEvents.pointerClickHandler);
                yield return null;
                yield return null;
                var after = FindButton(action).GetComponentInParent<ScrollRect>();
                Assert.That(after.content.anchoredPosition.y, Is.EqualTo(before).Within(1), action);
            }
        }

        [UnityTest]
        public IEnumerator FloatingControlsLeaveRoomInteractiveAcrossResize()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-floating-" + Guid.NewGuid().ToString("N"));
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                overlay.PreviewProfile = ProfileFor("13");
                project.UseStore(new RoomSaveStore(folder));
                yield return Press("Create room or floor plan");
                yield return Press("Living room");
                yield return Press("Rectangle");
                yield return Press("Create room");
                yield return Press("3D");
                var safe = BoundsInWindow(RectFor("Safe area"));
                float total = safe.width * safe.height;
                var chrome = GameObject.Find("Floating editor controls");
                var buttons = chrome.GetComponentsInChildren<Button>();
                CollectionAssert.AreEquivalent(new[] { "All rooms", "More", "2D", "Camera ball", "Add", "Undo", "Redo" },
                    buttons.Select(button => button.name));
                foreach (var button in buttons) CheckTarget(button);
                float occupied = buttons.Sum(button =>
                {
                    var rect = BoundsInWindow(button.transform);
                    return rect.width * rect.height;
                });
                Assert.That(1 - occupied / total, Is.GreaterThanOrEqualTo(.75f));
                Assert.That(overlay.IsInStage(new Vector2(safe.center.x, safe.yMax - 4)), Is.True,
                    "The old full-width upper band must accept scene touches between floating controls.");
                Assert.That(BoundsInWindow(FindButton("Camera ball").transform).center.x, Is.EqualTo(safe.center.x).Within(1));
                foreach (var profile in new[] { ProfileFor("320 stress") }.Concat(TabletWindows()).Append(ProfileFor("13")))
                {
                    overlay.PreviewProfile = profile;
                    yield return null;
                    foreach (var button in buttons) CheckTarget(button);
                    yield return Press("More");
                    foreach (var action in new[] { "Save", "Share", "Settings" }) CheckTarget(FindButton(action));
                    yield return Press("More");
                }

                yield return Press("Furnish");
                CheckSolidSheet(RectFor("Context"));
                var field = Input("Search furniture");
                field.text = "Oak";
                var cameraRect = overlay.RenderFrame;
                Assert.That(preview.Camera.pixelRect.width, Is.EqualTo(cameraRect.width).Within(1));
                foreach (var profile in new[]
                {
                    new PhoneLayout.Profile(844, 390, 0, 21, 47, 47),
                }.Concat(TabletWindows()).Append(ProfileFor("13")))
                {
                    overlay.PreviewProfile = profile;
                    yield return null;
                    yield return null;
                    Canvas.ForceUpdateCanvases();
                    Assert.That(Input("Search furniture"), Is.SameAs(field));
                    Assert.That(field.text, Is.EqualTo("Oak"));
                    CheckTarget(field);
                    safe = BoundsInWindow(RectFor("Safe area"));
                    var bounds = BoundsInWindow(RectFor("Context"));
                    Assert.That(safe.Contains(bounds.min) && safe.Contains(bounds.max), Is.True);
                    var scene = new Vector2(safe.xMin + safe.width * .08f, safe.center.y);
                    Assert.That(overlay.IsInStage(scene), Is.True);
                    if (profile.Width >= 844)
                    {
                        Assert.That(bounds.xMin, Is.GreaterThan(safe.center.x));
                        var hits = new List<RaycastResult>();
                        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = scene }, hits);
                        Assert.That(hits, Is.Empty, "The side sheet must leave the scene beside it touchable.");
                    }
                }
                yield return Press("Close Furniture");
                yield return Press("Settings");
                var settings = RectFor("Settings sheet");
                CheckSolidSheet(settings);
                Assert.That(BoundsInWindow(settings).width, Is.LessThan(safe.width));
                yield return Press("Done");
                // Add opens Furniture directly. Surfaces is under More and Build is on the plan.
                yield return Press("Add");
                CheckSolidSheet(RectFor("Context"));
                CheckTarget(Input("Search furniture"));
                yield return Press("Close Furniture");
                yield return Press("More");
                CheckTarget(FindButton("Surfaces"));
                yield return Press("More");
                yield return Press("2D");
                CheckTarget(FindButton("Build"));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        // Logical app-window sizes exercise resize and split-window reflow.
        // Device Simulator separately checks the actual device profiles/cutouts;
        // these bounds do not represent a native multitasking or gesture run.
        static PhoneLayout.Profile[] TabletWindows() => new[]
        {
            new PhoneLayout.Profile(820, 1180, 24, 20), // iPad portrait
            new PhoneLayout.Profile(1180, 820, 24, 20), // iPad landscape
            new PhoneLayout.Profile(507, 820, 24, 20), // iPad split window
            new PhoneLayout.Profile(800, 1280, 24, 24), // Galaxy Tab portrait
            new PhoneLayout.Profile(1280, 800, 24, 24), // Galaxy Tab landscape
            new PhoneLayout.Profile(592, 800, 24, 24) // Galaxy Tab split window
        };

        static void CheckSolidSheet(RectTransform sheet)
        {
            var surface = sheet.GetComponent<Image>();
            Assert.That(surface && surface.raycastTarget, Is.True, sheet.name);
            Assert.That((Color32)surface.color, Is.EqualTo(new Color32(245, 245, 245, 255)),
                "Sheets use the approved opaque neutral surface.");
        }

        [UnityTest]
        public IEnumerator MeasuredWorkflowFitsPortrait([ValueSource(nameof(Phones))] string phone)
        {
            var profile = ProfileFor(phone);
            string folder = Path.Combine(Path.GetTempPath(), "ois-layout-" + Guid.NewGuid().ToString("N"));
            string unitKey = MeasuredOverlay.UnitKey;
            bool hadUnit = PlayerPrefs.HasKey(unitKey);
            int previousUnit = PlayerPrefs.GetInt(unitKey);
            bool captureResolution = !Application.isEditor && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OIS_PHONE_CAPTURES"));
            var initialWindow = (Screen.width, Screen.height, Screen.fullScreenMode);
            try
            {
                if (captureResolution)
                {
                    Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                    for (int frame = 0; frame < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); frame++)
                        yield return null;
                }
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                overlay.PreviewProfile = profile;
                project.UseStore(new RoomSaveStore(folder));
                yield return null;
                Canvas.ForceUpdateCanvases();
                var safe = RectFor("Safe area");
                // Canvas root rounding can quantize its edge by one framebuffer pixel.
                float pixelInPoints = 1 / overlay.GetComponent<Canvas>().scaleFactor;
                Assert.That(safe.rect.width, Is.EqualTo(profile.Width).Within(pixelInPoints));
                Assert.That(safe.rect.height, Is.EqualTo(profile.Height - profile.Top - profile.Bottom).Within(pixelInPoints));
                Assert.That(BoundsInWindow(RectFor("Safe area")).yMin - preview.Camera.pixelRect.yMin,
                    Is.EqualTo(profile.Bottom * overlay.GetComponent<Canvas>().scaleFactor).Within(1));
                Assert.That(preview.Camera.pixelRect.yMax - BoundsInWindow(safe).yMax,
                    Is.EqualTo(profile.Top * overlay.GetComponent<Canvas>().scaleFactor).Within(1));

                yield return Press("Settings");
                yield return Press("Metres");
                yield return Press("Done");
                yield return Press("Create room or floor plan");
                yield return Press("Living room");
                yield return Press("Rectangle");
                Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
                CheckTarget(FindButton("Edit dimension"));
                yield return Press("Edit dimension");
                yield return Press("Dimension key 0");
                yield return Press("Dimension Done", false);
                Assert.That(project.Draft.Proposed.Interior.Width, Is.EqualTo(4));
                yield return Press("Dimension Cancel");
                yield return Press("Create room");
                Assert.That(GameObject.Find("Context"), Is.Null);
                CheckPlanFit(preview);
                yield return Capture(phone, "plan", preview.Camera);
                yield return Press("Build");
                yield return Press("Doors / openings");
                Assert.That(GameObject.Find("Width input"), Is.Null, "The visual palette does not force exact measurements before placement.");
                yield return Press("Opening choice Doorway legacy");
                Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
                Assert.That(overlay.OpeningProposal, Is.Not.Null);
                Assert.That(overlay.OpeningProposal.Kind, Is.EqualTo(OpeningKind.Doorway));
                Assert.That(GameObject.Find("From Living room corner A input"), Is.Null, "Exact offsets stay optional on every phone profile.");
                overlay.PickOpeningWall(new PlanPoint(-1.15, -1.56));
                CheckTarget(FindButton("Advanced opening dimensions"));
                yield return Press("Advanced opening dimensions");
                yield return Capture(phone, "doorway", preview.Camera);
                var offset = Input("From Living room corner A input");
                CheckTarget(offset);
                offset.text = "0";
                yield return Press("Commit opening", false);
                Assert.That(project.Floor.Openings, Is.Empty);
                offset.text = "0.40";
                yield return Press("Commit opening");
                Assert.That(project.Floor.Openings.Single().Offset, Is.EqualTo(.4));
                CheckPlanFit(preview);

                yield return Press("3D");
                Assert.That(preview.Zoom, Is.GreaterThan(1), "The free view starts closer than the full-room fit.");
                preview.ResetView();
                CheckOrbitFit(preview);
                yield return Press("Furnish");
                CheckOrbitFit(preview);
                yield return Capture(phone, "furniture", preview.Camera);
                var search = Input("Search furniture");
                CheckTarget(search);
                search.text = "zzz";
                Assert.That(VisibleLabel("No matching furniture"), Is.True);
                Assert.That(GameObject.Find("Preview Oak bench"), Is.Null);
                yield return Press("Expand furniture");
                Assert.That(Input("Search furniture"), Is.SameAs(search));
                Assert.That(search.text, Is.EqualTo("zzz"));
                Assert.That(overlay.FramingStage.height / overlay.SceneScale,
                    Is.GreaterThanOrEqualTo(100), "An expanded catalogue leaves a live scene above it.");
                search.text = "Oak bench";
                yield return Press("Preview Oak bench");
                yield return TapAwayToKeepFurniture(selectAfter: true);
                yield return Press("Surfaces");
                yield return Press("Flooring");
                yield return Press("Walnut");
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                yield return Press("2D");
                Physics.SyncTransforms();
                var bench = preview.Bench.GetComponent<BoxCollider>().bounds.center;
                Assert.That(preview.SelectBench(preview.Camera.WorldToScreenPoint(bench)), Is.True);
                yield return null;
                preview.RotateBench();
                Assert.That(project.ActiveRoom.Furnishings.Single().Yaw, Is.EqualTo(15));
                yield return Press("Walk");
                var eye = preview.Camera.transform.position;
                yield return DragJoystick(Vector2.up);
                Assert.That(preview.Camera.transform.position, Is.Not.EqualTo(eye));
                yield return DragJoystick(Vector2.down);
                Assert.That(project.Editable, Is.False);
                yield return Press("Exit Walk");
                Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
                yield return Press("Projects");
                yield return Press("Cancel");
                yield return Press("Projects");
                yield return Press("Save and close");
                yield return Press("Open saved room");
                yield return Capture(phone, "editor", preview.Camera);
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                Assert.That(project.ActiveRoom.Furnishings.Single().Yaw, Is.EqualTo(15));
                yield return Press("Save", requireEnabled: false);
                yield return Press("Build");
                yield return Press("Room dimensions");
                yield return Press("Apply");
                Assert.That(project.Dirty, Is.False);

                // Cut the available height to the space above a docked keyboard.
                // The actual software keyboard and input method are checked on-device.
                yield return Press("Build");
                yield return Press("Room dimensions");
                overlay.PreviewProfile = new PhoneLayout.Profile(profile.Width, profile.Height, profile.Top, profile.Height - profile.Top - 235);
                yield return null;
                var ceiling = Input("Ceiling height input");
                var scroll = Object.FindAnyObjectByType<ScrollRect>();
                PhoneLayout.Reveal(scroll, ceiling.GetComponent<RectTransform>());
                CheckTarget(ceiling, reveal: false);
                yield return Press("Apply");
                overlay.PreviewProfile = profile;
                yield return null;
                yield return Press("Undo");
                yield return Press("Save");
                yield return Press("Projects");
                File.WriteAllText(Path.Combine(folder, "room.json"), "corrupt layout test save");
                yield return Press("Open saved room");
                Assert.That(project.Recovered, Is.True);
                Assert.That(VisibleLabel("Opened the previous save. Close to protect the original files."), Is.True);
            }
            finally
            {
                if (captureResolution) Screen.SetResolution(initialWindow.width, initialWindow.height, initialWindow.fullScreenMode);
                if (hadUnit) PlayerPrefs.SetInt(unitKey, previousUnit);
                else PlayerPrefs.DeleteKey(unitKey);
                PlayerPrefs.Save();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void KeyboardAndSheetUseAvailableSpace()
        {
            var safe = new Rect(0, 102, 1170, 2289);
            Assert.That(PhoneLayout.AboveKeyboard(safe, 0), Is.EqualTo(safe));
            Assert.That(PhoneLayout.AboveKeyboard(safe, 1002), Is.EqualTo(new Rect(0, 1002, 1170, 1389)));
            Assert.That(PhoneLayout.SheetHeight(320, 260, false), Is.EqualTo(106));
            Assert.That(PhoneLayout.SheetHeight(320, 260, true), Is.EqualTo(188));
        }

        static IEnumerator Capture(string phone, string screen, Camera camera)
        {
            string directory = Environment.GetEnvironmentVariable("OIS_PHONE_CAPTURES");
            if (string.IsNullOrEmpty(directory) || (Application.isEditor && Application.isBatchMode)) yield break;

            yield return new WaitForEndOfFrame();
            var frame = camera.pixelRect;
            int x = Mathf.Max(0, Mathf.RoundToInt(frame.xMin));
            int y = Mathf.Max(0, Mathf.RoundToInt(frame.yMin));
            int width = Mathf.Min(Screen.width - x, Mathf.RoundToInt(frame.width));
            int height = Mathf.Min(Screen.height - y, Mathf.RoundToInt(frame.height));
            var phonePixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            phonePixels.ReadPixels(new Rect(x, y, width, height), 0, 0);
            phonePixels.Apply();
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, $"{phone.Replace(' ', '-')}-{screen}.png"), phonePixels.EncodeToPNG());
            Object.Destroy(phonePixels);
        }

        static void CheckPlanFit(RoomPreview preview)
        {
            var guides = BoundsInWindow(RectFor("Plan measurements"));
            foreach (var corner in new[] { new Vector3(-2.12f, 0, -1.62f), new Vector3(2.12f, 0, 1.62f) })
            {
                Assert.That(guides.Contains(preview.Camera.WorldToScreenPoint(corner)), Is.True);
            }
        }

        static void CheckOrbitFit(RoomPreview preview)
        {
            var visible = preview.Overlay.FramingStage;
            foreach (var x in new[] { -2.12f, 2.12f })
            foreach (var z in new[] { -1.62f, 1.62f })
            {
                Assert.That(visible.Contains(preview.Camera.WorldToScreenPoint(new Vector3(x, 0, z))), Is.True);
            }
            Assert.That(visible.Contains(preview.Camera.WorldToScreenPoint(new Vector3(-2.12f, 2.6f, 1.62f))), Is.True);
            var projected = (from x in new[] { -2.12f, 2.12f }
                             from y in new[] { 0f, 2.6f }
                             from z in new[] { -1.62f, 1.62f }
                             select preview.Camera.WorldToScreenPoint(new Vector3(x, y, z))).ToArray();
            float occupied = Mathf.Max((projected.Max(p => p.x) - projected.Min(p => p.x)) / visible.width,
                (projected.Max(p => p.y) - projected.Min(p => p.y)) / visible.height);
            foreach (var point in projected)
            {
                Assert.That(point.z, Is.GreaterThan(preview.Camera.nearClipPlane));
                Assert.That(visible.Contains(point), Is.True, "Every room-bound corner stays above the sheet.");
            }
            Assert.That(occupied, Is.GreaterThan(.6f), "The room should use the available stage, including above a sheet.");
        }

        static bool VisibleLabel(string text) => Object.FindObjectsByType<TextMeshProUGUI>()
            .Any(label => label.text == text && !label.canvasRenderer.cull);

        static TMP_InputField Input(string name) => Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);

        static RectTransform RectFor(string name) => GameObject.Find(name).GetComponent<RectTransform>();

        internal static Rect BoundsInWindow(Transform target)
        {
            var corners = new Vector3[4];
            ((RectTransform)target).GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        internal static PointerEventData CheckTarget(Selectable control, bool reveal = true)
        {
            Canvas.ForceUpdateCanvases();
            var rect = control.GetComponent<RectTransform>();
            var scroll = control.GetComponentInParent<ScrollRect>();
            if (scroll && reveal)
            {
                PhoneLayout.Reveal(scroll, rect);
                Canvas.ForceUpdateCanvases();
            }

            Assert.That(rect.rect.width, Is.GreaterThanOrEqualTo(PhoneLayout.Target - .05f), control.name);
            Assert.That(rect.rect.height, Is.GreaterThanOrEqualTo(PhoneLayout.Target - .05f), control.name);
            var target = BoundsInWindow(rect);
            var safe = BoundsInWindow(RectFor("Safe area"));
            Assert.That(target.xMin, Is.GreaterThanOrEqualTo(safe.xMin - .1f), control.name);
            Assert.That(target.xMax, Is.LessThanOrEqualTo(safe.xMax + .1f), control.name);
            Assert.That(target.yMin, Is.GreaterThanOrEqualTo(safe.yMin - .1f), control.name);
            Assert.That(target.yMax, Is.LessThanOrEqualTo(safe.yMax + .1f), control.name);
            var click = new PointerEventData(EventSystem.current) { position = target.center, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(click, hits);
            var graphic = control.targetGraphic;
            Assert.That(hits.FirstOrDefault().gameObject, Is.SameAs(control.gameObject),
                $"{control.name}: target {target}, safe {safe}, scroll {(scroll ? BoundsInWindow(scroll.viewport).ToString() : "-")}, " +
                $"graphic depth {graphic.depth}, culled {graphic.canvasRenderer.cull}, raycast {graphic.raycastTarget}, " +
                $"screen {Screen.width}x{Screen.height}, hits {string.Join(", ", hits.Select(hit => hit.gameObject.name))}");
            return click;
        }

        internal static IEnumerator Press(string name, bool requireEnabled = true)
        {
            yield return null;
            if (ViewIsAlreadyActive(name)) yield break;
            string action = EditorButton(name);
            string route = FindButton(action) ? null : EditorRoute(name);
            if (route != null) yield return Press(route);
            action = EditorButton(name);
            var button = FindButton(action);
            Assert.That(button, Is.Not.Null, "Expected " + action + " while requesting " + name);
            Assert.That(button.IsInteractable(), Is.EqualTo(requireEnabled), name);
            var click = CheckTarget(button);
            if (requireEnabled) ExecuteEvents.Execute(button.gameObject, click, ExecuteEvents.pointerClickHandler);
            yield return null;
            if (route == "Settings" && requireEnabled) yield return Press("Done");
        }

        internal static IEnumerator TapAwayToKeepFurniture(bool expectDismiss = true, bool selectAfter = false)
        {
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var overlay = preview.Overlay;
            string placedId = overlay.PendingFurniture?.Id ?? preview.FurnitureId;
            Assert.That(GameObject.Find("Place item"), Is.Null, "Valid placement has no confirmation button.");
            Assert.That(placedId, Is.Not.Null, "Tap-away operates on an already inserted or explicitly selected identity.");
            var stage = overlay.FramingStage;
            Vector2[] candidates = { new(stage.xMin + 26 * overlay.SceneScale, stage.yMax - 26 * overlay.SceneScale),
                new(stage.xMax - 26 * overlay.SceneScale, stage.yMax - 26 * overlay.SceneScale),
                new(stage.xMin + 26 * overlay.SceneScale, stage.yMin + 26 * overlay.SceneScale) };
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var placed = project.Furniture(placedId);
            Assert.That(placed, Is.Not.Null, "Catalogue selection is already committed before tap-away.");
            var beforeTap = project.Floor;
            int count = project.ActiveRoom.Furnishings.Count();
            Vector2 point = candidates.First(value =>
            {
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = value }, hits);
                return hits.Count == 0 && overlay.IsInStage(value) && preview.HitFurniture(value) == null;
            });
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var editor = settings.editorInputBehaviorInPlayMode;
            var update = settings.updateMode;
            bool run = Application.runInBackground;
            Touchscreen touch = null;
            try
            {
                Application.runInBackground = true;
                settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                touch = InputSystem.AddDevice<Touchscreen>();
                touch.MakeCurrent();
                InputSystem.QueueStateEvent(touch, new TouchState());
                yield return null; yield return null; yield return null;
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 7717, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                if (settings.updateMode == InputSettings.UpdateMode.ProcessEventsManually) InputSystem.Update();
                yield return null; yield return null;
                var gestureFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                Assert.That(typeof(RoomInput).GetField("gesture", gestureFlags)?.GetValue(Object.FindAnyObjectByType<RoomInput>()).ToString(), Is.EqualTo("Scene"),
                    "Tap begins on scene: current=" + Touchscreen.current?.deviceId + ", scoped=" + touch.deviceId + ", point=" + point + ", stage=" + overlay.FramingStage);
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 7717, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                if (settings.updateMode == InputSettings.UpdateMode.ProcessEventsManually) InputSystem.Update();
                yield return null; yield return null;
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                object Read(string name) => typeof(MeasuredOverlay).GetField(name, flags)?.GetValue(overlay);
                Assert.That(project.Floor, Is.SameAs(beforeTap), "Tap-away must not add, delete or reinsert a committed item.");
                Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(count));
                Assert.That(project.Furniture(placedId).SameAs(placed), Is.True);
                Assert.That(overlay.PendingFurniture == null, Is.EqualTo(expectDismiss),
                    $"Tap away: ready={project.FurnitureReady(placedId)}, failed={project.FurnitureFailed(placedId)}, placement={Read("furniturePlacementError")}, drag={Read("dragStart")}, height={Read("mountHeightValid")}, valid={typeof(MeasuredOverlay).GetProperty("PlacementContextValid", flags)?.GetValue(overlay)}, status={project.Status}, gesture={typeof(RoomInput).GetField("gesture", flags)?.GetValue(Object.FindAnyObjectByType<RoomInput>())}");
                if (expectDismiss)
                {
                    Assert.That(preview.FurnitureId, Is.Null, "Placing must not automatically select the object.");
                    Assert.That(GameObject.Find("Selected furniture toolbar"), Is.Null);
                    // Explicit selection setup for subsequent toolbar workflow tests.
                    if (selectAfter) { preview.SelectFurniture(placedId); yield return null; yield return null; }
                }
            }
            finally
            {
                if (touch?.added == true) InputSystem.RemoveDevice(touch);
                settings.backgroundBehavior = background; settings.editorInputBehaviorInPlayMode = editor;
                settings.updateMode = update;
                Application.runInBackground = run;
            }
        }

        internal static void PressImmediately(string name)
        {
            if (ViewIsAlreadyActive(name)) return;
            string action = EditorButton(name);
            string route = FindButton(action) ? null : EditorRoute(name);
            if (route != null) PressImmediately(route);
            action = EditorButton(name);
            var button = FindButton(action);
            Assert.That(button, Is.Not.Null, name);
            Assert.That(button.IsInteractable(), Is.True, name);
            button.onClick.Invoke();
            if (route == "Settings") PressImmediately("Done");
        }

        static Button FindButton(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(button => button.name == name);

        static bool ViewIsAlreadyActive(string name)
        {
            if (name == "Furnish" && GameObject.Find("Search furniture")) return true;
            if (name != "2D" && name != "3D") return false;
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            return preview && (name == "2D" ? preview.View == RoomView.Plan : preview.View == RoomView.Orbit);
        }

        static string EditorButton(string name) => name switch
        {
            "Furnish" => FindButton("Back to furniture") ? "Back to furniture" : "Add",
            "Size" => "Scale",
            "Remove furniture" => "Delete",
            "Walk" or "Exit Walk" => "Camera ball",
            "Levels" => "All rooms",
            "Projects" => FindButton("All projects") ? "All projects" : "Projects",
            "Exit house" => "Exit overview",
            _ => name
        };

        static string EditorRoute(string name) => name switch
        {
            "Create room or floor plan" or "Upload floor plan" or "Draw a floor plan" => "New project",
            "Surfaces" => "More",
            "Build" => FindButton("Back to editor") ? "Back to editor" : "2D",
            "Lock furniture" => "Furniture More",
            "Walk" => "3D",
            "Settings" or "Save" or "Share" => "More",
            "Undo" or "Redo" => "Settings",
            "Projects" or "Room" or "Exit house" => "All rooms",
            _ => null
        };

        static IEnumerator DragJoystick(Vector2 direction)
        {
            var ball = FindButton("Camera ball");
            var click = CheckTarget(ball);
            click.pointerId = 31001;
            click.pressPosition = click.position;
            ExecuteEvents.Execute(ball.gameObject, click, ExecuteEvents.pointerDownHandler);
            click.position += direction * (25 * Object.FindAnyObjectByType<MeasuredOverlay>().SceneScale);
            ExecuteEvents.Execute(ball.gameObject, click, ExecuteEvents.dragHandler);
            yield return new WaitForSecondsRealtime(.18f);
            ExecuteEvents.Execute(ball.gameObject, click, ExecuteEvents.pointerUpHandler);
        }
    }
}

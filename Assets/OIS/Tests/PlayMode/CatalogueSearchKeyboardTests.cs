using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using Unity.Profiling;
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
    // This fixture also compiles at the pre-fix source: optional result-queue
    // counters use reflection so the same queued route can record both builds.
    public sealed class CatalogueSearchKeyboardTests : CataloguePreferenceFixture
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        string folder;
        MeasuredOverlay overlay;
        SearchReport report;
        Mouse mouse;
        Touchscreen touch;
        int nextTouch = 18000;
        TMP_InputField field;
        Component updates;
        readonly List<KeySample> samples = new();
#if UNITY_EDITOR
        GlassAppRenderingTests.EditorGameViewScope viewport;
        [UnitySetUp]
        public IEnumerator RequireFullResolutionSearchViewport()
        {
            viewport = GlassAppRenderingTests.EditorGameViewScope.ConfigureCanonical();
            for (int frame = 0; frame < 160 && !viewport.HasActualPixels; ++frame)
            { viewport.Repaint(); yield return new WaitForSecondsRealtime(.025f); }
            Assert.That(viewport.HasActualPixels, Is.True, viewport.Diagnostics);
        }
#endif

        [TearDown]
        public void CleanupSearchFixture()
        {
            if (report != null)
            {
                report.samples = samples.ToArray();
                report.finalText = field ? field.text : "field released";
                report.resultRequested = Counter("Requested");
                report.resultApplied = Counter("Applied");
                report.resultCoalesced = Counter("Coalesced");
                report.maximumResultPendingFrames = Counter("MaximumPendingFrames");
                report.maximumResultPendingMs = Number("MaximumPendingMilliseconds");
                report.maximumResultApplyMs = Number("MaximumApplyMilliseconds");
                string json = JsonUtility.ToJson(report, true);
                string destination = Environment.GetEnvironmentVariable("OIS_SEARCH_INPUT_RESULTS");
                if (!string.IsNullOrWhiteSpace(destination))
                {
                    Assert.That(Path.IsPathRooted(destination), Is.True);
                    string path = Path.Combine(destination, report.pointer + ".json");
                    Directory.CreateDirectory(destination); File.WriteAllText(path, json);
                    TestContext.WriteLine("Queued search report: " + path);
                }
                else TestContext.WriteLine(json);
            }
            if (overlay) overlay.enabled = false;
#if UNITY_EDITOR
            viewport?.Dispose(); viewport = null;
#endif
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
            samples.Clear(); report = null;
        }

        [UnityTest]
        public IEnumerator RapidQueuedPointerKeysKeepExactTextCaretFocusAndSearchResults([Values("mouse", "touch")] string pointer)
        {
            var settings = InputSystem.settings;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            Application.runInBackground = true;
            mouse = pointer == "mouse" ? InputSystem.AddDevice<Mouse>() : null;
            touch = pointer == "touch" ? InputSystem.AddDevice<Touchscreen>() : null;
            folder = Path.Combine(Path.GetTempPath(), "ois-search-queued-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(7.4, 6.8, 2.8))), 0);
            byte[] saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            PlayerPrefs.DeleteKey(MeasuredOverlay.CataloguePreferenceKey);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13"); project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room"); yield return PhoneLayoutTests.Press("Furnish");
            if (TouchScreenKeyboard.isSupported) Assert.Ignore("This route measures the custom desktop/Remote keyboard; native keyboard acceptance is separate.");
            field = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
            updates = field.GetComponents<MonoBehaviour>().FirstOrDefault(component => component.GetType().Name == "CatalogueSearchUpdates");
            report = new SearchReport
            {
                sourceSha = Environment.GetEnvironmentVariable("OIS_LATENCY_SOURCE_SHA") ?? "unset",
                pointer = pointer, unity = Application.unityVersion, screen = Screen.width + "x" + Screen.height,
                catalogueEntries = FurnitureAsset.Browse.Count, hasResultQueue = updates != null,
                scope = "Synthetic local queued InputSystem state -> InputSystemUIInputModule -> actual raycast key -> synchronous text event; " +
                    "one frame down/one frame up, no per-key forced canvas or direct key invocation. " +
                    "Frame-granular observation includes local scheduling; excludes physical finger, USB/Remote transport and display latency."
            };
            Assert.That(report.catalogueEntries, Is.GreaterThan(400), "Use the populated production catalogue.");
            yield return QueuedTap(field.gameObject);
            yield return null; Canvas.ForceUpdateCanvases(); // Settle the keyboard once, outside the key timing loop.
            var keyboard = field.GetComponent<FurnitureSearchKeyboard>();
            Assert.That(keyboard.IsOpen && field.isFocused, Is.True);
            var keyIdentity = GameObject.Find("Search key Q");
            var hostIdentity = GameObject.Find("Furniture keyboard host");
            var events = new List<string>();
            field.onValueChanged.AddListener(events.Add);
            KeySample active = null;
            long releaseTicks = 0;
            int releaseFrame = 0;
            field.onValueChanged.AddListener(_ =>
            {
                if (active == null) return;
                active.valueEvents++;
                active.textEventMs = (Stopwatch.GetTimestamp() - releaseTicks) * 1000d / Stopwatch.Frequency;
                active.textEventFrames = Time.frameCount - releaseFrame;
            });
            using var mainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            using var allocated = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);

            string expected = "";
            foreach (string id in new[] { "Shift", "S", "S", "S", "S", "O", "F", "A", "Space", "Numbers", "2", "3", "Backspace", "Shift", "#", "Shift", "Numbers" })
            {
                switch (id)
                {
                    case "S": expected += expected.Length == 0 ? "S" : "s"; break;
                    case "O": expected += "o"; break;
                    case "F": expected += "f"; break;
                    case "A": expected += "a"; break;
                    case "Space": expected += " "; break;
                    case "2": case "3": case "#": expected += id; break;
                    case "Backspace": expected = expected[..^1]; break;
                }
                yield return Key(id, expected, id is not ("Shift" or "Numbers"));
            }
            Assert.That(expected, Is.EqualTo("Ssssofa 2#"));

            field.selectionStringAnchorPosition = 0; field.selectionStringFocusPosition = field.text.Length;
            expected = "";
            foreach (char value in "chaise return sofa")
            {
                expected += value;
                yield return Key(value == ' ' ? "Space" : char.ToUpperInvariant(value).ToString(), expected, true);
            }
            // Mid-string edits must retain the precise insertion position even
            // though the input module deselects before every real key press.
            field.selectionStringAnchorPosition = field.selectionStringFocusPosition = 7;
            yield return Key("X", "chaise xreturn sofa", true, 8);
            yield return Key("Backspace", "chaise return sofa", true, 7);
            int settle = Time.frameCount;
            while (!Matches().Any(asset => asset.CatalogueId == "ois.design.chaise-return-sofa") && Time.frameCount - settle < 120)
                yield return null;
            report.matchIds = Matches().Select(asset => asset.CatalogueId).ToArray();
            int submissions = 0;
            field.onSubmit.AddListener(_ => submissions++);
            yield return QueuedTap(GameObject.Find("Search key Done"));
            report.finalText = field.text;
            Assert.That(samples.All(sample => sample.actual == sample.expected), Is.True,
                "Every key must be accepted exactly once. See the per-key queued-input report.");
            Assert.That(samples.All(sample => sample.focused && sample.selected && sample.keyboardOpen), Is.True,
                "Key presses must preserve the same field, keyboard and edit focus.");
            Assert.That(samples.All(sample => sample.actualCaret == sample.expectedCaret), Is.True,
                "Pointer deselection must not reset the insertion point.");
            Assert.That(samples.Where(sample => sample.textChanged).All(sample => sample.valueEvents == 1 && sample.textEventFrames <= 1), Is.True,
                "The text event must be synchronous with the delivered click, without debounce or a lost key.");
            Assert.That(field.text, Is.EqualTo("chaise return sofa"));
            Assert.That(GameObject.Find("Search key Q"), Is.Null, "Search closes its keyboard.");
            Assert.That(keyboard.IsOpen, Is.False); Assert.That(submissions, Is.EqualTo(1));
            Assert.That(report.matchIds, Does.Contain("ois.design.chaise-return-sofa"));
            // TMP consumes Escape through its native Event route (the same
            // route used by the existing inline-name cancellation regression).
            yield return QueuedTap(field.gameObject); yield return null;
            field.selectionStringAnchorPosition = field.selectionStringFocusPosition = field.text.Length;
            yield return Key("X", "chaise return sofax", true);
            Assert.That(field.text, Is.EqualTo("chaise return sofax"));
            field.ProcessEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
            field.DeactivateInputField(); yield return null;
            Assert.That(field.text, Is.EqualTo("chaise return sofa"), "Escape restores the query at edit start, not a key's temporary focus restore.");
            Assert.That(keyboard.IsOpen, Is.False);
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));

            IEnumerator Key(string id, string text, bool changed, int caret = -1)
            {
                var target = GameObject.Find("Search key " + id);
                Assert.That(target, Is.Not.Null, id);
                var sample = new KeySample { key = id, expected = text, textChanged = changed,
                    expectedCaret = caret < 0 ? text.Length : caret, appliedBefore = Counter("Applied") };
                samples.Add(sample);
                Vector2 point = HitPoint(target);
                int touchId = nextTouch++;
                Queue(point, touchId, true);
                yield return null;
                active = sample; releaseTicks = Stopwatch.GetTimestamp(); releaseFrame = Time.frameCount;
                Queue(point, touchId, false);
                yield return null;
                sample.actual = field.text; sample.actualCaret = field.selectionStringFocusPosition;
                sample.focused = field.isFocused; sample.selected = EventSystem.current.currentSelectedGameObject == field.gameObject;
                sample.keyboardOpen = keyboard.IsOpen; sample.frameMs = Time.unscaledDeltaTime * 1000d;
                sample.appliedAfter = Counter("Applied"); sample.resultApplyMs = Number("LastApplyMilliseconds");
                sample.mainThreadNs = mainThread.Valid && mainThread.Count > 0 ? mainThread.LastValue : -1;
                sample.allocatedBytes = allocated.Valid && allocated.Count > 0 ? allocated.LastValue : -1;
                active = null;
                Assert.That(GameObject.Find("Search furniture"), Is.SameAs(field.gameObject));
                Assert.That(hostIdentity.GetComponentsInChildren<SearchKeyboardButton>().Any(button => button.gameObject == keyIdentity), Is.True,
                    "Typing and changing pages must reuse the same keyboard keys.");
            }
        }

        IEnumerator QueuedTap(GameObject target)
        {
            Vector2 point = HitPoint(target); int id = nextTouch++;
            Queue(point, id, true); yield return null;
            Queue(point, id, false); yield return null;
        }
        static Vector2 HitPoint(GameObject target)
        {
            Assert.That(target, Is.Not.Null);
            var rect = target.GetComponent<RectTransform>();
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.Count > 0 && (hits[0].gameObject == target || hits[0].gameObject.transform.IsChildOf(target.transform)), Is.True,
                target.name + " must receive the actual top UI hit.");
            return point;
        }
        void Queue(Vector2 point, int id, bool down)
        {
            if (mouse != null)
            {
                var state = new MouseState { position = point };
                InputSystem.QueueStateEvent(mouse, down ? state.WithButton(MouseButton.Left) : state);
            }
            else InputSystem.QueueStateEvent(touch, new TouchState { touchId = id,
                phase = down ? UnityEngine.InputSystem.TouchPhase.Began : UnityEngine.InputSystem.TouchPhase.Ended, position = point });
        }
        IReadOnlyList<FurnitureAsset> Matches() => (IReadOnlyList<FurnitureAsset>)typeof(MeasuredOverlay).GetField("matches", Private).GetValue(overlay);
        int Counter(string name) => updates == null ? -1 : Convert.ToInt32(updates.GetType().GetProperty(name, Private)?.GetValue(updates) ?? -1);
        double Number(string name) => updates == null ? -1 : Convert.ToDouble(updates.GetType().GetProperty(name, Private)?.GetValue(updates) ?? -1);

        [Serializable] sealed class KeySample
        {
            public string key, expected, actual;
            public bool textChanged, focused, selected, keyboardOpen;
            public int expectedCaret, actualCaret, valueEvents, textEventFrames, appliedBefore, appliedAfter;
            public double textEventMs, frameMs, resultApplyMs;
            public long mainThreadNs, allocatedBytes;
        }
        [Serializable] sealed class SearchReport
        {
            public string sourceSha, pointer, unity, screen, scope, finalText;
            public int catalogueEntries, resultRequested, resultApplied, resultCoalesced, maximumResultPendingFrames;
            public bool hasResultQueue;
            public double maximumResultPendingMs, maximumResultApplyMs;
            public string[] matchIds;
            public KeySample[] samples;
        }
    }
}

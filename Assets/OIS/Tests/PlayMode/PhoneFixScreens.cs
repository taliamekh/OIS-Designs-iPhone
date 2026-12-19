using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed partial class HistoricalThemeAppScreensTests
    {
        [UnityTest, Timeout(180000)]
        public IEnumerator PhoneFixScreensAtCanonicalPhonePixels()
        {
#if UNITY_EDITOR
            gameView = CanonicalGameView.Configure();
            for (int frame = 0; frame < 160 && !gameView.Ready; frame++)
            { gameView.Repaint(); yield return new WaitForSecondsRealtime(.025f); }
            Assert.That(gameView.Ready, Is.True, gameView.Diagnostics);
#endif
            string key = MeasuredOverlay.DrawGuideKey;
            intPreferences[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : (int?)null;
            PlayerPrefs.DeleteKey(key);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview = Object.FindAnyObjectByType<RoomPreview>();
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            camera = preview.Camera;
            canvas = overlay.GetComponent<Canvas>();
            project.UseStore(new RoomSaveStore(temporaryStore));
            overlay.PreviewProfile = phone;
            yield return Settle();
            IEnumerator Press(string id) => Tap(Button(id).gameObject);
            void NoHelper(string prefix)
            {
                Assert.That(overlay.GetComponentsInChildren<TMP_Text>().Any(t =>
                    t.text != null && t.text.StartsWith(prefix, System.StringComparison.Ordinal)), Is.False, prefix);
            }
            yield return Press("Settings");
            yield return Press("Done");
            yield return Press("New project");
            yield return Capture("create", "Four centered methods and an optional project name.");
            foreach (var id in new[] { "Create room or floor plan", "Draw a floor plan", "Upload floor plan", "Scan Room" })
            {
                var label = Button(id).GetComponentsInChildren<TMP_Text>().Single();
                Assert.That(label.alignment, Is.EqualTo(TextAlignmentOptions.Center));
                Assert.That(label.isTextTruncated, Is.False);
                Assert.That(ScreenRect(label.rectTransform).center.x, Is.EqualTo(Width / 2).Within(1));
            }
            yield return Press("Upload floor plan");
            yield return Capture("picker", "Source selection over a full-screen backdrop.");
            var popup = ScreenRect(GameObject.Find("Upload dialog").GetComponent<RectTransform>());
            Assert.That(popup.width, Is.EqualTo(popup.height).Within(1));
            Assert.That(popup.center.x, Is.EqualTo(Width / 2).Within(1));
            Assert.That(ScreenRect(GameObject.Find("Upload backdrop").GetComponent<RectTransform>()).height,
                Is.EqualTo(Height).Within(1));
            yield return Press("Cancel");
            yield return Press("Scan Room");
            Assert.That(GameObject.Find("Receiver address"), Is.Null);
            Assert.That(GameObject.Find("Receive stream"), Is.Null);
            Assert.That(GameObject.Find("Feature guide"), Is.Null);
            Assert.That(overlay.ReviewScanFile(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                Application.dataPath, "../Tools/Scanning/asymmetric.json"))), Is.True);
            yield return Settle();
            NoHelper("Check the outline");
            yield return Capture("scan-review", "Review of synthetic wall coordinates without camera input.");
            yield return Press("Back");
            yield return Press("Draw a floor plan");
            yield return Capture("draw-guide", "Drawing controls stay interactive during instruction.");
            Assert.That(ScreenRect(Button("Fit").GetComponent<RectTransform>()).Overlaps(
                ScreenRect(GameObject.Find("Feature guide").GetComponent<RectTransform>())), Is.False);
            var instruction = GameObject.Find("Instruction").GetComponentInChildren<TMP_Text>();
            Assert.That(instruction.alignment, Is.EqualTo(TextAlignmentOptions.Center));
            Assert.That(ScreenRect(instruction.rectTransform).center.x, Is.EqualTo(Width / 2).Within(1));
            Assert.That(instruction.isTextTruncated, Is.False);
            yield return Press("Next step");
            yield return Capture("draw-drag", "Animated wall drag.");
            yield return Press("Cancel");
            NoHelper("Tap a start point");
            yield return Press("Anchor");
            NoHelper("Tap a wall to place");
            yield return Capture("anchor", "Anchor controls with the guide dismissed.");
            yield return Press("Draw wall");
            yield return Press("Guide info");
            yield return Capture("replay", "Drawing guide replay prompt.");
            yield return Press("No");
            yield return Press("Back");
            yield return Press("T-shape");
            yield return Capture("preset", "Starting shape before creation.");
            yield return Press("Create room");
            Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
            yield return Capture("plan", "Concave floor in plan view.");
            var safe = PhoneLayout.Measure(phone).safe;
            foreach (var id in new[] { "3D", "Add", "Build" })
            {
                var bounds = ScreenRect(Button(id).GetComponent<RectTransform>());
                Assert.That(safe.Contains(bounds.center), Is.True, id);
                Assert.That(bounds.yMin, Is.GreaterThan(safe.yMin), id);
                Assert.That(bounds.xMin, Is.GreaterThanOrEqualTo(safe.xMin), id);
                Assert.That(bounds.xMax, Is.LessThanOrEqualTo(safe.xMax), id);
            }
            yield return Press("Edit dimension");
            yield return Capture("dimension", "Change a wall length while keeping the room visible.");
            yield return Press("Dimension Cancel");
            yield return Press("3D");
            yield return Capture("orbit", "Solid surface joins in the orbit view.");
            yield return Press("More");
            yield return Capture("more", "Viewing and editing controls.");
            yield return Press("View only");
            Assert.That(GameObject.Find("Add"), Is.Null);
            yield return Capture("view-only", "Navigation with editing disabled.");
            yield return Press("More");
            yield return Press("View only");
            yield return Press("All rooms");
            yield return Capture("rooms", "Active room and view settings.");
            yield return Press("Add level");
            yield return Capture("levels", "Level creation methods.");
            yield return Press("Back");
            yield return Press("Close All rooms");
            var item = new FurnitureItem(Selected, FurnitureAsset.Bench.Revision, new PlanPoint(0, .85), 0);
            Assert.That(project.SetFurniture(project.Floor, item), Is.True);
            preview.SelectFurniture(Selected);
            yield return Settle();
            yield return Press("Position");
            NoHelper("Live preview");
            yield return Capture("position", "Object placement fields.");
            yield return Tap(Field("Rotation degrees").gameObject);
            yield return Press("Key 4");
            yield return Press("Key 5");
            yield return Capture("rotation-diagonal", "45 degree floor indicator.");
            yield return Press("Keypad Cancel");
            yield return Tap(Field("Rotation degrees").gameObject);
            yield return Press("Key 9");
            yield return Press("Key 0");
            yield return Capture("rotation", "Numeric rotation preview.");
            yield return Press("Keypad Cancel");
            yield return Press("Cancel");
            preview.ClearSelection();
            yield return Settle();
            yield return Press("All rooms");
            yield return Press("All projects");
            if (FindButton("Save and close"))
            {
                yield return Capture("close", "Close room confirmation.");
                yield return Press("Save and close");
            }
        }
    }
}

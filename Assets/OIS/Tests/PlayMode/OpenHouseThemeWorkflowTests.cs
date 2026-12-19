using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class OpenHouseThemeWorkflowTests
    {
        [UnityTest]
        public IEnumerator DrawingShortcutUsesTheExistingRoomDraft()
        {
            var folder = Path.Combine(Path.GetTempPath(), "ois-open-house-draw-" + Guid.NewGuid().ToString("N"));
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(new RoomSaveStore(folder));
                yield return PhoneLayoutTests.Press("New project");
                yield return PhoneLayoutTests.Press("Draw a floor plan");
                Assert.That(project.Draft.Shape, Is.EqualTo(RoomShape.Drawn));
                Assert.That(project.Draft.Name, Is.EqualTo("Room"));
                Assert.That(Object.FindAnyObjectByType<MeasuredOverlay>().HasPlanTool, Is.True);
                Assert.That(project.IsOpen, Is.False);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator ThemeNavigationPreservesTheMeasuredEditorAndSavedRoom()
        {
            var folder = Path.Combine(Path.GetTempPath(), "ois-open-house-" + Guid.NewGuid().ToString("N"));
            IDisposable viewport = null;
#if UNITY_EDITOR
            if (!Application.isBatchMode)
                viewport = (IDisposable)typeof(RoomPreviewTests).GetNestedType("EditorPortraitViewport",
                    System.Reflection.BindingFlags.NonPublic).GetMethod("Open",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, null);
#endif
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                var overlay = preview.Overlay;
                overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
                project.UseStore(new RoomSaveStore(folder));
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                Assert.That(Find("New project"), Is.Not.Null);
                Assert.That(Find("Upload floor plan"), Is.Null, "Home has one project-creation entry.");
                Assert.That(Object.FindObjectsByType<ProjectCover>().Any(image => image.mainTexture && image.name == "Cover image"), Is.True);
                yield return Capture("01-projects", preview.Camera);
                yield return PhoneLayoutTests.Press("New project");
                foreach (string name in new[] { "Create room or floor plan", "Draw a floor plan", "Upload floor plan" })
                    PhoneLayoutTests.CheckTarget(Find(name));
                PhoneLayoutTests.CheckTarget(Find("Scan Room"));
                Assert.That(Labels().Any(label => label.text == "Coming soon"), Is.False);
                yield return Capture("02-new-project", preview.Camera);
                yield return PhoneLayoutTests.Press("Create room or floor plan");
                yield return Capture("03-room-types", preview.Camera);
                yield return PhoneLayoutTests.Press("Living room");
                yield return Capture("04-shapes", preview.Camera);
                yield return PhoneLayoutTests.Press("Rectangle");
                yield return Capture("05-dimensions", preview.Camera);
                yield return PhoneLayoutTests.Press("Create room");
                var dimensions = project.State;
                Assert.That(preview.View, Is.EqualTo(RoomView.Plan));
                yield return Capture("06-plan", preview.Camera);
                yield return PhoneLayoutTests.Press("Add");
                yield return Capture("07-add", preview.Camera);
                yield return PhoneLayoutTests.Press("Furnish");
                var search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
                search.text = "sofa";
                yield return null;
                var cards = Object.FindObjectsByType<Button>().Where(button => button.name.StartsWith("Preview ")).ToArray();
                Assert.That(cards.Length, Is.GreaterThanOrEqualTo(2));
                var positions = cards.Select(button => ((RectTransform)button.transform).anchorMin.x).Distinct().ToArray();
                CollectionAssert.AreEquivalent(new[] { 0f, .5f }, positions);
                foreach (var card in cards)
                    Assert.That(card.GetComponent<RectTransform>().rect.height, Is.GreaterThanOrEqualTo(150));
                yield return CatalogueImportTests.Until(() => cards.Any(card => card.GetComponentsInChildren<RawImage>().Any(image => image.texture)));
                yield return Capture("08-furniture", preview.Camera);
                yield return PhoneLayoutTests.Press("Filter furniture");
                yield return Capture("09-filters", preview.Camera);
                yield return PhoneLayoutTests.Press("Close Furniture");
                yield return PhoneLayoutTests.Press("Surfaces");
                yield return PhoneLayoutTests.Press("Flooring");
                yield return Capture("10-flooring", preview.Camera);
                yield return PhoneLayoutTests.Press("Choose floor material");
                yield return PhoneLayoutTests.Press(SurfaceLibrary.Name(FloorFinish.Walnut));
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Apply floor layout");
                yield return PhoneLayoutTests.Press("Surfaces");
                yield return PhoneLayoutTests.Press("Walls");
                yield return Capture("11-walls", preview.Camera);
                yield return PhoneLayoutTests.Press("Finish Cancel");
                yield return PhoneLayoutTests.Press("Surfaces");
                yield return PhoneLayoutTests.Press("Trim");
                yield return Capture("12-trim", preview.Camera);
                yield return PhoneLayoutTests.Press("Close Trim");
                yield return PhoneLayoutTests.Press("Build");
                yield return Capture("13-build", preview.Camera);
                yield return PhoneLayoutTests.Press("Doors / openings");
                yield return Capture("14-openings", preview.Camera);
                yield return PhoneLayoutTests.Press("Back");
                yield return PhoneLayoutTests.Press("Close Build");
                yield return PhoneLayoutTests.Press("All rooms");
                Assert.That(Labels().Any(label => label.text == "More options"), Is.True);
                Assert.That(Labels().Any(label => label.text == "Projects"), Is.False);
                yield return Capture("15-all-rooms", preview.Camera);
                yield return PhoneLayoutTests.Press("Close All rooms");
                yield return PhoneLayoutTests.Press("Settings");
                yield return Capture("16-settings", preview.Camera);
                yield return PhoneLayoutTests.Press("Done");
                Assert.That(project.State.Width, Is.EqualTo(dimensions.Width));
                Assert.That(project.State.Depth, Is.EqualTo(dimensions.Depth));
                Assert.That(project.State.Height, Is.EqualTo(dimensions.Height));
                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
                Assert.That(project.State.Width, Is.EqualTo(dimensions.Width));
            }
            finally
            {
                viewport?.Dispose();
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static Button Find(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(button => button.name == name);
        static TextMeshProUGUI[] Labels() => Object.FindObjectsByType<TextMeshProUGUI>();

        static IEnumerator Capture(string name, Camera camera)
        {
            string folder = Environment.GetEnvironmentVariable("OIS_THEME_CAPTURES");
            if (string.IsNullOrEmpty(folder) || Application.isBatchMode) yield break;
            yield return new WaitForEndOfFrame();
            var rect = camera.pixelRect;
            var texture = new Texture2D(Mathf.RoundToInt(rect.width), Mathf.RoundToInt(rect.height), TextureFormat.RGB24, false);
            texture.ReadPixels(rect, 0, 0);
            texture.Apply();
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
            Object.Destroy(texture);
        }
    }
}

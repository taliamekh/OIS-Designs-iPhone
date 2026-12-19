using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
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
    public sealed class MenuThemeAndFloorSheetTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator FinishScopeAndActionsUseOneRoundedHistoricalControlEach()
        {
            var host = new GameObject("Historical finish controls", typeof(RectTransform));
            host.GetComponent<RectTransform>().sizeDelta = new(300, FinishTargetPanel.PreferredHeight);
            int commits = 0, cancels = 0;
            try
            {
                var panel = FinishTargetPanel.Attach(host.GetComponent<RectTransform>(), TMP_Settings.defaultFontAsset,
                    null, null, null, () => commits++, () => cancels++);
                panel.SetSnapshot(new FinishTargetSnapshot("Room", new[]
                {
                    new FinishTargetOption("wall:0", "Wall 1", true),
                    new FinishTargetOption("wall:1", "Wall 2", false)
                }, false, true));
                yield return null;
                var buttons = host.GetComponentsInChildren<Button>();
                var sprite = ((Image)buttons[0].targetGraphic).sprite;
                Assert.That(sprite, Is.Not.Null);
                Assert.That(sprite.border, Is.EqualTo(Vector4.one * 22));
                foreach (var button in buttons)
                {
                    var images = button.GetComponentsInChildren<Image>();
                    Assert.That(images.Length, Is.EqualTo(2), button.name + " has only its rounded edge and inset Fill.");
                    Assert.That(images.All(image => image.sprite == sprite && image.type == Image.Type.Sliced), Is.True);
                    Assert.That(images.Count(image => image.raycastTarget), Is.EqualTo(1));
                    Assert.That(button.GetComponent<RectTransform>().rect.height, Is.EqualTo(44));
                }
                Assert.That(ChildFill(host, "Finish target wall:0").color, Is.EqualTo(MeasuredUiTheme.EditorChosen));
                Assert.That(ChildFill(host, "Finish target wall:1").color, Is.EqualTo(MeasuredUiTheme.EditorFill));
                Assert.That(ChildFill(host, "Finish Done").color, Is.EqualTo(MeasuredUiTheme.EditorPrimary));
                var done = buttons.Single(button => button.name == "Finish Done");
                Assert.That(done.GetComponentInChildren<TMP_Text>().color, Is.EqualTo(Color.white));
                var cancel = buttons.Single(button => button.name == "Finish Cancel");
                Assert.That(cancel.GetComponentInChildren<TMP_Text>().color, Is.EqualTo(MeasuredUiTheme.Ink));
                done.onClick.Invoke(); cancel.onClick.Invoke();
                Assert.That(commits, Is.EqualTo(1)); Assert.That(cancels, Is.EqualTo(1));
                panel.SetSnapshot(new FinishTargetSnapshot("Room", null, false, false));
                yield return null;
                Assert.That(done.interactable, Is.False);
                Assert.That(cancel.interactable, Is.True);
                Assert.That(done.GetComponent<CanvasGroup>().alpha, Is.EqualTo(.45f));
            }
            finally { Object.Destroy(host); }
        }

        [UnityTest]
        public IEnumerator FlooringAndLongLibraryStayCompactWithReachableActionsAcrossPortraitResizes()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-floor-sheet-" + Guid.NewGuid().ToString("N"));
            MeasuredOverlay overlay = null; MeasuredProject project = null;
            try
            {
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(4, 4, 3))), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                project = Object.FindAnyObjectByType<MeasuredProject>();
                overlay = Object.FindAnyObjectByType<MeasuredOverlay>(); project.UseStore(store);
                yield return PhoneLayoutTests.Press("Settings"); yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                yield return PhoneLayoutTests.Press("More"); yield return PhoneLayoutTests.Press("Surfaces");
                yield return PhoneLayoutTests.Press("Flooring");
                foreach (var profile in new[] { new PhoneLayout.Profile(320, 520, 0, 0), PhoneLayoutTests.ProfileFor("13 Pro Max") })
                {
                    overlay.PreviewProfile = profile;
                    yield return null; yield return null; Canvas.ForceUpdateCanvases();
                    var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
                    var floorSheet = GameObject.Find("Context").GetComponent<RectTransform>();
                    AssertCompact(safe, floorSheet);
                    var layoutScroll = floorSheet.GetComponentInChildren<ScrollRect>();
                    var apply = Button("Apply floor layout");
                    PhoneLayout.Reveal(layoutScroll, apply.GetComponent<RectTransform>());
                    Canvas.ForceUpdateCanvases();
                    AssertInside(layoutScroll.viewport, apply.GetComponent<RectTransform>());
                    PhoneLayoutTests.CheckTarget(Button("Close Flooring"));
                    // The numeric keyboard can cover the sheet, then leave the
                    // same compact floor workflow and fields reachable on close.
                    var repeat = GameObject.Find("Floor repeat").GetComponent<TMP_InputField>();
                    PhoneLayout.Reveal(layoutScroll, repeat.GetComponent<RectTransform>());
                    ExecuteEvents.Execute(repeat.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
                    yield return null;
                    Assert.That(overlay.NumericKeypadOpen, Is.True);
                    yield return PhoneLayoutTests.Press("Keypad Cancel");
                    AssertCompact(safe, floorSheet);

                    string chosen = null;
                    Vector2 beforePickerPosition = layoutScroll.content.anchoredPosition;
                    var choices = Enumerable.Range(0, 150).Select(index => new GlassMaterialChoice(
                        "finish-" + index, "Finish " + index, "Flooring")).ToArray();
                    typeof(MeasuredOverlay).GetMethod("OpenMaterialColourSheet", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(overlay, new object[] { "Floor material", Color.white, choices, "finish-0",
                            (Action<Color, string>)((_, id) => chosen = id), false, null, null, null, true });
                    yield return null; Canvas.ForceUpdateCanvases();
                    Assert.That(floorSheet.gameObject.activeInHierarchy, Is.False,
                        "A replacement material picker must not composite the inactive floor controls beneath itself.");
                    var sheet = GameObject.Find("Material sheet").GetComponent<RectTransform>();
                    AssertCompact(safe, sheet);
                    var list = sheet.GetComponentInChildren<ScrollRect>();
                    Assert.That(list.content.GetComponentsInChildren<Button>().Count(button => button.name.StartsWith("Finish ")), Is.EqualTo(150));
                    Assert.That(list.content.rect.height, Is.GreaterThan(list.viewport.rect.height * 10));
                    foreach (string command in new[] { "Cancel", "Done" })
                    {
                        var action = Button(command);
                        Assert.That(action.transform.IsChildOf(list.content), Is.False, command + " must stay outside the scrolling library.");
                        AssertInside(sheet, action.GetComponent<RectTransform>()); PhoneLayoutTests.CheckTarget(action);
                    }
                    var last = Button("Finish 149"); PhoneLayout.Reveal(list, last.GetComponent<RectTransform>());
                    yield return null; Canvas.ForceUpdateCanvases();
                    AssertInside(list.viewport, last.GetComponent<RectTransform>());
                    last.onClick.Invoke(); yield return null;
                    yield return PhoneLayoutTests.Press("Done");
                    Assert.That(floorSheet.gameObject.activeInHierarchy, Is.True, "Closing restores the existing context.");
                    Assert.That(layoutScroll.content.anchoredPosition, Is.EqualTo(beforePickerPosition));
                    Assert.That(project.Dirty || project.CanUndo, Is.False);
                    Assert.That(chosen, Is.EqualTo("finish-149"), "The final library choice must remain available after scrolling.");
                }
            }
            finally
            {
                if (overlay) overlay.enabled = false;
                if (project && project.IsOpen) project.Close(true);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        static Image ChildFill(GameObject host, string name) => host.GetComponentsInChildren<Button>()
            .Single(button => button.name == name).transform.Find("Fill").GetComponent<Image>();
        static Button Button(string name) => Object.FindObjectsByType<Button>().Single(button => button.name == name);
        static void AssertCompact(RectTransform safe, RectTransform sheet)
        {
            var bounds = BoundsOfRect(safe, sheet);
            Assert.That(bounds.max.y - safe.rect.yMin, Is.LessThanOrEqualTo(safe.rect.height * .4f + .1f));
            AssertInside(safe, sheet);
        }
        static void AssertInside(RectTransform viewport, RectTransform target)
        {
            var bounds = BoundsOfRect(viewport, target);
            Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(viewport.rect.xMin - .1f));
            Assert.That(bounds.max.x, Is.LessThanOrEqualTo(viewport.rect.xMax + .1f));
            Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(viewport.rect.yMin - .1f));
            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(viewport.rect.yMax + .1f));
        }
        static Bounds BoundsOfRect(RectTransform relativeTo, RectTransform target)
        {
            // A sheet's scrolling descendants can extend beyond its masked
            // bounds; measure the actual rectangle, not their unmasked union.
            var corners = new Vector3[4]; target.GetWorldCorners(corners);
            var bounds = new Bounds(relativeTo.InverseTransformPoint(corners[0]), Vector3.zero);
            for (int i = 1; i < corners.Length; i++) bounds.Encapsulate(relativeTo.InverseTransformPoint(corners[i]));
            return bounds;
        }
    }
}

using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class OpeningPalettePresentationTests
    {
        [Test]
        public void EveryPresetHasACompatibleSavedStyleAndValidDirectPlacementDimensions()
        {
            foreach (var choice in OpeningPalettePresets.AllWindows.Concat(OpeningPalettePresets.AllDoors))
            {
                var opening = new PlanOpening("preset", "room", 0, null, 0, choice.Kind, .20,
                    choice.DefaultWidth, choice.DefaultHeight, choice.DefaultSill, true, true, visualStyleId: choice.StyleId);
                Assert.That(opening.CheckData(), Is.Null, choice.Title);
                Assert.That(OpeningStyleVisuals.Supports(choice.Kind, choice.StyleId), Is.True, choice.Title);
                Assert.That(PlanOpening.SupportsVisualStyle(choice.Kind, choice.StyleId), Is.True, choice.Title);
            }
            Assert.That(OpeningPalettePresets.AllWindows.Select(value => value.StyleId), Does.Contain("window.grid"));
            Assert.That(PlanOpening.SupportsVisualStyle(OpeningKind.SingleSwing, "window.grid"), Is.False);
            Assert.That(PlanOpening.SupportsVisualStyle(OpeningKind.Window, null), Is.True, "Legacy saved appearance remains supported.");
            Assert.That(OpeningPalettePresets.ForKind(OpeningKind.DoubleSwing).Select(choice => choice.StyleId),
                Is.EqualTo(new[] { "door.plain", "door.panel", "door.glazed" }));
        }

        [UnityTest]
        public IEnumerator GridHasSixUnobstructedGlazedAperturesAndDoorStylesHaveRealHardware()
        {
            var host = new GameObject("Opening aperture test");
            try
            {
                var grid = OpeningStyleVisuals.BuildWindow(host.transform, "window.grid", 1.20f, 1.20f, null, null);
                var panes = grid.GetComponentsInChildren<Transform>().Where(t => t.name == "Grid glazing").ToArray();
                Assert.That(panes.Length, Is.EqualTo(6));
                foreach (var pane in panes)
                foreach (var renderer in grid.GetComponentsInChildren<MeshRenderer>().Where(r => r.name != "Grid glazing"))
                {
                    var point = renderer.transform.InverseTransformPoint(pane.position);
                    Assert.That(Mathf.Abs(point.x) <= .5f && Mathf.Abs(point.y) <= .5f && Mathf.Abs(point.z) <= .5f,
                        Is.False, "A frame/mullion must not close the actual glazing aperture.");
                }
                foreach (var style in OpeningStyleVisuals.StylesFor(OpeningKind.SingleSwing))
                {
                    var door = OpeningStyleVisuals.BuildDoorLeaf(host.transform, style.Id, .90f, 2.10f, .035f, null, null);
                    Assert.That(door.GetComponentsInChildren<MeshRenderer>().Count(r => r.name == "Door handle lever"), Is.EqualTo(2));
                    foreach (var filter in door.GetComponentsInChildren<MeshFilter>())
                    foreach (var vertex in filter.sharedMesh.vertices)
                    {
                        var point = door.InverseTransformPoint(filter.transform.TransformPoint(vertex));
                        Assert.That(point.x, Is.InRange(-.00001f, .90001f));
                        Assert.That(point.y, Is.InRange(-.00001f, 2.10001f));
                        Assert.That(point.z, Is.InRange(-.01751f, .01751f), "Hardware must remain in the existing validated leaf footprint.");
                    }
                }
                yield return null;
                Assert.That(host.GetComponentsInChildren<Collider>(), Is.Empty);
            }
            finally { Object.Destroy(host); }
        }

        [UnityTest]
        public IEnumerator ActualMeshProjectionsAreDistinctCachedAndRetainNoNativeThumbnailResources()
        {
            OpeningThumbnailGeometry.ClearCache();
            var values = OpeningPalettePresets.AllWindows.Select(OpeningThumbnailGeometry.For).ToArray();
            Assert.That(OpeningThumbnailGeometry.For(OpeningPalettePresets.AllWindows[0]), Is.SameAs(values[0]));
            Assert.That(values.Select(value => value.SourceMeshCount).Distinct().Count(), Is.EqualTo(4),
                "Fixed, hinged, overlapping-track and mullioned windows must be different geometry.");
            foreach (var value in values)
            {
                Assert.That(value.Triangles.Length, Is.GreaterThan(4));
                Assert.That(value.Triangles.Any(triangle => triangle.Colour.a < .9f), Is.True, "Real pane geometry remains translucent.");
                Assert.That(value.Size.x > 0 && value.Size.y > 0, Is.True);
            }
            for (int i = 0; i < 30; i++)
                OpeningThumbnailGeometry.For(new OpeningPaletteChoice(OpeningKind.Window, "window.fixed", "Fixed", 1 + i * .01, 1, .9));
            Assert.That(OpeningThumbnailGeometry.CachedCount, Is.EqualTo(OpeningThumbnailGeometry.MaximumCachedPreviews));
            yield return null;
            Assert.That(Resources.FindObjectsOfTypeAll<GameObject>().Any(go => go.name == "Temporary opening thumbnail geometry"), Is.False);
            // The cache is made solely of value-type projected triangles. It owns
            // no UnityEngine.Object, camera, texture, mesh or material handles.
            Assert.That(typeof(OpeningThumbnailData).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Any(field => typeof(Object).IsAssignableFrom(field.FieldType)), Is.False);
            OpeningThumbnailGeometry.ClearCache();
        }

        [UnityTest]
        public IEnumerator CardsEmitPresetImmediatelyAndAdvancedDimensionsOnlyOnExplicitAction()
        {
            var host = new GameObject("Opening palette UI test", typeof(RectTransform));
            var rect = host.GetComponent<RectTransform>(); rect.sizeDelta = new(390, 430);
            OpeningPaletteChoice selected = null; int advanced = 0;
            try
            {
                OpeningVisualPalette.Attach(rect, TMP_Settings.defaultFontAsset, OpeningPalettePresets.AllWindows,
                    choice => selected = choice, () => advanced++);
                yield return null; Canvas.ForceUpdateCanvases();
                Assert.That(host.GetComponentsInChildren<TMP_InputField>(), Is.Empty, "There is no mandatory size form in the visual palette.");
                var card = host.GetComponentsInChildren<Button>().Single(button => button.name == "Opening choice Window window.grid");
                card.onClick.Invoke();
                Assert.That(selected, Is.SameAs(OpeningPalettePresets.AllWindows[3]));
                Assert.That(selected.DefaultSill, Is.EqualTo(.80)); Assert.That(advanced, Is.Zero);
                host.GetComponentsInChildren<Button>().Single(button => button.name == "Advanced opening dimensions").onClick.Invoke();
                Assert.That(advanced, Is.EqualTo(1));
                rect.sizeDelta = new(300, 430); yield return null; Canvas.ForceUpdateCanvases();
                var cards = host.GetComponentsInChildren<Button>().Where(button => button.name.StartsWith("Opening choice ")).ToArray();
                foreach (var button in cards)
                {
                    var area = button.GetComponent<RectTransform>();
                    Assert.That(area.rect.width, Is.GreaterThan(140));
                    Assert.That(area.rect.height, Is.EqualTo(132));
                }
                Assert.That(OpeningVisualPalette.ColumnsFor(300), Is.EqualTo(2));
            }
            finally { Object.Destroy(host); OpeningThumbnailGeometry.ClearCache(); }
        }
    }
}

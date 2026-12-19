using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class MenuReplayAndGuideTests
    {
#if UNITY_EDITOR
        GlassAppRenderingTests.EditorGameViewScope viewport;
        [UnitySetUp]
        public IEnumerator RequireCanonicalViewport()
        {
            viewport = GlassAppRenderingTests.EditorGameViewScope.ConfigureCanonical();
            for (int frame = 0; frame < 160 && !viewport.HasActualPixels; ++frame)
            { viewport.Repaint(); yield return new WaitForSecondsRealtime(.025f); }
            Assert.That(viewport.HasActualPixels, Is.True, viewport.Diagnostics);
        }
        [TearDown] public void ReleaseCanonicalViewport() { viewport?.Dispose(); viewport = null; }
#endif
        static TMP_FontAsset Font => Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");

        [Test]
        public void PrimaryTmpReplayKeepsItsMaterialAtlasWhileImagesKeepTheirGraphicTexture()
        {
            var root = new GameObject("Atlas binding test", typeof(RectTransform));
            var texture = new Texture2D(8, 8, TextureFormat.Alpha8, false);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 8, 8), Vector2.one * .5f);
            try
            {
                var text = Child(root.transform, "TMP").gameObject.AddComponent<TextMeshProUGUI>(); text.font = Font;
                Assert.That(text.fontSharedMaterial.mainTexture, Is.Not.SameAs(text.mainTexture),
                    "This regression requires primary TMP's native material atlas to differ from Graphic's white fallback.");
                Assert.That(GlassBackdrop.ReplayTexture(text, text.fontSharedMaterial), Is.SameAs(text.fontSharedMaterial.mainTexture));
                var image = Child(root.transform, "Alpha sprite").gameObject.AddComponent<Image>(); image.sprite = sprite;
                Assert.That(GlassBackdrop.ReplayTexture(image, image.material), Is.SameAs(texture), "Sprite and Alpha8 semantics must remain Graphic-owned.");
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(sprite); Object.DestroyImmediate(texture); }
        }

        [UnityTest]
        public IEnumerator PrimaryTmpGlyphHolesSurviveActualPhoneBackdropReplayAndScrolling()
        {
            Assert.That(Screen.width, Is.EqualTo(1170), "Run in the canonical full-resolution graphics lane.");
            Assert.That(Screen.height, Is.EqualTo(2532));
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null));
            var cameraObject = new GameObject("TMP replay camera", typeof(Camera));
            var canvasObject = new GameObject("TMP replay canvas", typeof(Canvas));
            var output = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            output.Create();
            var glass = new Material(Resources.Load<Shader>("OisMobileGlassPlate"));
            var camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false; camera.cullingMask = 0; camera.backgroundColor = Color.blue;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.targetTexture = output;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.scaleFactor = 3; canvas.sortingOrder = 32700;
            try
            {
                var backdrop = GlassBackdrop.Configure(canvas, camera, glass);
                var clip = Child(canvas.transform, "Prior scroll viewport");
                // Intentionally asymmetric: a centered viewport cannot detect vertically mirrored replay.
                clip.anchorMin = new(.25f, .58f); clip.anchorMax = new(.75f, .98f);
                clip.offsetMin = clip.offsetMax = Vector2.zero; clip.gameObject.AddComponent<RectMask2D>();
                var rect = Child(clip, "Prior primary TMP O"); rect.sizeDelta = new(160, 200);
                var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
                text.font = Font; text.fontSize = 96; text.alignment = TextAlignmentOptions.Center; text.color = Color.black; text.text = "O";
                var plateRoot = Child(canvas.transform, "Later Glass");
                plateRoot.anchorMin = Vector2.zero; plateRoot.anchorMax = Vector2.one;
                plateRoot.offsetMin = plateRoot.offsetMax = Vector2.zero;
                GlassBackdrop.RegisterLayer(plateRoot);
                plateRoot.gameObject.AddComponent<GlassPlate>().Configure(glass, 24, .23f);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = output };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                foreach (float shift in new[] { 0f, -20f, 20f, 0f })
                {
                    rect.anchoredPosition = new(0, shift);
                    for (int i = 0; i < 3; ++i)
                    {
                        yield return null; Canvas.ForceUpdateCanvases(); text.ForceMeshUpdate();
                        RenderPipeline.SubmitRenderRequest(camera, request);
                    }
                    Assert.That(backdrop.PassExecuteCount, Is.GreaterThan(0));
                    var glyph = text.textInfo.characterInfo[0];
                    Vector2 low = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(glyph.bottomLeft));
                    Vector2 high = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(glyph.topRight));
                    var target = backdrop.LayerTexture(0); var previous = RenderTexture.active;
                    var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, true);
                    try
                    {
                        RenderTexture.active = target;
                        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                        Vector2 center = (low + high) * .25f; // backdrop is half physical resolution
                        Assert.That(image.GetPixel(Mathf.RoundToInt(center.x), Mathf.RoundToInt(center.y)).b,
                            Is.GreaterThan(.8f), "The O hole became a blurred black glyph QUAD instead of the material-atlas glyph, scroll=" + shift);
                        int ink = 0;
                        int mirroredInk = 0;
                        for (int y = Mathf.CeilToInt(low.y / 2); y < high.y / 2; ++y)
                        for (int x = Mathf.CeilToInt(low.x / 2); x < high.x / 2; ++x)
                        {
                            if (image.GetPixel(x, y).b < .4f) ++ink;
                            if (image.GetPixel(x, target.height - 1 - y).b < .4f) ++mirroredInk;
                        }
                        Assert.That(ink, Is.GreaterThan(100), "Legitimate prior TMP ink must remain at its actual screen position, not mirrored into another menu.");
                        Assert.That(mirroredInk, Is.Zero, "Top positioning-guide/toolbar ink must not be replayed into a bottom menu.");
                        Assert.That(image.GetPixel(target.width / 10, target.height / 2).b, Is.GreaterThan(.95f),
                            "Prior scroll clipping must retain scene detail outside its viewport.");
                    }
                    finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
                }
            }
            finally
            {
                camera.targetTexture = null;
                Object.DestroyImmediate(canvasObject); Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(glass); output.Release(); Object.DestroyImmediate(output);
            }
        }

        [Test]
        public void OpeningNormalGuidesAreTypedPositionClearancesEvenWhenSizeAndDistanceNumbersMatch()
        {
            var room = new PlanRoom("guides", "Guides", RoomShape.Rectangle, default, new RoomState(6, 4, 3));
            var wall = new FloorPlan(new[] { room }).Walls().First(); var face = wall.Faces.First();
            var opening = PlanOpening.OnWall("window", wall, face, OpeningKind.Window, 1, 1, 1, 1);
            var cut = new WallOpening(opening, wall, face);
            var cameraObject = new GameObject("Guide camera", typeof(Camera));
            var canvasObject = new GameObject("Guide canvas", typeof(Canvas));
            try
            {
                var camera = cameraObject.GetComponent<Camera>(); camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 3;
                var target = cut.Point((cut.Start + cut.End) * .5); var normal = wall.Axis.Left;
                camera.transform.position = new((float)(target.X + normal.X * 8), 1.5f, (float)(target.Z + normal.Z * 8));
                camera.transform.LookAt(new Vector3((float)target.X, 1.5f, (float)target.Z));
                canvasObject.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var rect = Child(canvasObject.transform, "Opening positioning");
                rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
                var guides = rect.gameObject.AddComponent<OpeningPlacementGuides>(); guides.Configure(Font);
                Canvas.ForceUpdateCanvases();
                guides.Show(camera, cut, Vector3.zero, MeasurementUnit.Metres, new Color(.27f, .35f, .30f), false);
                var kinds = rect.GetComponentsInChildren<MeasurementGuideLabel>(true).Select(label => label.Kind).ToArray();
                Assert.That(kinds, Is.EquivalentTo(new[] { MeasurementGuideKind.BeforeClearance, MeasurementGuideKind.AfterClearance,
                    MeasurementGuideKind.FloorClearance, MeasurementGuideKind.CeilingClearance }));
                Assert.That(guides.VisibleGuideKinds.Any(), Is.True);
                Assert.That(guides.VisibleGuideKinds.Any(MeasurementGuideLabel.IsObjectSize), Is.False,
                    "A matching 1m string cannot distinguish the intentionally retained floor distance from own height/width.");
                Assert.That(opening.Width, Is.EqualTo(1)); Assert.That(opening.Height, Is.EqualTo(1));
                Assert.That(rect.GetComponentsInChildren<TMP_Text>().All(label => label.text.EndsWith(" m")), Is.True,
                    "Positioning labels retain numeric values and local units, with no prose captions.");
            }
            finally { Object.DestroyImmediate(canvasObject); Object.DestroyImmediate(cameraObject); }
        }

        [Test]
        public void AdaptiveGuideTextPreservesAtlasAndClearsOutlineWithoutMutatingSource()
        {
            var first = new GameObject("First guide", typeof(RectTransform), typeof(TextMeshProUGUI));
            var second = new GameObject("Second guide", typeof(RectTransform), typeof(TextMeshProUGUI));
            var original = Font.material; float originalOutline = original.GetFloat("_OutlineWidth");
            var preset = new Material(original); preset.SetFloat("_OutlineWidth", .22f); preset.EnableKeyword("OUTLINE_ON");
            try
            {
                var a = first.GetComponent<TextMeshProUGUI>(); a.font = Font;
                var b = second.GetComponent<TextMeshProUGUI>(); b.font = Font;
                a.fontSharedMaterial = b.fontSharedMaterial = preset;
                MeasurementGuideLabel.Configure(a, MeasurementGuideKind.FloorClearance);
                MeasurementGuideLabel.Configure(b, MeasurementGuideKind.CeilingClearance);
                var actual = a.GetComponent<AdaptiveGuideForeground>().GetModifiedMaterial(preset);
                var other = b.GetComponent<AdaptiveGuideForeground>().GetModifiedMaterial(preset);
                Assert.That(actual.shader.name, Is.EqualTo("OIS/Adaptive Guide Text"));
                Assert.That(actual.mainTexture, Is.SameAs(preset.mainTexture));
                Assert.That(a.fontSharedMaterial, Is.SameAs(preset));
                Assert.That(actual.GetFloat("_OutlineWidth"), Is.Zero);
                Assert.That(actual.GetColor("_UnderlayColor").a, Is.Zero);
                Assert.That(actual.IsKeywordEnabled("OUTLINE_ON"), Is.False);
                Assert.That(actual.IsKeywordEnabled("UNDERLAY_ON"), Is.False);
                Assert.That(actual.GetFloat("_FaceDilate"), Is.GreaterThanOrEqualTo(.08f));
                Object.DestroyImmediate(first);
                Assert.That(other && other.shader.name == "OIS/Adaptive Guide Text", Is.True);
                Assert.That(preset.GetFloat("_OutlineWidth"), Is.EqualTo(.22f));
                Assert.That(original.GetFloat("_OutlineWidth"), Is.EqualTo(originalOutline));
            }
            finally { if (first) Object.DestroyImmediate(first); Object.DestroyImmediate(second); Object.DestroyImmediate(preset); }
        }

        [Test]
        public void MountedGuideSemanticsRetainFloorCeilingAndAlongWallClearances()
        {
            var room = new PlanRoom("mount", "Mount", RoomShape.Rectangle, default, new RoomState(6, 4, 3));
            var asset = FurnitureAsset.Browse.Single(value => value.CatalogueId == "ois.decor.floating-shelf");
            var item = FurnitureMount.OnFace(new FurnitureItem("shelf", asset.Revision, default, 0), room, 0, 2, .9);
            var guides = FurniturePlacementGuides.WallSegments(room, item);
            Assert.That(guides.Select(guide => guide.Kind), Is.EqualTo(new[] { MeasurementGuideKind.FloorClearance,
                MeasurementGuideKind.CeilingClearance, MeasurementGuideKind.AlongWallClearance, MeasurementGuideKind.AlongWallClearance }));
            Assert.That(guides[0].Distance, Is.EqualTo(item.Elevation));
            Assert.That(guides[1].Distance, Is.EqualTo(room.Interior.Height - item.Top));
            Assert.That(guides.Any(guide => MeasurementGuideLabel.IsObjectSize(guide.Kind)), Is.False);
        }

        static RectTransform Child(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); return rect;
        }
    }
}

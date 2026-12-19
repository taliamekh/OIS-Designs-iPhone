using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Real offscreen GPU tests. ReadPixels is confined to this bounded test fixture, never runtime adaptation.
    // Run with a graphics device; -nographics is not visibility evidence.
    public sealed class AdaptiveGlassRenderingTests
    {
        Material glass, ink, baselineGlass, baselineInk, fillMaterial;
        RenderTexture output;
        Texture2D backdrop;
        Mesh plateMesh, inkMesh, fillMesh;
        Vector4 previousPixels;
        Texture previousBackdrop;
        Texture previousOpaque;
        Vector4 previousOpaquePixels;
        int previousDepthMode;
        static readonly int Backdrop = Shader.PropertyToID("_OisGlassBackdrop0");
        static readonly int Pixels = Shader.PropertyToID("_OisGlassPixelSize");
        const int Size = 256;

        [SetUp]
        public void SetUp()
        {
            previousPixels = Shader.GetGlobalVector(Pixels);
            previousBackdrop = Shader.GetGlobalTexture(Backdrop);
            previousOpaque = Shader.GetGlobalTexture("_CameraOpaqueTexture");
            previousOpaquePixels = Shader.GetGlobalVector("_CameraOpaqueTexture_TexelSize");
            previousDepthMode = Shader.GetGlobalInt("unity_GUIZTestMode");
            var shader = Resources.Load<Shader>("OisMobileGlassPlate");
            Assert.That(shader && shader.isSupported, Is.True, "A supported GPU shader is required.");
            glass = new Material(shader);
            ink = new Material(Resources.Load<Shader>("OisGlassForeground"));
            fillMaterial = new Material(Shader.Find("UI/Default"));
#if UNITY_EDITOR
            // Frozen original is Editor-only so it cannot become a shipped fallback or replacement.
            baselineGlass = new Material(UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/OIS/Tests/Editor/OisGlassBaseline7ec.shader"));
            baselineInk = new Material(Shader.Find("UI/Default"));
            baselineInk.SetColor("_Color", new Color(37f / 255, 45f / 255, 54f / 255).linear);
#endif
            output = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            output.Create();
            backdrop = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            Shader.SetGlobalVector(Pixels, new Vector4(1f / Size, 1f / Size, 1, 1));
            Shader.SetGlobalInt("unity_GUIZTestMode", 8);
        }

        [TearDown]
        public void TearDown()
        {
            Shader.SetGlobalVector(Pixels, previousPixels);
            Shader.SetGlobalTexture(Backdrop, previousBackdrop);
            Shader.SetGlobalTexture("_CameraOpaqueTexture", previousOpaque);
            Shader.SetGlobalVector("_CameraOpaqueTexture_TexelSize", previousOpaquePixels);
            Shader.SetGlobalInt("unity_GUIZTestMode", previousDepthMode);
            RenderTexture.active = null;
            if (output) { output.Release(); Object.DestroyImmediate(output); }
            Object.DestroyImmediate(backdrop); Object.DestroyImmediate(glass); Object.DestroyImmediate(ink);
            if (plateMesh) Object.DestroyImmediate(plateMesh);
            if (inkMesh) Object.DestroyImmediate(inkMesh);
            if (fillMesh) Object.DestroyImmediate(fillMesh);
            if (fillMaterial) Object.DestroyImmediate(fillMaterial);
            if (baselineGlass) Object.DestroyImmediate(baselineGlass);
            if (baselineInk) Object.DestroyImmediate(baselineInk);
        }

        [UnityTest]
        public IEnumerator PaleIntentButtonsAndKeyboardKeysKeepReadableInkOnDarkGlass()
        {
            var pixels = new Color[Size * Size];
            for (int i = 0; i < pixels.Length; ++i) pixels[i] = new Color(.012f, .016f, .024f);
            backdrop.SetPixels(pixels); backdrop.Apply(false, false); Shader.SetGlobalTexture(Backdrop, backdrop);
            foreach (float alpha in new[] { .40f, .72f })
            {
                Draw(.23f, false, alpha);
                yield return null;
                var image = Read();
                Assert.That(Contrast(image.GetPixel(104, 128), image.GetPixel(128, 128)), Is.GreaterThanOrEqualTo(4.5f),
                    $"Pale button/key fill alpha={alpha} incorrectly retained white ink from the dark root plate.");
                var directory = Path.Combine(Application.temporaryCachePath, "ois-adaptive-glass-gpu");
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, $"dark-glass-filled-key-{alpha:F2}.png"), image.EncodeToPNG());
                Object.DestroyImmediate(image);
            }
        }

        [Test]
        public void FeedbackColourChangesBypassMonochromeAndOriginalMaterialIsPreserved()
        {
            var root = new GameObject("Feedback glass test", typeof(RectTransform), typeof(Canvas));
            try
            {
                var plate = Child(root.transform, "Glass", Vector2.zero, Vector2.one).gameObject.AddComponent<GlassPlate>();
                plate.Configure(glass, 24, .23f);
                var label = Child(root.transform, "Feedback", Vector2.zero, Vector2.one).gameObject.AddComponent<Image>();
                label.color = new Color(37f / 255, 45f / 255, 54f / 255);
                var binding = label.gameObject.AddComponent<AdaptiveGlassForeground>();
                var original = label.material;
                Assert.That(binding.GetModifiedMaterial(original), Is.Not.SameAs(original));
                Assert.That(label.material, Is.SameAs(original));
                label.color = Color.red;
                Assert.That(binding.GetModifiedMaterial(original), Is.SameAs(original), "Validation feedback red must remain meaningful.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void FloatingCaptionsAndNestedGlyphsFindFillGlassAndRespectOpaqueButtonBoundary()
        {
            var root = new GameObject("Floating glass test", typeof(RectTransform), typeof(Canvas));
            try
            {
                var hit = Child(root.transform, "Hit", Vector2.zero, Vector2.one);
                hit.gameObject.AddComponent<Image>().color = Color.clear;
                var fill = Child(hit, "Fill", Vector2.zero, Vector2.one);
                fill.gameObject.AddComponent<Image>().color = Color.clear;
                var plate = Child(fill, "Glass", Vector2.zero, Vector2.one).gameObject.AddComponent<GlassPlate>();
                plate.Configure(glass, 512, .23f);
                var caption = Child(hit, "Caption", Vector2.zero, Vector2.one);
                var symbol = Child(hit, "Symbol", Vector2.zero, Vector2.one);
                var glyph = Child(symbol, "Icon", Vector2.zero, Vector2.one);
                Assert.That(AdaptiveGlassForeground.FindPlate(caption), Is.SameAs(plate));
                Assert.That(AdaptiveGlassForeground.FindPlate(glyph), Is.SameAs(plate));
                Assert.That(AdaptiveGlassForeground.InterveningFill(caption, plate).w, Is.Zero);
                var solid = Child(hit, "Solid button", Vector2.zero, Vector2.one);
                solid.gameObject.AddComponent<Image>().color = Color.white;
                var solidLabel = Child(solid, "OnSolid label", Vector2.zero, Vector2.one);
                Assert.That(AdaptiveGlassForeground.FindPlate(solidLabel), Is.Null, "Opaque primary controls retain their own foreground.");
                var primary = Child(hit, "Primary button", Vector2.zero, Vector2.one);
                primary.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, .54f);
                var primaryFill = Child(primary, "Fill", Vector2.zero, Vector2.one);
                primaryFill.gameObject.AddComponent<Image>().color = new Color(.16f, .23f, .20f, .86f);
                var primaryLabel = Child(primary, "OnSolid primary label", Vector2.zero, Vector2.one);
                Assert.That(AdaptiveGlassForeground.FindPlate(primaryLabel), Is.Null, "Border's .86 primary Fill owns OnSolid contrast.");
            }
            finally { Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator GlassHasRenderedDepthAndReadableInkOnFlatGreenDarkSaturatedAndDetailedContent()
        {
            var cases = new[] { Color.white, new Color(.62f, 1, .30f), new Color(.012f, .016f, .024f),
                new Color(.04f, .06f, 1), new Color(1, .025f, .02f), new Color(.2f, .2f, .2f) };
            for (int densityIndex = 0; densityIndex < 2; ++densityIndex)
            for (int scenario = 0; scenario < cases.Length; ++scenario)
            {
                var pixels = new Color[Size * Size];
                for (int y = 0; y < Size; ++y)
                for (int x = 0; x < Size; ++x)
                    pixels[y * Size + x] = scenario == 5 ? (((x / 9 + y / 9) & 1) == 0 ? Color.white : Color.black) : cases[scenario];
                backdrop.SetPixels(pixels); backdrop.Apply(false, false);
                Shader.SetGlobalTexture(Backdrop, backdrop);
                float density = densityIndex == 0 ? .23f : .70f;
                var directory = Path.Combine(Application.temporaryCachePath, "ois-adaptive-glass-gpu");
                Directory.CreateDirectory(directory);
                if (baselineGlass)
                {
                    Shader.SetGlobalTexture("_CameraOpaqueTexture", backdrop);
                    Shader.SetGlobalVector("_CameraOpaqueTexture_TexelSize", new Vector4(1f / Size, 1f / Size, Size, Size));
                    Draw(density, true);
                    var baseline = Read();
                    File.WriteAllBytes(Path.Combine(directory, $"before-{densityIndex}-{scenario}.png"), baseline.EncodeToPNG());
                    Report(baseline, "before", densityIndex, scenario);
                    Object.DestroyImmediate(baseline);
                }
                Draw(density);
                yield return null;
                var image = Read();
                Color body = image.GetPixel(104, 128), foreground = image.GetPixel(128, 128);
                Assert.That(Contrast(body, foreground), Is.GreaterThanOrEqualTo(4.5f),
                    $"Rendered ink contrast failed, backdrop={scenario}, density={density}");
                // Shape must survive the white/flat case. Comparing edge pixels is stronger than component existence.
                if (scenario == 0)
                {
                    Color outside = image.GetPixel(31, 128), edge = image.GetPixel(49, 128);
                    Assert.That(Mathf.Abs(Luminance(outside) - Luminance(edge)), Is.GreaterThan(.035f), "Missing visible glass edge on white.");
                }
                File.WriteAllBytes(Path.Combine(directory, $"after-{densityIndex}-{scenario}.png"), image.EncodeToPNG());
                Report(image, "after", densityIndex, scenario);
                Object.DestroyImmediate(image);
            }
        }

        [UnityTest]
        public IEnumerator BackdropIncludesPriorClippedUiAndExcludesLaterUi()
        {
            var cameraObject = new GameObject("Glass capture test camera", typeof(Camera));
            var canvasObject = new GameObject("Glass capture test canvas", typeof(Canvas));
            // Batch mode has no GameView/backbuffer render obligation. Request a real, bounded offscreen render.
            var cameraTarget = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            cameraTarget.Create();
            var camera = cameraObject.GetComponent<Camera>();
            camera.depth = 100; camera.cullingMask = 0;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.blue;
            camera.enabled = false; camera.targetTexture = cameraTarget;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 32700;
            try
            {
                var capture = GlassBackdrop.Configure(canvas, camera, glass);
                Assert.That(capture, Is.Not.Null);
                var clip = Child(canvas.transform, "Prior clipped UI", new Vector2(.25f, .25f), new Vector2(.75f, .75f));
                clip.gameObject.AddComponent<RectMask2D>();
                var before = Child(clip, "Prior red UI", -Vector2.one, Vector2.one * 2);
                before.gameObject.AddComponent<Image>().color = Color.red;
                var plateRoot = Child(canvas.transform, "Later glass layer", Vector2.zero, Vector2.one);
                GlassBackdrop.RegisterLayer(plateRoot);
                var plate = plateRoot.gameObject.AddComponent<GlassPlate>(); plate.Configure(glass, 24, .23f);
                var nested = Child(plateRoot, "Nested glass chip", new Vector2(.4f, .4f), new Vector2(.6f, .6f));
                GlassBackdrop.RegisterLayer(nested);
                nested.gameObject.AddComponent<GlassPlate>().Configure(glass, 8, .23f);
                var after = Child(canvas.transform, "Excluded later green UI", Vector2.zero, Vector2.one);
                after.gameObject.AddComponent<Image>().color = Color.green;
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = cameraTarget };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True, "This fixture requires the configured URP renderer.");
                for (int i = 0; i < 4; ++i)
                {
                    yield return null;
                    Canvas.ForceUpdateCanvases();
                    // Installed URP ProcessRenderRequests invokes CameraRenderingScope, so this exercises the
                    // production beginCameraRendering -> EnqueuePass -> RecordRenderGraph -> GPU path.
                    RenderPipeline.SubmitRenderRequest(camera, request);
                }
                var target = capture.LayerTexture(0);
                TestContext.WriteLine("Glass compositor lifecycle: " + capture.RenderDiagnostics);
                Assert.That(capture.ActiveLayerCount, Is.EqualTo(1), "Nested GlassSurface chips must inherit their sheet's backdrop.");
                Assert.That(capture.CameraBeginCount, Is.EqualTo(4), "Four explicit requests must enter the camera render callback: " + capture.RenderDiagnostics);
                Assert.That(capture.PassEnqueueCount, Is.EqualTo(4), "Camera callbacks must enqueue the pass: " + capture.RenderDiagnostics);
                Assert.That(capture.GraphRecordCount, Is.EqualTo(4), "URP must record every enqueued pass: " + capture.RenderDiagnostics);
                Assert.That(capture.BackbufferSkipCount, Is.Zero, "Glass requires sampleable scene colour: " + capture.RenderDiagnostics);
                Assert.That(capture.PassExecuteCount, Is.EqualTo(4), "The real graph pass must execute: " + capture.RenderDiagnostics);
                Assert.That(target && target.IsCreated(), Is.True, "Render pass must produce its target: " + capture.RenderDiagnostics);
                var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, true);
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply(); RenderTexture.active = null;
                Color middle = image.GetPixel(target.width / 2, target.height / 2);
                Color outside = image.GetPixel(target.width / 10, target.height / 10);
                Assert.That(middle.r, Is.GreaterThan(.85f), "Backdrop omitted prior red UGUI or sampled later green UGUI.");
                Assert.That(middle.g, Is.LessThan(.12f), "Later UI leaked backwards into glass.");
                Assert.That(outside.b, Is.GreaterThan(.85f), "RectMask2D clipping did not preserve the scene outside.");
                Object.DestroyImmediate(image);
            }
            finally
            {
                camera.targetTexture = null;
                Object.DestroyImmediate(canvasObject); Object.DestroyImmediate(cameraObject);
                cameraTarget.Release(); Object.DestroyImmediate(cameraTarget);
            }
        }

        static RectTransform Child(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false); rect.anchorMin = min; rect.anchorMax = max;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            return rect;
        }

        void Draw(float density, bool baseline = false, float fillAlpha = 0)
        {
            if (plateMesh) Object.DestroyImmediate(plateMesh);
            if (inkMesh) Object.DestroyImmediate(inkMesh);
            if (fillMesh) Object.DestroyImmediate(fillMesh);
            plateMesh = Quad(new Rect(41, 41, 174, 174), new Rect(-7f / 160, -7f / 160, 174f / 160, 174f / 160));
            var shapes = new Vector4[4]; var areas = new Vector4[4]; var layers = new Vector4[4];
            for (int i = 0; i < 4; ++i) { shapes[i] = new Vector4(160, 160, 24, density); areas[i] = new Vector4(.5f, .5f, .625f, .625f); }
            plateMesh.SetUVs(1, shapes); plateMesh.SetUVs(2, areas); plateMesh.SetUVs(3, layers);
            inkMesh = Quad(new Rect(120, 116, 16, 24), new Rect(0, 0, 1, 1));
            ink.SetVector("_OisAdaptArea", new Vector4(.5f, .5f, .625f, .625f));
            ink.SetFloat("_OisAdaptDensity", density);
            ink.SetVector("_OisAdaptFill", new Vector4(1, 1, 1, fillAlpha));
            Graphics.Blit(backdrop, output);
            RenderTexture.active = output;
            GL.PushMatrix(); GL.LoadProjectionMatrix(Matrix4x4.Ortho(0, Size, 0, Size, -1, 1));
            (baseline ? baselineGlass : glass).SetPass(0); Graphics.DrawMeshNow(plateMesh, Matrix4x4.identity);
            if (fillAlpha > 0)
            {
                fillMesh = Quad(new Rect(80, 96, 96, 64), new Rect(0, 0, 1, 1));
                fillMaterial.SetColor("_Color", new Color(1, 1, 1, fillAlpha));
                fillMaterial.SetPass(0); Graphics.DrawMeshNow(fillMesh, Matrix4x4.identity);
            }
            (baseline ? baselineInk : ink).SetPass(0); Graphics.DrawMeshNow(inkMesh, Matrix4x4.identity);
            GL.PopMatrix(); RenderTexture.active = null;
        }

        static Mesh Quad(Rect rect, Rect uv)
        {
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(rect.xMin, rect.yMin), new Vector3(rect.xMin, rect.yMax),
                new Vector3(rect.xMax, rect.yMax), new Vector3(rect.xMax, rect.yMin) };
            mesh.uv = new[] { uv.min, new Vector2(uv.xMin, uv.yMax), uv.max, new Vector2(uv.xMax, uv.yMin) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            return mesh;
        }

        Texture2D Read()
        {
            var image = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
            RenderTexture.active = output; image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0); image.Apply(); RenderTexture.active = null;
            return image;
        }
        static float Luminance(Color color) => color.r * .2126f + color.g * .7152f + color.b * .0722f;
        static float Contrast(Color a, Color b)
        {
            float x = Luminance(a), y = Luminance(b);
            return (Mathf.Max(x, y) + .05f) / (Mathf.Min(x, y) + .05f);
        }
        static void Report(Texture2D image, string phase, int density, int scenario)
        {
            Color body = image.GetPixel(104, 128), foreground = image.GetPixel(128, 128);
            float edge = Mathf.Abs(Luminance(image.GetPixel(31, 128)) - Luminance(image.GetPixel(49, 128)));
            float transmission = Mathf.Abs(Luminance(image.GetPixel(96, 128)) - Luminance(image.GetPixel(105, 128)));
            TestContext.WriteLine($"Glass GPU {phase} density={density} scenario={scenario}: contrast={Contrast(body, foreground):F3}, edge={edge:F3}, detailedModulation={transmission:F3}, bodyLuminance={Luminance(body):F3}");
        }
    }
}

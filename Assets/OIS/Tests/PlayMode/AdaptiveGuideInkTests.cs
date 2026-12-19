using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TMPro;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Bounded real shader GPU checks. Actual label/line visibility remains the app fixture's responsibility.
    public sealed class AdaptiveGuideInkTests
    {
        [UnityTest]
        public IEnumerator SingleGuideInkSwitchesOnLightDarkMidtoneAndDetailedSceneWithoutSecondContour()
        {
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null));
            const int size = 256;
            var previousSource = Shader.GetGlobalTexture("_OisGuideScene");
            var previousPixels = Shader.GetGlobalVector("_OisGuideScenePixels");
            int previousDepth = Shader.GetGlobalInt("unity_GUIZTestMode");
            var source = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var output = new RenderTexture(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            output.Create();
            var material = new Material(Resources.Load<Shader>("OisGuideForeground"));
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(16, 126), new Vector3(16, 130), new Vector3(240, 130), new Vector3(240, 126) };
            mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.SetUVs(1, new[] { new Vector4(16, 128, 240, 128), new Vector4(16, 128, 240, 128), new Vector4(16, 128, 240, 128), new Vector4(16, 128, 240, 128) });
            mesh.SetUVs(2, new[] { new Vector4(0, 0, 0, 1), new Vector4(0, 0, 0, 1), new Vector4(0, 0, 0, 1), new Vector4(0, 0, 0, 1) });
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            try
            {
                Shader.SetGlobalVector("_OisGuideScenePixels", new Vector4(1f / size, 1f / size, 1, 1));
                Shader.SetGlobalInt("unity_GUIZTestMode", 8);
                foreach (int scenario in new[] { 0, 1, 2, 3 })
                {
                    var pixels = new Color[size * size];
                    for (int y = 0; y < size; ++y)
                    for (int x = 0; x < size; ++x)
                    {
                        float luminance = scenario switch { 0 => .01f, 1 => 1, 2 => .18f, _ => (x / 4 & 1) == 0 ? .01f : .8f };
                        pixels[y * size + x] = new Color(luminance, luminance, luminance, 1);
                    }
                    source.SetPixels(pixels); source.Apply(); Shader.SetGlobalTexture("_OisGuideScene", source);
                    Graphics.Blit(source, output);
                    var background = Read(output);
                    RenderTexture.active = output; GL.PushMatrix();
                    GL.LoadProjectionMatrix(Matrix4x4.Ortho(0, size, 0, size, -1, 1));
                    material.SetPass(0); Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
                    GL.PopMatrix(); RenderTexture.active = null;
                    yield return null;
                    var actual = Read(output);
                    try
                    {
                        int dark = 0, light = 0;
                        for (int x = 20; x < 236; ++x)
                        {
                            Color ink = actual.GetPixel(x, 128), body = background.GetPixel(x, 128);
                            float luma = ink.r;
                            Assert.That(luma < .015f || luma > .985f, Is.True, "A stroke location has one binary ink, with no coloured/grey second contour.");
                            if (luma < .5f) ++dark; else ++light;
                            Assert.That(Contrast(ink, body), Is.GreaterThanOrEqualTo(4.5f), "Actual single-ink contrast failed, scenario=" + scenario);
                            Assert.That(actual.GetPixel(x, 124), Is.EqualTo(background.GetPixel(x, 124)), "An outline or halo painted outside the sole source stroke.");
                        }
                        if (scenario == 0) Assert.That(light, Is.EqualTo(216));
                        if (scenario == 1) Assert.That(dark, Is.EqualTo(216));
                        if (scenario == 3) { Assert.That(light, Is.GreaterThan(50)); Assert.That(dark, Is.GreaterThan(50)); }
                    }
                    finally { Object.DestroyImmediate(actual); Object.DestroyImmediate(background); }
                }
            }
            finally
            {
                Shader.SetGlobalTexture("_OisGuideScene", previousSource); Shader.SetGlobalVector("_OisGuideScenePixels", previousPixels);
                Shader.SetGlobalInt("unity_GUIZTestMode", previousDepth); RenderTexture.active = null;
                Object.DestroyImmediate(material); Object.DestroyImmediate(mesh); Object.DestroyImmediate(source);
                output.Release(); Object.DestroyImmediate(output);
            }
        }

        [Test]
        public void GuideStrokeContainsOneSourceStrokeAndRetainsGridOptOutFlag()
        {
            using var mesh = new VertexHelper();
            MeasurementGuideLabel.Stroke(mesh, new(0, 0), new(80, 0), Color.red);
            Assert.That(mesh.currentVertCount, Is.EqualTo(12), "Only one stroke and its ordinary alpha antialiasing fringes are permitted.");
            UIVertex vertex = default;
            for (int i = 0; i < mesh.currentVertCount; ++i)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                Assert.That(vertex.uv2.w, Is.EqualTo(1));
                Assert.That(vertex.color.r, Is.EqualTo(255)); Assert.That(vertex.color.g, Is.EqualTo(255)); Assert.That(vertex.color.b, Is.EqualTo(255));
            }
            mesh.AddVert(Vector3.zero, Color.green, Vector2.zero); mesh.PopulateUIVertex(ref vertex, 12);
            Assert.That(vertex.uv2.w, Is.Zero, "Unmarked plan-grid geometry keeps its original colour/opacity.");
        }

        [UnityTest]
        public IEnumerator SharedSceneSnapshotExistsWithZeroGlassLayersAndReleasesWithGuideDemand()
        {
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null));
            var previousTexture = Shader.GetGlobalTexture("_OisGuideScene");
            var previousPixels = Shader.GetGlobalVector("_OisGuideScenePixels");
            var canvasObject = new GameObject("Guide-only canvas", typeof(Canvas));
            var cameraObject = new GameObject("Guide-only camera", typeof(Camera));
            var output = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear); output.Create();
            var glass = new Material(Resources.Load<Shader>("OisMobileGlassPlate"));
            var camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false; camera.cullingMask = 0; camera.targetTexture = output;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            var canvas = canvasObject.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            try
            {
                var backdrop = GlassBackdrop.Configure(canvas, camera, glass);
                var label = new GameObject("Real guide", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
                label.transform.SetParent(canvas.transform, false); label.font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF"); label.text = "1.00 m";
                MeasurementGuideLabel.Configure(label, MeasurementGuideKind.FloorClearance);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = output };
                Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                for (int i = 0; i < 3; ++i) { yield return null; Canvas.ForceUpdateCanvases(); RenderPipeline.SubmitRenderRequest(camera, request); }
                Assert.That(backdrop.ActiveLayerCount, Is.Zero, "This is the guide-only/native-Glass route.");
                foreach (string targetName in new[] { "composite", "temporary" })
                    Assert.That(typeof(GlassBackdrop).GetField(targetName,
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(backdrop),
                        Is.Null, "Guide-only capture must not allocate unused Glass replay/blur targets.");
                var first = backdrop.GuideSceneTexture;
                Assert.That(first && first.IsCreated(), Is.True);
                Assert.That(first.width, Is.EqualTo(Screen.width)); Assert.That(first.height, Is.EqualTo(Screen.height));
                Assert.That(first.format, Is.EqualTo(RenderTextureFormat.ARGB32)); Assert.That(first.depth, Is.Zero);
                Assert.That(first.useMipMap, Is.False); Assert.That(first.antiAliasing, Is.EqualTo(1));
                long bytes = (long)first.width * first.height * 4;
                TestContext.WriteLine("One shared full-resolution guide snapshot: " + first.width + "x" + first.height + ", " + bytes + " colour bytes.");
                label.enabled = false; Canvas.ForceUpdateCanvases(); RenderPipeline.SubmitRenderRequest(camera, request);
                Assert.That(backdrop.GuideSceneTexture, Is.Null); Assert.That(first.IsCreated(), Is.False);
                Assert.That(Shader.GetGlobalVector("_OisGuideScenePixels").w, Is.Zero);
                label.enabled = true;
                yield return null; Canvas.ForceUpdateCanvases(); RenderPipeline.SubmitRenderRequest(camera, request);
                Assert.That(backdrop.GuideSceneTexture && backdrop.GuideSceneTexture.IsCreated(), Is.True);
                var second = backdrop.GuideSceneTexture; backdrop.enabled = false;
                Assert.That(backdrop.GuideSceneTexture, Is.Null); Assert.That(second.IsCreated(), Is.False);
                Assert.That(Shader.GetGlobalVector("_OisGuideScenePixels").w, Is.Zero);
            }
            finally
            {
                camera.targetTexture = null; Object.DestroyImmediate(canvasObject); Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(glass); output.Release(); Object.DestroyImmediate(output);
                Shader.SetGlobalTexture("_OisGuideScene", previousTexture); Shader.SetGlobalVector("_OisGuideScenePixels", previousPixels);
            }
        }

        static Texture2D Read(RenderTexture target)
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, true);
            try { RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply(); return image; }
            finally { RenderTexture.active = previous; }
        }
        static float Contrast(Color a, Color b)
        {
            float x = a.r * .2126f + a.g * .7152f + a.b * .0722f, y = b.r * .2126f + b.g * .7152f + b.b * .0722f;
            return (Mathf.Max(x, y) + .05f) / (Mathf.Min(x, y) + .05f);
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Run ONLY in the isolated graphics-enabled batch test lane, with:
    // -screen-width 1170 -screen-height 2532 -testFilter Ois.RoomPreview.Tests.GlassAppRenderingTests
    // OIS_GLASS_APP_EVIDENCE selects an absolute output directory; OIS_GLASS_SOURCE_COMMIT identifies the source.
    // This is real app UGUI/URP output. It is desktop GPU evidence, never native/physical-phone acceptance.
    public sealed class GlassAppRenderingTests
    {
        const int Width = 1170, Height = 2532;
        const string SelectedItem = "glass-app-table";
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        readonly PhoneLayout.Profile phone = new(390, 844, 47, 34);
        readonly Dictionary<string, int?> ints = new();
        readonly Dictionary<string, string> strings = new();
        readonly List<Texture2D> readbacks = new();
        readonly JArray captures = new(), timings = new();
        string temporaryStore, evidence;
        MeasuredProject project;
        RoomPreview preview;
        MeasuredOverlay overlay;
        Canvas canvas;
        Camera sceneCamera, uiCamera;
        GlassBackdrop backdrop;
        RenderTexture target;
        long cameraFrames, cameraBeginTimestamp;
        double lastCameraCpuMs;
        bool oldSceneEnabled, oldRunInBackground;
        int oldMask, oldWidth, oldHeight;
        FullScreenMode oldFullScreen;
        RenderTexture oldSceneTarget, oldActiveTarget;
        Rect oldSceneRect;
        float oldSceneAspect, oldPlane;
        RenderMode oldCanvasMode;
        Camera oldCanvasCamera;
        bool prepared, bound;
        bool frozenPairs;
#if UNITY_EDITOR
        EditorGameViewScope editorViewport;
#endif

        [SetUp]
        public void SetUp()
        {
            Assert.That(Application.isBatchMode, Is.True, "Use the isolated batch runner; this fixture owns its test scene/store.");
            Assert.That(Application.isEditor, Is.True, "This fixture captures the real canonical Editor GameView.");
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null), "GPU evidence requires a graphics device.");
            Assert.That(QualitySettings.activeColorSpace, Is.EqualTo(ColorSpace.Linear), "Contrast measurements require the configured linear app rendering path.");
            captures.Clear(); timings.Clear(); ints.Clear(); strings.Clear(); frozenPairs = false;
            oldWidth = Screen.width; oldHeight = Screen.height; oldFullScreen = Screen.fullScreenMode;
            oldRunInBackground = Application.runInBackground; oldActiveTarget = RenderTexture.active;
            prepared = true;
            Application.runInBackground = true;
            foreach (string key in new[] { MeasuredOverlay.UnitKey, MeasuredOverlay.FurnitureGridKey, MeasuredOverlay.QuickMoveKey })
                ints[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : (int?)null;
            foreach (string key in new[] { MeasuredOverlay.PaintKey, MeasuredOverlay.CataloguePreferenceKey })
                strings[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            temporaryStore = Path.Combine(Path.GetTempPath(), "ois-glass-app-" + Guid.NewGuid().ToString("N"));
            evidence = Environment.GetEnvironmentVariable("OIS_GLASS_APP_EVIDENCE");
            if (string.IsNullOrEmpty(evidence)) evidence = Path.Combine(Application.temporaryCachePath, "ois-glass-app-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
            Assert.That(Path.IsPathRooted(evidence), Is.True, "Evidence output must be an absolute path.");
            Directory.CreateDirectory(evidence);
        }

        [TearDown]
        public void TearDown()
        {
            if (!prepared) return;
            try
            {
                WriteManifest();
                Unbind();
                if (overlay) overlay.enabled = false;
                if (project && project.IsOpen) project.Close(true);
                foreach (var image in readbacks) if (image) Object.DestroyImmediate(image);
                readbacks.Clear();
                if (temporaryStore != null && Directory.Exists(temporaryStore)) Directory.Delete(temporaryStore, true);
            }
            finally
            {
                foreach (var value in ints) if (value.Value.HasValue) PlayerPrefs.SetInt(value.Key, value.Value.Value); else PlayerPrefs.DeleteKey(value.Key);
                foreach (var value in strings) if (value.Value != null) PlayerPrefs.SetString(value.Key, value.Value); else PlayerPrefs.DeleteKey(value.Key);
                Application.runInBackground = oldRunInBackground;
                RenderTexture.active = oldActiveTarget;
#if UNITY_EDITOR
                editorViewport?.Dispose(); editorViewport = null;
#endif
                if (Screen.width != oldWidth || Screen.height != oldHeight) Screen.SetResolution(oldWidth, oldHeight, oldFullScreen);
                prepared = false;
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator RealAppGlassMatrixAndBoundedCompositorCost()
        {
            yield return RequireActualPixels();

            var cases = new[]
            {
                new BackdropCase("green", "B6FF96", WallMaterial.SmoothPaint, FloorFinish.WhiteOak),
                new BackdropCase("dark", "101923", WallMaterial.SmoothPaint, FloorFinish.Slate),
                new BackdropCase("saturated", "173CE0", WallMaterial.SmoothPaint, FloorFinish.WhiteOak),
                new BackdropCase("detailed", "CDAE89", WallMaterial.Brick, FloorFinish.Herringbone)
            };
            foreach (var item in cases)
            {
                yield return OpenRoom(item);
                yield return Capture(item.Name + "-floating", true);
                if (item.Name == "green")
                {
                    yield return Measure("controls-fallback-disabled", false);
                    yield return Measure("controls-composited", true);
                }

                preview.SelectFurniture(SelectedItem); yield return Settle();
                Assert.That(Button("Scale"), Is.Not.Null, "The real selected-furniture toolbar must be visible.");
                yield return Capture(item.Name + "-selected-toolbar", true);
                yield return Tap(Button("Scale").gameObject);
                yield return Tap(Field("Width input").gameObject);
                Assert.That(overlay.NumericKeypadOpen, Is.True);
                yield return Capture(item.Name + "-numeric-overlap", true);
                if (item.Name == "green")
                {
                    Assert.That(backdrop.ActiveLayerCount, Is.Zero, "The solid keypad must not sample earlier controls.");
                    yield return Measure("numeric-overlap-fallback-disabled", false);
                    yield return Measure("numeric-overlap-composited", true);
                }
                yield return Tap(Button("Keypad Cancel").gameObject);
                yield return Tap(Button("Cancel").gameObject);
                preview.ClearSelection(); yield return Settle();

                yield return Tap(Button("More").gameObject);
                yield return Tap(Button("Surfaces").gameObject);
                yield return Tap(Button("Walls").gameObject);
                Assert.That(overlay.FinishEditorOpen, Is.True);
                var sheet = GameObject.Find("Material sheet").GetComponent<RectTransform>();
                var safe = GameObject.Find("Safe area").GetComponent<RectTransform>();
                Assert.That(sheet.rect.height, Is.LessThanOrEqualTo(safe.rect.height * .40f + 1), "Collapsed wall editor must leave 60% of the portrait room unobstructed.");
                yield return Capture(item.Name + "-compact-wall-sheet", true);
                yield return Tap(Button("Finish Cancel").gameObject);

                yield return Tap(Button("Add").gameObject);
                var search = Field("Search furniture");
                yield return Tap(search.gameObject);
                Assert.That(search.GetComponent<FurnitureSearchKeyboard>()?.IsOpen, Is.True, "Use the production fallback text keyboard.");
                yield return Capture(item.Name + "-furniture-text-keyboard", true);
                Assert.That(File.ReadAllBytes(Path.Combine(temporaryStore, item.Name, "room.json")), Is.EqualTo(item.SavedBytes));
                Unbind();
            }
            yield return OpenHome(cases[0]);
            yield return Tap(Field("Project name home").gameObject);
            Assert.That(GameObject.Find("Project name keyboard"), Is.Not.Null);
            yield return Capture("project-name-text-keyboard", false);
            WriteManifest();
        }

        [UnityTest, Timeout(360000)]
        public IEnumerator ActualPositioningGuidesAcrossRoomBackdrops()
        {
            yield return RequireActualPixels();
            var cases = new[]
            {
                new BackdropCase("white", "FAF8F4", WallMaterial.SmoothPaint, FloorFinish.WhiteOak),
                new BackdropCase("green", "B6FF96", WallMaterial.SmoothPaint, FloorFinish.WhiteOak),
                new BackdropCase("dark", "101923", WallMaterial.SmoothPaint, FloorFinish.Slate),
                new BackdropCase("detailed", "CDAE89", WallMaterial.Brick, FloorFinish.Herringbone)
            };
            foreach (var item in cases)
            {
                yield return OpenRoom(item);
                preview.SelectFurniture(SelectedItem); yield return Settle();
                yield return GuideRenderEvidence.Capture(canvas, RequireRenderedFrame, ReadTarget, Save,
                    evidence, item.Name + "-floor-guides", intentionalScaleAllowed: false);
                var room = project.ActiveRoom;
                var asset = FurnitureAsset.Browse.Single(value => value.CatalogueId == "ois.decor.wall-clock");
                var clock = FurnitureMount.OnFace(new FurnitureItem("guide-clock", asset.Revision, default, 0), room, 2, 2.7, 1.6);
                Assert.That(project.SetFurniture(project.Floor, clock), Is.True, project.Status);
                yield return CatalogueImportTests.Until(() => project.FurnitureReady(clock.Id));
                preview.SelectFurniture(clock.Id); yield return Settle();
                yield return GuideRenderEvidence.Capture(canvas, RequireRenderedFrame, ReadTarget, Save,
                    evidence, item.Name + "-mounted-guides", intentionalScaleAllowed: false);
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Windows");
                var choice = Object.FindObjectsByType<Button>().First(value => value.name.StartsWith("Opening choice Window ", StringComparison.Ordinal));
                yield return Tap(choice.gameObject);
                preview.SetView(RoomView.Orbit); preview.ResetView(); yield return Settle();
                Assert.That(overlay.OpeningProposal, Is.Not.Null);
                yield return GuideRenderEvidence.Capture(canvas, RequireRenderedFrame, ReadTarget, Save,
                    evidence, item.Name + "-opening-guides", intentionalScaleAllowed: false);
                yield return Tap(Button("Cancel opening addition").gameObject);
                if (item.Name == "dark")
                {
                    Assert.That(project.ApplySurfaces(project.ActiveRoom.Surfaces.WithCeiling(new WallCoating(
                        WallMaterial.SmoothPaint, "101923", FinishSheen.Matte))), Is.True);
                    clock = FurnitureMount.OnFace(project.Furniture(clock.Id), project.ActiveRoom, 2, 2.7, 2.55);
                    Assert.That(project.SetFurniture(project.Floor, clock), Is.True);
                    preview.SetView(RoomView.Walk); yield return Settle();
                    Vector3 aim = project.LevelOffset + MeasuredGeometry.World(project.ActiveRoom.Center + clock.Center, clock.Elevation + clock.Height / 2);
                    var look = Quaternion.LookRotation(aim - sceneCamera.transform.position).eulerAngles;
                    var angles = sceneCamera.transform.eulerAngles;
                    preview.Navigate(new Vector2(Mathf.DeltaAngle(angles.y, look.y) / .16f, -Mathf.DeltaAngle(angles.x, look.x) / .14f), false);
                    preview.SelectFurniture(clock.Id); yield return Settle();
                    yield return GuideRenderEvidence.Capture(canvas, RequireRenderedFrame, ReadTarget, Save,
                        evidence, "dark-ceiling-walk-guides", intentionalScaleAllowed: false);
                }
                Unbind();
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator ActualSelectedGuidesBoundedCompositorCost()
        {
            yield return RequireActualPixels();
            yield return OpenRoom(new BackdropCase("guide-cost", "FAF8F4", WallMaterial.SmoothPaint, FloorFinish.WhiteOak));
            preview.SelectFurniture(SelectedItem); yield return Settle();
            Assert.That(backdrop.GuideSceneTexture && backdrop.GuideSceneTexture.IsCreated(), Is.True);
            Assert.That(backdrop.GuideSceneTexture.width, Is.EqualTo(Width));
            Assert.That(backdrop.GuideSceneTexture.height, Is.EqualTo(Height));
            yield return Measure("selected-guides-compositor-disabled", false);
            yield return Measure("selected-guides-composited", true);
            Assert.That(backdrop.GuideSceneTexture && backdrop.GuideSceneTexture.IsCreated(), Is.True);
            WriteManifest();
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator ActualMenusReplayAtlasWitness()
            => ActualMenusReplayWitness(false);

        [UnityTest, Timeout(180000)]
        public IEnumerator ActualMenusReplayProjectionWitness()
            => ActualMenusReplayWitness(true);

        IEnumerator ActualMenusReplayWitness(bool projection)
        {
            yield return RequireActualPixels();
            var green = new BackdropCase("green", "B6FF96", WallMaterial.SmoothPaint, FloorFinish.WhiteOak);
            yield return OpenRoom(green);
            yield return Tap(Button("More").gameObject);
            yield return Tap(Button("Surfaces").gameObject);
            yield return Tap(Button("Walls").gameObject);
            yield return Settle(); PrepareUi();
            var capture = projection ? (Func<GlassBackdrop, Canvas, Camera, Func<IEnumerator>, Func<Texture2D>, Action<Texture2D, string>, string, string, IEnumerator>)MenuReplayEvidence.CaptureProjectionWitness
                : MenuReplayEvidence.CaptureAtlasWitness;
            yield return capture(backdrop, canvas, preview.Camera,
                RequireRenderedFrame, ReadTarget, Save, evidence, "wall-sheet");
            yield return Tap(Button("Finish Cancel").gameObject);
            yield return Tap(Button("Add").gameObject);
            yield return Tap(Field("Search furniture").gameObject);
            yield return Settle(); PrepareUi();
            yield return capture(backdrop, canvas, preview.Camera,
                RequireRenderedFrame, ReadTarget, Save, evidence, "furniture-keyboard");
            Unbind();
            yield return OpenHome(green);
            yield return Tap(Field("Project name home").gameObject);
            yield return Settle(); PrepareUi();
            yield return capture(backdrop, canvas, preview.Camera,
                RequireRenderedFrame, ReadTarget, Save, evidence, "project-keyboard");
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator RealAppFrozenBaselinePairs()
        {
#if !UNITY_EDITOR
            Assert.Ignore("The frozen 7ec shader is deliberately Editor-only.");
#endif
            frozenPairs = true;
            yield return RequireActualPixels();
            var green = new BackdropCase("green", "B6FF96", WallMaterial.SmoothPaint, FloorFinish.WhiteOak);
            yield return OpenRoom(green);
            yield return FrozenPair("paired-green-floating");
            yield return Tap(Button("More").gameObject);
            yield return Tap(Button("Surfaces").gameObject);
            yield return Tap(Button("Walls").gameObject);
            Assert.That(overlay.FinishEditorOpen, Is.True);
            yield return FrozenPair("paired-green-compact-wall-sheet");
            yield return Tap(Button("Finish Cancel").gameObject);
            Assert.That(File.ReadAllBytes(Path.Combine(temporaryStore, "green", "room.json")), Is.EqualTo(green.SavedBytes));
            WriteManifest();
        }

        IEnumerator FrozenPair(string name)
        {
#if UNITY_EDITOR
            yield return Settle(); PrepareUi();
            const string shaderAsset = "Assets/OIS/Tests/Editor/OisGlassBaseline7ec.shader";
            const string sourceCommit = "7ec7d7fbd7d8b324ad6d7bafe075551919177e31";
            const string expectedOriginalHash = "0d26bc9f31c1c626442e3b2f46528de0715c1ccb1fe3d0ea1d9a7e770bb3b708";
            string normalized = File.ReadAllText(Path.Combine(Application.dataPath, "OIS/Tests/Editor/OisGlassBaseline7ec.shader"))
                .Replace("\r\n", "\n").Replace("Shader \"Hidden/OIS/Tests/Glass Baseline 7ec\"", "Shader \"OIS/Mobile Glass Plate\"");
            using (var digest = SHA256.Create())
                Assert.That(Hash(digest.ComputeHash(System.Text.Encoding.UTF8.GetBytes(normalized))), Is.EqualTo(expectedOriginalHash),
                    "Frozen shader must match the exact 7ec source after shader-name/line-ending normalization.");
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(shaderAsset);
            Assert.That(shader && shader.isSupported, Is.True, "Do not replace an unsupported baseline with a convenient material.");
            var frozen = new Material(shader) { name = "Test-only actual widget 7ec baseline", hideFlags = HideFlags.HideAndDontSave };
            var plates = canvas.GetComponentsInChildren<GlassPlate>(true).ToDictionary(value => value, value => value.material);
            var bindings = canvas.GetComponentsInChildren<AdaptiveGlassForeground>(true).ToDictionary(value => value, value => value.enabled);
            var graphics = canvas.GetComponentsInChildren<Graphic>().Where(value => value.isActiveAndEnabled).ToArray();
            var geometry = graphics.ToDictionary(value => value, value => MeshHash(value.canvasRenderer.GetMesh()));
            var colours = graphics.ToDictionary(value => value, value => value.color);
            var cameraData = sceneCamera.GetUniversalAdditionalCameraData();
            var colourOption = cameraData.requiresColorOption;
            var previousOpaque = Shader.GetGlobalTexture("_CameraOpaqueTexture");
            var previousOpaqueSize = Shader.GetGlobalVector("_CameraOpaqueTexture_TexelSize");
            bool compositorEnabled = backdrop.enabled;
            OpaqueSourceWitness opaqueWitness = null;
            var position = sceneCamera.transform.position; var rotation = sceneCamera.transform.rotation;
            Rect viewport = sceneCamera.rect; float fieldOfView = sceneCamera.fieldOfView;
            var before = new JObject
            {
                ["sourceCommit"] = sourceCommit, ["shaderAsset"] = shaderAsset, ["normalizedOriginalShaderSha256"] = expectedOriginalHash,
                ["cameraPosition"] = position.ToString("F6"), ["cameraRotation"] = rotation.ToString("F6"),
                ["cameraViewport"] = RectJson(viewport), ["fieldOfView"] = fieldOfView,
                ["scope"] = "Exact7ec glass shader and original static foreground materials on current actual widgets/meshes/layout. Current scene/exposure/profile unchanged. Not a historical full-app/layout/native/performance replay.",
                ["plateCount"] = plates.Count, ["bindingCount"] = bindings.Count,
                ["sourceForegrounds"] = new JArray(graphics.Where(value => value.GetComponent<AdaptiveGlassForeground>()).Select(value => new JObject
                    { ["path"] = PathOf(value.transform), ["material"] = value.material.name, ["shader"] = value.material.shader.name,
                        ["staticColour"] = value.color.ToString(), ["atlas"] = value.mainTexture ? value.mainTexture.name : null }))
            };
            try
            {
                backdrop.enabled = false;
                foreach (var binding in bindings) binding.Key.enabled = false;
                foreach (var plate in plates) plate.Key.material = frozen;
                cameraData.requiresColorTexture = true;
                opaqueWitness = new OpaqueSourceWitness(sceneCamera);
                frozen.SetVector("_OisViewport", new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
                PrepareUi();
                yield return RequireRenderedFrame(); yield return RequireRenderedFrame();
                // URP clears registered global bindings after executing a graph. Inspect an exact GPU copy
                // made inside that graph, never the post-frame global (which is intentionally reset to black).
                var opaque = opaqueWitness.Texture;
                Assert.That(opaqueWitness.Copies, Is.GreaterThan(0), "Faithful baseline must produce the actual URP opaque-camera source.");
                Assert.That(opaque && opaque.IsCreated(), Is.True);
                before["opaqueTexture"] = new JObject { ["width"] = opaque.width, ["height"] = opaque.height, ["created"] = opaque.IsCreated(),
                    ["format"] = opaque.graphicsFormat.ToString(), ["filter"] = opaque.filterMode.ToString(), ["gpuWitnessCopies"] = opaqueWitness.Copies,
                    ["scope"] = "Exact GPU copy of this camera's URP opaque texture; provenance witness only, never substituted into the rendered widget. PNG is an 8-bit display export of the source format." };
                before["cameraRequiresColour"] = cameraData.requiresColorTexture;
                before["compositorEnabled"] = backdrop.enabled;
                var image = ReadTarget(); Save(image, name + ".before-7ec.png"); ReleaseImage(image);
                var opaqueImage = Read(opaque); Save(opaqueImage, name + ".opaque-source.png"); ReleaseImage(opaqueImage);
            }
            finally
            {
                opaqueWitness?.Dispose();
                foreach (var plate in plates) if (plate.Key) plate.Key.material = plate.Value;
                foreach (var binding in bindings) if (binding.Key) binding.Key.enabled = binding.Value;
                cameraData.requiresColorOption = colourOption;
                backdrop.enabled = compositorEnabled;
                Shader.SetGlobalTexture("_CameraOpaqueTexture", previousOpaque);
                Shader.SetGlobalVector("_CameraOpaqueTexture_TexelSize", previousOpaqueSize);
                Object.DestroyImmediate(frozen);
                PrepareUi();
            }
            Assert.That(cameraData.requiresColorOption, Is.EqualTo(colourOption));
            foreach (var plate in plates) Assert.That(plate.Key.material, Is.SameAs(plate.Value));
            foreach (var binding in bindings) Assert.That(binding.Key.enabled, Is.EqualTo(binding.Value));
            before["allTemporaryStateRestored"] = true;
            before["pairStatus"] = "Frozen baseline captured; corrected render/geometry/contrast verification pending.";
            File.WriteAllText(Path.Combine(evidence, name + ".pair.json"), before.ToString(Formatting.Indented));
            yield return Capture(name, true, before);
            Assert.That(sceneCamera.transform.position, Is.EqualTo(position)); Assert.That(sceneCamera.transform.rotation, Is.EqualTo(rotation));
            Assert.That(sceneCamera.rect, Is.EqualTo(viewport)); Assert.That(sceneCamera.fieldOfView, Is.EqualTo(fieldOfView));
            foreach (var graphic in graphics)
            {
                Assert.That(graphic.color, Is.EqualTo(colours[graphic]), "Original static foreground colour changed: " + PathOf(graphic.transform));
                Assert.That(MeshHash(graphic.canvasRenderer.GetMesh()), Is.EqualTo(geometry[graphic]), "Paired widget geometry changed: " + PathOf(graphic.transform));
            }
            before["currentGeometryAndStaticColoursVerified"] = true;
            before["pairStatus"] = "Both actual widget renders captured; state, geometry, colours and corrected contrast verified.";
            before["correctedImage"] = name + ".png";
            ((JObject)captures[captures.Count - 1])["frozenBaseline"] = before;
            File.WriteAllText(Path.Combine(evidence, name + ".pair.json"), before.ToString(Formatting.Indented));
            WriteManifest();
#else
            yield break;
#endif
        }

        static string MeshHash(Mesh mesh)
        {
            if (!mesh) return "no mesh";
            using var data = new MemoryStream();
            using (var writer = new BinaryWriter(data, System.Text.Encoding.UTF8, true))
            {
                foreach (var vertex in mesh.vertices) { writer.Write(vertex.x); writer.Write(vertex.y); writer.Write(vertex.z); }
                var uv = new List<Vector4>();
                for (int channel = 0; channel < 4; ++channel)
                {
                    mesh.GetUVs(channel, uv);
                    foreach (var value in uv) { writer.Write(value.x); writer.Write(value.y); writer.Write(value.z); writer.Write(value.w); }
                }
                foreach (int index in mesh.triangles) writer.Write(index);
            }
            using var digest = SHA256.Create(); return Hash(digest.ComputeHash(data.ToArray()));
        }
        static string Hash(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

        sealed class OpaqueSourceWitness : IDisposable
        {
            readonly Camera camera;
            readonly CopyPass pass;
            internal RenderTexture Texture { get; private set; }
            internal int Copies { get; private set; }
            internal OpaqueSourceWitness(Camera camera)
            {
                this.camera = camera; pass = new CopyPass(this);
                RenderPipelineManager.beginCameraRendering += Begin;
            }
            void Begin(ScriptableRenderContext context, Camera value)
            {
                if (value == camera) value.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            }
            public void Dispose()
            {
                RenderPipelineManager.beginCameraRendering -= Begin;
                if (Texture) { Texture.Release(); Object.DestroyImmediate(Texture); Texture = null; }
            }
            sealed class CopyPass : ScriptableRenderPass
            {
                readonly OpaqueSourceWitness owner;
                internal CopyPass(OpaqueSourceWitness owner) { this.owner = owner; renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; }
                sealed class Data { internal TextureHandle Source; internal OpaqueSourceWitness Owner; }
                public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
                {
                    var source = frame.Get<UniversalResourceData>().cameraOpaqueTexture;
                    Assert.That(source.IsValid(), Is.True, "The baseline must enable the actual camera opaque-copy pass.");
                    var descriptor = source.GetDescriptor(graph);
                    if (!owner.Texture)
                    {
                        var target = new RenderTextureDescriptor(descriptor.width, descriptor.height)
                            { graphicsFormat = descriptor.format, depthBufferBits = 0, msaaSamples = 1 };
                        owner.Texture = new RenderTexture(target) { name = "Test-only exact opaque source witness", filterMode = descriptor.filterMode, wrapMode = descriptor.wrapMode };
                        owner.Texture.Create();
                    }
                    using var builder = graph.AddUnsafePass<Data>("Test-only frozen glass opaque provenance", out var data);
                    data.Source = source; data.Owner = owner;
                    builder.UseTexture(source, AccessFlags.Read); builder.AllowPassCulling(false);
                    builder.SetRenderFunc((Data value, UnsafeGraphContext context) =>
                    {
                        var command = CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                        command.CopyTexture((RenderTargetIdentifier)value.Source, value.Owner.Texture);
                        ++value.Owner.Copies;
                    });
                }
            }
        }

        IEnumerator RequireActualPixels()
        {
#if UNITY_EDITOR
            // Editor batch ignores player -screen-* flags and Screen.SetResolution. Use only the repository's
            // GameView size helper; never invoke Remote Prepare/activation, Play, input or profile-application hooks.
            editorViewport = EditorGameViewScope.ConfigureCanonical();
            for (int frame = 0; frame < 120 && !editorViewport.HasActualPixels; ++frame)
            {
                editorViewport.Repaint();
                yield return new WaitForSecondsRealtime(.025f);
            }
            Assert.That(editorViewport.HasActualPixels, Is.True, "The canonical GameView must create an actual 1170x2532 render target: " + editorViewport.Diagnostics);
#else
            Screen.SetResolution(Width, Height, FullScreenMode.Windowed);
            for (int frame = 0; frame < 120 && (Screen.width != Width || Screen.height != Height); ++frame) yield return null;
#endif
            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(new Vector2Int(Width, Height)),
                "Actual Screen must settle at 1170x2532 after canonical Editor GameView configuration or player resolution setup.");
            Assert.That(new Vector2Int(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height),
                Is.EqualTo(new Vector2Int(Width, Height)), "Device.Screen must agree; an unrelated simulator profile invalidates this fixture.");

        }

        IEnumerator OpenRoom(BackdropCase item)
        {
            yield return OpenHome(item);
            yield return Tap(Button("Open saved room").gameObject);
            // Do not use PhoneLayoutTests.Press("Build"): that helper explicitly changes the view to 2D.
            if (preview.View != RoomView.Orbit) yield return Tap(Button("3D").gameObject);
            preview.SetView(RoomView.Orbit); preview.ResetView(); project.SetCutaway(true);
            yield return Settle();
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            for (int frame = 0; frame < 120; ++frame)
            {
                var model = project.FurnitureTransform(SelectedItem);
                if (model && model.GetComponentsInChildren<MeshFilter>().Any(mesh => mesh.sharedMesh && mesh.sharedMesh.vertexCount > 0)) break;
                yield return null;
            }
            Assert.That(project.FurnitureTransform(SelectedItem)?.GetComponentsInChildren<MeshFilter>().Any(mesh => mesh.sharedMesh && mesh.sharedMesh.vertexCount > 0), Is.True,
                "Real seeded furniture geometry must load; do not replace it with UI/CPU mock geometry.");
        }

        IEnumerator OpenHome(BackdropCase item)
        {
            Unbind();
            if (project && project.IsOpen) project.Close(true);
            var storePath = Path.Combine(temporaryStore, item.Name);
            var store = new RoomSaveStore(storePath);
            if (item.SavedBytes == null)
            {
                var coating = new WallCoating(item.Material, item.Colour, FinishSheen.Eggshell);
                var surfaces = new RoomSurfaces();
                for (int edge = 0; edge < 4; ++edge) surfaces = surfaces.WithWall(edge, coating);
                var furniture = new[]
                {
                    new FurnitureItem(SelectedItem, FurnitureAsset.Table.Revision, new(-1.2, .35), 0),
                    new FurnitureItem("glass-app-bench", FurnitureAsset.Bench.Revision, new(.4, .8), 90),
                    new FurnitureItem("glass-app-stool", FurnitureAsset.Stool.Revision, new(.65, -.7), 25)
                };
                var room = new PlanRoom("glass-room", "Living room", RoomShape.Rectangle, default,
                    new RoomState(5, 5, 3, finish: item.Floor), furniture: furniture, surfaces: surfaces);
                var floor = new FloorPlan(new[] { room });
                Assert.That(floor.Validate(), Is.Null);
                store.Save(new FloorHistory(floor), 0);
                item.SavedBytes = File.ReadAllBytes(Path.Combine(storePath, "room.json"));
                File.WriteAllBytes(Path.Combine(evidence, item.Name + "-source-room.json"), item.SavedBytes);
            }
            yield return SceneManager.LoadSceneAsync("MeasuredRoom", LoadSceneMode.Single);
            project = Object.FindAnyObjectByType<MeasuredProject>(); preview = Object.FindAnyObjectByType<RoomPreview>(); overlay = preview.Overlay;
            project.UseStore(store); overlay.PreviewProfile = phone;
            yield return null;
            yield return Tap(Button("Settings").gameObject); yield return Tap(Button("Done").gameObject);
            Bind();
            yield return Settle();
        }

        void Bind()
        {
            canvas = overlay.GetComponent<Canvas>(); sceneCamera = preview.Camera;
            oldSceneEnabled = sceneCamera.enabled; oldSceneTarget = sceneCamera.targetTexture;
            oldSceneRect = sceneCamera.rect; oldSceneAspect = sceneCamera.aspect; oldMask = sceneCamera.cullingMask;
            oldCanvasMode = canvas.renderMode; oldCanvasCamera = canvas.worldCamera; oldPlane = canvas.planeDistance;
            bound = true;
#if UNITY_EDITOR
            Assert.That(editorViewport != null && editorViewport.HasActualPixels, Is.True);
            target = editorViewport.ActualTarget; // Borrow the real GameView target; never release/destroy it.
#endif
            Assert.That(canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay), "Keep the app's real Canvas route unchanged.");
            Assert.That(sceneCamera.targetTexture, Is.Null, "The app camera must render normally into the actual GameView.");
            sceneCamera.enabled = true;
            RenderPipelineManager.beginCameraRendering += CameraBeginning;
            RenderPipelineManager.endCameraRendering += CameraEnded;
            PrepareUi(true);
        }

        void Unbind()
        {
            if (!bound) return;
            RenderPipelineManager.beginCameraRendering -= CameraBeginning;
            RenderPipelineManager.endCameraRendering -= CameraEnded;
            if (canvas) { canvas.renderMode = oldCanvasMode; canvas.worldCamera = oldCanvasCamera; canvas.planeDistance = oldPlane; }
            if (sceneCamera)
            {
                sceneCamera.enabled = oldSceneEnabled; sceneCamera.targetTexture = oldSceneTarget;
                sceneCamera.cullingMask = oldMask; sceneCamera.rect = oldSceneRect; sceneCamera.aspect = oldSceneAspect;
            }
            uiCamera = null; target = null; backdrop = null; bound = false;
        }

        void PrepareUi(bool regenerateText = false)
        {
            Canvas.ForceUpdateCanvases();
            if (regenerateText)
            {
                foreach (var text in canvas.GetComponentsInChildren<TMP_Text>()) if (text.isActiveAndEnabled) text.ForceMeshUpdate();
                Canvas.ForceUpdateCanvases();
            }
            backdrop = canvas.GetComponent<GlassBackdrop>();
            Assert.That(canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(canvas.scaleFactor, Is.EqualTo(3).Within(.001));
            Assert.That(overlay.SceneScale, Is.EqualTo(3).Within(.001));
            Assert.That(overlay.RenderFrame, Is.EqualTo(new Rect(0, 0, Width, Height)));
            var safe = PhoneLayout.Measure(phone);
            Assert.That(safe.safe, Is.EqualTo(new Rect(0, 102, 1170, 2289)));
            Assert.That(target.IsCreated() && target.width == Width && target.height == Height, Is.True);
            var rect = canvas.GetComponent<RectTransform>(); var corners = new Vector3[4]; rect.GetWorldCorners(corners);
            Assert.That(Vector2.Distance(new Vector2(corners[0].x, corners[0].y), Vector2.zero), Is.LessThan(1), "UGUI world coordinates must still be output pixels for the production compositor.");
            Assert.That(Vector2.Distance(new Vector2(corners[2].x, corners[2].y), new Vector2(Width, Height)), Is.LessThan(1));
        }

        IEnumerator Settle()
        {
            for (int i = 0; i < 4; ++i) { if (bound) { PrepareUi(); yield return RequireRenderedFrame(); } else yield return null; }
        }

        IEnumerator Capture(string name, bool requireOrbit, JObject frozenBaseline = null)
        {
            yield return Settle(); PrepareUi();
            if (requireOrbit) Assert.That(preview.View, Is.EqualTo(RoomView.Orbit), "Evidence must be 3D, not a helper-switched plan view.");
            var pose = sceneCamera.transform.position; var rotation = sceneCamera.transform.rotation; var viewport = sceneCamera.rect;
            bool canvasEnabled = canvas.enabled;
            try { canvas.enabled = false; yield return RequireRenderedFrame(); }
            finally { canvas.enabled = canvasEnabled; }
            var sceneOnly = ReadTarget(); Save(sceneOnly, name + ".scene.png");
            PrepareUi(); yield return RequireRenderedFrame();
            var rendered = ReadTarget(); Save(rendered, name + ".png");
            Assert.That(sceneCamera.transform.position, Is.EqualTo(pose)); Assert.That(sceneCamera.transform.rotation, Is.EqualTo(rotation));
            Assert.That(sceneCamera.rect, Is.EqualTo(viewport), "The dedicated UI render must not reset the scene viewport.");
            JObject layers = LayerEvidence(name);
            var record = new JObject
            {
                ["name"] = name, ["view"] = preview.View.ToString(), ["target"] = new JArray(target.width, target.height),
                ["targetCreated"] = target.IsCreated(), ["targetSrgb"] = target.sRGB, ["logical"] = new JArray(390, 844),
                ["scale"] = canvas.scaleFactor, ["safePixels"] = RectJson(PhoneLayout.Measure(phone).safe),
                ["sceneViewport"] = RectJson(viewport), ["scenePosition"] = pose.ToString("F6"), ["sceneRotation"] = rotation.ToString("F6"),
                ["lifecycle"] = backdrop ? backdrop.RenderDiagnostics : "no glass", ["layers"] = layers,
                ["sceneWitness"] = SceneWitness(sceneOnly, rendered), ["edges"] = EdgeEvidence(rendered), ["textShaderEvidence"] = TextShaderEvidence()
            };
            if (frozenBaseline != null) record["frozenBaseline"] = frozenBaseline;
            captures.Add(record); WriteManifest();
            if (requireOrbit && (name.EndsWith("-floating", StringComparison.Ordinal) || name.EndsWith("-compact-wall-sheet", StringComparison.Ordinal)))
            {
                var witness = (JObject)record["sceneWitness"];
                Assert.That(witness.Value<int>("uncoveredSamples"), Is.GreaterThan(0), "The actual room must remain visible beside this UI.");
                Assert.That(witness.Value<double>("meanRgbError"), Is.LessThan(.01), "The real UGUI camera must preserve scene colour outside UI.");
            }
            if (backdrop)
            {
                // The solid interface retains the camera pass exclusively for adaptive guides.
                Assert.That(canvas.GetComponentsInChildren<GlassPlate>(true), Is.Empty);
                Assert.That(backdrop.ActiveLayerCount, Is.Zero);
                if (AdaptiveGuideForeground.HasActiveGuides(canvas))
                    Assert.That(backdrop.PassExecuteCount, Is.GreaterThan(0), "Active guides need their scene sample.");
                Assert.That(backdrop.BackbufferSkipCount, Is.Zero, backdrop.RenderDiagnostics);
                for (int i = 0; i < backdrop.ActiveLayerCount; ++i)
                {
                    var layer = backdrop.LayerTexture(i);
                    Assert.That(layer && layer.IsCreated(), Is.True);
                    Assert.That(new Vector2Int(layer.width, layer.height), Is.EqualTo(new Vector2Int(585, 1266)), "Shared backdrop must use actual half physical resolution.");
                    Save(Read(layer), name + $".backdrop-{i}.png");
                }
            }
            yield return ContrastEvidence(name, rendered, value => record["foreground"] = value);
            WriteManifest();
            ReleaseImage(sceneOnly); ReleaseImage(rendered);
        }

        JObject LayerEvidence(string name)
        {
            if (!backdrop) return new JObject { ["activeCount"] = 0 };
            var roots = (List<RectTransform>)typeof(GlassBackdrop).GetField("roots", Hidden).GetValue(backdrop);
            var candidates = new HashSet<string>();
            foreach (var plate in canvas.GetComponentsInChildren<GlassPlate>())
            {
                if (!plate.isActiveAndEnabled || plate.canvasRenderer.cull || plate.depth < 0) continue;
                var root = roots.FirstOrDefault(value => value && plate.transform.IsChildOf(value));
                candidates.Add(root ? PathOf(root) : "<implicit floating layer>");
            }
            var record = new JObject { ["activeCount"] = backdrop.ActiveLayerCount, ["uncappedCandidateCount"] = candidates.Count,
                ["candidateRoots"] = new JArray(candidates.OrderBy(value => value)), ["registeredRoots"] = new JArray(roots.Where(value => value).Select(value => PathOf(value))) };
            File.WriteAllText(Path.Combine(evidence, name + ".layers.json"), record.ToString(Formatting.Indented));
            TestContext.WriteLine(name + " glass layers: " + record.ToString(Formatting.None));
            Assert.That(candidates.Count, Is.LessThanOrEqualTo(4), "Do not hide or raise the layer cap. Group these actual semantic roots: " + string.Join(" | ", candidates));
            Assert.That(backdrop.ActiveLayerCount, Is.EqualTo(candidates.Count));
            return record;
        }

        JArray TextShaderEvidence()
        {
            var result = new JArray();
            foreach (var text in canvas.GetComponentsInChildren<TMP_Text>().Where(value => value.isActiveAndEnabled))
            {
                var material = text.canvasRenderer.materialCount > 0 ? text.canvasRenderer.GetMaterial(0) : null;
                var mesh = text.canvasRenderer.GetMesh(); var uv = new List<Vector4>();
                if (mesh) mesh.GetUVs(0, uv);
                var atlas = text.font ? text.font.atlasTexture : null;
                var boundTexture = material && material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;
                var entry = new JObject
                {
                    ["path"] = PathOf(text.transform), ["text"] = text.text, ["font"] = text.font ? text.font.name : null,
                    ["actualShader"] = material ? material.shader.name : null, ["actualMaterial"] = material ? material.name : null,
                    ["sourceShader"] = text.material ? text.material.shader.name : null, ["sourceColour"] = text.color.ToString(),
                    ["fontAtlas"] = atlas ? atlas.name : null, ["fontAtlasDimensions"] = atlas ? new JArray(atlas.width, atlas.height) : null,
                    ["materialAtlas"] = boundTexture ? boundTexture.name : null,
                    ["materialAtlasMatchesFont"] = boundTexture == atlas,
                    ["graphicMainTexture"] = text.mainTexture ? text.mainTexture.name : null,
                    ["keywords"] = material ? new JArray(material.shaderKeywords) : new JArray(),
                    ["rectMaskAncestors"] = text.GetComponentsInParent<RectMask2D>().Length,
                    ["firstUv0"] = new JArray(uv.Take(4).Select(value => new JArray(value.x, value.y, value.z, value.w)))
                };
                foreach (string property in new[] { "_GradientScale", "_OutlineWidth", "_OutlineSoftness", "_ScaleRatioA", "_FaceDilate", "_OisAdaptDensity", "_OisAdaptLayer" })
                    entry[property] = material && material.HasProperty(property) ? new JValue(material.GetFloat(property)) : JValue.CreateNull();
                foreach (string property in new[] { "_FaceColor", "_ClipRect", "_OisAdaptArea", "_OisAdaptFill" })
                {
                    if (!material || !material.HasProperty(property)) { entry[property] = JValue.CreateNull(); continue; }
                    var value = material.GetVector(property); entry[property] = new JArray(value.x, value.y, value.z, value.w);
                }
                result.Add(entry);
            }
            return result;
        }

        IEnumerator ContrastEvidence(string name, Texture2D rendered, Action<JArray> completed)
        {
            var keypad = GameObject.Find("Numeric keypad")?.transform;
            // Solid controls use ordinary TMP and icon graphics. Guide ink has its own pixel matrix.
            var root = keypad ? keypad : canvas.transform;
            var candidates = root.GetComponentsInChildren<Graphic>()
                .Where(graphic => (graphic is TMP_Text || graphic is MeasuredIcon) &&
                    !graphic.GetComponent<AdaptiveGuideForeground>());
            var labels = candidates.Distinct()
                .Where(graphic => graphic && graphic.isActiveAndEnabled && !graphic.canvasRenderer.cull && graphic.color.a >= .99f &&
                    AdaptiveGlassForeground.IsNeutral(graphic.color) &&
                    graphic.canvasRenderer.GetInheritedAlpha() >= .99f &&
                    (!graphic.GetComponentInParent<Button>() || graphic.GetComponentInParent<Button>().IsInteractable())).ToArray();
            var regions = labels.ToDictionary(graphic => graphic, graphic => graphic is TMP_Text text
                ? text.textInfo.characterInfo.Take(text.textInfo.characterCount).Where(character => character.isVisible)
                    .Select(character => GlyphRect(text, character)).ToArray()
                : new[] { GraphicRect(graphic) });
            foreach (var label in labels) label.enabled = false;
            Texture2D without = null;
            FrozenBackdropForContrast frozen = null;
            try
            {
                // Hold the exact rendered GPU backdrop while hiding foregrounds. Otherwise hiding a label
                // also removes its blurred ghost from higher glass layers and creates a false low-contrast diff.
                frozen = new FrozenBackdropForContrast(backdrop);
                Canvas.ForceUpdateCanvases();
                yield return RequireRenderedFrame();
                without = ReadTarget(); Save(without, name + ".without-neutral-text.png");
            }
            finally
            {
                foreach (var label in labels) if (label) label.enabled = true;
                frozen?.Dispose(); PrepareUi();
            }
            yield return RequireRenderedFrame(); // Restore fresh production backdrop targets and the visible app.
            var result = new JArray();
            foreach (var label in labels)
            {
                var differences = new List<(float delta, float contrast, float chroma)>();
                foreach (var rect in regions[label])
                    for (int y = rect.yMin; y < rect.yMax; ++y)
                    for (int x = rect.xMin; x < rect.xMax; ++x)
                    {
                        // Read back the actual display-encoded target, then measure contrast in linear light.
                        Color front = LinearPixel(rendered, x, y), background = LinearPixel(without, x, y);
                        float delta = Mathf.Max(Mathf.Abs(front.r - background.r), Mathf.Max(Mathf.Abs(front.g - background.g), Mathf.Abs(front.b - background.b)));
                        float chroma = Mathf.Max(front.r, Mathf.Max(front.g, front.b)) - Mathf.Min(front.r, Mathf.Min(front.g, front.b));
                        if (delta > .03f) differences.Add((delta, Contrast(front, background), chroma));
                    }
                string textValue = label is TMP_Text text ? text.text : label.name;
                if (differences.Count < 4)
                {
                    result.Add(new JObject { ["path"] = PathOf(label.transform), ["text"] = textValue, ["kind"] = label.GetType().Name,
                        ["status"] = "No visible difference: clipped, covered, or missing; inspect image.", ["changedPixels"] = differences.Count,
                        ["screenRegions"] = new JArray(regions[label].Select(rect => new JArray(rect.x, rect.y, rect.width, rect.height))) });
                    continue;
                }
                float strongest = differences.Max(value => value.delta);
                var interiorPixels = differences.Where(value => value.delta >= strongest * .85f).ToArray();
                var interior = interiorPixels.Select(value => (double)value.contrast).OrderBy(value => value).ToArray();
                double median = interior[interior.Length / 2];
                int area = regions[label].Sum(rect => rect.width * rect.height);
                result.Add(new JObject { ["path"] = PathOf(label.transform), ["text"] = textValue, ["kind"] = label.GetType().Name,
                    ["status"] = "measured", ["changedPixels"] = differences.Count,
                    ["screenRegions"] = new JArray(regions[label].Select(rect => new JArray(rect.x, rect.y, rect.width, rect.height))),
                    ["interiorPixels"] = interior.Length, ["medianInteriorContrast"] = median,
                    ["highChromaInteriorPixels"] = interiorPixels.Count(value => value.chroma > .25f),
                    ["changedCoverageOfGlyphBounds"] = area > 0 ? differences.Count / (double)area : 0,
                    ["comparison"] = "Real GPU masking/occlusion with exact captured backdrops held constant; neutral foregrounds alone hidden.",
                    ["validationScope"] = keypad ? "Active numeric entry sheet; underlying controls are tested in their unobscured contexts." : "Visible context foreground." });
            }
            ReleaseImage(without);
            File.WriteAllText(Path.Combine(evidence, name + ".foreground.json"), result.ToString(Formatting.Indented));
            var measured = result.OfType<JObject>().Where(value => value.Value<string>("status") == "measured").ToArray();
            Assert.That(measured.Length, Is.GreaterThan(0), "Actual rendered neutral glyph pixels must be visible; component existence is insufficient.");
            foreach (var value in measured)
            {
                Assert.That(value.Value<int>("highChromaInteriorPixels"), Is.Zero, name + " invalid coloured neutral glyph: " + value.Value<string>("path"));
                Assert.That(value.Value<double>("medianInteriorContrast"), Is.GreaterThanOrEqualTo(4.5),
                    name + " actual glyph contrast: " + value.Value<string>("path") + " text=" + value.Value<string>("text"));
            }
            if (name.Contains("numeric-overlap"))
                foreach (string action in new[] { "Key 1", "Key 2", "Key 3", "Key 4", "Key 5", "Key 6", "Key 7", "Key 8", "Key 9", "Key 0", "Key .", "Key ⌫", "Keypad Cancel", "Keypad Done" })
                {
                    var value = measured.SingleOrDefault(entry => entry.Value<string>("path").Contains("/" + action + "/"));
                    Assert.That(value, Is.Not.Null, "The actual active keypad glyph must render: " + action);
                    Assert.That(value.Value<double>("changedCoverageOfGlyphBounds"), Is.LessThan(.95), "A solid glyph quad is not valid TMP text: " + action);
                }
            completed(result);
        }

        sealed class FrozenBackdropForContrast : IDisposable
        {
            static readonly int Pixels = Shader.PropertyToID("_OisGlassPixelSize");
            readonly GlassBackdrop owner;
            readonly RenderTexture[] copies = new RenderTexture[4];
            bool paused;
            internal FrozenBackdropForContrast(GlassBackdrop owner)
            {
                this.owner = owner;
                if (!owner || !owner.enabled) return;
                try
                {
                    var pixels = Shader.GetGlobalVector(Pixels);
                    for (int i = 0; i < owner.ActiveLayerCount; ++i)
                    {
                        var source = owner.LayerTexture(i);
                        Assert.That(source && source.IsCreated(), Is.True);
                        copies[i] = new RenderTexture(source.descriptor) { name = "Test-only frozen GPU contrast backdrop " + i, filterMode = source.filterMode, wrapMode = source.wrapMode };
                        copies[i].Create(); Graphics.CopyTexture(source, copies[i]);
                    }
                    owner.enabled = false; paused = true;
                    for (int i = 0; i < copies.Length; ++i) if (copies[i]) Shader.SetGlobalTexture("_OisGlassBackdrop" + i, copies[i]);
                    Shader.SetGlobalVector(Pixels, pixels);
                }
                catch { Dispose(); throw; }
            }
            public void Dispose()
            {
                if (paused) { owner.enabled = true; Shader.SetGlobalVector(Pixels, Vector4.zero); paused = false; }
                foreach (var copy in copies) if (copy) { copy.Release(); Object.DestroyImmediate(copy); }
            }
        }

        IEnumerator Measure(string name, bool composited)
        {
            Assert.That(backdrop, Is.Not.Null); bool wasEnabled = backdrop.enabled;
            var cpu = new List<double>(); var gpu = new List<double>(); var frameCpu = new List<double>();
            var drawCalls = new List<double>();
            var frame = new FrameTiming[1]; ulong previousTimestamp = 0;
            using var calls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 1);
            try
            {
                backdrop.enabled = composited;
                for (int i = 0; i < 150; ++i)
                {
                    PrepareUi(); yield return RequireRenderedFrame();
                    if (i >= 30)
                    {
                        cpu.Add(lastCameraCpuMs);
                        if (calls.Valid && calls.Count > 0) drawCalls.Add(calls.LastValue);
                        if (FrameTimingManager.GetLatestTimings(1, frame) > 0 && frame[0].frameStartTimestamp != previousTimestamp)
                        {
                            previousTimestamp = frame[0].frameStartTimestamp;
                            if (frame[0].gpuFrameTime > 0) gpu.Add(frame[0].gpuFrameTime);
                            if (frame[0].cpuFrameTime > 0) frameCpu.Add(frame[0].cpuFrameTime);
                        }
                    }
                    FrameTimingManager.CaptureFrameTimings();
                }
                var record = new JObject { ["name"] = name, ["warmFrames"] = 30, ["measuredRequests"] = 120,
                    ["interpretation"] = "Current app fallback-disabled versus composited path. Includes backdrop sampling cost; not old 7ec shader speed.",
                    ["actualCameraRenderCpuMs"] = Statistics(cpu), ["wholeFrameCpuMs"] = Statistics(frameCpu), ["wholeFrameGpuMs"] = Statistics(gpu),
                    ["wholeFrameDrawCalls"] = Statistics(drawCalls), ["renderTextures"] = TextureEvidence(),
                    ["gpuUnavailable"] = gpu.Count == 0, ["layerCount"] = backdrop.ActiveLayerCount,
                    ["lifecycle"] = backdrop.RenderDiagnostics, ["targetPixels"] = new JArray(target.width, target.height) };
                timings.Add(record); WriteManifest(); TestContext.WriteLine("Bounded glass timing " + record.ToString(Formatting.None));
            }
            finally { backdrop.enabled = wasEnabled; }
        }

        void CameraBeginning(ScriptableRenderContext context, Camera camera)
        {
            if (camera == sceneCamera) cameraBeginTimestamp = Stopwatch.GetTimestamp();
        }
        void CameraEnded(ScriptableRenderContext context, Camera camera)
        {
            if (camera != sceneCamera) return;
            lastCameraCpuMs = (Stopwatch.GetTimestamp() - cameraBeginTimestamp) * 1000d / Stopwatch.Frequency;
            ++cameraFrames;
        }
        IEnumerator RequireRenderedFrame()
        {
            long previous = cameraFrames;
            for (int frame = 0; frame < 120 && cameraFrames == previous; ++frame)
            {
#if UNITY_EDITOR
                editorViewport.Repaint();
#endif
                yield return new WaitForSecondsRealtime(.025f);
            }
            Assert.That(cameraFrames, Is.GreaterThan(previous), "Canonical GameView must actually render the original app camera after this UI state change.");
#if UNITY_EDITOR
            Assert.That(editorViewport.HasActualPixels, Is.True, editorViewport.Diagnostics);
            target = editorViewport.ActualTarget;
#endif
        }

        JObject TextureEvidence()
        {
            var textures = new List<RenderTexture> { target };
            foreach (string field in new[] { "composite", "temporary", "guideScene" })
                if (typeof(GlassBackdrop).GetField(field, Hidden).GetValue(backdrop) is RenderTexture texture && texture) textures.Add(texture);
            textures.AddRange(((RenderTexture[])typeof(GlassBackdrop).GetField("blurred", Hidden).GetValue(backdrop)).Where(value => value));
            return new JObject { ["count"] = textures.Count,
                ["reportedRuntimeBytes"] = textures.Sum(value => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(value)),
                ["textures"] = new JArray(textures.Select(value => new JObject { ["name"] = value.name, ["width"] = value.width,
                    ["height"] = value.height, ["depthBits"] = value.depth, ["created"] = value.IsCreated() })),
                ["scope"] = "Borrowed actual GameView target plus external GlassBackdrop textures; excludes URP transient pools and total device memory." };
        }

        static JObject Statistics(List<double> values)
        {
            var sorted = values.OrderBy(value => value).ToArray();
            return new JObject { ["samples"] = values.Count, ["median"] = sorted.Length == 0 ? JValue.CreateNull() : new JValue(sorted[sorted.Length / 2]),
                ["p95"] = sorted.Length == 0 ? JValue.CreateNull() : new JValue(sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * .95) - 1)]) };
        }

        JObject SceneWitness(Texture2D sceneOnly, Texture2D rendered)
        {
            int count = 0; double error = 0;
            // Full-stage procedural graphics contain sparse outlines. Their RectTransforms
            // cannot stand in for opaque coverage; use the actual rendered UI triangles.
            var coverage = new List<(Vector2[] vertices, int[] triangles, Color32[] colours, float alpha)>();
            foreach (var graphic in canvas.GetComponentsInChildren<Graphic>())
            {
                float alpha = graphic.canvasRenderer.GetInheritedAlpha();
                if (!graphic.isActiveAndEnabled || graphic.canvasRenderer.cull || alpha <= .01f) continue;
                var mesh = graphic.canvasRenderer.GetMesh();
                if (!mesh || mesh.vertexCount == 0) continue;
                var vertices = mesh.vertices.Select(vertex => RectTransformUtility.WorldToScreenPoint(uiCamera,
                    graphic.transform.TransformPoint(vertex))).ToArray();
                coverage.Add((vertices, mesh.triangles, mesh.colors32, alpha));
            }
            Rect stage = overlay.FramingStage;
            for (int y = (int)stage.yMin + 24; y < stage.yMax - 24; y += 59)
            for (int x = (int)stage.xMin + 24; x < stage.xMax - 24; x += 53)
            {
                var point = new Vector2(x, y);
                if (Covered(point)) continue;
                Color a = sceneOnly.GetPixel(x, y), b = rendered.GetPixel(x, y);
                error += Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b); ++count;
            }
            return new JObject { ["uncoveredSamples"] = count, ["meanRgbError"] = count == 0 ? JValue.CreateNull() : new JValue(error / count / 3),
                ["interpretation"] = "Scene pixels outside actual visible UGUI triangle coverage, with conservative texture-alpha coverage; zero samples are explicitly unavailable." };

            bool Covered(Vector2 point)
            {
                foreach (var shape in coverage)
                for (int i = 0; i + 2 < shape.triangles.Length; i += 3)
                {
                    int a = shape.triangles[i], b = shape.triangles[i + 1], c = shape.triangles[i + 2];
                    if (shape.colours.Length == shape.vertices.Length &&
                        Math.Max(shape.colours[a].a, Math.Max(shape.colours[b].a, shape.colours[c].a)) * shape.alpha <= 2.55f) continue;
                    var p = shape.vertices[a]; var q = shape.vertices[b]; var r = shape.vertices[c];
                    float area = Cross(q - p, r - p);
                    if (Mathf.Abs(area) < .001f) continue;
                    float u = Cross(q - p, point - p), v = Cross(r - q, point - q), w = Cross(p - r, point - r);
                    if ((u >= -.001f && v >= -.001f && w >= -.001f) ||
                        (u <= .001f && v <= .001f && w <= .001f)) return true;
                }
                return false;
            }
            float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        }

        JArray EdgeEvidence(Texture2D image)
        {
            var result = new JArray();
            foreach (var plate in canvas.GetComponentsInChildren<GlassPlate>().Where(value => value.isActiveAndEnabled && !value.canvasRenderer.cull))
            {
                var corners = new Vector3[4]; plate.rectTransform.GetWorldCorners(corners);
                Vector2 low = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[0]), high = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[2]);
                int y = Mathf.Clamp(Mathf.RoundToInt((low.y + high.y) * .5f), 0, Height - 1);
                int inside = Mathf.Clamp(Mathf.RoundToInt(low.x + 3), 0, Width - 1), outside = Mathf.Clamp(Mathf.RoundToInt(low.x - 9), 0, Width - 1);
                result.Add(new JObject { ["path"] = PathOf(plate.transform), ["depth"] = plate.depth, ["layer"] = plate.BackdropLayer,
                    ["leftMidpointLuminanceDelta"] = Mathf.Abs(Luminance(LinearPixel(image, inside, y)) - Luminance(LinearPixel(image, outside, y))),
                    ["interpretation"] = "Actual image edge sample; inspect PNG for overlap/occlusion and paired bevel, not a component-presence acceptance." });
            }
            return result;
        }

        IEnumerator Tap(GameObject targetObject)
        {
            Assert.That(targetObject, Is.Not.Null);
            foreach (var scrolling in targetObject.GetComponentsInParent<ScrollRect>().Reverse())
                PhoneLayout.Reveal(scrolling, targetObject.GetComponent<RectTransform>());
            Canvas.ForceUpdateCanvases();
            var rect = targetObject.GetComponent<RectTransform>();
            var point = RectTransformUtility.WorldToScreenPoint(bound ? uiCamera : null, rect.TransformPoint(rect.rect.center));
            var data = new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0), targetObject.name + " must receive real UGUI pointer events.");
            var hit = hits[0].gameObject;
            Assert.That(hit == targetObject || hit.transform.IsChildOf(targetObject.transform), Is.True, "The actual top hit must belong to " + targetObject.name);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }

        static Button Button(string name)
        {
            var result = Object.FindObjectsByType<Button>().SingleOrDefault(value => value.name == name);
            Assert.That(result, Is.Not.Null, "Expected actual UI button: " + name);
            return result;
        }
        static TMP_InputField Field(string name) => Object.FindObjectsByType<TMP_InputField>().Single(value => value.name == name);
        RectInt GlyphRect(TMP_Text text, TMP_CharacterInfo character)
        {
            Vector2 a = RectTransformUtility.WorldToScreenPoint(uiCamera, text.transform.TransformPoint(character.bottomLeft));
            Vector2 b = RectTransformUtility.WorldToScreenPoint(uiCamera, text.transform.TransformPoint(character.topRight));
            int x = Mathf.Clamp(Mathf.FloorToInt(a.x), 0, Width - 1), y = Mathf.Clamp(Mathf.FloorToInt(a.y), 0, Height - 1);
            return new RectInt(x, y, Math.Max(0, Mathf.Clamp(Mathf.CeilToInt(b.x), 0, Width) - x), Math.Max(0, Mathf.Clamp(Mathf.CeilToInt(b.y), 0, Height) - y));
        }
        RectInt GraphicRect(Graphic graphic)
        {
            var rect = graphic.rectTransform.rect;
            return GlyphRectProxy(graphic.transform.TransformPoint(rect.min), graphic.transform.TransformPoint(rect.max));
        }
        RectInt GlyphRectProxy(Vector3 min, Vector3 max)
        {
            Vector2 a = RectTransformUtility.WorldToScreenPoint(uiCamera, min), b = RectTransformUtility.WorldToScreenPoint(uiCamera, max);
            int x = Mathf.Clamp(Mathf.FloorToInt(a.x), 0, Width - 1), y = Mathf.Clamp(Mathf.FloorToInt(a.y), 0, Height - 1);
            return new RectInt(x, y, Math.Max(0, Mathf.Clamp(Mathf.CeilToInt(b.x), 0, Width) - x), Math.Max(0, Mathf.Clamp(Mathf.CeilToInt(b.y), 0, Height) - y));
        }
        static string PathOf(Transform value) => value.parent ? PathOf(value.parent) + "/" + value.name : value.name;
        static JArray RectJson(Rect value) => new(value.x, value.y, value.width, value.height);
        static float Luminance(Color value) => value.r * .2126f + value.g * .7152f + value.b * .0722f;
        static Color LinearPixel(Texture2D image, int x, int y) => image.isDataSRGB ? image.GetPixel(x, y).linear : image.GetPixel(x, y);
        static float Contrast(Color a, Color b) => (Mathf.Max(Luminance(a), Luminance(b)) + .05f) / (Mathf.Min(Luminance(a), Luminance(b)) + .05f);
        Texture2D ReadTarget() => Read(target);
        Texture2D Read(RenderTexture texture)
        {
            var previous = RenderTexture.active;
            var result = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false, !texture.sRGB);
            try
            {
                RenderTexture.active = texture; result.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                // The actual D3D GameView target has top-origin rows. Normalize that readback exactly once
                // so GetPixel(x,y), UGUI screen coordinates and the exported PNG all describe the same point.
                // Ordinary shared backdrop/opaque textures keep their own normal render-texture readback route.
                if (texture == target && SystemInfo.graphicsUVStartsAtTop)
                {
                    var pixels = result.GetPixels32(); int width = result.width, height = result.height;
                    for (int y = 0; y < height / 2; ++y)
                        for (int x = 0; x < width; ++x)
                        {
                            int a = y * width + x, b = (height - 1 - y) * width + x;
                            (pixels[a], pixels[b]) = (pixels[b], pixels[a]);
                        }
                    result.SetPixels32(pixels);
                }
                result.Apply();
            }
            finally { RenderTexture.active = previous; }
            readbacks.Add(result); return result;
        }
        void ReleaseImage(Texture2D image) { if (!image) return; readbacks.Remove(image); Object.DestroyImmediate(image); }
        void Save(Texture2D image, string filename)
        {
            byte[] bytes;
            if (image.isDataSRGB) bytes = image.EncodeToPNG();
            else
            {
                // Shared backdrop targets store linear light. Encode a display copy, retaining raw data for metrics.
                var display = new Texture2D(image.width, image.height, TextureFormat.RGBA32, false, false);
                try
                {
                    var pixels = image.GetPixels();
                    for (int i = 0; i < pixels.Length; ++i) pixels[i] = pixels[i].gamma;
                    display.SetPixels(pixels); display.Apply(); bytes = display.EncodeToPNG();
                }
                finally { Object.DestroyImmediate(display); }
            }
            File.WriteAllBytes(Path.Combine(evidence, filename), bytes);
            using var hash = SHA256.Create();
            File.WriteAllText(Path.Combine(evidence, filename + ".sha256"), BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant());
            if (image != null && filename.Contains(".backdrop-")) ReleaseImage(image);
        }
        void WriteManifest()
        {
            if (string.IsNullOrEmpty(evidence) || !Directory.Exists(evidence)) return;
            var manifest = new JObject { ["sourceCommit"] = Environment.GetEnvironmentVariable("OIS_GLASS_SOURCE_COMMIT") ?? "not supplied",
                ["runtimeAssemblyMvid"] = typeof(MeasuredOverlay).Assembly.ManifestModule.ModuleVersionId.ToString(),
                ["unity"] = Application.unityVersion, ["graphics"] = SystemInfo.graphicsDeviceType.ToString(), ["colourSpace"] = QualitySettings.activeColorSpace.ToString(),
                ["screen"] = new JArray(Screen.width, Screen.height), ["route"] = "Actual canonical GameView render target, enabled original app camera, unchanged ScreenSpaceOverlay Canvas; desktop GPU only",
                ["gameViewReadbackYNormalized"] = SystemInfo.graphicsUVStartsAtTop,
                ["readbackCoordinates"] = "CPU pixels and UGUI use bottom-left screen origin; native top-origin GameView rows are reversed before measurements and PNG encoding. No colour or content alteration.",
                ["baselineScope"] = frozenPairs
                    ? "Opaque camera copy versus normal rendering on solid controls with identical geometry. The archived shader is verified but no control uses a Glass plate."
                    : "Timings compare the guide component disabled and enabled. Solid controls use no Glass layers.",
                ["captures"] = captures, ["boundedTimings"] = timings };
#if UNITY_EDITOR
            manifest["actualEditorGameView"] = editorViewport?.Diagnostics ?? "not configured";
#endif
            File.WriteAllText(Path.Combine(evidence, frozenPairs ? "glass-app-frozen-pairs.json" : "glass-app-evidence.json"), manifest.ToString(Formatting.Indented));
        }

#if UNITY_EDITOR
        // The fixture is already guarded to an isolated batch Editor. Restore its previous view and release
        // only a window created for this fixture; saved profile bytes and native/Remote preferences are untouched.
        internal sealed class EditorGameViewScope : IDisposable
        {
            const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            UnityEditor.EditorWindow window, previous;
            Type gameType, readinessType;
            MethodInfo selectSize;
            int previousIndex;
            bool previousMaximized;

            internal static EditorGameViewScope ConfigureCanonical()
            {
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                Type Find(string name) => assemblies.Select(assembly => assembly.GetType(name, false)).FirstOrDefault(type => type != null);
                var profileType = Find("Ois.RoomPreview.Editor.PhoneTestingProfile");
                var sessionType = Find("Ois.RoomPreview.Editor.PhoneTestingSession");
                Assert.That(profileType != null && sessionType != null, Is.True, "Repository canonical phone-testing Editor helpers must be loaded.");
                var result = new EditorGameViewScope
                {
                    gameType = typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView", true),
                    readinessType = Find("Ois.RoomPreview.Editor.EditorRenderReadiness")
                };
                Assert.That(result.readinessType, Is.Not.Null, "Use the repository's actual GameView render-target readiness probe.");
                result.previous = Resources.FindObjectsOfTypeAll(result.gameType).OfType<UnityEditor.EditorWindow>().FirstOrDefault();
                result.selectSize = result.gameType.GetMethod("SizeSelectionCallback", Instance);
                if (result.previous)
                {
                    result.previousIndex = (int)result.gameType.GetProperty("selectedSizeIndex", Instance).GetValue(result.previous);
                    result.previousMaximized = result.previous.maximized;
                }
                try
                {
                    object profile = profileType.GetMethod("Load", Static).Invoke(null, null);
                    sessionType.GetMethod("ConfigureGameView", Static).Invoke(null, new[] { profile });
                    result.window = Resources.FindObjectsOfTypeAll(result.gameType).OfType<UnityEditor.EditorWindow>().FirstOrDefault();
                    Assert.That(result.window, Is.Not.Null, "Canonical ConfigureGameView must select the actual Editor GameView.");
                    result.Repaint();
                    return result;
                }
                catch { result.Dispose(); throw; }
            }

            internal RenderTexture ActualTarget => readinessType.GetProperty("Texture", Static).GetValue(null) as RenderTexture;
            internal bool HasActualPixels
            {
                get
                {
                    var texture = ActualTarget;
                    return texture && texture.IsCreated() && texture.width == Width && texture.height == Height &&
                        Screen.width == Width && Screen.height == Height &&
                        UnityEngine.Device.Screen.width == Width && UnityEngine.Device.Screen.height == Height;
                }
            }
            internal string Diagnostics
            {
                get
                {
                    var texture = ActualTarget;
                    return $"Screen={Screen.width}x{Screen.height}, Device.Screen={UnityEngine.Device.Screen.width}x{UnityEngine.Device.Screen.height}, " +
                        $"GameViewTarget={(texture ? texture.width : 0)}x{(texture ? texture.height : 0)}, created={(texture && texture.IsCreated())}";
                }
            }
            internal void Repaint()
            {
                if (window) window.Repaint();
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            }
            public void Dispose()
            {
                if (!window && gameType != null) window = Resources.FindObjectsOfTypeAll(gameType).OfType<UnityEditor.EditorWindow>().FirstOrDefault();
                if (!window) return;
                if (previous)
                {
                    selectSize.Invoke(previous, new object[] { previousIndex, null });
                    previous.maximized = previousMaximized; previous.Repaint();
                }
                else window.Close();
                window = null;
            }
        }
#endif

        sealed class BackdropCase
        {
            internal readonly string Name, Colour;
            internal readonly WallMaterial Material;
            internal readonly FloorFinish Floor;
            internal byte[] SavedBytes;
            internal BackdropCase(string name, string colour, WallMaterial material, FloorFinish floor) =>
                (Name, Colour, Material, Floor) = (name, colour, material, floor);
        }
    }
}

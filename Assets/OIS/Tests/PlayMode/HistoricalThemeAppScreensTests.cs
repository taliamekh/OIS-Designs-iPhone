using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Portable unchanged to 4e05aaf and the repaired source. No new Glass types,
    // mocked widgets or frozen shader: every capture is the whole actual app.
    // Sole isolated graphical Editor runner only. Set OIS_THEME_APP_EVIDENCE to
    // an absolute output directory and OIS_THEME_SOURCE_COMMIT to the full hash.
    public sealed partial class HistoricalThemeAppScreensTests
    {
        const int Width = 1170, Height = 2532;
        const string Selected = "historical-theme-table";
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        readonly PhoneLayout.Profile phone = new(390, 844, 47, 34);
        readonly Dictionary<string, int?> intPreferences = new();
        readonly Dictionary<string, string> stringPreferences = new();
        readonly JArray captures = new();
        MeasuredProject project;
        RoomPreview preview;
        MeasuredOverlay overlay;
        Canvas canvas;
        Camera camera;
        string evidence, temporaryStore;
        bool prepared, oldBackground, fixedRoomCamera;
        long cameraFrames;
        RenderTexture oldActive;
#if UNITY_EDITOR
        CanonicalGameView gameView;
#endif

        [SetUp]
        public void PrepareIsolatedHistoricalCapture()
        {
            Assert.That(Application.isEditor && Application.isBatchMode, Is.True, "Run only in the sole isolated graphical batch Editor.");
            Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null));
            evidence = Environment.GetEnvironmentVariable("OIS_THEME_APP_EVIDENCE");
            if (string.IsNullOrEmpty(evidence)) Assert.Ignore("Opt in with absolute OIS_THEME_APP_EVIDENCE output.");
            Assert.That(Path.IsPathRooted(evidence), Is.True);
            Directory.CreateDirectory(evidence);
            temporaryStore = Path.Combine(Path.GetTempPath(), "ois-historical-theme-" + Guid.NewGuid().ToString("N"));
            oldBackground = Application.runInBackground; oldActive = RenderTexture.active;
            prepared = true; Application.runInBackground = true;
            captures.Clear(); intPreferences.Clear(); stringPreferences.Clear();
            foreach (string key in new[] { MeasuredOverlay.UnitKey, MeasuredOverlay.FurnitureGridKey, MeasuredOverlay.QuickMoveKey })
                intPreferences[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetInt(key) : (int?)null;
            foreach (string key in new[] { MeasuredOverlay.PaintKey, MeasuredOverlay.CataloguePreferenceKey })
                stringPreferences[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null;
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            PlayerPrefs.DeleteKey(MeasuredOverlay.PaintKey); PlayerPrefs.DeleteKey(MeasuredOverlay.CataloguePreferenceKey);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        [TearDown]
        public void ReleaseHistoricalCapture()
        {
            if (!prepared) return;
            try
            {
                WriteManifest();
                RenderPipelineManager.beginCameraRendering -= BeginCamera;
                RenderPipelineManager.endCameraRendering -= EndCamera;
                if (overlay) overlay.enabled = false;
                if (project && project.IsOpen) project.Close(true);
#if UNITY_EDITOR
                gameView?.Dispose(); gameView = null;
#endif
                if (Directory.Exists(temporaryStore)) Directory.Delete(temporaryStore, true);
            }
            finally
            {
                foreach (var item in intPreferences) if (item.Value.HasValue) PlayerPrefs.SetInt(item.Key, item.Value.Value); else PlayerPrefs.DeleteKey(item.Key);
                foreach (var item in stringPreferences) if (item.Value != null) PlayerPrefs.SetString(item.Key, item.Value); else PlayerPrefs.DeleteKey(item.Key);
                Application.runInBackground = oldBackground; RenderTexture.active = oldActive; prepared = false;
            }
        }

        [UnityTest, Timeout(360000)]
        public IEnumerator ActualHistoricalAndCurrentAppScreensAtCanonicalPhonePixels()
        {
#if UNITY_EDITOR
            gameView = CanonicalGameView.Configure();
            for (int frame = 0; frame < 160 && !gameView.Ready; frame++)
            { gameView.Repaint(); yield return new WaitForSecondsRealtime(.025f); }
            Assert.That(gameView.Ready, Is.True, gameView.Diagnostics);
#else
            Assert.Ignore("The comparison requires the real Editor GameView.");
#endif
            var store = new RoomSaveStore(temporaryStore);
            var surfaces = new RoomSurfaces();
            for (int edge = 0; edge < 4; edge++) surfaces = surfaces.WithWall(edge,
                new WallCoating(WallMaterial.SmoothPaint, "B6FF96", FinishSheen.Eggshell));
            var room = new PlanRoom("historical-theme-room", "Living room", RoomShape.Rectangle, default,
                new RoomState(5, 5, 3, finish: FloorFinish.WhiteOak), surfaces: surfaces, furniture: new[]
                {
                    new FurnitureItem(Selected, FurnitureAsset.Table.Revision, new(-1.2, .35), 0),
                    new FurnitureItem("historical-theme-bench", FurnitureAsset.Bench.Revision, new(.4, .8), 90)
                });
            var floor = new FloorPlan(new[] { room }); Assert.That(floor.Validate(), Is.Null);
            store.Save(new FloorHistory(floor), 0);
            byte[] saved = File.ReadAllBytes(Path.Combine(temporaryStore, "room.json"));
            File.WriteAllBytes(Path.Combine(evidence, "source-room.json"), saved);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>(); preview = Object.FindAnyObjectByType<RoomPreview>();
            overlay = Object.FindAnyObjectByType<MeasuredOverlay>(); camera = preview.Camera; canvas = overlay.GetComponent<Canvas>();
            project.UseStore(store); overlay.PreviewProfile = phone;
            yield return Settle();
            yield return Tap(Button("Settings").gameObject); yield return Tap(Button("Done").gameObject);
            yield return Capture("01-projects", "Projects layout is historical; current inline editable names are retained.");
            yield return Tap(Button("New project").gameObject);
            yield return Capture("02-new-project", "Current creation title field is additive; compare original page surfaces and actions.");
            yield return Tap(Button("Back").gameObject);
            yield return Tap(Button("Open saved room").gameObject);
            preview.SetView(RoomView.Orbit); preview.ResetView(); project.SetCutaway(true);
            fixedRoomCamera = true;
            for (int frame = 0; frame < 180 && !ReadySelectedModel(); frame++) yield return null;
            Assert.That(ReadySelectedModel(), Is.True, "Capture includes actual seeded furniture geometry.");
            yield return Capture("03-floating", "Same synthetic room and fixed original-camera pose in both source revisions.");
            preview.SelectFurniture(Selected); yield return Settle();
            yield return Capture("04-selected-controls", "Both revisions use the actual furniture selection controls.");
            yield return Tap(Button("Scale").gameObject);
            yield return Capture("05-scale-fields", "Original shared input fields before numeric keyboard focus.");
            yield return Tap(Field("Width input").gameObject);
            Assert.That(GameObject.Find("Numeric keypad"), Is.Not.Null);
            yield return Capture("06-numeric-keypad", "Both revisions render the original numeric keypad over actual scale UI.");
            yield return Tap(Button("Keypad Cancel").gameObject); yield return Tap(Button("Cancel").gameObject);
            preview.ClearSelection(); yield return Settle();
            yield return Tap(Button("More").gameObject); yield return Tap(Button("Surfaces").gameObject);
            yield return Tap(Button("Flooring").gameObject);
            yield return Capture("07-flooring", "Corrected flooring sheet is intentionally compact; old layout is captured without replacement.");
            yield return Tap(Button("Choose floor material").gameObject);
            yield return Capture("08-floor-materials", "Same actual full material library; compactness differs by source, fixed header remains real UI.");
            yield return Tap(Button("Cancel").gameObject); yield return Tap(Button("Close Flooring").gameObject);
            yield return Tap(Button("More").gameObject); yield return Tap(Button("Surfaces").gameObject);
            yield return Tap(Button("Walls").gameObject);
            bool compactWall = FindButton("Finish Cancel");
            yield return Capture("09-wall-finish", compactWall
                ? "New rounded scope/actions use original shared palette; historical counterpart is the old actual wall page."
                : "Historical actual wall page, including its original fields/wheel/actions; no current-widget substitution.");
            if (!compactWall) yield return Tap(Button("Choose wall material").gameObject);
            yield return Capture("10-wall-materials", "Actual historical material modal versus actual corrected compact wall editor; geometry differences are intentional.");
            if (compactWall) yield return Tap(Button("Finish Cancel").gameObject);
            else { yield return Tap(Button("Cancel").gameObject); yield return Tap(Button("Close Walls").gameObject); }
            yield return Tap(Button("Add").gameObject);
            yield return Capture("11-catalogue", "Same catalogue; pooled cards and current features are retained.");
            var search = Field("Search furniture"); yield return Tap(search.gameObject);
            Assert.That(GameObject.Find("Furniture search keyboard"), Is.Not.Null);
            foreach (string letter in new[] { "O", "A", "K" }) yield return Tap(Button("Search key " + letter).gameObject);
            Assert.That(search.text, Is.EqualTo("oak"));
            yield return Capture("12-search-keyboard", "Historical alphabetic layout versus current QWERTY; compare material, ink, focused field and state semantics.");
            var key = Button("Search key O"); var press = PointAt(key.gameObject);
            ExecuteEvents.Execute(key.gameObject, press, ExecuteEvents.pointerEnterHandler);
            ExecuteEvents.Execute(key.gameObject, press, ExecuteEvents.pointerDownHandler);
            yield return Capture("13-search-key-pressed", "Pressed key feedback in the complete actual app; no synthetic keyboard.");
            ExecuteEvents.Execute(key.gameObject, press, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(key.gameObject, press, ExecuteEvents.pointerExitHandler);
            yield return Tap(Button("Search key Done").gameObject);
            Assert.That(File.ReadAllBytes(Path.Combine(temporaryStore, "room.json")), Is.EqualTo(saved), "Capture flow must leave explicit seeded save unchanged.");
            WriteManifest();
        }

        bool ReadySelectedModel() => project.FurnitureTransform(Selected)?.GetComponentsInChildren<MeshFilter>()
            .Any(mesh => mesh.sharedMesh && mesh.sharedMesh.vertexCount > 0) == true;
        void BeginCamera(ScriptableRenderContext _, Camera rendering)
        {
            if (rendering != camera || !fixedRoomCamera) return;
            // Freeze only the test camera pose; keep the original enabled app
            // camera, Canvas, compositor, materials, lighting and real geometry.
            camera.orthographic = false; camera.fieldOfView = 55; camera.nearClipPlane = .035f;
            Vector3 eye = new(6.2f, 5.2f, -7.2f), target = new(0, 1.1f, 0);
            camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
        }
        void EndCamera(ScriptableRenderContext _, Camera rendering) { if (rendering == camera) cameraFrames++; }
        IEnumerator Settle()
        {
            for (int frame = 0; frame < 4; frame++)
            {
                Canvas.ForceUpdateCanvases();
                foreach (var text in canvas.GetComponentsInChildren<TMP_Text>()) if (text.isActiveAndEnabled) text.ForceMeshUpdate();
                long before = cameraFrames;
                for (int attempt = 0; attempt < 120 && cameraFrames == before; attempt++)
                {
#if UNITY_EDITOR
                    gameView.Repaint();
#endif
                    yield return new WaitForSecondsRealtime(.025f);
                }
                Assert.That(cameraFrames, Is.GreaterThan(before), "The original app camera must actually render this UI state.");
            }
        }
        IEnumerator Capture(string name, string layoutNote)
        {
            yield return Settle();
#if UNITY_EDITOR
            Assert.That(gameView.Ready, Is.True, gameView.Diagnostics);
            var target = gameView.Target;
            Assert.That(canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(camera.enabled && !camera.targetTexture, Is.True);
            Assert.That(canvas.scaleFactor, Is.EqualTo(3).Within(.001));
            Assert.That(overlay.RenderFrame, Is.EqualTo(new Rect(0, 0, Width, Height)));
            Assert.That(PhoneLayout.Measure(phone).safe, Is.EqualTo(new Rect(0, 102, 1170, 2289)));
            var image = new Texture2D(Width, Height, TextureFormat.RGBA32, false, !target.sRGB);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                var pixels = image.GetPixels32();
                if (SystemInfo.graphicsUVStartsAtTop)
                    for (int y = 0; y < Height / 2; y++) for (int x = 0; x < Width; x++)
                    { int a = y * Width + x, b = (Height - 1 - y) * Width + x; (pixels[a], pixels[b]) = (pixels[b], pixels[a]); }
                image.SetPixels32(pixels); image.Apply();

                byte[] png;
                if (image.isDataSRGB) png = image.EncodeToPNG();
                else
                {
                    var display = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
                    try { var colours = image.GetPixels(); for (int i = 0; i < colours.Length; i++) colours[i] = colours[i].gamma;
                        display.SetPixels(colours); display.Apply(); png = display.EncodeToPNG(); }
                    finally { Object.DestroyImmediate(display); }
                }
                File.WriteAllBytes(Path.Combine(evidence, name + ".png"), png);
                Assert.That(pixels.Where((_, index) => index % 17 == 0).Distinct().Take(21).Count(),
                    Is.GreaterThan(20), "A blank/unrendered target is not whole-app evidence.");
                var record = new JObject { ["name"] = name, ["pngSha256"] = Digest(png), ["layoutNote"] = layoutNote,
                    ["page"] = typeof(MeasuredOverlay).GetField("page", Instance).GetValue(overlay).ToString(),
                    ["cameraPosition"] = Vector(camera.transform.position), ["cameraRotation"] = Vector(camera.transform.eulerAngles),
                    ["cameraFov"] = camera.fieldOfView, ["cameraPixels"] = RectJson(camera.pixelRect),
                    ["screen"] = new JArray(Screen.width, Screen.height), ["target"] = new JArray(target.width, target.height),
                    ["canvasMode"] = canvas.renderMode.ToString(), ["canvasScale"] = canvas.scaleFactor,
                    ["safePixels"] = RectJson((Rect)typeof(MeasuredOverlay).GetField("safePixels", Instance).GetValue(overlay)),
                    ["tokens"] = Tokens(), ["graphics"] = Graphics(), ["buttons"] = Buttons() };
                captures.Add(record); WriteManifest();
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
#endif
        }
        JObject Tokens()
        {
            var result = new JObject();
            foreach (string name in new[] { "Paper", "Scene", "Ink", "Muted", "Line", "Surface", "Solid", "Accent", "OnSolid", "Warm" })
                result[name] = Colour((Color)typeof(MeasuredOverlay).GetProperty(name, Instance).GetValue(overlay));
            return result;
        }
        JArray Graphics() => new(canvas.GetComponentsInChildren<Graphic>().Where(graphic => graphic.isActiveAndEnabled).Select(graphic =>
            new JObject { ["path"] = PathOf(graphic.transform), ["type"] = graphic.GetType().Name, ["colour"] = Colour(graphic.color),
                ["text"] = graphic is TMP_Text text ? text.text : null, ["rect"] = RectJson(ScreenRect(graphic.rectTransform)),
                ["shader"] = graphic.material ? graphic.material.shader.name : null, ["inheritedAlpha"] = graphic.canvasRenderer.GetInheritedAlpha(),
                ["sliced"] = graphic is Image image && image.type == Image.Type.Sliced, ["raycast"] = graphic.raycastTarget }));
        JArray Buttons() => new(canvas.GetComponentsInChildren<Button>().Where(button => button.isActiveAndEnabled).Select(button =>
            new JObject { ["path"] = PathOf(button.transform), ["interactable"] = button.IsInteractable(),
                ["rect"] = RectJson(ScreenRect(button.GetComponent<RectTransform>())), ["highlighted"] = Colour(button.colors.highlightedColor),
                ["pressed"] = Colour(button.colors.pressedColor), ["disabled"] = Colour(button.colors.disabledColor) }));
        IEnumerator Tap(GameObject target)
        {
            Assert.That(target, Is.Not.Null);
            foreach (var scroll in target.GetComponentsInParent<ScrollRect>().Reverse()) PhoneLayout.Reveal(scroll, target.GetComponent<RectTransform>());
            Canvas.ForceUpdateCanvases();
            var data = PointAt(target); var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(data, hits);
            Assert.That(hits.Count, Is.GreaterThan(0), target.name);
            var hit = hits[0].gameObject;
            Assert.That(hit == target || hit.transform.IsChildOf(target.transform), Is.True, target.name + " must receive its actual top pointer hit.");
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, data, ExecuteEvents.pointerClickHandler);
            yield return null;
        }
        static PointerEventData PointAt(GameObject target) => new(EventSystem.current)
            { position = ScreenRect(target.GetComponent<RectTransform>()).center, button = PointerEventData.InputButton.Left };
        static Button FindButton(string name) => Object.FindObjectsByType<Button>().SingleOrDefault(button => button.name == name);
        static Button Button(string name) { var button = FindButton(name); Assert.That(button, Is.Not.Null, name); return button; }
        static TMP_InputField Field(string name) => Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);
        static Rect ScreenRect(RectTransform rect)
        {
            var corners = new Vector3[4]; rect.GetWorldCorners(corners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(null, corners[0]), b = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }
        static string PathOf(Transform value) => value.parent ? PathOf(value.parent) + "/" + value.name : value.name;
        static JArray Vector(Vector3 value) => new(value.x, value.y, value.z);
        static JArray Colour(Color value) => new(value.r, value.g, value.b, value.a);
        static JArray RectJson(Rect value) => new(value.x, value.y, value.width, value.height);
        static string Digest(byte[] bytes) { using var hash = SHA256.Create(); return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        void WriteManifest()
        {
            if (string.IsNullOrEmpty(evidence) || !Directory.Exists(evidence)) return;
            var manifest = new JObject { ["sourceCommit"] = Environment.GetEnvironmentVariable("OIS_THEME_SOURCE_COMMIT") ?? "not supplied",
                ["runtimeAssemblyMvid"] = typeof(MeasuredOverlay).Assembly.ManifestModule.ModuleVersionId.ToString(),
                ["unity"] = Application.unityVersion, ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                ["colourSpace"] = QualitySettings.activeColorSpace.ToString(), ["readbackYNormalized"] = SystemInfo.graphicsUVStartsAtTop,
                ["route"] = "Whole actual app at its original ScreenSpaceOverlay Canvas and original enabled camera, borrowed actual canonical GameView render texture. No frozen shader or current-widget historical substitute.",
                ["scope"] = "Desktop GPU historical/current comparison; no physical Remote/native/device acceptance. Layout differences are explicitly recorded per screenshot.",
                ["sourceRoomSha256"] = File.Exists(Path.Combine(evidence, "source-room.json")) ? Digest(File.ReadAllBytes(Path.Combine(evidence, "source-room.json"))) : null,
                ["captures"] = captures };
            File.WriteAllText(Path.Combine(evidence, "historical-theme-app-screens.json"), manifest.ToString(Formatting.Indented));
        }

#if UNITY_EDITOR
        sealed class CanonicalGameView : IDisposable
        {
            UnityEditor.EditorWindow window, previous;
            Type gameType, readinessType;
            int priorIndex; bool priorMaximized;
            internal static CanonicalGameView Configure()
            {
                Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(name, false)).FirstOrDefault(type => type != null);
                var result = new CanonicalGameView { gameType = typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView", true),
                    readinessType = Find("Ois.RoomPreview.Editor.EditorRenderReadiness") };
                Assert.That(result.readinessType, Is.Not.Null);
                result.previous = Resources.FindObjectsOfTypeAll(result.gameType).OfType<UnityEditor.EditorWindow>().FirstOrDefault();
                if (result.previous) { result.priorIndex = (int)result.gameType.GetProperty("selectedSizeIndex", Instance).GetValue(result.previous); result.priorMaximized = result.previous.maximized; }
                try
                {
                    var profileType = Find("Ois.RoomPreview.Editor.PhoneTestingProfile");
                    var sessionType = Find("Ois.RoomPreview.Editor.PhoneTestingSession");
                    Assert.That(profileType != null && sessionType != null, Is.True);
                    object profile = profileType.GetMethod("Load", Static).Invoke(null, null);
                    // Only sets GameView. Never Prepare/Activate Remote, change
                    // stream settings, apply saved profile, or arm phone input.
                    sessionType.GetMethod("ConfigureGameView", Static).Invoke(null, new[] { profile });
                    result.window = Resources.FindObjectsOfTypeAll(result.gameType).OfType<UnityEditor.EditorWindow>().FirstOrDefault();
                    Assert.That(result.window, Is.Not.Null); result.Repaint(); return result;
                }
                catch { result.Dispose(); throw; }
            }
            internal RenderTexture Target => readinessType.GetProperty("Texture", Static).GetValue(null) as RenderTexture;
            internal bool Ready => Target && Target.IsCreated() && Target.width == Width && Target.height == Height &&
                Screen.width == Width && Screen.height == Height && UnityEngine.Device.Screen.width == Width && UnityEngine.Device.Screen.height == Height;
            internal string Diagnostics => $"Screen={Screen.width}x{Screen.height}, Device={UnityEngine.Device.Screen.width}x{UnityEngine.Device.Screen.height}, target={(Target ? Target.width : 0)}x{(Target ? Target.height : 0)}, created={(Target && Target.IsCreated())}";
            internal void Repaint() { if (window) window.Repaint(); UnityEditor.EditorApplication.QueuePlayerLoopUpdate(); }
            public void Dispose()
            {
                if (!window && gameType != null) window = Resources.FindObjectsOfTypeAll(gameType).OfType<UnityEditor.EditorWindow>().FirstOrDefault();
                if (!window) return;
                if (previous) { gameType.GetMethod("SizeSelectionCallback", Instance).Invoke(previous, new object[] { priorIndex, null }); previous.maximized = priorMaximized; previous.Repaint(); }
                else window.Close();
                window = null;
            }
        }
#endif
    }
}

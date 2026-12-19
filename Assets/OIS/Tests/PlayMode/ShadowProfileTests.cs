using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class ShadowProfileTests : CataloguePreferenceFixture
    {
        readonly List<Object> created = new();
        readonly List<Behaviour> paused = new();
        RenderPipelineAsset previous;
        UniversalRenderPipelineAsset source;
        RoomLighting lighting;
        Camera camera;
        string folder;

        [SetUp]
        public void IsolatePipeline()
        {
            foreach (var preview in Object.FindObjectsByType<RoomPreview>(FindObjectsSortMode.None))
                Pause(preview);
            foreach (var owner in Object.FindObjectsByType<RoomLighting>(FindObjectsSortMode.None))
                Pause(owner);
            previous = QualitySettings.renderPipeline;
            var effective = (previous ? previous : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
            Assert.That(effective, Is.Not.Null);
            source = Keep(Object.Instantiate(effective));
            source.shadowDistance = 50;
            source.cascadeBorder = .1f;
            QualitySettings.renderPipeline = source;
            var host = Keep(new GameObject("Shadow profile fixture"));
            camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.farClipPlane = 300;
            lighting = host.AddComponent<RoomLighting>();
        }

        [TearDown]
        public void RestorePipeline()
        {
            if (lighting) lighting.enabled = false;
            QualitySettings.renderPipeline = previous;
            for (int i = created.Count - 1; i >= 0; i--)
                if (created[i]) Object.DestroyImmediate(created[i]);
            created.Clear();
            foreach (var item in paused) if (item) item.enabled = true;
            paused.Clear();
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
            folder = null;
        }

        [Test]
        public void RefreshOwnsTransientPipelineAndLeavesConfiguredSourceUnchanged()
        {
            var sourceData = source.rendererDataList[0];
            var bounds = new Bounds(new Vector3(0, 1.3f, 0), new Vector3(4, 2.6f, 3));
            camera.transform.position = new Vector3(3, 5, -7);
            lighting.Refresh(camera, bounds);
            var owned = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            Assert.That(owned, Is.Not.SameAs(source));
            Assert.That(owned.hideFlags, Is.EqualTo(HideFlags.HideAndDontSave));
            Assert.That(owned.shadowDistance, Is.LessThan(25));
            Assert.That(source.shadowDistance, Is.EqualTo(50));
            Assert.That(source.rendererDataList[0], Is.SameAs(sourceData));
            Assert.That(owned.mainLightShadowmapResolution, Is.EqualTo(source.mainLightShadowmapResolution));
            Assert.That(owned.shadowCascadeCount, Is.EqualTo(source.shadowCascadeCount));
            Assert.That(owned.shadowDepthBias, Is.EqualTo(source.shadowDepthBias));
            lighting.Refresh(camera, bounds);
            Assert.That(QualitySettings.renderPipeline, Is.SameAs(owned), "A stable view must reuse its owned asset.");
        }

        [Test]
        public void RangeCoversEveryCornerAndFinalCascadeFadeWithCasterMargin()
        {
            // Corner radius sqrt(3^2 + 4^2 + 10^2), plus a metre and
            // ten-percent fade compensation, rounded up to half a metre = 14 m.
            var bounds = new Bounds(new Vector3(0, 0, 10), new Vector3(6, 8, 0));
            lighting.Refresh(camera, bounds);
            Assert.That(Active.shadowDistance, Is.EqualTo(14));
            var offset = new Vector3(130, 8, -64);
            camera.transform.SetPositionAndRotation(offset, Quaternion.Euler(38, 219, 0));
            bounds.center += offset;
            lighting.Refresh(camera, bounds);
            Assert.That(Active.shadowDistance, Is.EqualTo(14), "Elevated/transformed rooms retain the same coverage.");
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                Assert.That(Vector3.Distance(camera.transform.position, point) + 1,
                    Is.LessThanOrEqualTo(Active.shadowDistance * .9f));
            }
        }

        [Test]
        public void CameraAndHouseExtentChangesExpandAndContractWithoutAFixedFiftyMetreCap()
        {
            var bounds = new Bounds(Vector3.zero, Vector3.one * 4);
            camera.transform.position = new Vector3(0, 4, -7);
            lighting.Refresh(camera, bounds);
            float close = Active.shadowDistance;
            camera.transform.position += Vector3.back * 12;
            lighting.Refresh(camera, bounds);
            Assert.That(Active.shadowDistance, Is.GreaterThan(close + 10));
            bounds.size = new Vector3(100, 6, 80);
            lighting.Refresh(camera, bounds);
            Assert.That(Active.shadowDistance, Is.GreaterThan(50), "A larger multi-level house must not lose remote shadows at the old fixed extent.");
            camera.farClipPlane = 21;
            lighting.Refresh(camera, bounds);
            Assert.That(Active.shadowDistance, Is.EqualTo(21), "Shadows cannot extend past actual camera visibility.");
            bounds.size = Vector3.one * 2;
            camera.transform.position = new Vector3(0, 2, -3);
            lighting.Refresh(camera, bounds);
            Assert.That(Active.shadowDistance, Is.LessThan(close));
            Assert.That(source.shadowDistance, Is.EqualTo(50));
        }

        [Test]
        public void TinyPoseChangesKeepTheSameAssetAndQuantizedExtent()
        {
            var bounds = new Bounds(Vector3.zero, new Vector3(4, 3, 3));
            camera.transform.position = new Vector3(0, 4, -7);
            lighting.Refresh(camera, bounds);
            var owned = Active;
            float distance = owned.shadowDistance;
            for (int i = 0; i < 30; i++)
            {
                camera.transform.position += Vector3.right * .0001f;
                lighting.Refresh(camera, bounds);
            }
            Assert.That(Active, Is.SameAs(owned));
            Assert.That(Active.shadowDistance, Is.EqualTo(distance));
        }

        [UnityTest]
        public IEnumerator DisablingRestoresOnlyItsOwnSelectionAndDisposesTheClone()
        {
            lighting.Refresh(camera, new Bounds(Vector3.zero, Vector3.one * 4));
            var owned = Active;
            lighting.enabled = false;
            Assert.That(QualitySettings.renderPipeline, Is.SameAs(source));
            yield return null;
            Assert.That(owned == null, Is.True, "The temporary asset is released after Unity destruction.");
            lighting.enabled = true;
            lighting.Refresh(camera, new Bounds(Vector3.zero, Vector3.one * 4));
            Assert.That(Active, Is.Not.SameAs(source));
        }

        [UnityTest]
        public IEnumerator ExternalPipelineReplacementIsNeitherOverwrittenNorRestoredOver()
        {
            var bounds = new Bounds(Vector3.zero, Vector3.one * 4);
            lighting.Refresh(camera, bounds);
            var owned = Active;
            var external = Keep(Object.Instantiate(source));
            QualitySettings.renderPipeline = external;
            lighting.Refresh(camera, bounds);
            lighting.Refresh(camera, bounds);
            Assert.That(QualitySettings.renderPipeline, Is.SameAs(external));
            Object.Destroy(lighting);
            yield return null;
            Assert.That(owned == null, Is.True);
            Assert.That(QualitySettings.renderPipeline, Is.SameAs(external));
        }

        [Test]
        public void InvalidSourceBoundsDoNotInstallAGlobalPipeline()
        {
            lighting.Refresh(camera, default);
            lighting.Refresh(camera, new Bounds(new Vector3(float.NaN, 0, 0), Vector3.one));
            lighting.Refresh(null, new Bounds(Vector3.zero, Vector3.one));
            Assert.That(QualitySettings.renderPipeline, Is.SameAs(source));
        }

        [UnityTest]
        public IEnumerator ProductionStoolCastsAVisibleContactShadowOnANoncastingReceiver()
        {
            // An isolated layer lets this exercise the production furniture builder
            // without a wall shadow or another scene light satisfying the assertion.
            const int layer = 30, width = 256;
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) Pause(light);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null);
            var material = Keep(new Material(shader));
            material.SetColor("_BaseColor", new Color(.75f, .75f, .75f));
            material.SetFloat("_Smoothness", 0);
            var root = Keep(new GameObject("Contact furniture fixture"));
            new FurnitureVisuals(null, material, material).Create(FurnitureAsset.Stool, root.transform);
            var floor = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
            floor.transform.SetPositionAndRotation(new Vector3(0, -.05f, 0), Quaternion.identity);
            floor.transform.localScale = new Vector3(4, .1f, 4);
            floor.layer = layer;
            var receiver = floor.GetComponent<MeshRenderer>();
            receiver.sharedMaterial = material;
            receiver.shadowCastingMode = ShadowCastingMode.Off;
            receiver.receiveShadows = true;
            foreach (var part in root.GetComponentsInChildren<Transform>()) part.gameObject.layer = layer;
            var key = Keep(new GameObject("Contact key light")).AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.28f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 1;
            key.cullingMask = 1 << layer;
            key.transform.rotation = Quaternion.Euler(51, -33, 0);
            key.gameObject.AddComponent<UniversalAdditionalLightData>().usePipelineSettings = true;
            camera.cullingMask = 1 << layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.gray;
            camera.fieldOfView = 45;
            camera.aspect = 1;
            camera.farClipPlane = 20;
            camera.transform.position = new Vector3(2.8f, 3, -4);
            camera.transform.LookAt(new Vector3(0, .2f, 0));
            camera.gameObject.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            var target = Keep(new RenderTexture(width, width, 24, RenderTextureFormat.ARGB32));
            var pixels = Keep(new Texture2D(width, width, TextureFormat.RGB24, false));
            target.Create();
            camera.targetTexture = target;
            lighting.Refresh(camera, new Bounds(new Vector3(0, .3f, 0), new Vector3(4, .6f, 4)));
            yield return null;
            Color[] shadows = Read();
            key.shadows = LightShadows.None;
            Color[] unshadowed = Read();
            int darkerFloorSamples = 0;
            float largestDarkening = 0;
            for (int z = -12; z <= 12; z++)
            for (int x = -12; x <= 12; x++)
            {
                var point = new Vector3(x * .06f, .002f, z * .06f);
                if (Mathf.Abs(point.x) < .24f && Mathf.Abs(point.z) < .23f) continue;
                var screen = camera.WorldToViewportPoint(point);
                int index = Mathf.Clamp((int)(screen.y * width), 0, width - 1) * width +
                    Mathf.Clamp((int)(screen.x * width), 0, width - 1);
                float darkening = unshadowed[index].grayscale - shadows[index].grayscale;
                if (darkening > .025f) darkerFloorSamples++;
                largestDarkening = Mathf.Max(largestDarkening, darkening);
            }
            Assert.That(largestDarkening, Is.GreaterThan(.05f), "The stool must visibly ground itself on the receiver.");
            Assert.That(darkerFloorSamples, Is.GreaterThan(3), "More than a single antialiased edge pixel must receive the furniture shadow.");
            camera.targetTexture = null;
            target.Release();

            Color[] Read()
            {
                var previousTarget = RenderTexture.active;
                try
                {
                    var request = new RenderPipeline.StandardRequest { destination = target };
                    Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, width, width), 0, 0);
                    pixels.Apply();
                    return pixels.GetPixels();
                }
                finally { RenderTexture.active = previousTarget; }
            }
        }

#if UNITY_EDITOR
        [TestCase("PC", 1f, 4, 2048, 2)]
        [TestCase("Mobile", 1f, 2, 1024, 1)]
        public void ConfiguredProfileKeepsExplicitRasterAndShadowBudget(string name, float scale, int msaa, int atlas, int cascades)
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>($"Assets/Settings/{name}_RPAsset.asset");
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile.renderScale, Is.EqualTo(scale));
            Assert.That(profile.msaaSampleCount, Is.EqualTo(msaa));
            Assert.That(profile.mainLightShadowmapResolution, Is.EqualTo(atlas));
            Assert.That(profile.shadowCascadeCount, Is.EqualTo(cascades));
            Assert.That(profile.supportsSoftShadows, Is.True);
            Assert.That(profile.shadowDepthBias, Is.EqualTo(.05f));
            Assert.That(profile.shadowNormalBias, Is.EqualTo(.2f));
        }
#endif

        [UnityTest]
        public IEnumerator ProductionFloorBoardsCoatingsAndLampLightsKeepNoncastingPolicy()
        {
            lighting.enabled = false;
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var lamp = FurnitureAsset.Browse.First(asset => asset.Category == "lighting" && asset.CatalogueId.EndsWith("-floor", StringComparison.Ordinal));
            var room = new PlanRoom("shadow-room", "Shadow room", RoomShape.Rectangle, default,
                new RoomState(6, 5, 2.8), furniture: new[] {
                    new FurnitureItem("contact-bench", FurnitureAsset.Bench.Revision, new PlanPoint(-1, 0), 0),
                    new FurnitureItem("warm-lamp", lamp.Revision, new PlanPoint(1, 0), 0)
                }, surfaces: RoomSurfaces.Default.WithWall(0, WallCoating.Default));
            folder = Path.Combine(Application.temporaryCachePath, "shadow-policy-" + Guid.NewGuid().ToString("N"));
            Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] {
                new MeasuredLevel("shadow-ground", "Ground", 0, default, new FloorPlan(new[] { room }))
            }), Is.True, project.Status);
            yield return CatalogueImportTests.Until(() => project.FurnitureTransform("warm-lamp")?.GetComponentInChildren<Light>());
            var geometry = project.RendererFor("shadow-ground");
            var renderers = geometry.GetComponentsInChildren<MeshRenderer>(true);
            var boards = renderers.Where(renderer => renderer.name.EndsWith(" boards", StringComparison.Ordinal)).ToArray();
            var coatings = renderers.Where(renderer => renderer.name.Contains(" wall face ")).ToArray();
            Assert.That(boards, Is.Not.Empty);
            Assert.That(coatings, Is.Not.Empty);
            Assert.That(boards.Concat(coatings).All(renderer => renderer.shadowCastingMode == ShadowCastingMode.Off), Is.True);
            Assert.That(project.FurnitureTransform("contact-bench").GetComponentsInChildren<Renderer>()
                .Any(renderer => renderer.shadowCastingMode != ShadowCastingMode.Off), Is.True,
                "Furniture still supplies contact and directional shadows.");
            var practical = project.FurnitureTransform("warm-lamp").GetComponentInChildren<Light>();
            Assert.That(practical.shadows, Is.EqualTo(LightShadows.None));
            Assert.That(practical.type, Is.EqualTo(LightType.Point));
            var key = GameObject.Find("Key light").GetComponent<Light>();
            Assert.That(!key.TryGetComponent<UniversalAdditionalLightData>(out var data) || data.usePipelineSettings, Is.True,
                "The configured pipeline bias must be the effective key-light bias.");
        }

        UniversalRenderPipelineAsset Active => (UniversalRenderPipelineAsset)QualitySettings.renderPipeline;
        T Keep<T>(T item) where T : Object { created.Add(item); return item; }
        void Pause(Behaviour behaviour)
        {
            if (!behaviour.enabled) return;
            paused.Add(behaviour);
            behaviour.enabled = false;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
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
    public sealed class CameraRepairRenderTests : CataloguePreferenceFixture
    {
        // Bounded real Unity render targets, never desktop/window capture. Optional
        // evidence output is separate from functional assertions and normal startup.
        [UnityTest]
        public IEnumerator RecordPhoneViewsAndShadowVariants()
        {
            string output = Environment.GetEnvironmentVariable("OIS_CAMERA_RENDERS");
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            string folder = Path.Combine(Application.temporaryCachePath, "camera-render-" + Guid.NewGuid().ToString("N"));
            var room = new PlanRoom("west", "West", RoomShape.Rectangle, default, MeasuredProject.Sample);
            var other = new PlanRoom("east", "East", RoomShape.Rectangle, new PlanPoint(4.12, 0), MeasuredProject.Sample);
            var plan = new FloorPlan(new[] { room, other });
            Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] { new MeasuredLevel("ground", "Ground", 0, default, plan) }), Is.True, project.Status);
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return null;
            var camera = preview.Camera;
            var canvas = preview.Overlay.GetComponent<Canvas>();
            var originalPipeline = QualitySettings.renderPipeline;
            var active = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Assert.That(active, Is.Not.Null, "A real active URP is required for render evidence.");
            var key = GameObject.Find("Key light").GetComponent<Light>();
            var originalShadows = key.shadows;
            var owned = new List<Object>();
            var profile = new JObject {
                ["qualityIndex"] = QualitySettings.GetQualityLevel(),
                ["qualityName"] = QualitySettings.names[QualitySettings.GetQualityLevel()],
                ["pipeline"] = active.name, ["renderScale"] = active.renderScale,
                ["msaa"] = active.msaaSampleCount, ["shadowDistance"] = active.shadowDistance,
                ["shadowAtlas"] = active.mainLightShadowmapResolution, ["cascades"] = active.shadowCascadeCount,
                ["softShadows"] = active.supportsSoftShadows, ["depthBias"] = active.shadowDepthBias,
                ["normalBias"] = active.shadowNormalBias, ["keyShadowStrength"] = key.shadowStrength,
                ["keyUsesPipelineBias"] = !key.TryGetComponent<UniversalAdditionalLightData>(out var lightData) || lightData.usePipelineSettings,
                ["frames"] = new JArray()
            };
            try
            {
                if (!string.IsNullOrEmpty(output)) Directory.CreateDirectory(output);
                preview.enabled = false;
                canvas.enabled = false;
                Object.FindAnyObjectByType<RoomInput>().enabled = false;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.aspect = 390f / 844;
                camera.orthographic = false;
                Vector3 focus = new(0, .8f, 0);
                foreach (float yaw in new[] { -40f, 50f, 140f, 230f })
                {
                    var rotation = Quaternion.Euler(35, yaw, 0);
                    var eye = focus - rotation * Vector3.forward * 10;
                    camera.transform.SetPositionAndRotation(eye, rotation);
                    project.UpdateShell(RoomView.Orbit, eye);
                    camera.GetComponent<RoomLighting>()?.Refresh(camera, project.FitBounds(RoomFit.Floor));
                    yield return null;
                    Capture($"free-{yaw:0}", 390, 844);
                }
                // The same exact pose isolates shadow/AO contributions. Clone the
                // pipeline, renderer data and features; never mutate project assets.
                var pipeline = Object.Instantiate(active); owned.Add(pipeline);
                var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(field, Is.Not.Null);
                var sourceData = (ScriptableRendererData[])field.GetValue(pipeline);
                var data = new ScriptableRendererData[sourceData.Length];
                for (int i = 0; i < data.Length; i++)
                {
                    data[i] = Object.Instantiate(sourceData[i]); owned.Add(data[i]);
                    for (int j = 0; j < data[i].rendererFeatures.Count; j++)
                    {
                        var feature = Object.Instantiate(data[i].rendererFeatures[j]); owned.Add(feature);
                        data[i].rendererFeatures[j] = feature;
                    }
                }
                field.SetValue(pipeline, data);
                QualitySettings.renderPipeline = pipeline;
                var r = Quaternion.Euler(37, -35, 0);
                camera.transform.SetPositionAndRotation(new Vector3(0, .7f, 0) - r * Vector3.forward * 7, r);
                project.UpdateShell(RoomView.Orbit, camera.transform.position);
                foreach (string mode in new[] { "current", "key-only", "ao-only", "neither" })
                {
                    key.shadows = mode is "current" or "key-only" ? originalShadows : LightShadows.None;
                    foreach (var renderer in data)
                    foreach (var feature in renderer.rendererFeatures)
                        if (feature.name.Contains("AmbientOcclusion")) feature.SetActive(mode is "current" or "ao-only");
                    yield return null;
                    Capture("shadows-" + mode, 390, 844);
                }
                key.shadows = originalShadows;
                QualitySettings.renderPipeline = originalPipeline;
                preview.enabled = true;
                preview.SetView(RoomView.Walk);
                yield return null;
                preview.enabled = false;
                Capture("walk", 390, 844);
                Capture("walk-small", 320, 568);
                Capture("walk-large", 428, 926);
                if (!string.IsNullOrEmpty(output)) File.WriteAllText(Path.Combine(output, "render-settings.json"), profile.ToString());
            }
            finally
            {
                key.shadows = originalShadows;
                QualitySettings.renderPipeline = originalPipeline;
                preview.enabled = true;
                canvas.enabled = true;
                foreach (var item in owned) Object.Destroy(item);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }

            void Capture(string name, int width, int height)
            {
                if (string.IsNullOrEmpty(output)) return;
                float aspect = camera.aspect;
                float lens = camera.fieldOfView;
                var rect = camera.rect;
                var oldTarget = camera.targetTexture;
                camera.aspect = width / (float)height;
                var previous = RenderTexture.active;
                var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    target.Create();
                    // The Editor window may be landscape with a phone-shaped
                    // frame inside it. Bind this camera to the private target and
                    // set its full rect immediately before rendering; layout can
                    // otherwise leave a narrow letterboxed viewport in the PNG.
                    camera.targetTexture = target;
                    camera.rect = new Rect(0, 0, 1, 1);
                    // Refresh through the production camera path after changing
                    // target aspect, so small/large Walk frames use its adaptive
                    // lens rather than the preceding iPhone13 vertical angle.
                    if (preview.View == RoomView.Walk)
                    {
                        preview.Navigate(Vector2.zero, false);
                        Assert.That(Camera.VerticalToHorizontalFieldOfView(camera.fieldOfView, camera.aspect), Is.EqualTo(46f).Within(.1f));
                    }
                    var request = new RenderPipeline.StandardRequest { destination = target };
                    Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, width, height), 0, 0); image.Apply();
                    File.WriteAllBytes(Path.Combine(output, name + ".png"), image.EncodeToPNG());
                    ((JArray)profile["frames"]).Add(new JObject { ["name"] = name, ["width"] = width, ["height"] = height,
                        ["fov"] = camera.fieldOfView, ["aspect"] = camera.aspect, ["pixelRect"] = camera.pixelRect.ToString(),
                        ["horizontalFov"] = Camera.VerticalToHorizontalFieldOfView(camera.fieldOfView, camera.aspect),
                        ["shadowDistance"] = (GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset)?.shadowDistance,
                        ["eye"] = camera.transform.position.ToString(), ["rotation"] = camera.transform.eulerAngles.ToString() });
                }
                finally
                {
                    RenderTexture.active = previous;
                    camera.targetTexture = oldTarget; camera.rect = rect; camera.aspect = aspect; camera.fieldOfView = lens;
                    target.Release(); Object.Destroy(target); Object.Destroy(image);
                }
            }
        }
    }
}

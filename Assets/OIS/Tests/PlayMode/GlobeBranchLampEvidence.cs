using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Test-only adapter: recreates the exact 7ec7d7f lighting without changing the
    // immutable catalogue payload, so a cherry-picked repair still has a before.
    internal static class GlobeBranchLampEvidence
    {
        internal const string Revision = "ois.design.globe-branch-floor@0.7.10#7862c5ea0d1ac809ea9357fc29a2dfd9af7273f0ff955672c5de983e93e95822";
        internal static FurnitureAsset Asset => FurnitureAsset.Browse.Single(asset => asset.Revision == Revision);
        internal static string Output(string suffix)
        {
            string root = Environment.GetEnvironmentVariable("OIS_GLOBE_RENDERS");
            root = Path.Combine(string.IsNullOrWhiteSpace(root) ? Application.temporaryCachePath : root, suffix);
            Directory.CreateDirectory(root);
            TestContext.Progress.WriteLine("Globe lamp evidence: " + root);
            return root;
        }

        internal static LampEmitterDefinition Before() => new(new FurnitureLampEmitters.Record
        {
            revision = Revision, lightType = "Point", position = new[] { -.22f, 1.65f, 0 },
            direction = new[] { 0f, -1, 0 }, colour = new[] { 1f, .79f, .53f },
            temperatureKelvin = 2700, range = 2.8f, intensity = .5f, spotAngle = 100, glowRadius = .018f,
            glowPositions = new[] { new[] { -.22f, 1.65f, 0 }, new[] { -.136754f, 1.4f, -.172332f },
                new[] { .219625f, 1.2f, .012842f } }
        });

        internal static MeshRenderer Opal(Transform root) => root.GetComponentsInChildren<MeshRenderer>()
            .Single(renderer => renderer.sharedMaterials.Any(material => material && material.name.StartsWith("opal", StringComparison.Ordinal)));

        internal static void AssertAligned(FurnitureLampEmitter emitter)
        {
            Assert.That(emitter.PracticalLightCount, Is.EqualTo(3));
            Assert.That(emitter.Practicals.Sum(light => light.intensity), Is.EqualTo(.18f).Within(.00001f),
                "The fixture total must not be multiplied by its bulb count.");
            for (int i = 0; i < emitter.PracticalLightCount; i++)
            {
                var light = emitter.Practicals[i];
                Assert.That(Vector3.Distance(light.transform.position,
                    emitter.transform.TransformPoint(emitter.Definition.PracticalPositions[i])), Is.LessThan(.00001f));
                Assert.That(light.enabled, Is.EqualTo(emitter.BudgetAllowed && emitter.isActiveAndEnabled));
                Assert.That(light.shadows, Is.EqualTo(LightShadows.None));
                Assert.That(light.range, Is.EqualTo(1.65f).Within(.00001f));
            }
        }

        internal sealed class Capture : IDisposable
        {
            readonly Camera camera;
            readonly RenderTexture previousTarget, target;
            readonly Rect previousRect;
            readonly float previousAspect;
            readonly Texture2D readback, png;
            readonly string output;
            bool disposed;
            internal readonly JObject Settings;
            internal readonly JArray Frames = new();

            internal Capture(Camera camera, string output, int width = 720, int height = 900)
            {
                this.camera = camera;
                this.output = output;
                previousTarget = camera.targetTexture; previousRect = camera.rect; previousAspect = camera.aspect;
                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                Assert.That(target.Create(), Is.True);
                readback = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
                png = new Texture2D(width, height, TextureFormat.RGB24, false);
                camera.targetTexture = target; camera.rect = new Rect(0, 0, 1, 1); camera.aspect = width / (float)height;
                var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                Assert.That(pipeline, Is.Not.Null, "Actual URP GPU rendering is required.");
                Settings = new JObject { ["revision"] = Revision, ["width"] = width, ["height"] = height,
                    ["pipeline"] = pipeline.name, ["quality"] = QualitySettings.names[QualitySettings.GetQualityLevel()],
                    ["renderScale"] = pipeline.renderScale, ["msaa"] = pipeline.msaaSampleCount,
                    ["hdr"] = camera.allowHDR, ["ambientMode"] = RenderSettings.ambientMode.ToString(),
                    ["ambientIntensity"] = RenderSettings.ambientIntensity, ["frames"] = Frames,
                    ["protocol"] = "Normal camera.targetTexture render; two complete frames per state; no SubmitRenderRequest; linear HDR metrics, gamma PNG preview." };
            }

            internal IEnumerator Frame(string name, Action<Color[]> pixels = null)
            {
                camera.rect = new Rect(0, 0, 1, 1); camera.aspect = target.width / (float)target.height;
                int start = Time.frameCount;
                yield return null;
                yield return null;
                Assert.That(Time.frameCount - start, Is.GreaterThanOrEqualTo(2));
                var active = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); readback.Apply();
                    var colours = readback.GetPixels();
                    Assert.That(colours.Any(colour => colour.r > .005f), Is.True, "Blank render target cannot pass evidence.");
                    pixels?.Invoke(colours);
                    var display = colours.Select(colour => new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(colour.r)),
                        Mathf.LinearToGammaSpace(Mathf.Clamp01(colour.g)), Mathf.LinearToGammaSpace(Mathf.Clamp01(colour.b)))).ToArray();
                    png.SetPixels(display); png.Apply();
                    File.WriteAllBytes(Path.Combine(output, name + ".png"), png.EncodeToPNG());
                    Frames.Add(new JObject { ["name"] = name, ["frame"] = Time.frameCount,
                        ["eye"] = Vector(camera.transform.position), ["rotation"] = Vector(camera.transform.eulerAngles),
                        ["fov"] = camera.fieldOfView, ["orthographic"] = camera.orthographic,
                        ["orthographicSize"] = camera.orthographicSize, ["targetWidth"] = target.width,
                        ["targetHeight"] = target.height, ["pixelWidth"] = camera.pixelWidth, ["pixelHeight"] = camera.pixelHeight,
                        ["postProcessing"] = camera.GetUniversalAdditionalCameraData().renderPostProcessing,
                        ["bloomIntensity"] = VolumeManager.instance.stack?.GetComponent<Bloom>()?.intensity.value ?? 0,
                        ["postExposure"] = VolumeManager.instance.stack?.GetComponent<ColorAdjustments>()?.postExposure.value ?? 0 });
                }
                finally { RenderTexture.active = active; }
            }

            internal float DiscMean(Color[] pixels, Vector3 world, float radiusPixels = 7)
            {
                Vector3 point = camera.WorldToScreenPoint(world);
                int cx = Mathf.RoundToInt(point.x), cy = Mathf.RoundToInt(point.y), radius = Mathf.CeilToInt(radiusPixels);
                float total = 0; int count = 0;
                for (int y = cy - radius; y <= cy + radius; y++)
                for (int x = cx - radius; x <= cx + radius; x++)
                    if (x >= 0 && x < target.width && y >= 0 && y < target.height &&
                        (x - cx) * (x - cx) + (y - cy) * (y - cy) <= radiusPixels * radiusPixels)
                    { total += Luminance(pixels[y * target.width + x]); count++; }
                Assert.That(count, Is.GreaterThan(0), "Globe must be inside the captured frame.");
                return total / count;
            }

            internal float WallPeakDelta(Color[] on, Color[] off, Transform fixture)
            {
                float peak = 0;
                // Sample the actual wall plane, excluding the fixture's projected
                // opaque silhouette. This measures illumination, not bulb emission.
                Physics.SyncTransforms();
                for (float y = .65f; y <= 2.15f; y += .025f)
                for (float x = -1.1f; x <= 1.1f; x += .025f)
                {
                    var point = new Vector3(x, y, -.061f);
                    var ray = new Ray(camera.transform.position, point - camera.transform.position);
                    if (Physics.Raycast(ray, out var hit, Vector3.Distance(ray.origin, point) + .01f) &&
                        hit.transform.IsChildOf(fixture)) continue;
                    var screen = camera.WorldToScreenPoint(point);
                    int px = Mathf.RoundToInt(screen.x), py = Mathf.RoundToInt(screen.y);
                    if (px < 0 || px >= target.width || py < 0 || py >= target.height) continue;
                    peak = Mathf.Max(peak, Luminance(on[py * target.width + px]) - Luminance(off[py * target.width + px]));
                }
                return peak;
            }

            internal static JArray Vector(Vector3 value) => new(value.x, value.y, value.z);
            internal static float Luminance(Color colour) => colour.r * .2126f + colour.g * .7152f + colour.b * .0722f;
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                File.WriteAllText(Path.Combine(output, "render-settings.json"), Settings.ToString());
                camera.targetTexture = previousTarget; camera.rect = previousRect; camera.aspect = previousAspect;
                target.Release(); Object.Destroy(target); Object.Destroy(readback); Object.Destroy(png);
            }
        }
    }
}

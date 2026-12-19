using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Bounded diagnostic adapter for the sole canonical GameView runner. Never changes native text or Glass.
    internal static class MenuReplayEvidence
    {
        internal static IEnumerator CaptureProjectionWitness(GlassBackdrop backdrop, Canvas canvas, Camera sceneCamera,
            Func<IEnumerator> renderFrame, Func<Texture2D> readTarget, Action<Texture2D, string> save,
            string directory, string name)
        {
#if UNITY_EDITOR
            Assert.That(Screen.width, Is.EqualTo(1170)); Assert.That(Screen.height, Is.EqualTo(2532));
            bool? projection = null;
            var atlases = new Dictionary<Graphic, Texture>();
            var sources = new JArray();
            var corners = new Vector3[4];
            foreach (var graphic in canvas.GetComponentsInChildren<Graphic>())
            {
                if (!graphic.isActiveAndEnabled || graphic.canvasRenderer.cull || graphic.depth < 0) continue;
                graphic.rectTransform.GetWorldCorners(corners);
                var low = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                var high = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                sources.Add(new JObject { ["path"] = PathOf(graphic.transform), ["depth"] = graphic.depth,
                    ["type"] = graphic.GetType().Name, ["screenRect"] = new JArray(low.x, low.y, high.x, high.y) });
                if (graphic is not TextMeshProUGUI || graphic.canvasRenderer.materialCount == 0) continue;
                var material = graphic.canvasRenderer.GetMaterial(0);
                if (material && material.mainTexture) atlases.Add(graphic, material.mainTexture);
            }
            void Rearm(ScriptableRenderContext _, Camera camera)
            {
                if (camera != sceneCamera) return;
                backdrop.OverrideReplayTexturesForNextFrame(atlases);
                backdrop.OverrideReplayProjectionForNextFrame(projection);
            }
            RenderPipelineManager.beginCameraRendering += Rearm;
            try
            {
                foreach (bool textureProjection in new[] { true, false })
                {
                    projection = textureProjection;
                    yield return renderFrame();
                    var phase = textureProjection ? "texture-projection" : "screen-projection";
                    var actual = readTarget();
                    try { save(actual, name + "." + phase + ".png"); }
                    finally { if (actual) Object.DestroyImmediate(actual); }
                    for (int i = 0; i < backdrop.ActiveLayerCount; ++i)
                    {
                        var target = backdrop.LayerTexture(i); var previous = RenderTexture.active;
                        var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, !target.sRGB);
                        try
                        {
                            RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                            save(image, name + "." + phase + ".backdrop-" + i + ".png");
                        }
                        finally { RenderTexture.active = previous; if (image) Object.DestroyImmediate(image); }
                    }
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Rearm;
                backdrop.OverrideReplayTexturesForNextFrame(null);
                backdrop.OverrideReplayProjectionForNextFrame(null);
            }
            yield return renderFrame();
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name + ".replay-projection.json"), new JObject {
                ["target"] = new JArray(1170, 2532), ["sources"] = sources,
                ["scope"] = "Material atlases identical in both captures. Only preceding-UGUI projection changes; native UI/Glass, scene seed, clipping and blur retained." }.ToString());
#else
            Assert.Ignore("Explicit replay projection witnesses are Editor-only.");
            yield break;
#endif
        }

        internal static IEnumerator CaptureAtlasWitness(GlassBackdrop backdrop, Canvas canvas, Camera sceneCamera,
            Func<IEnumerator> renderFrame, Func<Texture2D> readTarget, Action<Texture2D, string> save,
            string directory, string name)
        {
#if UNITY_EDITOR
            Assert.That(Screen.width, Is.EqualTo(1170)); Assert.That(Screen.height, Is.EqualTo(2532));
            Assert.That(canvas.scaleFactor, Is.EqualTo(3).Within(.001));
            var replacements = new Dictionary<Graphic, Texture>();
            var sources = new JArray();
            foreach (var text in canvas.GetComponentsInChildren<TextMeshProUGUI>())
            {
                if (!text.isActiveAndEnabled || text.canvasRenderer.cull || text.depth < 0) continue;
                var renderer = text.canvasRenderer;
                var material = renderer.materialCount > 0 ? renderer.GetMaterial(0) : null;
                if (!material || !material.mainTexture) continue;
                replacements.Add(text, material.mainTexture);
                sources.Add(new JObject { ["path"] = PathOf(text.transform), ["text"] = text.text, ["depth"] = text.depth,
                    ["graphicMainTexture"] = text.mainTexture ? text.mainTexture.name : null,
                    ["materialAtlas"] = material.mainTexture.name, ["differs"] = text.mainTexture != material.mainTexture,
                    ["shader"] = material.shader.name, ["meshVertices"] = renderer.GetMesh() ? renderer.GetMesh().vertexCount : 0 });
            }
            yield return renderFrame();
            SaveFrame("production");
            void Rearm(ScriptableRenderContext _, Camera camera)
            {
                if (camera == sceneCamera) backdrop.OverrideReplayTexturesForNextFrame(replacements);
            }
            RenderPipelineManager.beginCameraRendering += Rearm;
            try { yield return renderFrame(); SaveFrame("material-atlas"); }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Rearm;
                backdrop.OverrideReplayTexturesForNextFrame(null);
            }
            yield return renderFrame(); // Restore freshly produced production targets before returning to the runner.
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name + ".replay-atlas.json"), new JObject {
                ["target"] = new JArray(1170, 2532), ["sources"] = sources,
                ["scope"] = "Only replayed primary TMP texture binding differs; same native text, mesh, clipping, blur, Glass, scene and layer order." }.ToString());
            void SaveFrame(string phase)
            {
                var actual = readTarget();
                try { save(actual, name + "." + phase + ".png"); }
                finally { if (actual) Object.DestroyImmediate(actual); }
                for (int i = 0; i < backdrop.ActiveLayerCount; ++i)
                {
                    var target = backdrop.LayerTexture(i);
                    var previous = RenderTexture.active;
                    var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, !target.sRGB);
                    try
                    {
                        RenderTexture.active = target;
                        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                        save(image, name + "." + phase + ".backdrop-" + i + ".png");
                    }
                    finally { RenderTexture.active = previous; if (image) Object.DestroyImmediate(image); }
                }
            }
#else
            Assert.Ignore("Explicit replay texture witnesses are Editor-only.");
            yield break;
#endif
        }

        static string PathOf(Transform target) => target.parent ? PathOf(target.parent) + "/" + target.name : target.name;
    }
}

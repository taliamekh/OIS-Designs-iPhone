using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Only the sole real-app GPU fixture calls this bounded helper. No mock labels, camera changes,
    // CPU runtime sampling, or persistent workers. readTarget must already normalize GameView rows.
    internal static class GuideRenderEvidence
    {
        internal static IEnumerator Capture(Canvas canvas, Func<IEnumerator> renderFrame, Func<Texture2D> readTarget,
            Action<Texture2D, string> save, string directory, string name, bool intentionalScaleAllowed = false)
        {
            Assert.That(Screen.width, Is.EqualTo(1170)); Assert.That(Screen.height, Is.EqualTo(2532));
            Assert.That(canvas.scaleFactor, Is.EqualTo(3).Within(.001));
            Texture2D rendered = null, without = null;
            var labels = new List<Label>();
            var lines = new List<Line>();
            var failures = new List<string>();
            try
            {
                yield return renderFrame();
                rendered = readTarget();
                Assert.That(new Vector2Int(rendered.width, rendered.height), Is.EqualTo(new Vector2Int(1170, 2532)));
                save(rendered, name + ".guides.png");
                var guideScene = canvas.GetComponent<GlassBackdrop>()?.GuideSceneTexture;
                Assert.That(guideScene && guideScene.IsCreated(), Is.True, "Adaptive guide ink requires a real scene snapshot.");
                Assert.That(new Vector2Int(guideScene.width, guideScene.height), Is.EqualTo(new Vector2Int(1170, 2532)));
                Assert.That(Shader.GetGlobalVector("_OisGuideScenePixels").w, Is.EqualTo(1));
                SaveScene(guideScene, save, name + ".guide-scene.png");
                var uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                foreach (var text in canvas.GetComponentsInChildren<TMP_Text>())
                {
                    if (!Visible(text)) continue;
                    var binding = text.GetComponent<MeasurementGuideLabel>();
                    var kind = binding ? (MeasurementGuideKind?)binding.Kind : ScaleKind(text);
                    if (!kind.HasValue) continue;
                    var material = text.canvasRenderer.materialCount > 0 ? text.canvasRenderer.GetMaterial(0) : null;
                    if (!text.GetComponent<AdaptiveGuideForeground>() || !material || material.shader.name != "OIS/Adaptive Guide Text" ||
                        material.GetFloat("_OutlineWidth") != 0 || material.IsKeywordEnabled("OUTLINE_ON") ||
                        material.IsKeywordEnabled("UNDERLAY_ON") || material.IsKeywordEnabled("UNDERLAY_INNER") || material.GetColor("_UnderlayColor").a != 0)
                        failures.Add("Guide must use one adaptive ink with no outline/underlay: " + PathOf(text.transform));
                    if (!intentionalScaleAllowed && MeasurementGuideLabel.IsObjectSize(kind.Value))
                        failures.Add("Normal positioning contains own-object size kind: " + kind + " " + PathOf(text.transform));
                    labels.Add(new Label(text, kind.Value, uiCamera, rendered.width, rendered.height));
                }
                foreach (var graphic in canvas.GetComponentsInChildren<Graphic>())
                    if (Visible(graphic) && (graphic is OpeningPlacementGuides or FurniturePlacementGuides or MeasuredPlanGuides or PlanWallDimensions))
                    {
                        var material = graphic.canvasRenderer.materialCount > 0 ? graphic.canvasRenderer.GetMaterial(0) : null;
                        if (!graphic.GetComponent<AdaptiveGuideForeground>() || !material || material.shader.name != "OIS/Adaptive Guide Foreground")
                            failures.Add("Guide line must use the single adaptive scene-ink shader: " + PathOf(graphic.transform));
                        lines.Add(new Line(graphic, uiCamera, rendered.width, rendered.height));
                    }
                Assert.That(labels.Count, Is.GreaterThan(0), "The caller must prepare a real active guide context before capturing.");
                var hidden = labels.Select(value => (Graphic)value.Source).Concat(lines.Select(value => value.Source)).Distinct().ToArray();
                var hiddenSet = new HashSet<Graphic>(hidden);
                var laterUi = canvas.GetComponentsInChildren<Graphic>().Where(Visible).ToArray();
                foreach (var line in lines)
                {
                    line.Occluded = OpaqueLaterUi(line.Source, laterUi, hiddenSet, uiCamera, rendered.width, rendered.height,
                        line.Pixels, out line.OcclusionWitnesses);
                    line.Unoccluded = new HashSet<int>(line.Pixels); line.Unoccluded.ExceptWith(line.Occluded);
                }
                var states = hidden.ToDictionary(value => value, value => value.enabled);
                FrozenGlass frozen = null;
                try
                {
                    // Hiding earlier guides must not change any higher Glass backdrop used in the comparison.
                    frozen = new FrozenGlass(canvas.GetComponent<GlassBackdrop>());
                    foreach (var graphic in hidden) graphic.enabled = false;
                    Canvas.ForceUpdateCanvases();
                    yield return renderFrame();
                    without = readTarget();
                    Assert.That(new Vector2Int(without.width, without.height), Is.EqualTo(new Vector2Int(rendered.width, rendered.height)));
                    save(without, name + ".without-guides.png");
                }
                finally
                {
                    foreach (var pair in states) if (pair.Key) pair.Key.enabled = pair.Value;
                    frozen?.Dispose(); Canvas.ForceUpdateCanvases();
                }
                yield return renderFrame(); // Return with freshly generated production Glass and all guides restored.
                var labelResults = new JArray(); int measuredGlyphs = 0;
                foreach (var label in labels)
                {
                    var glyphs = new JArray();
                    foreach (var glyph in label.Glyphs)
                    {
                        var pixels = QuadPixels(glyph.Corners, label.Clip, rendered.width, rendered.height);
                        var unclipped = QuadPixels(glyph.Corners, new Rect(0, 0, rendered.width, rendered.height), rendered.width, rendered.height);
                        unclipped.ExceptWith(pixels);
                        var metric = Measure(pixels, rendered, without);
                        var outsideMask = Measure(unclipped, rendered, without);
                        int required = Math.Max(3, (int)Math.Ceiling(pixels.Count * .015));
                        string status = pixels.Count < 4 || label.Culled ? "clipped" : "measured";
                        bool passed = status == "clipped" || metric.HighContrast >= required;
                        if (status == "measured") ++measuredGlyphs;
                        if (!passed) failures.Add($"{label.Path} kind={label.Kind} glyph[{glyph.Index}]={glyph.Character}: " +
                            $"{metric.HighContrast}/{required} high-contrast pixels, peak={metric.MaximumContrast:F3}");
                        glyphs.Add(new JObject { ["index"] = glyph.Index, ["character"] = glyph.Character,
                            ["materialIndex"] = glyph.MaterialIndex, ["sourceScreenQuad"] = Points(glyph.Corners),
                            ["unclippedQuadArea"] = Math.Abs(Cross(glyph.Corners[1] - glyph.Corners[0], glyph.Corners[3] - glyph.Corners[0])),
                            ["maskClippedCandidatePixels"] = pixels.Count, ["requiredHighContrastPixels"] = required,
                            ["pixelsOutsideMaskBounds"] = unclipped.Count, ["outsideMaskDifference"] = outsideMask.Json(),
                            ["outsideMaskScope"] = "Diagnostic only: another guide can overlap this glyph's clipped-away source quad. Inspect shared source geometry before attributing changes.",
                            ["status"] = status, ["passed"] = passed, ["pixels"] = metric.Json() });
                    }
                    labelResults.Add(new JObject { ["path"] = label.Path, ["semanticKind"] = label.Kind.ToString(),
                        ["semanticSource"] = label.Source.GetComponent<MeasurementGuideLabel>() ? "MeasurementGuideLabel.Kind" : "Existing intentional Scale control identity",
                        ["text"] = label.Text, ["units"] = Units(label.Text), ["canvasCulled"] = label.Culled, ["sourceDepth"] = label.Depth,
                        ["occlusionPolicy"] = "Every mask-visible glyph retains the full contrast gate; higher UI cannot excuse a covered positioning value.",
                        ["sourceScreenRect"] = RectJson(label.Bounds), ["effectiveMaskClip"] = RectJson(label.Clip),
                        ["masks"] = label.Masks, ["material"] = MaterialEvidence(label.Source), ["glyphs"] = glyphs });
                }
                var lineResults = new JArray();
                foreach (var line in lines)
                {
                    var metric = Measure(line.Unoccluded, rendered, without);
                    int required = Math.Max(3, (int)Math.Ceiling(line.Unoccluded.Count * .015));
                    bool passed = line.Unoccluded.Count < 4 || line.Culled || metric.HighContrast >= required;
                    if (!passed) failures.Add($"{line.Path}: guide lines have {metric.HighContrast}/{required} high-contrast single-ink pixels.");
                    lineResults.Add(new JObject { ["path"] = line.Path, ["type"] = line.Source.GetType().Name,
                        ["sourceDepth"] = line.Depth,
                        ["sourceScreenVertices"] = Points(line.Vertices), ["opaqueTriangleCount"] = line.OpaqueTriangles,
                        ["excludedGridOrFringeTriangles"] = line.ExcludedTriangles, ["masks"] = line.Masks,
                        ["effectiveMaskClip"] = RectJson(line.Clip), ["canvasCulled"] = line.Culled,
                        ["maskedOpaqueMeshPixels"] = line.Pixels.Count, ["requiredHighContrastPixels"] = required,
                        ["unoccludedMeshPixels"] = line.Unoccluded.Count, ["coveredByLaterOpaqueUiPixels"] = line.Occluded.Count,
                        ["occlusionWitnesses"] = line.OcclusionWitnesses, ["allMeshPixelsBeforeOcclusion"] = Measure(line.Pixels, rendered, without).Json(),
                        ["material"] = MaterialEvidence(line.Source), ["passed"] = passed, ["pixels"] = metric.Json() });
                }
                if (measuredGlyphs == 0) failures.Add("No actual visible glyphs were measured; fully clipped guides cannot establish readability.");
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, name + ".guide-evidence.json"), new JObject {
                    ["name"] = name, ["sourceCommit"] = Environment.GetEnvironmentVariable("OIS_GLASS_SOURCE_COMMIT") ?? "not supplied",
                    ["runtimeAssemblyMvid"] = typeof(MeasuredOverlay).Assembly.ManifestModule.ModuleVersionId.ToString(),
                    ["target"] = new JArray(rendered.width, rendered.height), ["scale"] = canvas.scaleFactor,
                    ["sceneSnapshot"] = new JObject { ["width"] = rendered.width, ["height"] = rendered.height,
                        ["colourBytes"] = (long)rendered.width * rendered.height * 4, ["sharedPerCanvas"] = true,
                        ["blurPasses"] = 0, ["perLabelReadbacksAtRuntime"] = 0, ["source"] = "Unblurred pre-UGUI full-resolution scene seed" },
                    ["intentionalScaleAllowed"] = intentionalScaleAllowed, ["guidesImage"] = name + ".guides.png",
                    ["backgroundImage"] = name + ".without-guides.png", ["labels"] = labelResults, ["lines"] = lineResults,
                    ["sceneImage"] = name + ".guide-scene.png",
                    ["contrastRule"] = "Each mask-visible glyph requires max(3, ceil(mask-visible quad pixels * .015)) changed single-ink pixels with >=4.5 linear-light contrast. Either adaptive dark ink or adaptive light ink qualifies; outline/underlay state is forbidden. Source quad/masks bound candidates; no strongest-pixel substitution or averaging hides failing glyphs.",
                    ["comparison"] = "Same real app camera and UI state; only guide Graphics disabled for one bounded capture, with exact preceding Glass targets frozen. All enabled states restored in finally; production Glass rerendered before return.",
                    ["failures"] = new JArray(failures), ["passed"] = failures.Count == 0 }.ToString());
                Assert.That(failures, Is.Empty, name + " actual guide readability:\n" + string.Join("\n", failures));
            }
            finally { if (rendered) Object.DestroyImmediate(rendered); if (without) Object.DestroyImmediate(without); }
        }

        static bool Visible(Graphic graphic) => graphic && graphic.isActiveAndEnabled && graphic.gameObject.activeInHierarchy &&
            graphic.canvasRenderer.GetInheritedAlpha() > .001f && graphic.color.a > .001f;

        static JObject MaterialEvidence(Graphic graphic)
        {
            var material = graphic.canvasRenderer.materialCount > 0 ? graphic.canvasRenderer.GetMaterial(0) : null;
            return new JObject { ["shader"] = material ? material.shader.name : null,
                ["adaptiveSceneBinding"] = graphic.GetComponent<AdaptiveGuideForeground>() != null,
                ["outlineWidth"] = material && material.HasProperty("_OutlineWidth") ? material.GetFloat("_OutlineWidth") : 0,
                ["outlineKeyword"] = material && material.IsKeywordEnabled("OUTLINE_ON"),
                ["underlayKeyword"] = material && (material.IsKeywordEnabled("UNDERLAY_ON") || material.IsKeywordEnabled("UNDERLAY_INNER")),
                ["underlayAlpha"] = material && material.HasProperty("_UnderlayColor") ? material.GetColor("_UnderlayColor").a : 0 };
        }
        static void SaveScene(RenderTexture target, Action<Texture2D, string> save, string name)
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, !target.sRGB);
            try
            {
                RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply(); save(image, name);
            }
            finally { RenderTexture.active = previous; if (image) Object.DestroyImmediate(image); }
        }

        static MeasurementGuideKind? ScaleKind(TMP_Text text)
        {
            // These are existing semantic control identities, never inferred from a numeric caption.
            var parent = text.transform.parent;
            if (!parent || !parent.parent || parent.parent.name != "Object scale handles") return null;
            return parent.name switch { "Live width" => MeasurementGuideKind.ObjectWidth, "Live height" => MeasurementGuideKind.ObjectHeight,
                "Live depth" => MeasurementGuideKind.ObjectDepth, _ => null };
        }

        sealed class Label
        {
            internal readonly TMP_Text Source;
            internal readonly MeasurementGuideKind Kind;
            internal readonly string Path, Text;
            internal readonly Rect Bounds, Clip;
            internal readonly JArray Masks;
            internal readonly bool Culled;
            internal readonly int Depth;
            internal readonly List<Glyph> Glyphs = new();
            internal Label(TMP_Text text, MeasurementGuideKind kind, Camera camera, int width, int height)
            {
                Source = text; Kind = kind; Path = PathOf(text.transform); Text = text.text;
                Depth = text.depth;
                Culled = text.canvasRenderer.cull; Bounds = BoundsOf(ScreenCorners(text.rectTransform, camera));
                Clip = MaskClip(text, camera, width, height, out Masks);
                foreach (var character in text.textInfo.characterInfo.Take(text.textInfo.characterCount).Where(value => value.isVisible))
                {
                    var info = text.textInfo.meshInfo[character.materialReferenceIndex];
                    var points = new Vector2[4];
                    for (int i = 0; i < 4; ++i)
                        points[i] = RectTransformUtility.WorldToScreenPoint(camera, text.transform.TransformPoint(info.vertices[character.vertexIndex + i]));
                    Glyphs.Add(new Glyph { Index = character.index, Character = character.character.ToString(),
                        MaterialIndex = character.materialReferenceIndex, Corners = points });
                }
            }
        }
        sealed class Glyph { internal int Index, MaterialIndex; internal string Character; internal Vector2[] Corners; }

        sealed class Line
        {
            internal readonly Graphic Source;
            internal readonly string Path;
            internal readonly Rect Clip;
            internal readonly JArray Masks;
            internal readonly bool Culled;
            internal readonly Vector2[] Vertices;
            internal readonly HashSet<int> Pixels = new();
            internal readonly int OpaqueTriangles, ExcludedTriangles;
            internal readonly int Depth;
            internal HashSet<int> Occluded, Unoccluded;
            internal JArray OcclusionWitnesses;
            internal Line(Graphic graphic, Camera camera, int width, int height, int alphaThreshold = 204)
            {
                Source = graphic; Path = PathOf(graphic.transform); Culled = graphic.canvasRenderer.cull;
                Depth = graphic.depth;
                Clip = MaskClip(graphic, camera, width, height, out Masks);
                var mesh = graphic.canvasRenderer.GetMesh();
                Vertices = mesh ? mesh.vertices.Select(point => RectTransformUtility.WorldToScreenPoint(camera, graphic.transform.TransformPoint(point))).ToArray() : Array.Empty<Vector2>();
                if (!mesh) return;
                var triangles = mesh.triangles; var colors = mesh.colors32;
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                    if (colors.Length <= Math.Max(a, Math.Max(b, c)) || Math.Min(colors[a].a, Math.Min(colors[b].a, colors[c].a)) < alphaThreshold)
                    { ++ExcludedTriangles; continue; }
                    ++OpaqueTriangles;
                    AddTriangle(Pixels, Vertices[a], Vertices[b], Vertices[c], Clip, width, height);
                }
            }
        }

        static HashSet<int> OpaqueLaterUi(Graphic guide, Graphic[] candidates, HashSet<Graphic> hidden, Camera camera,
            int width, int height, HashSet<int> guidePixels, out JArray witnesses)
        {
            var result = new HashSet<int>(); witnesses = new JArray();
            foreach (var graphic in candidates)
            {
                var renderer = graphic.canvasRenderer;
                if (hidden.Contains(graphic) || graphic.depth <= guide.depth || renderer.cull || (graphic is TMP_Text or TMP_SubMeshUI) ||
                    graphic.mainTexture != Texture2D.whiteTexture || renderer.GetColor().a * renderer.GetInheritedAlpha() < .999f ||
                    graphic.GetComponentsInParent<Mask>().Any(mask => mask.isActiveAndEnabled)) continue;
                var material = renderer.materialCount > 0 ? renderer.GetMaterial(0) : null;
                if (!material || material.shader.name != "UI/Default" || material.HasProperty("_Color") && material.GetColor("_Color").a < .999f) continue;
                // Only known opaque, white-texture UI triangles can remove a line candidate. Unknown
                // textured/Glass/stencil silhouettes remain eligible; unchanged pixels never imply occlusion.
                var shape = new Line(graphic, camera, width, height, 254);
                shape.Pixels.IntersectWith(guidePixels);
                if (shape.Pixels.Count == 0) continue;
                result.UnionWith(shape.Pixels);
                witnesses.Add(new JObject { ["path"] = shape.Path, ["depth"] = shape.Depth, ["type"] = graphic.GetType().Name,
                    ["coveredGuidePixels"] = shape.Pixels.Count, ["screenVertices"] = Points(shape.Vertices),
                    ["opaqueTriangleCount"] = shape.OpaqueTriangles, ["masks"] = shape.Masks,
                    ["evidence"] = "Later-depth UI/Default white-texture mesh; opaque vertex, renderer, inherited and material alpha; actual masked triangle coverage." });
            }
            return result;
        }

        sealed class Metric
        {
            internal int Changed, HighContrast, DarkerHighContrast, LighterHighContrast;
            internal float MaximumContrast = 1;
            internal JObject Json() => new() { ["changedPixels"] = Changed, ["highContrastPixels"] = HighContrast,
                ["darkerInkPixels"] = DarkerHighContrast, ["lighterInkPixels"] = LighterHighContrast, ["maximumContrast"] = MaximumContrast };
        }
        static Metric Measure(HashSet<int> candidates, Texture2D actual, Texture2D background)
        {
            var result = new Metric();
            foreach (int pixel in candidates)
            {
                int x = pixel % actual.width, y = pixel / actual.width;
                Color front = Linear(actual, x, y), back = Linear(background, x, y);
                float delta = Mathf.Max(Mathf.Abs(front.r - back.r), Mathf.Max(Mathf.Abs(front.g - back.g), Mathf.Abs(front.b - back.b)));
                if (delta < .03f) continue;
                ++result.Changed;
                float a = Luminance(front), b = Luminance(back);
                float contrast = (Mathf.Max(a, b) + .05f) / (Mathf.Min(a, b) + .05f);
                result.MaximumContrast = Math.Max(result.MaximumContrast, contrast);
                if (contrast < 4.5f) continue;
                ++result.HighContrast;
                if (a < b) ++result.DarkerHighContrast; else ++result.LighterHighContrast;
            }
            return result;
        }

        static HashSet<int> QuadPixels(Vector2[] points, Rect clip, int width, int height)
        {
            var result = new HashSet<int>();
            AddTriangle(result, points[0], points[1], points[2], clip, width, height);
            AddTriangle(result, points[0], points[2], points[3], clip, width, height);
            return result;
        }
        static void AddTriangle(HashSet<int> result, Vector2 a, Vector2 b, Vector2 c, Rect clip, int width, int height)
        {
            if (Math.Abs(Cross(b - a, c - a)) < .001f) return;
            var area = Intersect(BoundsOf(new[] { a, b, c }), clip);
            int x0 = Mathf.Clamp(Mathf.FloorToInt(area.xMin), 0, width), x1 = Mathf.Clamp(Mathf.CeilToInt(area.xMax), 0, width);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(area.yMin), 0, height), y1 = Mathf.Clamp(Mathf.CeilToInt(area.yMax), 0, height);
            for (int y = y0; y < y1; ++y)
            for (int x = x0; x < x1; ++x)
            {
                var point = new Vector2(x + .5f, y + .5f);
                if (!clip.Contains(point)) continue;
                float p = Cross(b - a, point - a), q = Cross(c - b, point - b), r = Cross(a - c, point - c);
                if ((p >= 0 && q >= 0 && r >= 0) || (p <= 0 && q <= 0 && r <= 0)) result.Add(y * width + x);
            }
        }
        static Rect MaskClip(Graphic graphic, Camera camera, int width, int height, out JArray masks)
        {
            var result = new Rect(0, 0, width, height); masks = new JArray();
            foreach (var mask in graphic.GetComponentsInParent<RectMask2D>())
            {
                if (!mask.isActiveAndEnabled) continue;
                var rect = BoundsOf(ScreenCorners(mask.rectTransform, camera)); result = Intersect(result, rect);
                masks.Add(new JObject { ["path"] = PathOf(mask.transform), ["type"] = "RectMask2D", ["screenRect"] = RectJson(rect),
                    ["softness"] = new JArray(mask.softness.x, mask.softness.y) });
            }
            foreach (var mask in graphic.GetComponentsInParent<Mask>())
            {
                if (!mask.isActiveAndEnabled) continue;
                var rect = BoundsOf(ScreenCorners(mask.rectTransform, camera)); result = Intersect(result, rect);
                masks.Add(new JObject { ["path"] = PathOf(mask.transform), ["type"] = "Stencil Mask", ["screenRect"] = RectJson(rect),
                    ["scope"] = "Bounds limit candidates; actual captured pixels retain the mask silhouette." });
            }
            return result;
        }
        static Vector2[] ScreenCorners(RectTransform rect, Camera camera)
        {
            var corners = new Vector3[4]; rect.GetWorldCorners(corners);
            return corners.Select(point => RectTransformUtility.WorldToScreenPoint(camera, point)).ToArray();
        }
        static Rect BoundsOf(Vector2[] points) => Rect.MinMaxRect(points.Min(point => point.x), points.Min(point => point.y), points.Max(point => point.x), points.Max(point => point.y));
        static Rect Intersect(Rect a, Rect b)
        {
            float x0 = Math.Max(a.xMin, b.xMin), y0 = Math.Max(a.yMin, b.yMin);
            return Rect.MinMaxRect(x0, y0, Math.Max(x0, Math.Min(a.xMax, b.xMax)), Math.Max(y0, Math.Min(a.yMax, b.yMax)));
        }
        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        static JArray Points(IEnumerable<Vector2> points) => new(points.Select(point => new JArray(point.x, point.y)));
        static JArray RectJson(Rect rect) => new(rect.x, rect.y, rect.width, rect.height);
        static string Units(string value) => value.EndsWith(" m", StringComparison.Ordinal) ? "m" : value.Contains("'") ? "ft/in" : "as displayed";
        static string PathOf(Transform value) => value.parent ? PathOf(value.parent) + "/" + value.name : value.name;
        static Color Linear(Texture2D image, int x, int y) => image.isDataSRGB ? image.GetPixel(x, y).linear : image.GetPixel(x, y);
        static float Luminance(Color value) => value.r * .2126f + value.g * .7152f + value.b * .0722f;

        sealed class FrozenGlass : IDisposable
        {
            readonly GlassBackdrop owner;
            readonly RenderTexture[] copies = new RenderTexture[4];
            RenderTexture guideCopy;
            bool paused;
            internal FrozenGlass(GlassBackdrop backdrop)
            {
                owner = backdrop;
                if (!owner || !owner.enabled) return;
                try
                {
                    var pixels = Shader.GetGlobalVector("_OisGlassPixelSize");
                    var guidePixels = Shader.GetGlobalVector("_OisGuideScenePixels");
                    if (owner.GuideSceneTexture)
                    {
                        var guide = owner.GuideSceneTexture;
                        guideCopy = new RenderTexture(guide.descriptor) { name = "Test-only frozen guide scene", filterMode = guide.filterMode, wrapMode = guide.wrapMode };
                        guideCopy.Create(); Graphics.CopyTexture(guide, guideCopy);
                    }
                    for (int i = 0; i < owner.ActiveLayerCount; ++i)
                    {
                        var source = owner.LayerTexture(i);
                        Assert.That(source && source.IsCreated(), Is.True);
                        copies[i] = new RenderTexture(source.descriptor) { name = "Test-only guide contrast backdrop " + i,
                            filterMode = source.filterMode, wrapMode = source.wrapMode };
                        copies[i].Create(); Graphics.CopyTexture(source, copies[i]);
                    }
                    owner.enabled = false; paused = true;
                    for (int i = 0; i < copies.Length; ++i) if (copies[i]) Shader.SetGlobalTexture("_OisGlassBackdrop" + i, copies[i]);
                    Shader.SetGlobalVector("_OisGlassPixelSize", pixels);
                    if (guideCopy) Shader.SetGlobalTexture("_OisGuideScene", guideCopy);
                    Shader.SetGlobalVector("_OisGuideScenePixels", guidePixels);
                }
                catch { Dispose(); throw; }
            }
            public void Dispose()
            {
                if (paused) { owner.enabled = true; Shader.SetGlobalVector("_OisGlassPixelSize", Vector4.zero); paused = false; }
                Shader.SetGlobalVector("_OisGuideScenePixels", Vector4.zero);
                foreach (var copy in copies) if (copy) { copy.Release(); Object.DestroyImmediate(copy); }
                if (guideCopy) { guideCopy.Release(); Object.DestroyImmediate(guideCopy); guideCopy = null; }
            }
        }
    }
}

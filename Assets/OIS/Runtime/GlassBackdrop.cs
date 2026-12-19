using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // One scene copy and two separable blur passes per active semantic UI layer, never per control.
    // Replays ONLY preceding UGUI draws into a backdrop. It never reparents, disables, or edits input UI.
    [DisallowMultipleComponent]
    internal sealed class GlassBackdrop : MonoBehaviour
    {
        const int MaximumLayers = 4;
        static readonly int PixelSize = Shader.PropertyToID("_OisGlassPixelSize");
        static readonly int BlurStep = Shader.PropertyToID("_OisGlassBlurStep");
        static readonly int SceneRect = Shader.PropertyToID("_OisGlassSceneRect");
        static readonly int ClearColor = Shader.PropertyToID("_OisGlassClear");
        static readonly int MainTexture = Shader.PropertyToID("_MainTex");
        static readonly int GuideTexture = Shader.PropertyToID("_OisGuideScene");
        static readonly int GuidePixels = Shader.PropertyToID("_OisGuideScenePixels");
        static readonly int[] Backdrops = { Shader.PropertyToID("_OisGlassBackdrop0"), Shader.PropertyToID("_OisGlassBackdrop1"),
            Shader.PropertyToID("_OisGlassBackdrop2"), Shader.PropertyToID("_OisGlassBackdrop3") };
        readonly List<RectTransform> roots = new();
        readonly List<GlassPlate> plates = new();
        readonly List<Entry> ordered = new();
        readonly Dictionary<Graphic, Entry> cache = new();
        readonly List<Graphic> removed = new();
        readonly List<Layer> layers = new();
        readonly List<Entry> openMasks = new();
        readonly Vector3[] corners = new Vector3[4];
        bool guidesOnly;
        Canvas owner;
        Camera scene;
        Material filter;
        RenderTexture composite, temporary, guideScene;
        readonly RenderTexture[] blurred = new RenderTexture[MaximumLayers];
        BackdropPass pass;
        int generation;
        bool overflowReported;
#if UNITY_EDITOR
        // Explicit, one-render diagnostic only. It is consumed before drawing and cannot persist across frames.
        IReadOnlyDictionary<Graphic, Texture> nextReplayTextures;
        bool? nextReplayTextureProjection;
        internal void OverrideReplayTexturesForNextFrame(IReadOnlyDictionary<Graphic, Texture> textures) => nextReplayTextures = textures;
        internal void OverrideReplayProjectionForNextFrame(bool? renderIntoTexture) => nextReplayTextureProjection = renderIntoTexture;
#endif
        internal int ActiveLayerCount => layers.Count;
        internal int CachedGraphicCount => cache.Count;
        // Fixed-size lifecycle evidence, sampled explicitly by focused tests. No frame logs or pixel readback.
        internal int CameraBeginCount { get; private set; }
        internal int PassEnqueueCount { get; private set; }
        internal int GraphRecordCount { get; private set; }
        internal int PassExecuteCount { get; private set; }
        internal int BackbufferSkipCount { get; private set; }
        internal string RenderDiagnostics => $"cameraBegin={CameraBeginCount}, enqueue={PassEnqueueCount}, " +
            $"graphRecord={GraphRecordCount}, execute={PassExecuteCount}, backbufferSkip={BackbufferSkipCount}, layers={layers.Count}";
        internal RenderTexture LayerTexture(int layer) => layer >= 0 && layer < layers.Count ? blurred[layer] : null;
        internal RenderTexture GuideSceneTexture => guideScene;

        internal static GlassBackdrop Configure(Canvas canvas, Camera sceneCamera, Material glassMaterial)
            => glassMaterial ? ConfigureCamera(canvas, sceneCamera, false) : null;

        internal static void ConfigureGuides(Canvas canvas, Camera sceneCamera)
            => ConfigureCamera(canvas, sceneCamera, true);

        static GlassBackdrop ConfigureCamera(Canvas canvas, Camera sceneCamera, bool guidesOnly)
        {
            if (!canvas || !sceneCamera) return null;
            var result = canvas.GetComponent<GlassBackdrop>() ?? canvas.gameObject.AddComponent<GlassBackdrop>();
            if (result.scene != sceneCamera) result.ReleaseGuideScene();
            result.guidesOnly = guidesOnly;
            result.owner = canvas;
            result.scene = sceneCamera;
            // Establish camera data before URP selects/caches this camera's renderer at the start of its stack.
            sceneCamera.GetUniversalAdditionalCameraData();
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 |
                AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
            if (!result.filter)
            {
                var shader = Resources.Load<Shader>("OisGlassBackdrop");
                if (!shader || !shader.isSupported) { result.enabled = false; return null; }
                result.filter = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                result.pass = new BackdropPass(result);
            }
            return result;
        }

        internal static void RegisterLayer(RectTransform root)
        {
            if (!root) return;
            var backdrop = root.GetComponentInParent<GlassBackdrop>();
            if (!backdrop) return;
            backdrop.roots.RemoveAll(candidate => !candidate);
            foreach (var candidate in backdrop.roots)
                if (root == candidate || root.IsChildOf(candidate)) return;
            // GlassSurface is also used for chips inside sheets. Nested registrations inherit one semantic layer.
            backdrop.roots.RemoveAll(candidate => candidate.IsChildOf(root));
            backdrop.roots.Add(root);
        }

        internal static void BindForeground(Graphic graphic)
        {
            if (!graphic) return;
            if (!graphic.TryGetComponent<AdaptiveGlassForeground>(out _))
                graphic.gameObject.AddComponent<AdaptiveGlassForeground>();
        }

        void OnEnable()
        {
            Canvas.willRenderCanvases += Prepare;
            Canvas.preWillRenderCanvases += PrepareAreas;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        void OnDisable()
        {
            Canvas.willRenderCanvases -= Prepare;
            Canvas.preWillRenderCanvases -= PrepareAreas;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            Shader.SetGlobalVector(PixelSize, Vector4.zero);
            ReleaseTargets();
        }

        void OnDestroy()
        {
            foreach (var entry in cache.Values) entry.Dispose();
            cache.Clear();
            if (filter) Destroy(filter);
        }

        void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != scene || !owner || !filter || !isActiveAndEnabled) return;
            if (guidesOnly && !AdaptiveGuideForeground.HasActiveGuides(owner)) return;
            ++CameraBeginCount;
            Canvas.ForceUpdateCanvases();
            Prepare();
            // The documented URP injection point precedes graph sorting and intermediate-target selection.
            // Do not reject this frame merely because UGUI depth has not settled at the early camera callback.
            scene.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            ++PassEnqueueCount;
        }

        void PrepareAreas()
        {
            foreach (var plate in plates) if (plate) plate.RefreshSamplingArea();
        }

        // Registry traversal is cheap; CanvasRenderer.GetMesh runs only after an actual Graphic dirty callback.
        void Prepare()
        {
            if (!owner || !filter) return;
            if (guidesOnly)
            {
                if (!AdaptiveGuideForeground.HasActiveGuides(owner)) ReleaseGuideScene();
                return;
            }
            ++generation;
            ordered.Clear(); plates.Clear();
            var graphics = GraphicRegistry.GetGraphicsForCanvas(owner);
            // UGUI's IndexedSet deliberately does not implement enumeration in this installed package.
            for (int graphicIndex = 0; graphicIndex < graphics.Count; ++graphicIndex)
            {
                var graphic = graphics[graphicIndex];
                if (!graphic || !graphic.isActiveAndEnabled || graphic.canvasRenderer.cull || graphic.depth < 0) continue;
                if (!cache.TryGetValue(graphic, out var entry)) cache.Add(graphic, entry = new Entry(graphic));
                entry.Generation = generation;
                ordered.Add(entry);
                if (graphic is GlassPlate plate) plates.Add(plate);
            }
            removed.Clear();
            foreach (var pair in cache) if (pair.Value.Generation != generation) removed.Add(pair.Key);
            foreach (var graphic in removed) { cache[graphic].Dispose(); cache.Remove(graphic); }
            ordered.Sort((a, b) => a.Graphic.depth.CompareTo(b.Graphic.depth));
            roots.RemoveAll(root => !root);
            if (!AdaptiveGuideForeground.HasActiveGuides(owner)) ReleaseGuideScene();
            layers.Clear();
            foreach (var plate in plates)
            {
                RectTransform root = null;
                foreach (var candidate in roots)
                    if (plate.transform.IsChildOf(candidate) && (!root || candidate.IsChildOf(root))) root = candidate;
                int index = layers.FindIndex(layer => layer.Root == root);
                if (index < 0) layers.Add(new Layer { Root = root, Cutoff = plate.depth });
                else layers[index].Cutoff = Mathf.Min(layers[index].Cutoff, plate.depth);
            }
            layers.Sort((a, b) => a.Cutoff.CompareTo(b.Cutoff));
            if (layers.Count > MaximumLayers)
            {
                if (!overflowReported) Debug.LogWarning("Glass supports four simultaneous backdrop layers. Combine sibling control roots.", this);
                overflowReported = true;
                layers.RemoveRange(MaximumLayers, layers.Count - MaximumLayers);
            }
            foreach (var plate in plates)
            {
                int layer = 0;
                for (int i = 1; i < layers.Count; ++i)
                    if (plate.depth >= layers[i].Cutoff) layer = i;
                if (plate.BackdropLayer != layer) { plate.BackdropLayer = layer; plate.SetVerticesDirty(); }
                plate.RefreshSamplingArea();
            }
        }

        void EnsureTargets()
        {
            int width = Mathf.Max(1, (Screen.width + 1) / 2), height = Mathf.Max(1, (Screen.height + 1) / 2);
            if (!composite || composite.width != width || composite.height != height)
            {
                ReleaseTargets();
                composite = Target("OIS Glass UI composite", width, height, 24);
                temporary = Target("OIS Glass blur temporary", width, height, 0);
            }
            for (int i = 0; i < layers.Count; ++i)
                if (!blurred[i]) blurred[i] = Target("OIS Glass backdrop " + i, width, height, 0);
        }

        static RenderTexture Target(string name, int width, int height, int depth)
        {
            var target = new RenderTexture(width, height, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            target.Create();
            return target;
        }

        void ReleaseTargets()
        {
            ReleaseGuideScene();
            ReleaseGlassTargets();
        }

        void ReleaseGlassTargets()
        {
            Release(ref composite); Release(ref temporary);
            for (int i = 0; i < MaximumLayers; ++i) Release(ref blurred[i]);
            static void Release(ref RenderTexture texture)
            {
                if (!texture) return;
                texture.Release(); Destroy(texture); texture = null;
            }
        }

        void ReleaseGuideScene()
        {
            if (!guideScene) return;
            guideScene.Release(); Destroy(guideScene); guideScene = null;
            Shader.SetGlobalVector(GuidePixels, Vector4.zero);
            Shader.SetGlobalTexture(GuideTexture, Texture2D.whiteTexture);
        }

        void Render(CommandBuffer command, RenderTargetIdentifier source, Matrix4x4 view, Matrix4x4 projection)
        {
#if UNITY_EDITOR
            var replayTextures = nextReplayTextures;
            nextReplayTextures = null;
            bool replayTextureProjection = nextReplayTextureProjection ?? false;
            nextReplayTextureProjection = null;
#else
            const bool replayTextureProjection = false;
#endif
            ++PassExecuteCount;
            if (layers.Count > 0) EnsureTargets();
            else ReleaseGlassTargets();
            Rect viewport = scene.rect;
            command.SetGlobalVector(SceneRect, new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
            command.SetGlobalColor(ClearColor, scene.backgroundColor.linear);
            command.SetGlobalVector(PixelSize, new Vector4(1f / Mathf.Max(1, Screen.width), 1f / Mathf.Max(1, Screen.height), owner.scaleFactor, layers.Count > 0 ? 1 : 0));
            if (AdaptiveGuideForeground.HasActiveGuides(owner))
            {
                if (!guideScene || guideScene.width != Screen.width || guideScene.height != Screen.height)
                {
                    ReleaseGuideScene();
                    guideScene = Target("OIS shared unblurred guide scene", Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height), 0);
                }
                // One full-resolution screen-oriented seed, before any UGUI replay. Guides sample only
                // their real underlying scene; neither their previous ink nor any panel feeds back.
                command.Blit(source, guideScene, filter, 0);
                command.SetGlobalTexture(GuideTexture, guideScene);
                command.SetGlobalVector(GuidePixels, new Vector4(1f / guideScene.width, 1f / guideScene.height, owner.scaleFactor, 1));
            }
            if (layers.Count == 0)
            {
                command.SetRenderTarget(source);
                command.SetViewport(new Rect(0, 0, scene.pixelWidth, scene.pixelHeight));
                command.SetViewProjectionMatrices(view, projection);
                return;
            }
            command.Blit(source, composite, filter, 0);
            command.SetRenderTarget(composite);
            command.ClearRenderTarget(true, false, Color.clear);
            // The seed and all Glass sampling use screen-oriented UVs. A render-texture projection
            // flips preceding UGUI vertically on top-origin APIs, moving top controls into bottom menus.
            var ortho = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(0, Screen.width, 0, Screen.height, -10000, 10000), replayTextureProjection);
            int next = 0;
            openMasks.Clear();
            for (int layer = 0; layer < layers.Count; ++layer)
            {
                command.SetRenderTarget(composite);
                command.SetViewport(new Rect(0, 0, composite.width, composite.height));
                command.SetViewProjectionMatrices(Matrix4x4.identity, ortho);
                while (next < ordered.Count && ordered[next].Graphic.depth < layers[layer].Cutoff)
                    Replay(command, ordered[next++]
#if UNITY_EDITOR
                        , replayTextures
#endif
                    );
                command.DisableScissorRect();
                // Radius in logical points, then converted once to actual output pixels; independent of opaque texture scale.
                command.SetGlobalVector(BlurStep, new Vector4(2.6f * owner.scaleFactor / Screen.width, 0, 0, 0));
                command.Blit(composite, temporary, filter, 1);
                command.SetGlobalVector(BlurStep, new Vector4(0, 2.6f * owner.scaleFactor / Screen.height, 0, 0));
                command.Blit(temporary, blurred[layer], filter, 1);
                command.SetGlobalTexture(Backdrops[layer], blurred[layer]);
            }
            command.DisableScissorRect();
            command.SetRenderTarget(source);
            command.SetViewport(new Rect(0, 0, scene.pixelWidth, scene.pixelHeight));
            command.SetViewProjectionMatrices(view, projection);
        }

        void Replay(CommandBuffer command, Entry entry
#if UNITY_EDITOR
            , IReadOnlyDictionary<Graphic, Texture> replayTextures
#endif
        )
        {
            var graphic = entry.Graphic;
            var renderer = graphic.canvasRenderer;
            for (int i = openMasks.Count - 1; i >= 0; --i)
            {
                var mask = openMasks[i];
                if (graphic.transform.IsChildOf(mask.Graphic.transform)) break;
                command.DisableScissorRect();
                var maskRenderer = mask.Graphic.canvasRenderer;
                for (int pop = 0; pop < maskRenderer.popMaterialCount; ++pop)
                    command.DrawMesh(mask.Mesh, mask.Graphic.transform.localToWorldMatrix, maskRenderer.GetPopMaterial(pop), 0, 0, mask.Properties);
                openMasks.RemoveAt(i);
            }
            if (renderer.GetInheritedAlpha() <= .001f) return;
            entry.Refresh();
            if (entry.Mesh.vertexCount == 0) return;
            Rect clip = new(0, 0, Screen.width, Screen.height);
            foreach (var mask in entry.RectMasks)
            {
                if (!mask.isActiveAndEnabled) continue;
                mask.rectTransform.GetWorldCorners(corners);
                Vector2 a = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                Vector2 b = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                clip = Intersect(clip, Rect.MinMaxRect(a.x, a.y, b.x, b.y));
            }
            if (clip.width <= 0 || clip.height <= 0) return;
            command.EnableScissorRect(new Rect(clip.x * composite.width / Screen.width, clip.y * composite.height / Screen.height,
                clip.width * composite.width / Screen.width, clip.height * composite.height / Screen.height));
            for (int submesh = 0; submesh < entry.Mesh.subMeshCount && submesh < renderer.materialCount; ++submesh)
            {
                var material = renderer.GetMaterial(submesh);
                if (!material) continue;
                // Primary TMP deliberately inherits Graphic.mainTexture (white). Native TMP renders its
                // material atlas, not that Graphic fallback. Replay must use the same SDF/sprite atlas.
                Texture texture = ReplayTexture(graphic, material);
#if UNITY_EDITOR
                if (replayTextures != null && replayTextures.TryGetValue(graphic, out var witnessTexture)) texture = witnessTexture;
#endif
                entry.Properties.SetTexture(MainTexture, texture);
                entry.Properties.SetColor("_TextureSampleAdd", texture is Texture2D alpha && alpha.format == TextureFormat.Alpha8
                    ? new Color(1, 1, 1, 0) : Color.clear);
                command.DrawMesh(entry.Mesh, graphic.transform.localToWorldMatrix, material, submesh, 0, entry.Properties);
            }
            if (renderer.hasPopInstruction) openMasks.Add(entry);
        }

        internal static Texture ReplayTexture(Graphic graphic, Material material) =>
            (graphic is TMP_Text or TMP_SubMeshUI) && material && material.mainTexture ? material.mainTexture : graphic.mainTexture;

        static Rect Intersect(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
            Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));

        sealed class Layer { internal RectTransform Root; internal int Cutoff; }
        sealed class Entry
        {
            internal readonly Graphic Graphic;
            internal readonly Mesh Mesh = new() { name = "OIS cached backdrop UI mesh", hideFlags = HideFlags.HideAndDontSave };
            internal readonly MaterialPropertyBlock Properties = new();
            internal RectMask2D[] RectMasks;
            readonly List<Vector4> uv = new();
            internal int Generation;
            bool dirty = true;
            Color32[] originalColors;
            Color previousMultiplier = Color.clear;
            internal Entry(Graphic graphic)
            {
                Graphic = graphic;
                RectMasks = graphic.GetComponentsInParent<RectMask2D>(true);
                graphic.RegisterDirtyVerticesCallback(Dirty);
                graphic.RegisterDirtyMaterialCallback(Dirty);
            }
            void Dirty() => dirty = true;
            internal void Refresh()
            {
                if (dirty)
                {
                    // GetMesh returns Unity's borrowed live mesh in Unity 6.6. Copy only on dirty; never modify it.
                    var original = Graphic.canvasRenderer.GetMesh();
                    Mesh.Clear();
                    if (original)
                    {
                        Mesh.indexFormat = original.indexFormat;
                        Mesh.vertices = original.vertices;
                        Mesh.normals = original.normals;
                        Mesh.tangents = original.tangents;
                        Mesh.colors32 = original.colors32;
                        for (int channel = 0; channel < 4; ++channel)
                        {
                            original.GetUVs(channel, uv);
                            Mesh.SetUVs(channel, uv);
                        }
                        Mesh.subMeshCount = original.subMeshCount;
                        for (int submesh = 0; submesh < original.subMeshCount; ++submesh)
                            Mesh.SetIndices(original.GetIndices(submesh), original.GetTopology(submesh), submesh);
                        Mesh.bounds = original.bounds;
                    }
                    RectMasks = Graphic.GetComponentsInParent<RectMask2D>(true);
                    originalColors = Mesh.colors32;
                }
                Color multiplier = Graphic.canvasRenderer.GetColor();
                multiplier.a *= Graphic.canvasRenderer.GetInheritedAlpha();
                if (originalColors != null && (dirty || previousMultiplier != multiplier))
                {
                    var colors = new Color32[originalColors.Length];
                    for (int i = 0; i < colors.Length; ++i) colors[i] = (Color)originalColors[i] * multiplier;
                    Mesh.colors32 = colors;
                    previousMultiplier = multiplier;
                }
                dirty = false;
            }
            internal void Dispose()
            {
                if (Graphic) { Graphic.UnregisterDirtyVerticesCallback(Dirty); Graphic.UnregisterDirtyMaterialCallback(Dirty); }
                Destroy(Mesh);
            }
        }

        sealed class BackdropPass : ScriptableRenderPass
        {
            readonly GlassBackdrop owner;
            internal BackdropPass(GlassBackdrop backdrop)
            {
                owner = backdrop;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }
            sealed class Data
            {
                internal GlassBackdrop Owner;
                internal TextureHandle Source;
                internal Matrix4x4 View, Projection;
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                ++owner.GraphRecordCount;
                owner.Prepare();
                if (!owner.isActiveAndEnabled || owner.layers.Count == 0 && !AdaptiveGuideForeground.HasActiveGuides(owner.owner)) return;
                var resources = frame.Get<UniversalResourceData>();
                var camera = frame.Get<UniversalCameraData>();
                // Explicit intermediate + the after-post event prevent sampling a platform backbuffer.
                if (resources.isActiveTargetBackBuffer) { ++owner.BackbufferSkipCount; return; }
                using var builder = graph.AddUnsafePass<Data>("OIS shared glass backdrop", out var data);
                data.Owner = owner; data.Source = resources.activeColorTexture;
                data.View = camera.GetViewMatrix(); data.Projection = GL.GetGPUProjectionMatrix(camera.GetProjectionMatrix(), true);
                builder.UseTexture(data.Source, AccessFlags.Read);
                builder.AllowPassCulling(false); builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc((Data value, UnsafeGraphContext context) =>
                    value.Owner.Render(CommandBufferHelpers.GetNativeCommandBuffer(context.cmd), value.Source, value.View, value.Projection));
            }
        }
    }
}

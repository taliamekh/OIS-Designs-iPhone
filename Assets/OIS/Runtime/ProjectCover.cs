using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // The last successful save owns the cover. Drafts and older saves can always draw their own plan.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class ProjectCover : MaskableGraphic
    {
        readonly List<(PlanPoint[] points, Color ink, float width, bool closed)> paths = new();
        PlanBounds bounds;
        Texture2D photo;
        public override Texture mainTexture => photo ? photo : Texture2D.whiteTexture;

        internal static void Capture(RoomSaveStore store, long revision, Camera source, FloorPlan plan, Vector3 offset, float height)
        {
            if (!source || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
            var previous = RenderTexture.active;
            GameObject host = null;
            RenderTexture target = null;
            Texture2D pixels = null;
            try
            {
                var bounds = new PlanBounds(plan.Rooms.SelectMany(room => room.Inside()));
                host = new GameObject("Project cover camera", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
                var camera = host.GetComponent<Camera>();
                camera.CopyFrom(source);
                camera.enabled = false;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.orthographic = true;
                camera.aspect = 1;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = MeasuredUiTheme.Surface;
                camera.cullingMask &= ~(1 << LayerMask.NameToLayer("UI"));
                var rotation = source.orthographic ? Quaternion.Euler(90, 0, 0) :
                    Quaternion.Euler(38, source.transform.eulerAngles.y, 0);
                var centre = new Vector3((float)bounds.Center.X, height * .5f, (float)bounds.Center.Z);
                float radius = 0;
                foreach (double x in new[] { bounds.Min.X, bounds.Max.X })
                foreach (double z in new[] { bounds.Min.Z, bounds.Max.Z })
                foreach (float y in new[] { 0f, height })
                {
                    var point = Quaternion.Inverse(rotation) * (new Vector3((float)x, y, (float)z) - centre);
                    radius = Mathf.Max(radius, Mathf.Abs(point.x), Mathf.Abs(point.y));
                }
                camera.orthographicSize = radius * 1.10f + .12f;
                float distance = 10 + radius * 4;
                camera.farClipPlane = distance * 2;
                camera.transform.SetPositionAndRotation(offset + centre - rotation * Vector3.forward * distance, rotation);
                camera.ResetProjectionMatrix();
                target = RenderTexture.GetTemporary(640, 640, 24, RenderTextureFormat.ARGB32);
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request)) return;
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                pixels = new Texture2D(640, 640, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, 640, 640), 0, 0);
                pixels.Apply();
                var data = pixels.EncodeToJPG(90);
                if (data == null || data.Length < 1024) return;
                using var file = File.Create(store.PreviewPath);
                using var writer = new BinaryWriter(file);
                writer.Write(revision);
                writer.Write(data);
            }
            catch (Exception e) { Debug.LogWarning("Project cover skipped: " + e.Message); }
            finally
            {
                RenderTexture.active = previous;
                if (target) RenderTexture.ReleaseTemporary(target);
                if (pixels) Destroy(pixels);
                if (host) Destroy(host);
            }
        }

        bool ReadPhoto(RoomSaveStore store, long revision)
        {
            if (!File.Exists(store.PreviewPath)) return false;
            try
            {
                using var file = File.OpenRead(store.PreviewPath);
                if (file.Length <= sizeof(long) || file.Length > 1024 * 1024) return false;
                using var reader = new BinaryReader(file);
                if (reader.ReadInt64() != revision) return false;
                photo = new Texture2D(2, 2, TextureFormat.RGB24, false);
                if (photo.LoadImage(reader.ReadBytes((int)file.Length - sizeof(long)), true)) return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (photo) Destroy(photo);
            photo = null;
            return false;
        }

        internal void Show(RoomSaveStore store, bool demo)
        {
            raycastTarget = false;
            try
            {
                var draft = store.HasDraft ? store.LoadDraft() : null;
                var saved = draft == null && store.HasSave ? store.Load() : null;
                if (saved != null && !saved.Recovered && ReadPhoto(store, saved.Revision)) return;
                var plan = draft?.Floor?.Current ?? saved?.Floor?.Current;
                if (plan == null && demo && draft == null) plan = HouseFixture.Load()[0].Plan;
                if (plan != null)
                    foreach (var room in plan.Rooms)
                    {
                        paths.Add((room.Inside(), MeasuredUiTheme.Ink, 2.3f, true));
                        foreach (var item in room.Furnishings)
                            paths.Add((item.Footprint(room.Center), MeasuredUiTheme.Muted, 1.2f, true));
                    }
                if (draft?.Draft.Proposed != null)
                    paths.Add((draft.Draft.Proposed.Inside(), MeasuredUiTheme.Ink, 2.3f, true));
                else if (draft?.Draft.Edges.Count > 0)
                    for (int i = 0; i < draft.Draft.Edges.Count; i++)
                    {
                        var (a, b) = draft.Draft.Span(i);
                        paths.Add((new[] { a, b }, MeasuredUiTheme.Ink, 2.3f, false));
                    }
                if (paths.Count > 0) bounds = new PlanBounds(paths.SelectMany(p => p.points));
            }
            catch (Exception e) { Debug.LogWarning("Cannot read project preview: " + e.Message); }
        }

        protected override void OnDestroy()
        {
            if (photo) Destroy(photo);
            base.OnDestroy();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            if (photo)
            {
                float half = Mathf.Min(rect.width, rect.height) * .5f;
                Quad(rect.center + new Vector2(-half,-half), rect.center + new Vector2(-half,half),
                    rect.center + new Vector2(half,half), rect.center + new Vector2(half,-half), Color.white);
                return;
            }
            if (paths.Count == 0) return;
            float scale = .8f * Mathf.Min(rect.width / Mathf.Max(.1f, (float)bounds.Width),
                rect.height / Mathf.Max(.1f, (float)bounds.Depth));
            Vector2 Map(PlanPoint p) => rect.center + new Vector2((float)(p.X - bounds.Center.X), (float)(p.Z - bounds.Center.Z)) * scale;
            foreach (var path in paths)
            {
                var points = path.points;
                for (int i = 0; i < points.Length - (path.closed ? 0 : 1); i++)
                {
                    if (mesh.currentVertCount >= 64000) return;
                    var a = Map(points[i]);
                    var b = Map(points[(i + 1) % points.Length]);
                    var n = Vector2.Perpendicular((b - a).normalized) * (rect.width < 100 ? .3f : .5f) * path.width;
                    Quad(a - n, a + n, b + n, b - n, path.ink);
                }
            }
            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ink)
            {
                int start = mesh.currentVertCount;
                mesh.AddVert(a, ink, Vector2.zero);
                mesh.AddVert(b, ink, Vector2.up);
                mesh.AddVert(c, ink, Vector2.one);
                mesh.AddVert(d, ink, Vector2.right);
                mesh.AddTriangle(start, start+1, start+2);
                mesh.AddTriangle(start, start+2, start+3);
            }
        }
    }
}

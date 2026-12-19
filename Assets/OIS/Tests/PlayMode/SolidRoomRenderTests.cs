using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class SolidRoomRenderTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator GridFillsEmptyReturnsAndRefreshesWhenOnlyTheOutlineChanges()
        {
            var canvas = new GameObject("Grid test", typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var rect = new GameObject("Plan measurements", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(canvas.transform, false);
            rect.sizeDelta = new Vector2(300, 300);
            var graphic = rect.gameObject.AddComponent<MeasuredPlanGuides>();
            var camera = new GameObject("Plan camera", typeof(Camera)).GetComponent<Camera>();
            try
            {
                graphic.Configure(TMPro.TMP_Settings.defaultFontAsset);
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 4;
                camera.pixelRect = new Rect(Screen.width * .5f - 200, Screen.height * .5f - 200, 400, 400);
                camera.aspect = 1;
                camera.transform.SetPositionAndRotation(Vector3.up * 8, Quaternion.Euler(90, 0, 0));
                yield return null;
                foreach (var shape in new[] { RoomShape.Rectangle, RoomShape.TShape, RoomShape.UShape,
                    RoomShape.LShape, RoomShape.Trapezoid })
                {
                    var room = new PlanRoom("r", "Room", shape, default, new RoomState(4, 4, 2.6));
                    graphic.Show(camera, room, MeasurementUnit.Metres, Color.black, Color.gray);
                    Canvas.ForceUpdateCanvases();
                    var vertices = graphic.canvasRenderer.GetMesh().vertices;
                    Assert.That(Strokes(-120, 0), Is.EqualTo(2), "The exterior grid must remain visible.");
                    Assert.That(Strokes(-70, -40), Is.EqualTo(shape == RoomShape.TShape ? 2 : 0), shape.ToString());
                    Assert.That(Strokes(70, -40), Is.EqualTo(shape == RoomShape.TShape ? 2 : 0), shape.ToString());
                    Assert.That(Strokes(0, 60), Is.EqualTo(shape == RoomShape.UShape ? 2 : 0), shape.ToString());
                    Assert.That(Strokes(60, 60), Is.EqualTo(shape == RoomShape.LShape ? 2 : 0), shape.ToString());
                    Assert.That(Strokes(90, 70), Is.EqualTo(shape is RoomShape.Trapezoid or RoomShape.LShape ? 2 : 0), shape.ToString());

                    int Strokes(float x, float y)
                    {
                        int count = 0;
                        for (int i = 0; i + 3 < vertices.Length; i += 4)
                        {
                            var a = vertices[i];
                            var b = vertices[i + 2];
                            if (x >= Mathf.Min(a.x, b.x) && x <= Mathf.Max(a.x, b.x) &&
                                y >= Mathf.Min(a.y, b.y) && y <= Mathf.Max(a.y, b.y)) count++;
                        }
                        return count;
                    }
                }
            }
            finally { Object.Destroy(canvas.gameObject); Object.Destroy(camera.gameObject); }
        }

        [UnityTest]
        public IEnumerator WallsOverlapBackingAndCoatingsMeetAtBothReturns()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var geometry = Geometry();
            foreach (var shape in new[] { RoomShape.Rectangle, RoomShape.TShape })
            {
                var room = new PlanRoom("r", "Sample", shape, default, new RoomState(5, 4, 2.6));
                var inside = room.Inside();
                var surfaces = new RoomSurfaces(2, 37);
                for (int edge = 0; edge < inside.Length; edge++)
                    surfaces = surfaces.WithWall(edge, WallCoating.Default);
                room = room.WithSurfaces(surfaces);
                var plan = new FloorPlan(new[] { room });
                geometry.Show(plan, room);
                geometry.SetView(RoomView.Walk, false, Vector3.up);
                var floor = geometry.transform.Find("Floor").GetComponentsInChildren<MeshFilter>();
                var boards = floor.Single(f => f.name.EndsWith(" boards")).sharedMesh;
                var backing = floor.Single(f => f.name == (shape == RoomShape.Rectangle ? "Floor surface" : "Sample floor"));
                Assert.That(backing.sharedMesh.bounds.max.y, Is.EqualTo(0).Within(.00001), "Cutaway edge reaches the finished floor.");
                float substrate = backing.sharedMesh.vertices[0].y;
                Assert.That(substrate, Is.LessThan(0));
                var vertices = boards.vertices;
                var triangles = boards.triangles;
                double area = 0;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    var a = vertices[triangles[i]];
                    area += Vector3.Cross(vertices[triangles[i + 1]] - a, vertices[triangles[i + 2]] - a).y * .5;
                }
                Assert.That(area, Is.EqualTo(PlanGeometry.Area(inside)).Within(.0001), "No exposed substrate between boards.");
                var faces = new Vector3[inside.Length][];
                foreach (var segment in plan.Walls())
                {
                    int edge = segment.Faces[0].Edge;
                    var group = geometry.WallVisual(segment);
                    var solid = group.GetComponentsInChildren<MeshRenderer>().Single(r => !r.name.Contains(" wall face "));
                    Assert.That(solid.bounds.min.y, Is.LessThan(substrate));
                    Assert.That(solid.bounds.max.y, Is.EqualTo(2.6f).Within(.00001));
                    faces[edge] = group.Find("Sample wall face " + (edge + 1)).GetComponent<MeshFilter>().sharedMesh.vertices;
                }
                for (int i = 0; i < faces.Length; i++)
                    Assert.That(Vector3.Distance(faces[i][3], faces[(i + 1) % faces.Length][0]), Is.LessThan(.00001f),
                        "Coating discontinuity after edge " + i);
            }
            geometry.Hide();
        }

        [UnityTest]
        public IEnumerator PracticalLightsStayInTheirRoomAndReleaseTheirLayers()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var geometry = Geometry();
            var lamp = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.paper-rib-floor");
            var left = new PlanRoom("l", "Left", RoomShape.Rectangle, new(-2.06, 0), new RoomState(4, 4, 2.6),
                furniture: new[] { new FurnitureItem("lamp", lamp.Revision, new(1.4, 0), 0) });
            var right = new PlanRoom("r", "Right", RoomShape.Rectangle, new(2.06, 0), new RoomState(4, 4, 2.6),
                furniture: new[] { new FurnitureItem("table", FurnitureAsset.Table.Revision, new(-1, 0), 0) });
            var plan = new FloorPlan(new[] { left, right });
            Assert.That(plan.Validate(), Is.Null);
            geometry.Show(plan, left);
            yield return CatalogueImportTests.Until(() => geometry.FurnitureReady("lamp"));
            var source = geometry.FurnitureTransform("lamp").GetComponentInChildren<Light>();
            Assert.That(source.enabled, Is.True);
            uint layer = source.GetUniversalAdditionalLightData().renderingLayers;
            Assert.That(layer, Is.GreaterThan(1u));
            var renderers = geometry.GetComponentsInChildren<MeshRenderer>(true);
            foreach (string suffix in new[] { " floor", " floor boards", " ceiling" })
            {
                Assert.That(renderers.Single(r => r.name == "Left" + suffix).renderingLayerMask, Is.EqualTo(1u | layer));
                Assert.That(renderers.Single(r => r.name == "Right" + suffix).renderingLayerMask, Is.EqualTo(1u));
            }
            Assert.That(geometry.FurnitureTransform("table").GetComponentsInChildren<Renderer>(true)
                .All(r => (r.renderingLayerMask & layer) == 0), Is.True);
            var clear = new PlanRoom(left.Id, left.Name, left.Shape, left.Center, left.Interior);
            geometry.Show(new FloorPlan(new[] { clear, right }), clear);
            Assert.That(geometry.transform.Find("Floor").GetComponentsInChildren<MeshRenderer>().All(r => r.renderingLayerMask == 1u), Is.True);
            geometry.Hide();
        }

        static MeasuredGeometry Geometry()
        {
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            preview.enabled = false;
            preview.Overlay.enabled = false;
            Object.FindAnyObjectByType<RoomInput>().enabled = false;
            return Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
        }
    }
}

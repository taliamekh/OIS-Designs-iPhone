using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSelectionCacheTests
    {
        GameObject model, ui, cameraHost;
        Mesh mesh;
        [TearDown]
        public void TearDown()
        {
            if (model) Object.DestroyImmediate(model);
            if (ui) Object.DestroyImmediate(ui);
            if (cameraHost) Object.DestroyImmediate(cameraHost);
            if (mesh) Object.DestroyImmediate(mesh);
        }

        [UnityTest]
        public IEnumerator ExactPositionSeamsKeepEveryTriangleSilhouetteAndWorldCorner()
        {
            model = new GameObject("Selection cache model");
            model.transform.SetPositionAndRotation(new Vector3(1.3f, -.5f, 2), Quaternion.Euler(9, 17, -4));
            // Two square triangles, a disconnected triangle, an overlapping
            // duplicate and a genuinely distinct position inside Vector3.== tolerance.
            var source = new[]
            {
                new Vector3(0,0,0), new Vector3(1,0,0), new Vector3(1,1,0),
                new Vector3(0,0,0), new Vector3(1,1,0), new Vector3(0,1,0),
                new Vector3(2,0,0), new Vector3(3,0,0), new Vector3(2,1,0),
                new Vector3(0,0,0), new Vector3(1,0,0), new Vector3(1,1,0),
                new Vector3(.0000005f,0,0), new Vector3(1,0,0), new Vector3(1,1,0)
            };
            Assert.That(source[0] == source[12], Is.True, "The fixture includes near positions that an epsilon comparison would merge.");
            Assert.That(source[0].Equals(source[12]), Is.False);
            mesh = new Mesh { name = "Flat triangle seam fixture" };
            mesh.vertices = source;
            mesh.triangles = Enumerable.Range(0, source.Length).ToArray();
            mesh.uv = Enumerable.Range(0, source.Length).Select(i => new Vector2(i % 3 / 2f, i % 2)).ToArray();
            mesh.normals = Enumerable.Range(0, source.Length).Select(i => i % 2 == 0 ? Vector3.forward : Vector3.back).ToArray();
            mesh.RecalculateBounds();
            for (int i = 0; i < 2; i++)
            {
                var child = new GameObject("Seamed part " + i, typeof(MeshFilter), typeof(MeshRenderer));
                child.transform.SetParent(model.transform, false);
                child.GetComponent<MeshFilter>().sharedMesh = mesh;
            }
            var originalVertices = mesh.vertices; var originalTriangles = mesh.triangles;
            var bounds = FurnitureSelectionBounds.Calculate(model.transform);
            var expected = new List<Vector3>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
            {
                var matrix = model.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (int index in filter.sharedMesh.triangles) expected.Add(matrix.MultiplyPoint3x4(filter.sharedMesh.vertices[index]));
            }
            ui = new GameObject("Cache fixture UI", typeof(RectTransform), typeof(Canvas));
            var canvas = ui.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var target = new GameObject("Selection ink", typeof(RectTransform)).AddComponent<FurnitureSelectionGraphic>();
            target.transform.SetParent(ui.transform, false); target.rectTransform.sizeDelta = new Vector2(390, 844);
            cameraHost = new GameObject("Cache fixture camera");
            var camera = cameraHost.AddComponent<Camera>(); camera.orthographic = true; camera.orthographicSize = 3;
            camera.transform.position = model.transform.TransformPoint(new Vector3(1.5f, .5f, -5));
            camera.transform.LookAt(model.transform.TransformPoint(new Vector3(1.5f, .5f, 0)));
            Canvas.ForceUpdateCanvases(); yield return null;
            target.Show(camera, model.transform, bounds, Color.cyan, 1);
            var cached = Read<Vector3[]>(target, "vertices"); var indices = Read<int[]>(target, "triangles");
            Assert.That(target.SourceVertexCount, Is.EqualTo(30));
            Assert.That(target.CachedVertexCount, Is.EqualTo(8), "Deduplicate exact seams across both MeshFilters, retaining the nearby distinct point.");
            Assert.That(target.CachedTriangleCount, Is.EqualTo(10), "Overlapping triangles remain in the cache.");
            Assert.That(indices.Select(index => cached[index]), Is.EqualTo(expected), "Expanded triangles preserve all exact positions, winding and order.");
            Assert.That(mesh.vertices, Is.EqualTo(originalVertices)); Assert.That(mesh.triangles, Is.EqualTo(originalTriangles));
            Assert.That(FurnitureSelectionBounds.Calculate(model.transform), Is.EqualTo(bounds));
            for (int corner = 0; corner < 8; corner++)
                Assert.That(target.WorldCorner(corner), Is.EqualTo(model.transform.localToWorldMatrix.MultiplyPoint3x4(FurnitureSelectionBounds.Corner(bounds, corner))));
            foreach (float angle in new[] { 0f, 27f, 81f })
            {
                camera.transform.RotateAround(model.transform.TransformPoint(bounds.center), Vector3.up, angle);
                var view = camera.worldToCameraMatrix * model.transform.localToWorldMatrix;
                var projection = new FurnitureSelectionProjection(view, camera.projectionMatrix * view, camera.pixelRect, target.rectTransform, canvas);
                var actual = new FurnitureSilhouetteCoverage(); var reference = new FurnitureSilhouetteCoverage();
                var area = new Rect(-600, -600, 1200, 1200); actual.Reset(area); reference.Reset(area);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    actual.AddTriangle(projection.Local(cached[indices[i]]), projection.Local(cached[indices[i + 1]]), projection.Local(cached[indices[i + 2]]));
                    reference.AddTriangle(projection.Local(expected[i]), projection.Local(expected[i + 1]), projection.Local(expected[i + 2]));
                }
                actual.Trace(); reference.Trace(); Assert.That(actual.Edges, Is.EqualTo(reference.Edges));
            }
            // Camera movement reuses the same arrays; model traversal remains a cache operation.
            target.Show(camera, model.transform, bounds, Color.cyan, 1);
            Assert.That(Read<Vector3[]>(target, "vertices"), Is.SameAs(cached));
            Assert.That(Read<int[]>(target, "triangles"), Is.SameAs(indices));
        }

        static T Read<T>(FurnitureSelectionGraphic target, string name) =>
            (T)typeof(FurnitureSelectionGraphic).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSelectionProjectionTests
    {
        GameObject ui, cameraHost, model;
        RenderTexture texture;

        [TearDown]
        public void TearDown()
        {
            if (cameraHost) Object.DestroyImmediate(cameraHost);
            if (model) Object.DestroyImmediate(model);
            if (ui) Object.DestroyImmediate(ui);
            if (texture) Object.DestroyImmediate(texture);
        }

        [UnityTest]
        public IEnumerator CachedProjectionMatchesUnityAcrossLensViewportAndNearPlane()
        {
            var (camera, canvas, target) = Create();
            model.transform.SetPositionAndRotation(new Vector3(.4f, -.2f, .6f), Quaternion.Euler(11, 23, -7));
            model.transform.localScale = new Vector3(1.3f, .8f, 1.7f);
            target.localRotation = Quaternion.Euler(7, -12, 23);
            target.localScale = new Vector3(.8f, 1.25f, 1);
            canvas.scaleFactor = 1.75f;
            Canvas.ForceUpdateCanvases();
            yield return null;
            texture = new RenderTexture(720, 720, 24);
            foreach (bool renderTarget in new[] { false, true })
            foreach (bool orthographic in new[] { false, true })
            foreach (var pixels in new[] { new Rect(87, 89, 300, 400), new Rect(110, 40, 480, 270) })
            {
                camera.targetTexture = renderTarget ? texture : null;
                camera.orthographic = orthographic;
                camera.orthographicSize = 3.1f;
                camera.pixelRect = pixels;
                camera.aspect = pixels.width / pixels.height;
                camera.ResetProjectionMatrix();
                // Off-axis projection also covers physical-camera/lens-shift XY.
                var lens = camera.projectionMatrix;
                if (orthographic) { lens.m03 += .13f; lens.m13 -= .09f; }
                else { lens.m02 += .13f; lens.m12 -= .09f; }
                camera.projectionMatrix = lens;
                var projection = Projection(camera, canvas, target);
                Assert.That(projection.UsesAffineMapping, Is.True);
                foreach (float depth in new[] { -2f, .02f, camera.nearClipPlane - .0005f, camera.nearClipPlane + .0005f, 1f, 5f })
                foreach (var offset in new[] { new Vector2(-.03f, .04f), new Vector2(.02f, -.01f), Vector2.zero })
                {
                    var world = camera.transform.TransformPoint(new Vector3(offset.x, offset.y, depth));
                    var local = model.transform.InverseTransformPoint(world);
                    var expected = camera.WorldToScreenPoint(model.transform.TransformPoint(local));
                    var actual = projection.Screen(local);
                    AssertCoordinate(actual.x, expected.x, "screen x");
                    AssertCoordinate(actual.y, expected.y, "screen y");
                    Assert.That(actual.z, Is.EqualTo(expected.z).Within(.0001f), "Forward depth and near-plane classification.");
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(target, expected, null, out var expectedUi);
                    var actualUi = projection.Local(local);
                    AssertCoordinate(actualUi.x, expectedUi.x, "Overlay x");
                    AssertCoordinate(actualUi.y, expectedUi.y, "Overlay y");
                }
            }
        }

        [UnityTest]
        public IEnumerator CameraAndWorldSpaceCanvasesRetainNativeScreenMapping()
        {
            var (camera, canvas, target) = Create();
            foreach (var mode in new[] { RenderMode.ScreenSpaceCamera, RenderMode.WorldSpace })
            {
                canvas.renderMode = mode; canvas.worldCamera = camera;
                canvas.planeDistance = 2;
                Canvas.ForceUpdateCanvases();
                yield return null;
                var projection = Projection(camera, canvas, target);
                Assert.That(projection.UsesAffineMapping, Is.False);
                var local = new Vector3(.2f, .1f, .4f);
                var expected = camera.WorldToScreenPoint(model.transform.TransformPoint(local));
                RectTransformUtility.ScreenPointToLocalPointInRectangle(target, expected, camera, out var expectedUi);
                var actualUi = projection.Local(local);
                AssertCoordinate(actualUi.x, expectedUi.x, mode + " x");
                AssertCoordinate(actualUi.y, expectedUi.y, mode + " y");
            }
        }

        [UnityTest]
        public IEnumerator CachedDenseVertexProjectionCostsLessThanNativePerVertexMapping()
        {
            var (camera, canvas, target) = Create();
            Canvas.ForceUpdateCanvases();
            yield return null;
            var projection = Projection(camera, canvas, target);
            const int count = 14296 * 3;
            var points = new Vector3[count];
            for (int i = 0; i < count; i++)
                points[i] = new Vector3((i % 37 - 18) * .03f, (i % 23) * .02f, (i % 31 - 15) * .03f);
            var matrix = model.transform.localToWorldMatrix;
            var cached = new List<double>(); var native = new List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            float checksum = 0;
            // Identical points and UI mapping; neither path renders or reads a GPU.
            // The existing actual-Citrus rebuild fixture retains the 50 ms budget.
            for (int pass = 0; pass < 4; pass++)
            {
                watch.Restart();
                foreach (var point in points) checksum += projection.Local(point).x;
                watch.Stop(); if (pass > 0) cached.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart();
                foreach (var point in points)
                {
                    var screen = camera.WorldToScreenPoint(matrix.MultiplyPoint3x4(point));
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(target, screen, null, out var local);
                    checksum += local.x;
                }
                watch.Stop(); if (pass > 0) native.Add(watch.Elapsed.TotalMilliseconds);
            }
            cached.Sort(); native.Sort();
            Assert.That(float.IsFinite(checksum), Is.True);
            Debug.Log($"OIS selection projection CPU: {count} vertices, cached median {cached[1]:F3} ms, native median {native[1]:F3} ms.");
            Assert.That(cached[1], Is.LessThan(native[1] * .8), "Dense projection must retain a material CPU reduction over the previous native-per-vertex path.");
        }

        (Camera camera, Canvas canvas, RectTransform target) Create()
        {
            cameraHost = new GameObject("Projection fixture camera");
            var camera = cameraHost.AddComponent<Camera>();
            camera.transform.position = new Vector3(3, 2, -5);
            camera.transform.LookAt(new Vector3(.3f, .6f, .2f));
            camera.nearClipPlane = .035f; camera.farClipPlane = 100; camera.fieldOfView = 47;
            ui = new GameObject("Projection fixture UI", typeof(RectTransform), typeof(Canvas));
            var canvas = ui.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var target = new GameObject("Projection target", typeof(RectTransform)).GetComponent<RectTransform>();
            target.SetParent(ui.transform, false); target.sizeDelta = new Vector2(390, 844);
            target.anchoredPosition = new Vector2(17, -26);
            model = new GameObject("Projection fixture model");
            return (camera, canvas, target);
        }

        FurnitureSelectionProjection Projection(Camera camera, Canvas canvas, RectTransform target)
        {
            var localToView = camera.worldToCameraMatrix * model.transform.localToWorldMatrix;
            return new FurnitureSelectionProjection(localToView, camera.projectionMatrix * localToView,
                camera.pixelRect, target, canvas);
        }

        static void AssertCoordinate(float actual, float expected, string label) =>
            Assert.That(actual, Is.EqualTo(expected).Within(.03f + Mathf.Abs(expected) * .00005f), label);
    }
}

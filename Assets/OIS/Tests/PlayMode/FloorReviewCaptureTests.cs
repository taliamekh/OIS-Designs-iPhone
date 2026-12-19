using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Deliberately uses only Phase 9 APIs so the identical harness can capture its baseline.
    public sealed class FloorReviewCaptureTests
    {
        [UnityTest]
        public IEnumerator ExactCatalogueFloorReview()
        {
            string output = Environment.GetEnvironmentVariable("OIS_FLOOR_REVIEW");
            string source = Environment.GetEnvironmentVariable("OIS_FLOOR_FIXTURE");
            if (string.IsNullOrEmpty(output) || string.IsNullOrEmpty(source)) Assert.Ignore("Opt-in floor capture.");
            Directory.CreateDirectory(output);
            string temporary = Path.Combine(Path.GetTempPath(), "ois-floor-review-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            File.Copy(source, Path.Combine(temporary, "room.json"));
            var originalWindow = (Screen.width, Screen.height, Screen.fullScreenMode);
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                project.UseStore(new RoomSaveStore(temporary));
                Assert.That(project.OpenSaved(), Is.True);
                Assert.That(project.State.Width, Is.EqualTo(7.4));
                Assert.That(project.State.Depth, Is.EqualTo(6.8));
                yield return CatalogueImportTests.Until(() => project.ActiveRoom.Furnishings.All(item =>
                    project.FurnitureTransform(item.Id)?.GetComponentInChildren<MeshRenderer>() != null));
                preview.SetView(RoomView.Orbit);
                yield return null;
                preview.enabled = false;
                preview.Overlay.enabled = false;
                preview.Overlay.GetComponent<Canvas>().enabled = false;
                Object.FindAnyObjectByType<RoomInput>().enabled = false;
                Screen.SetResolution(1500, 1100, FullScreenMode.Windowed);
                for (int i = 0; i < 40; i++) yield return null;
                var camera = preview.Camera;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.orthographic = false;
                camera.fieldOfView = 45;
                yield return Capture("floor-room", new Vector3(9, 10, -12), new Vector3(0, .45f, 0));
                camera.fieldOfView = 50;
                yield return Capture("floor-detail", new Vector3(3.4f, 2.8f, -5.2f), new Vector3(0, 0, -1.8f));
                var report = new StringBuilder();
                report.AppendLine($"{Application.unityVersion}; {SystemInfo.operatingSystem}; {SystemInfo.graphicsDeviceName}; {SystemInfo.graphicsDeviceVersion}");
                report.AppendLine("Exact fixture: 7.4 x 6.8 x 2.8 m; camera room eye (9,10,-12), target (0,.45,0), vFOV 45; detail eye (3.4,2.8,-5.2), target (0,0,-1.8), vFOV 50.");
                var root = GameObject.Find("Floor").transform;
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>())
                {
                    var vertices = filter.sharedMesh.vertices.Select(filter.transform.TransformPoint).ToArray();
                    var min = vertices.Aggregate(Vector3.Min);
                    var max = vertices.Aggregate(Vector3.Max);
                    report.AppendLine($"{filter.name}: min={min:F5}, max={max:F5}, vertices={vertices.Length}");
                }
                File.WriteAllText(Path.Combine(output, "floor-geometry.txt"), report.ToString());
                Assert.That(File.ReadAllBytes(Path.Combine(temporary, "room.json")), Is.EqualTo(File.ReadAllBytes(source)));
                project.Close(true);

                IEnumerator Capture(string name, Vector3 eye, Vector3 target)
                {
                    camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));
                    for (int i = 0; i < 8; i++) yield return null;
                    yield return new WaitForEndOfFrame();
                    var pixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                    pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
                    Object.Destroy(pixels);
                }
            }
            finally
            {
                Screen.SetResolution(originalWindow.width, originalWindow.height, originalWindow.fullScreenMode);
                Directory.Delete(temporary, true);
            }
        }
    }
}

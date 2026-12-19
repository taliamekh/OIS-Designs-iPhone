using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class SpatialProfileTests
    {
        [UnityTest, Timeout(360000)]
        public IEnumerator ProfilePinnedSixRoomsAndFortyModels()
        {
            string file = Environment.GetEnvironmentVariable("OIS_SPATIAL_FIXTURE");
            if (string.IsNullOrEmpty(file)) Assert.Ignore("Set OIS_SPATIAL_FIXTURE for the Windows renderer benchmark.");
            byte[] bytes = File.ReadAllBytes(file);
            var floors = HouseFixture.Read(bytes);
            var plans = floors.Select(floor => floor.Plan).ToArray();
            Assert.That(plans.Sum(p => p.Rooms.Count), Is.EqualTo(6));
            Assert.That(plans.Sum(p => p.Rooms.Sum(r => r.Furniture.Count)), Is.EqualTo(40));
            Assert.That(plans.Sum(p => p.Walls().Sum(w => w.Cuts.Count)), Is.EqualTo(5));

            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var camera = preview.Camera;
            preview.enabled = false;
            preview.Overlay.GetComponent<Canvas>().enabled = false;
            Object.FindAnyObjectByType<MeasuredOverlay>().enabled = false;
            Object.FindAnyObjectByType<RoomInput>().enabled = false;
            var original = Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var levels = new[] { original, Object.Instantiate(original.gameObject).GetComponent<MeasuredGeometry>() };
            var target = new Vector3(4.4f, 1.45f, 2.6f);
            // Fixed dimensions make separate fresh-player runs directly comparable.
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            for (int frame = 0; frame < 30; frame++) yield return null;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.orthographic = false;
            camera.fieldOfView = 54;
            var timer = Stopwatch.StartNew();
            Show();
            yield return Ready();
            double readyMs = timer.Elapsed.TotalMilliseconds;
            long peakUnityBytes = Profiler.GetTotalAllocatedMemoryLong();
            long peakPrivateBytes = CatalogueWorkflowTests.PrivateBytes();
            var frameTimes = new List<float>();
            float seconds = int.TryParse(Environment.GetEnvironmentVariable("OIS_PROFILE_SECONDS"), out int requested)
                ? Mathf.Clamp(requested, 2, 300) : 3;
            var start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < seconds)
            {
                float t = Time.realtimeSinceStartup - start;
                float angle = t / 12 * Mathf.PI * 2;
                var focus = target + new Vector3(Mathf.Sin(t / 9) * 1.1f, Mathf.Sin(t / 12) * .65f, Mathf.Cos(t / 11));
                var eye = focus + new Vector3(Mathf.Sin(angle) * 9.5f, 5.5f + 1.2f * Mathf.Cos(angle / 2), Mathf.Cos(angle) * 9.5f);
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye, Vector3.up));
                yield return null;
                frameTimes.Add(Time.unscaledDeltaTime * 1000);
                if (frameTimes.Count % 120 != 0) continue;
                peakUnityBytes = Math.Max(peakUnityBytes, Profiler.GetTotalAllocatedMemoryLong());
                peakPrivateBytes = Math.Max(peakPrivateBytes, CatalogueWorkflowTests.PrivateBytes());
            }

            var afterClose = new List<long>();
            for (int repeat = 0; repeat < 10; repeat++)
            {
                foreach (var geometry in levels) geometry.Hide();
                yield return null;
                Assert.That(FurniturePayload.Shared.ModelCount, Is.Zero);
                afterClose.Add(Profiler.GetTotalAllocatedMemoryLong());
                if (repeat == 9) break;
                Show();
                yield return Ready();
            }
            frameTimes.Sort();
            string text = FormattableString.Invariant(
                $"Fixture 6 rooms, 2 loaded levels, 40 exact items, 5 openings. D3D route {seconds:F0}s, first ready {readyMs:F0} ms, p95 {frameTimes[Mathf.CeilToInt(frameTimes.Count * .95f) - 1]:F2} ms, {frameTimes.Count} frames.") +
                Environment.NewLine + $"{SystemInfo.operatingSystem} | {SystemInfo.processorType} | {SystemInfo.graphicsDeviceName} | {SystemInfo.graphicsDeviceType}" +
                Environment.NewLine + $"Viewport {Screen.width} x {Screen.height}; vSync {QualitySettings.vSyncCount}; target FPS {Application.targetFrameRate}; AA {QualitySettings.antiAliasing}; {SystemInfo.graphicsDeviceVersion}" +
                Environment.NewLine + "Room dimensions W x D x H metres: " + string.Join("; ", plans.SelectMany(plan => plan.Rooms)
                    .Select(room => FormattableString.Invariant($"{room.Id} {room.Interior.Width:F4} x {room.Interior.Depth:F4} x {room.Interior.Height:F4}"))) +
                Environment.NewLine + $"Peak Unity allocated {peakUnityBytes} bytes | peak private {peakPrivateBytes} bytes" +
                Environment.NewLine + $"Unity allocated bytes after each close {string.Join(", ", afterClose)}";
            TestContext.WriteLine(text);
            string output = Environment.GetEnvironmentVariable("OIS_SPATIAL_RESULTS");
            if (!string.IsNullOrEmpty(output)) File.WriteAllText(output, text);

            void Show()
            {
                for (int i = 0; i < levels.Length; i++)
                {
                    var offset = floors[i].Alignment;
                    levels[i].transform.position = Vector3.zero;
                    levels[i].Show(plans[i], plans[i].Rooms[0]);
                    levels[i].SetView(RoomView.Orbit);
                    levels[i].transform.position = MeasuredGeometry.World(offset, floors[i].Elevation);
                }
            }

            IEnumerator Ready() => CatalogueImportTests.Until(() => plans.SelectMany((plan, i) =>
                plan.Rooms.SelectMany(room => room.Furniture.Select(item =>
                    levels[i].FurnitureTransform(item.Id)?.GetComponentInChildren<MeshRenderer>()))).All(renderer => renderer != null));
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Ois.Rooms;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Opt-in, bounded Windows application measurements. No Remote/device latency claim.
    public sealed class LatencyProfileTests : CataloguePreferenceFixture
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo Rows = typeof(MeasuredOverlay).GetField("furnitureRows", Private);
        static readonly MethodInfo UpdateRows = typeof(MeasuredOverlay).GetMethod("UpdateCatalogueRows", Private);
        static readonly MethodInfo UpdateCamera = typeof(RoomPreview).GetMethod("UpdateCamera", Private);
        string folder, unitKey;
        int unit;
        bool hadUnit;

        [SetUp]
        public void CaptureUnit()
        {
            unitKey = MeasuredOverlay.UnitKey;
            hadUnit = PlayerPrefs.HasKey(unitKey);
            unit = PlayerPrefs.GetInt(unitKey);
        }

        [TearDown]
        public void Cleanup()
        {
            if (hadUnit) PlayerPrefs.SetInt(unitKey, unit);
            else PlayerPrefs.DeleteKey(unitKey);
            PlayerPrefs.Save();
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator BoundedWindowsLatencyRoute()
        {
            string destination = Environment.GetEnvironmentVariable("OIS_LATENCY_RESULTS");
            if (string.IsNullOrWhiteSpace(destination)) Assert.Ignore("Set OIS_LATENCY_RESULTS to opt into the bounded latency route.");
            Assert.That(Application.platform, Is.EqualTo(RuntimePlatform.WindowsEditor).Or.EqualTo(RuntimePlatform.WindowsPlayer));
            folder = Path.Combine(Path.GetTempPath(), "ois-latency-" + Guid.NewGuid().ToString("N"));
            PlayerPrefs.DeleteKey(MeasuredOverlay.CataloguePreferenceKey);
            PlayerPrefs.SetInt(unitKey, 0);
            var store = Seed(folder);
            var saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var overlay = preview.Overlay;
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            var report = Conditions();
            var timer = Stopwatch.StartNew();
            yield return PhoneLayoutTests.Press("Open saved room");
            yield return CatalogueImportTests.Until(() => new[] { "chaise", "table", "hutch" }.All(id =>
                project.FurnitureTransform(id)?.GetComponentInChildren<MeshRenderer>() != null));
            report.fixtureOpenReadyMs = timer.Elapsed.TotalMilliseconds;
            Assert.That(FurniturePayload.Shared.ModelCount, Is.EqualTo(3));
            yield return PhoneLayoutTests.Press("3D");
            using var counters = new Counters();
            var phases = new List<Phase>();
            var orbit = new Phase("warmOrbitSyntheticNavigate", 300);
            orbit.Begin();
            for (int i = 0; i < 300; ++i)
            {
                preview.Navigate(new Vector2(4.8f, Mathf.Sin(i * .05f) * .4f), false);
                yield return null;
                orbit.Sample(counters);
            }
            orbit.End(); phases.Add(orbit);
            report.unchangedCamera = Micro(UpdateCamera, preview, 1000);

            timer.Restart();
            yield return PhoneLayoutTests.Press("Furnish");
            var compact = RowAccess.For(overlay);
            yield return Settle(compact, null, counters);
            report.firstCatalogueReadyMs = timer.Elapsed.TotalMilliseconds;
            yield return PhoneLayoutTests.Press("Expand furniture");
            var rows = RowAccess.For(overlay);
            var list = GameObject.Find("Sheet body").GetComponent<ScrollRect>();
            Canvas.ForceUpdateCanvases();
            list.StopMovement(); list.verticalNormalizedPosition = 1;
            yield return Settle(rows, null, counters);
            report.unchangedCatalogue = Micro(UpdateRows, overlay, 2000);
            var idle = new Phase("idleExpandedFurnish", 180);
            idle.Begin();
            for (int i = 0; i < 180; ++i) { yield return null; idle.Sample(counters); }
            idle.End(); phases.Add(idle);

            var snapshots = new List<Snapshot>();
            var observed = new Dictionary<string, string>(StringComparer.Ordinal);
            var forward = new Phase("scrollForwardEightRanges", 300);
            var reverse = new Phase("scrollReverseEightRanges", 300);
            Observe("start", 0);
            forward.Begin();
            for (int step = 1; step <= 8; ++step) yield return Visit("forward", step, forward);
            forward.End(); phases.Add(forward);
            reverse.Begin();
            for (int step = 7; step >= 0; --step) yield return Visit("reverse", step, reverse);
            reverse.End(); phases.Add(reverse);
            report.snapshots = snapshots.ToArray();
            report.uniqueThumbnailIdsObserved = observed.Count;
            report.phases = phases.Select(phase => phase.Result()).ToArray();
            report.profilerMetrics = counters.Descriptions();
            report.finalAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
            report.finalPrivateBytes = CatalogueWorkflowTests.PrivateBytes();
            report.modelCountBeforeExit = FurniturePayload.Shared.ModelCount;
            yield return PhoneLayoutTests.Press("Close Furniture");
            report.thumbnailCountAfterCatalogueExit = FurniturePayload.Shared.ThumbnailCount;
            report.retainedThumbnailCountAfterCatalogueExit = OptionalCount("RetainedThumbnailCount");
            Assert.That(report.thumbnailCountAfterCatalogueExit, Is.Zero);
            yield return PhoneLayoutTests.Press("Projects");
            Assert.That(FurniturePayload.Shared.ModelCount, Is.Zero);
            Assert.That(FurniturePayload.Shared.ThumbnailCount, Is.Zero);
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
            report.screenEnd = Screen.width + "x" + Screen.height;
            string absolute = Path.GetFullPath(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            File.WriteAllText(absolute, JsonUtility.ToJson(report, true));
            TestContext.WriteLine("Bounded Windows latency report: " + absolute);

            IEnumerator Visit(string direction, int step, Phase phase)
            {
                list.StopMovement();
                float range = Mathf.Max(0, list.content.rect.height - list.viewport.rect.height);
                list.verticalNormalizedPosition = range == 0 ? 1 : 1 - Mathf.Clamp(step * 164f, 0, range) / range;
                var settled = Stopwatch.StartNew();
                yield return Settle(rows, phase, counters);
                var snapshot = Observe(direction, step);
                snapshot.readyMs = settled.Elapsed.TotalMilliseconds;
            }

            Snapshot Observe(string direction, int step)
            {
                var snapshot = rows.Snapshot();
                snapshot.direction = direction; snapshot.step = step;
                snapshot.normalizedPosition = list.verticalNormalizedPosition;
                snapshot.offset = list.content.anchoredPosition.y;
                snapshot.modelCount = FurniturePayload.Shared.ModelCount;
                snapshot.thumbnailCount = FurniturePayload.Shared.ThumbnailCount;
                snapshot.retainedThumbnailCount = OptionalCount("RetainedThumbnailCount");
                foreach (var item in snapshot.thumbnails)
                {
                    if (observed.TryGetValue(item.id, out string old) && old != item.textureEntityId)
                        report.revisitedThumbnailInstanceChanges++;
                    observed[item.id] = item.textureEntityId;
                }
                snapshots.Add(snapshot);
                return snapshot;
            }
        }

        static IEnumerator Settle(RowAccess rows, Phase phase, Counters counters)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            do
            {
                yield return null;
                phase?.Sample(counters);
            } while (!rows.Ready() && Time.realtimeSinceStartup < deadline);
            Assert.That(rows.Ready(), Is.True, "Every active nonlegacy thumbnail must finish before advancing the range.");
        }

        static MicroResult Micro(MethodInfo method, object target, int count)
        {
            Assert.That(method, Is.Not.Null);
            var call = (Action)Delegate.CreateDelegate(typeof(Action), target, method);
            call(); // Exclude delegate creation and first-call/JIT work.
            long probeBytes = -1;
            try
            {
                long beforeProbe = GC.GetAllocatedBytesForCurrentThread();
                var probe = new byte[1024];
                probeBytes = GC.GetAllocatedBytesForCurrentThread() - beforeProbe;
                GC.KeepAlive(probe);
            }
            catch (NotSupportedException) { }
            bool supported = probeBytes >= 1024;
            var timer = new Stopwatch();
            long allocated = supported ? GC.GetAllocatedBytesForCurrentThread() : -1;
            timer.Start();
            for (int i = 0; i < count; ++i) call();
            timer.Stop();
            long bytesAfter = supported ? GC.GetAllocatedBytesForCurrentThread() : -1;
            return new MicroResult { method = method.DeclaringType.Name + "." + method.Name,
                calls = count, totalMs = timer.Elapsed.TotalMilliseconds,
                threadAllocationCounterSupported = supported, allocationProbeBytes = probeBytes,
                threadAllocatedBytes = supported ? bytesAfter - allocated : -1 };
        }

        static int OptionalCount(string name) => typeof(FurniturePayload).GetProperty(name, Private)?.GetValue(FurniturePayload.Shared) is int count ? count : -1;

        static Report Conditions() => new()
        {
            sourceSha = Environment.GetEnvironmentVariable("OIS_LATENCY_SOURCE_SHA") ?? "unset",
            scope = "Windows application / synthetic navigation and UI fixture; not physical Remote or native-device latency. Fixture cold means first use in this test, not an OS disk-cache claim. Microbenchmarks are separate repeated same-frame calls.",
            unity = Application.unityVersion, platform = Application.platform.ToString(), editor = Application.isEditor,
            os = SystemInfo.operatingSystem, cpu = SystemInfo.processorType, gpu = SystemInfo.graphicsDeviceName,
            graphicsApi = SystemInfo.graphicsDeviceType.ToString(), screenStart = Screen.width + "x" + Screen.height,
            profile = "390x844 points, top47 bottom34; actual screen preserved",
            focusedAtStart = Application.isFocused, targetFps = Application.targetFrameRate, vSync = QualitySettings.vSyncCount,
            quality = QualitySettings.names[QualitySettings.GetQualityLevel()], antiAliasing = QualitySettings.antiAliasing,
            pipeline = GraphicsSettings.currentRenderPipeline ? GraphicsSettings.currentRenderPipeline.name + " (" + GraphicsSettings.currentRenderPipeline.GetType().Name + ")" : "Built-in",
            catalogueModels = FurnitureAsset.Browse.Count(asset => asset.Entry != null), catalogueLegacy = FurnitureAsset.Browse.Count(asset => asset.Entry == null)
        };

        static RoomSaveStore Seed(string destination)
        {
            var room = new PlanRoom("latency-room", "Latency living room", RoomShape.Rectangle, default, new(7.4, 6.8, 2.8));
            var floor = new FloorPlan(new[] { room })
                .WithFurniture(room.Id, new FurnitureItem("chaise", Asset("chaise-return-sofa"), new(-1.7, 2.37), 0))
                .WithFurniture(room.Id, new FurnitureItem("table", Asset("oval-trestle-coffee"), new(-1.7, .76), 0))
                .WithFurniture(room.Id, new FurnitureItem("hutch", Asset("glass-display-hutch"), new(2.6, 2.7), 0));
            var store = new RoomSaveStore(destination); store.Save(new FloorHistory(floor), 0); return store;
            static string Asset(string name) => FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design." + name).Revision;
        }

        sealed class RowAccess
        {
            readonly IList rows;
            readonly FieldInfo asset, rect, image, index;
            RowAccess(IList rows)
            {
                this.rows = rows;
                Assert.That(rows.Count, Is.GreaterThan(0));
                var type = rows[0].GetType();
                asset = type.GetField("Asset", Private); rect = type.GetField("Rect", Private);
                image = type.GetField("Thumbnail", Private); index = type.GetField("Index", Private);
            }
            internal static RowAccess For(MeasuredOverlay overlay) => new((IList)Rows.GetValue(overlay));
            internal bool Ready()
            {
                int active = 0;
                foreach (var row in rows)
                {
                    if (!((RectTransform)rect.GetValue(row)).gameObject.activeInHierarchy) continue;
                    active++;
                    if (((FurnitureAsset)asset.GetValue(row))?.Entry != null && !((RawImage)image.GetValue(row)).texture) return false;
                }
                return active > 0;
            }
            internal Snapshot Snapshot()
            {
                var values = new List<Thumbnail>();
                foreach (var row in rows)
                {
                    if (!((RectTransform)rect.GetValue(row)).gameObject.activeInHierarchy) continue;
                    var item = (FurnitureAsset)asset.GetValue(row);
                    if (item.Entry == null) continue;
                    var texture = ((RawImage)image.GetValue(row)).texture;
                    values.Add(new Thumbnail { id = item.CatalogueId, revision = item.Revision,
                        index = (int)index.GetValue(row), textureEntityId = texture ? texture.GetEntityId().ToString() : null });
                }
                return new Snapshot { poolCount = rows.Count, thumbnails = values.OrderBy(value => value.index).ToArray() };
            }
        }

        sealed class Counters : IDisposable
        {
            internal const int MetricCount = 7;
            readonly Metric[] metrics = {
                new("GC Allocated In Frame"), new("Main Thread"), new("Render Thread"), new("Draw Calls Count"),
                new("Canvas.BuildBatch"), new("Canvas.SendWillRenderCanvases"), new("GPU Frame Time") };
            internal void Sample(List<double>[] samples)
            {
                for (int i = 0; i < metrics.Length; ++i)
                    if (metrics[i].Available && metrics[i].Recorder.Count > 0) samples[i].Add(metrics[i].Recorder.LastValue);
            }
            internal MetricDescription[] Descriptions() => metrics.Select(metric => new MetricDescription
                { name = metric.Name, category = metric.Category, unit = metric.Unit, available = metric.Available, error = metric.Error }).ToArray();
            public void Dispose() { foreach (var metric in metrics) metric.Dispose(); }
        }

        sealed class Metric : IDisposable
        {
            internal readonly string Name;
            internal string Category;
            internal string Unit => Available ? Recorder.UnitType.ToString() : "unavailable";
            internal ProfilerRecorder Recorder;
            internal string Error;
            internal bool Available => Recorder.Valid;
            internal Metric(string name)
            {
                Name = name;
                try
                {
                    var handles = new List<ProfilerRecorderHandle>();
                    ProfilerRecorderHandle.GetAvailable(handles);
                    foreach (var handle in handles)
                    {
                        var description = ProfilerRecorderHandle.GetDescription(handle);
                        if (!string.Equals(description.Name, name, StringComparison.Ordinal) ||
                            name == "Draw Calls Count" && !description.Category.Equals(ProfilerCategory.Render)) continue;
                        Category = description.Category.Name;
                        Recorder = ProfilerRecorder.StartNew(description.Category, name, 1);
                        break;
                    }
                    if (!Recorder.Valid) Error = "Metric name unavailable on this runner";
                }
                catch (Exception error) { Error = error.GetType().Name + ": " + error.Message; }
            }
            public void Dispose() { if (Recorder.Valid) Recorder.Dispose(); }
        }

        sealed class Phase
        {
            readonly string name;
            readonly List<double> frames;
            readonly List<double>[] metrics;
            readonly int[] collections = new int[3];
            int unfocused;
            internal Phase(string name, int capacity)
            {
                this.name = name; frames = new List<double>(capacity);
                metrics = Enumerable.Range(0, Counters.MetricCount).Select(_ => new List<double>(capacity)).ToArray();
            }
            internal void Begin() { for (int i = 0; i < 3; ++i) collections[i] = GC.CollectionCount(i); }
            internal void Sample(Counters counters)
            {
                frames.Add(Time.unscaledDeltaTime * 1000d); counters.Sample(metrics);
                if (!Application.isFocused) unfocused++;
            }
            internal void End() { for (int i = 0; i < 3; ++i) collections[i] = GC.CollectionCount(i) - collections[i]; }
            internal PhaseResult Result() => new() { name = name, frameMs = Stats.Of(frames), unfocusedFrames = unfocused,
                gcCollectionDeltas = collections, metricSamples = metrics.Select(Stats.Of).ToArray() };
        }

        [Serializable] sealed class Stats
        {
            public int samples;
            public double p50, p95, p99, maximum;
            internal static Stats Of(List<double> values)
            {
                if (values.Count == 0) return new Stats { samples = 0, p50 = -1, p95 = -1, p99 = -1, maximum = -1 };
                var sorted = values.OrderBy(value => value).ToArray();
                return new Stats { samples = sorted.Length, p50 = At(.50), p95 = At(.95), p99 = At(.99), maximum = sorted[^1] };
                double At(double fraction) => sorted[Math.Max(0, (int)Math.Ceiling(sorted.Length * fraction) - 1)];
            }
        }
        [Serializable] sealed class MicroResult
        {
            public string method; public int calls; public double totalMs;
            public bool threadAllocationCounterSupported; public long threadAllocatedBytes, allocationProbeBytes;
        }
        [Serializable] sealed class MetricDescription { public string name, category, unit, error; public bool available; }
        [Serializable] sealed class PhaseResult { public string name; public Stats frameMs; public int unfocusedFrames; public int[] gcCollectionDeltas; public Stats[] metricSamples; }
        [Serializable] sealed class Thumbnail { public string id, revision, textureEntityId; public int index; }
        [Serializable] sealed class Snapshot
        {
            public string direction; public int step, poolCount, modelCount, thumbnailCount, retainedThumbnailCount;
            public float normalizedPosition, offset; public double readyMs; public Thumbnail[] thumbnails;
        }
        [Serializable] sealed class Report
        {
            public string sourceSha, scope, unity, platform, os, cpu, gpu, graphicsApi, screenStart, screenEnd, profile, quality, pipeline;
            public bool editor, focusedAtStart;
            public int targetFps, vSync, antiAliasing, catalogueModels, catalogueLegacy, revisitedThumbnailInstanceChanges,
                uniqueThumbnailIdsObserved, modelCountBeforeExit, thumbnailCountAfterCatalogueExit, retainedThumbnailCountAfterCatalogueExit;
            public double fixtureOpenReadyMs, firstCatalogueReadyMs;
            public long finalAllocatedBytes, finalPrivateBytes;
            public MicroResult unchangedCamera, unchangedCatalogue;
            public MetricDescription[] profilerMetrics; public PhaseResult[] phases; public Snapshot[] snapshots;
        }
    }
}

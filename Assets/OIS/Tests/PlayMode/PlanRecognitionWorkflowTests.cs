#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Recognition;
using Ois.RecognitionFloor;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;
using static PlanAccuracyMatch;

namespace Ois.RoomPreview.Tests
{
    public sealed class PlanRecognitionWorkflowTests
    {
        string home;
        PlanImportSession session;
        Task pending;
        NativeSelection selection;

        [SetUp]
        public void CreateIsolatedStore()
        {
            home = Path.Combine(Path.GetTempPath(), "ois-phase13-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
        }

        [UnityTearDown]
        public IEnumerator RemoveIsolatedStore()
        {
            try
            {
                if (session != null) yield return Complete(session.CloseAsync(pending));
                if (selection?.Workspace != null && Directory.Exists(selection.Workspace))
                {
                    yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                    yield return Until(() => !Directory.Exists(selection.Workspace), "closing the import workspace");
                }
            }
            finally
            {
                session = null;
                pending = null;
                selection = null;
                if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
            }
        }

        [UnityTest]
#if UNITY_EDITOR_WIN
        public IEnumerator ReviewUsesUnityDeviceSimulatorSafeAreas()
        {
            if (Environment.GetEnvironmentVariable("OIS_DEVICE_SIMULATOR") != "1")
                Assert.Ignore("Opt in on a graphical Windows Unity Editor with OIS_DEVICE_SIMULATOR=1.");
            Assert.That(Application.isBatchMode, Is.False);
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.DeviceSimulation.SimulatorWindow")).First(t => t != null);
            var window = UnityEditor.EditorWindow.GetWindow(type);
            window.Show();
            window.Focus();
            yield return null;
            var main = type.GetProperty("main")?.GetValue(window);
            Assert.That(main, Is.Not.Null, "The pinned Unity Device Simulator must initialize.");
            var runtime = main.GetType();
            Array devices = (Array)runtime.GetProperty("devices").GetValue(main);
            var profiles = new Dictionary<string, int>();
            for (int i = 0; i < devices.Length; i++)
            {
                object asset = devices.GetValue(i);
                const System.Reflection.BindingFlags member = System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                object info = asset.GetType().GetProperty("deviceInfo", member)?.GetValue(asset)
                    ?? asset.GetType().GetField("deviceInfo", member)?.GetValue(asset);
                if (info != null) profiles[(string)info.GetType().GetField("friendlyName").GetValue(info)] = i;
            }
            var index = runtime.GetProperty("deviceIndex");
            var jpeg = ReadFixtures()["11-jpeg-double-line"];
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = null;
            selection = new NativeSelection(jpeg.Path);
            overlay.StartPlanImport(selection);
            yield return Until(() => GameObject.Find("Review level 1"), "staging the Device Simulator fixture");
            yield return PhoneLayoutTests.Press("Review level 1");
            yield return Until(() => GameObject.Find("Known span"), "loading the Device Simulator raster");
            yield return PhoneLayoutTests.Press("Known span");
            var field = GameObject.Find("Measurement").GetComponent<TMP_InputField>();
            field.text = "8.70";
            var deviceScreen = typeof(UnityEngine.Device.Screen);
            var orientation = deviceScreen.GetProperty("orientation");
            foreach (var (name, android, rotate) in new[]
            {
                ("Apple iPhone 13 (OIS)", false, true),
                ("Apple iPhone 13 mini (OIS)", false, false),
                ("Apple iPhone SE (2nd generation)", false, false),
                ("Apple iPhone 13 Pro Max", false, false),
                ("Apple iPhone 15 Pro (OIS)", false, true),
                ("Apple iPhone XR", false, false),
                ("Apple iPhone 8", false, false),
                ("Apple iPad Air (4th generation)", false, true),
                ("Apple iPad Pro 11", false, true),
                ("Apple iPad Mini 4", false, true),
                ("Samsung Galaxy Tab S9 11-inch (OIS layout)", true, true)
            })
            {
                Assert.That(profiles.ContainsKey(name), Is.True, name);
                index.SetValue(main, profiles[name]);
                foreach (var expected in rotate ? new[] { ScreenOrientation.Portrait, ScreenOrientation.LandscapeLeft }
                             : new[] { ScreenOrientation.Portrait })
                {
                    orientation.SetValue(null, expected);
                    window.Repaint();
                    for (int i = 0; i < 5; i++) yield return null;
                    Assert.That(UnityEngine.Device.Screen.orientation, Is.EqualTo(expected), name);
                    Assert.That(UnityEngine.Device.Application.platform,
                        Is.EqualTo(android ? RuntimePlatform.Android : RuntimePlatform.IPhonePlayer), name);
                    var area = UnityEngine.Device.Screen.safeArea;
                    Assert.That(area.width, Is.GreaterThan(0), name);
                    Assert.That(overlay.SceneScale, Is.GreaterThanOrEqualTo(1), name);
                    Assert.That(GameObject.Find("Measurement").GetComponent<TMP_InputField>(), Is.SameAs(field));
                    Assert.That(field.text, Is.EqualTo("8.70"));
                    foreach (string key in new[] { "Align page", "Fit", "2×", "4×", "Known span", "Set length" })
                        PhoneLayoutTests.CheckTarget(GameObject.Find(key).GetComponent<Button>());
                    PhoneLayoutTests.CheckTarget(field);
                    var cutouts = UnityEngine.Device.Screen.cutouts;
                    var target = PhoneLayoutTests.BoundsInWindow(field.transform);
                    Assert.That(cutouts.Any(cutout => cutout.Overlaps(target)), Is.False, name);
                    Debug.Log($"Phase 14 Device Simulator: {name} {expected}, {UnityEngine.Device.Screen.width}×" +
                        $"{UnityEngine.Device.Screen.height}, safe {area}, cutouts {cutouts.Length}.");
                }
            }
            yield return PhoneLayoutTests.Press("Back");
            yield return PhoneLayoutTests.Press("Back");
            yield return Until(() => !Directory.Exists(selection.Workspace), "cleaning the Simulator import");
        }

        [UnityTest]
#endif
        public IEnumerator ProductionPreviewAndRecognitionMeetHeldOutWindowsTargets()
        {
            string manifest = FixtureManifest();
            var json = JObject.Parse(File.ReadAllText(manifest));
            var elapsed = new List<double>();
            long highestSampledPrivateIncrease = 0;
            var totals = new Dictionary<string, int[]>();
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var doc in json["documents"])
            {
                string group = (string)doc["group"];
                if (group == "invalid") continue; // The provider suite independently tests rejection.
                string path = Path.Combine(Path.GetDirectoryName(manifest), (string)doc["path"]);
                selection = new NativeSelection(path);
                session = new PlanImportSession(home, selection);
                yield return Complete(pending = session.OpenAsync());
                Assert.That(session.Errors, Is.Empty, path);
                foreach (var label in doc["pages"])
                {
                    var normal = label["normalization"];
                    string mode = (string)normal["mode"];
                    if (mode != "identity" && !(mode == "pdfCropRotation" && (int)normal["pdfRotationDegrees"] == 0))
                        continue; // Rectified and rotated sources have separate correction coverage.
                    var page = session.Pages.Single(p => p.PageIndex == (int)label["index"]);
                    Assert.That(page.PreviewError, Is.Null, path);
                    process.Refresh();
                    long baseline = process.PrivateMemorySize64, peak = baseline;
                    var timer = Stopwatch.StartNew();
                    pending = session.PrepareAsync(page);
                    while (!pending.IsCompleted)
                    {
                        process.Refresh();
                        peak = Math.Max(peak, process.PrivateMemorySize64);
                        Assert.That(timer.Elapsed.TotalSeconds, Is.LessThan(30), path);
                        yield return null;
                    }
                    pending.GetAwaiter().GetResult();
                    var preview = PlanRaster.Read(page.RasterPath, PlanImportLimits.MaxSide, readable: false);
                    try
                    {
                        Assert.That(Math.Max(preview.width, preview.height), Is.LessThanOrEqualTo(PlanImportLimits.MaxSide));
                        elapsed.Add(timer.Elapsed.TotalMilliseconds);
                        process.Refresh();
                        peak = Math.Max(peak, process.PrivateMemorySize64);
                        highestSampledPrivateIncrease = Math.Max(highestSampledPrivateIncrease, peak - baseline);
                    }
                    finally { Object.Destroy(preview); }
                    if ((string)label["role"] != "floor") continue;
                    if (!page.Selected) Assert.That(session.Toggle(page), Is.Null);
                    var sheet = new FixturePage(label);
                    Assert.That(page.Calibrate(sheet.Span("primary", page.Width, page.Height)), Is.Null, path);
                    Assert.That(page.Verify(sheet.Span("check", page.Width, page.Height)), Is.Null, path);
                    page.SetOrigin(sheet.Origin(page.Width, page.Height));
                    yield return Complete(pending = session.RecognizeAsync(page));
                    var proposal = page.Recognition.Result;
                    Debug.Log("Native recognition candidates " + page.DisplayName + ": " +
                        string.Join(" | ", page.Recognition.Diagnostics));
                    RecordCandidateDiagnostics(page);
                    Assert.That(proposal.Rooms.Count, Is.EqualTo(sheet.ExpectedRooms), path);
                    var walls = proposal.Walls.Select(wall => new Segment(wall.Start, wall.End)).ToArray();
                    var openings = proposal.Openings.Where(opening => opening.Kind != ProposedOpeningKind.Unclassified)
                        .Select(opening => new Segment(opening.Start, opening.End,
                            opening.Kind == ProposedOpeningKind.Door ? "door" : "window")).ToArray();
                    var expectedWalls = ReadSegments(label["walls"]);
                    var expectedOpenings = ReadSegments(label["openings"]);
                    double Limit(string name) => (double)json["tolerances"][name];
                    string bucket = page.Kind == PlanFileKind.Pdf ? group : "PNG/JPEG";
                    if (!totals.TryGetValue(bucket, out var n)) totals[bucket] = n = new int[8];
                    n[0]++;
                    n[1] += walls.Count(wall => Covered(wall, expectedWalls, Limit));
                    n[2] += walls.Length;
                    n[3] += expectedWalls.Count(wall => Covered(wall, walls, Limit));
                    n[4] += expectedWalls.Length;
                    n[5] += MatchOpenings(openings, expectedOpenings, Limit);
                    n[6] += openings.Length;
                    n[7] += expectedOpenings.Length;
                }
                yield return Complete(session.CloseAsync(pending));
                session = null;
                pending = null;
            }
            Assert.That(totals.Keys, Is.EquivalentTo(new[] { "vector", "raster", "PNG/JPEG" }));
            Assert.That(elapsed.Count, Is.EqualTo(15));
            elapsed.Sort();
            double p95 = elapsed[(int)Math.Ceiling(.95 * elapsed.Count) - 1];
            Debug.Log($"Phase 14 final Windows: {elapsed.Count} previews, p95 {p95:F1} ms from staged bytes " +
                $"through preview upload; max per-preview increase in sampled process private bytes " +
                $"{highestSampledPrivateIncrease / 1048576.0:F1} MiB.");
            Assert.That(p95, Is.LessThanOrEqualTo(3000));
            Assert.That(highestSampledPrivateIncrease, Is.LessThanOrEqualTo(128 * 1024 * 1024L));
            foreach (var (group, n) in totals)
            {
                int suggested = n[6], truth = n[7];
                Debug.Log($"Phase 14 {group}: {n[0]} floors with verified scale and exact room count; " +
                    $"wall precision {n[1]}/{n[2]} recall {n[3]}/{n[4]}; opening precision {n[5]}/{suggested} recall {n[5]}/{truth}.");
                Assert.That(n[1] / (double)n[2], Is.GreaterThanOrEqualTo(.90), group);
                Assert.That(n[3] / (double)n[4], Is.GreaterThanOrEqualTo(.80), group);
                Assert.That(n[5] / (double)suggested, Is.GreaterThanOrEqualTo(.85), group);
                Assert.That(n[5] / (double)truth, Is.GreaterThanOrEqualTo(.75), group);
            }

            static Segment[] ReadSegments(JToken items) => items.Select(item => new Segment(
                Point(item["start"]), Point(item["end"]), (string)item["kind"])).ToArray();
            static PlanCoordinate Point(JToken coordinate) => new((double)coordinate[0], (double)coordinate[1]);
        }

        [UnityTest]
        public IEnumerator MixedNativeBatchReviewsAndSavesPdfAndPngFloors()
        {
            var fixtures = ReadFixtures();
            var pdf = fixtures["04-vector-multipage"];
            var png = fixtures["10-png-filled"];
            var jpeg = fixtures["11-jpeg-double-line"];
            var locked = fixtures["20-locked"];
            string copy = Path.Combine(home, "99-identical-backup.pdf");
            File.Copy(pdf.Path, copy);
            string[] originals = { pdf.Path, png.Path, jpeg.Path, locked.Path, copy };
            var sourceBytes = originals.Select(File.ReadAllBytes).ToArray();

            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var previous = SeedPreviousProject(project);
            selection = new NativeSelection(jpeg.Path, copy, pdf.Path, locked.Path, png.Path, pdf.Path);
            session = new PlanImportSession(home, selection);
            var timer = Stopwatch.StartNew();
            yield return Complete(pending = session.OpenAsync());
            Debug.Log($"Phase 13 native batch staged and reviewed {session.Pages.Count} pages in {timer.ElapsedMilliseconds} ms.");
            Assert.That(session.Errors.Single(), Does.Contain(Path.GetFileName(locked.Path)));

            var pdfPages = session.Pages.Where(page => page.DisplayName == Path.GetFileName(pdf.Path)).ToArray();
            Assert.That(pdfPages.Select(page => page.PageIndex), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(pdfPages.Select(page => page.DocumentId).Distinct().Count(), Is.EqualTo(1));
            var duplicates = session.Pages.Where(page => page.DisplayName == Path.GetFileName(copy)).ToArray();
            Assert.That(duplicates.Select(page => page.PageIndex), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(duplicates.All(page => page.Flags.HasFlag(PlanReviewFlags.DuplicatePage) && !page.Selected), Is.True);
            Assert.That(pdfPages[3].Flags.HasFlag(PlanReviewFlags.DuplicatePage), Is.False,
                "The marked archive page differs from the original upper sheet and remains available for review.");

            var lower = pdfPages[2];
            var upper = session.Pages.Single(page => page.DisplayName == Path.GetFileName(png.Path));
            var picture = session.Pages.Single(page => page.DisplayName == Path.GetFileName(jpeg.Path));
            Assert.That(new[] { lower.Kind, upper.Kind, picture.Kind },
                Is.EqualTo(new[] { PlanFileKind.Pdf, PlanFileKind.Png, PlanFileKind.Jpeg }));
            Assert.That(session.Assigned, Is.Empty, "The mixed upload has no trustworthy floor order.");
            Assert.That(lower.Flags.HasFlag(PlanReviewFlags.AmbiguousLevelOrder), Is.True);
            foreach (var (page, document) in new[] { (lower, pdf), (upper, png), (picture, jpeg) })
            {
                Assert.That(page.SourcePath, Is.Not.EqualTo(document.Path));
                Assert.That(Path.GetDirectoryName(page.SourcePath), Is.EqualTo(selection.Workspace));
                Assert.That(File.ReadAllBytes(page.SourcePath), Is.EqualTo(File.ReadAllBytes(document.Path)));
                Assert.That(File.Exists(page.ThumbnailPath), Is.True);
            }

            Assert.That(session.Toggle(upper), Is.Null);
            Assert.That(session.Toggle(lower), Is.Null);
            session.Move(1, -1);
            Assert.That(session.Assigned, Is.EqualTo(new[] { lower, upper }));
            lower.Name = "Ground rooms";
            upper.Name = "Upper rooms";

            foreach (var page in session.Assigned)
            {
                var sheet = (page.Kind == PlanFileKind.Pdf ? pdf : png).Page(page.PageIndex);
                yield return FindProposal(page, sheet);
                var review = page.Recognition;
                Assert.That(review.Build.Error, Is.Null);
                CheckOpeningKinds(review.Build.Floor.Openings);
                Assert.That(page.Rooms, Is.Empty, "Review leaves the editable floor empty until accepted.");
                Assert.That(page.Openings, Is.Empty);
                Assert.That(project.ImportedHouses(), Is.Empty);
                Assert.That(project.IsOpen, Is.False);

                int window = review.Build.Openings.First(item => item.Status == OpeningReviewStatus.Ready &&
                    item.Decision == OpeningDecision.Window).Index;
                review.SetOpening(window, OpeningDecision.Pending);
                Assert.That(page.AcceptRecognition(), Does.Contain("undecided"));
                Assert.That(page.Rooms, Is.Empty);
                review.SetOpening(window, OpeningDecision.Window);
                Assert.That(review.SetCeiling(2.65), Is.True);
                Assert.That(page.AcceptRecognition(), Is.Null);
                CheckOpeningKinds(page.Openings);
            }
            Assert.That(session.Validate(), Is.Null);
            Assert.That(project.ImportedHouses(), Is.Empty, "Accepting each page still leaves the house in review.");

            string offline = upper.RasterPath + ".interrupted";
            File.Move(upper.RasterPath, offline);
            Assert.That(project.CreateImportedHouse(session.Assigned), Is.False);
            Assert.That(project.IsOpen, Is.False);
            Assert.That(project.ImportedHouses(), Is.Empty);
            Assert.That(Directory.GetDirectories(Path.Combine(home, "projects")).Select(Path.GetFileName),
                Is.EqualTo(new[] { "p-existing-design" }),
                "A failure while saving the second page cannot leave a partial project slot.");
            File.Move(offline, upper.RasterPath);

            Assert.That(project.CreateImportedHouse(session.Assigned), Is.True, project.Status);
            Assert.That(project.IsImportedHouse && !project.Dirty && !project.CanUndo, Is.True);
            Assert.That(project.Levels.Select(level => level.Name), Is.EqualTo(new[] { "Ground rooms", "Upper rooms" }));
            Assert.That(project.Levels.Select(level => level.SourceTag), Is.EqualTo(new[] { lower.Id, upper.Id }));
            Assert.That(project.Levels[1].Elevation, Is.EqualTo(2.80).Within(.001));
            string id = project.ImportedHouses().Single().Id;
            var store = project.HomeStore.ForProject(id);
            var committed = store.Load();
            Assert.That(committed.Revision, Is.EqualTo(1), "The entire import is committed in one save revision.");
            Assert.That(committed.Levels.Count, Is.EqualTo(2));
            Assert.That(Directory.GetFiles(store.ReferenceDirectory).Length, Is.EqualTo(4));
            CheckReference(store, lower, 0, "pdf-page-raster-v1");
            CheckReference(store, upper, 1, "image-raster-v1");
            yield return Complete(session.CloseAsync(pending));
            session = null;
            Assert.That(Directory.Exists(selection.Workspace), Is.False);

            var door = project.Floor.Openings.First(opening => opening.Kind == OpeningKind.Doorway);
            var windowOpening = project.Floor.Openings.First(opening => opening.Kind == OpeningKind.Window);
            EditOpening(project, door, door.Sill);
            EditOpening(project, windowOpening, .84);
            Assert.That(project.SelectLevel(upper.Id), Is.True);
            var room = project.Floor.Rooms.First(item => item.FitsBench(item.Center, 0));
            Assert.That(project.SelectRoom(room.Id), Is.True);
            Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut).WithBench(0, 0, 0)), Is.True, project.Status);
            Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(1));
            project.Undo(false);
            Assert.That(project.ActiveRoom.Furnishings, Is.Empty);
            project.Undo(true);
            Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(1));
            Assert.That(project.EditLevel(upper.Name, 3.04, new PlanPoint(.24, -.18)), Is.True);
            Assert.That(project.Save(), Is.True, project.Status);
            Assert.That(project.Close(), Is.True);
            Assert.That(project.OpenSaved(store), Is.True, project.Status);
            Assert.That(project.ActiveLevel.Id, Is.EqualTo(upper.Id));
            Assert.That(project.ActiveLevel.Elevation, Is.EqualTo(3.04));
            Assert.That(project.ActiveLevel.Alignment.X, Is.EqualTo(.24));
            Assert.That(project.SelectRoom(room.Id), Is.True);
            Assert.That(project.ActiveRoom.Furnishings.Count(), Is.EqualTo(1));
            Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
            Assert.That(project.SelectLevel(lower.Id), Is.True);
            Assert.That(project.Floor.Openings.Single(opening => opening.Id == door.Id).Width,
                Is.EqualTo(door.Width - .03).Within(1e-9));
            Assert.That(project.Floor.Openings.Single(opening => opening.Id == windowOpening.Id).Sill, Is.EqualTo(.84));
            CheckReference(store, lower, 0, "pdf-page-raster-v1");
            CheckReference(store, upper, 1, "image-raster-v1");
            CheckPreviousProject(previous);
            for (int i = 0; i < originals.Length; i++)
                Assert.That(File.ReadAllBytes(originals[i]), Is.EqualTo(sourceBytes[i]), originals[i]);
            Assert.That(project.Close(), Is.True);
        }

        [UnityTest]
        public IEnumerator EmbeddedLabelsOrderAndCommitBothFloorsOfOneNativePdf()
        {
            var pdf = ReadFixtures()["04-vector-multipage"];
            string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(pdf.Path), "..", "acceptance", "river-row-labeled.pdf"));
            Assert.That(File.Exists(path), Is.True, "Regenerate the Phase 13 fixtures to include river-row-labeled.pdf.");
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(new RoomSaveStore(home));

            selection = new NativeSelection(path);
            session = new PlanImportSession(home, selection);
            yield return Complete(pending = session.OpenAsync());
            Assert.That(session.Errors, Is.Empty);
            Assert.That(session.Pages.Select(page => page.PageLabel),
                Is.EqualTo(new[] { "Cover Sheet", "Upper Floor Plan", "Ground Floor Plan" }));
            Assert.That(session.Pages[0].Flags.HasFlag(PlanReviewFlags.ExplicitNonFloorPage), Is.True);
            Assert.That(session.Pages[0].Selected, Is.False);
            Assert.That(session.Assigned.Select(page => page.PageIndex), Is.EqualTo(new[] { 2, 1 }));
            Assert.That(session.Assigned.Select(page => page.Name), Is.EqualTo(new[] { "Ground floor", "Upper floor" }));
            Assert.That(session.Assigned.Select(page => page.DocumentId).Distinct().Count(), Is.EqualTo(1));
            foreach (var page in session.Assigned)
            {
                yield return FindProposal(page, pdf.Page(page.PageIndex));
                Assert.That(page.AcceptRecognition(), Is.Null);
                CheckOpeningKinds(page.Openings);
            }

            Assert.That(project.CreateImportedHouse(session.Assigned), Is.True, project.Status);
            var store = project.HomeStore.ForProject(project.ImportedHouses().Single().Id);
            Assert.That(store.Load().Revision, Is.EqualTo(1));
            Assert.That(project.Levels.Select(level => level.Name), Is.EqualTo(new[] { "Ground floor", "Upper floor" }));
            for (int i = 0; i < 2; i++) CheckReference(store, session.Assigned[i], i, "pdf-page-raster-v1");
            Assert.That(project.Close(), Is.True);
        }

        [UnityTest]
        public IEnumerator InformativeFilenamesOrderTwoSeparateNativePdfFloors()
        {
            var fixtures = ReadFixtures();
            var basement = fixtures["05-vector-split-basement"];
            var ground = fixtures["06-scan-split-upper"];
            string firstAlphabetically = Path.Combine(home, "A - Ground floor plan.pdf");
            string secondAlphabetically = Path.Combine(home, "Z - Basement floor plan.pdf");
            File.Copy(ground.Path, firstAlphabetically);
            File.Copy(basement.Path, secondAlphabetically);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(new RoomSaveStore(home));

            selection = new NativeSelection(firstAlphabetically, secondAlphabetically);
            session = new PlanImportSession(home, selection);
            yield return Complete(pending = session.OpenAsync());
            Assert.That(session.Errors, Is.Empty);
            Assert.That(session.Pages.Select(page => page.DisplayName),
                Is.EqualTo(new[] { Path.GetFileName(firstAlphabetically), Path.GetFileName(secondAlphabetically) }));
            Assert.That(session.Assigned.Select(page => page.DisplayName),
                Is.EqualTo(new[] { Path.GetFileName(secondAlphabetically), Path.GetFileName(firstAlphabetically) }));
            Assert.That(session.Assigned.Select(page => page.Name), Is.EqualTo(new[] { "Basement", "Ground floor" }));
            Assert.That(session.Assigned.Select(page => page.DocumentId).Distinct().Count(), Is.EqualTo(2));

            for (int i = 0; i < session.Assigned.Count; i++)
            {
                var page = session.Assigned[i];
                yield return FindProposal(page, (i == 0 ? basement : ground).Page(0));
                Assert.That(page.AcceptRecognition(), Is.Null);
                CheckOpeningKinds(page.Openings);
            }

            Assert.That(project.CreateImportedHouse(session.Assigned), Is.True, project.Status);
            var store = project.HomeStore.ForProject(project.ImportedHouses().Single().Id);
            Assert.That(project.Close(), Is.True);
            Assert.That(project.OpenSaved(store), Is.True, project.Status);
            Assert.That(project.Levels.Select(level => level.Name), Is.EqualTo(new[] { "Basement", "Ground floor" }));
            Assert.That(project.Levels.Select(level => level.Plan.Rooms.Count),
                Is.EqualTo(new[] { basement.Page(0).ExpectedRooms, ground.Page(0).ExpectedRooms }));
            for (int i = 0; i < 2; i++) CheckReference(store, session.Assigned[i], i, "pdf-page-raster-v1");
            Assert.That(project.Close(), Is.True);
        }

        [UnityTest]
        public IEnumerator PerspectiveJpegRectifiesAndRecognizesVerifiedRooms()
        {
            var photo = ReadFixtures()["16-photo-perspective"];
            var sheet = photo.Page(0);
            selection = new NativeSelection(photo.Path);
            session = new PlanImportSession(home, selection);
            yield return Complete(pending = session.OpenAsync());
            Assert.That(session.Errors, Is.Empty);
            var page = session.Assigned.Single();
            Assert.That(page.Kind, Is.EqualTo(PlanFileKind.Jpeg));
            yield return Complete(pending = session.PrepareAsync(page));
            Assert.That((page.Width, page.Height), Is.EqualTo(sheet.UprightSize));

            var corners = sheet.NormalizedCorners();
            var timer = Stopwatch.StartNew();
            yield return Complete(pending = session.CorrectAsync(page, 0, corners, sheet.PaperAspect));
            Debug.Log($"Phase 13 perspective rectification completed in {timer.ElapsedMilliseconds} ms.");
            Assert.That(page.Quad, Is.EqualTo(corners));
            Assert.That(page.Flags.HasFlag(PlanReviewFlags.Rectified), Is.True);
            Assert.That(page.Width / (double)page.Height, Is.EqualTo(sheet.PaperAspect).Within(.005));

            yield return FindProposal(page, sheet);
            var review = page.Recognition;
            foreach (var opening in review.Build.Openings.Where(item => item.Status is OpeningReviewStatus.Pending or OpeningReviewStatus.Unsupported))
                review.SetOpening(opening.Index, OpeningDecision.Omit);
            Assert.That(page.AcceptRecognition(), Is.Null);
            Assert.That(page.EditableFloor().Rooms.Count, Is.EqualTo(sheet.ExpectedRooms));
            Assert.That(page.EditableFloor().Validate(), Is.Null);
        }

        [UnityTest]
        public IEnumerator PinchKeepsCalibrationStableAndActionsReachableAcrossPhoneAndTabletWidths()
        {
            var jpeg = ReadFixtures()["11-jpeg-double-line"];
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            selection = new NativeSelection(jpeg.Path);
            overlay.StartPlanImport(selection);
            yield return Until(() => GameObject.Find("Review level 1"), "loading the source page");
            yield return PhoneLayoutTests.Press("Review level 1");
            yield return Until(() => GameObject.Find("Known span"), "loading the source raster");
            yield return PhoneLayoutTests.Press("Known span");
            var surface = Object.FindAnyObjectByType<PlanImportPreview>();
            var scroll = surface.GetComponentInParent<ScrollRect>();
            Canvas.ForceUpdateCanvases();
            PhoneLayout.Reveal(scroll, surface.rectTransform);
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            var center = PhoneLayoutTests.BoundsInWindow(surface.transform).center;
            float scale = overlay.SceneScale;
            var settings = InputSystem.settings;
            var oldBackground = Application.runInBackground;
            var oldUpdate = settings.updateMode;
            var oldBehavior = settings.backgroundBehavior;
#if UNITY_EDITOR
            var oldFocus = settings.editorInputBehaviorInPlayMode;
#endif
            Touchscreen touch = null;
            try
            {
                Application.runInBackground = true;
                settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
                touch = InputSystem.AddDevice<Touchscreen>();
                yield return null;
                foreach (float offset in new[] { -40f, 40f })
                {
                    var point = center + Vector2.right * offset * scale;
                    var hits = new List<RaycastResult>();
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
                    Assert.That(hits.FirstOrDefault().gameObject, Is.SameAs(surface.gameObject),
                        $"Pinch start {point}, hits {string.Join(", ", hits.Select(h => h.gameObject.name))}");
                }
                Send(1, UnityEngine.InputSystem.TouchPhase.Began, -40);
                Send(2, UnityEngine.InputSystem.TouchPhase.Began, 40);
                yield return null;
                yield return null;
                Send(1, UnityEngine.InputSystem.TouchPhase.Moved, -76);
                Send(2, UnityEngine.InputSystem.TouchPhase.Moved, 76);
                yield return null;
                yield return null;
                Assert.That(surface.Viewport.scale, Is.EqualTo(1.9f).Within(.03f));
                Send(2, UnityEngine.InputSystem.TouchPhase.Ended, 76);
                yield return null;
                yield return null;
                var stopped = surface.Viewport;
                Send(1, UnityEngine.InputSystem.TouchPhase.Moved, -28);
                yield return null;
                yield return null;
                Assert.That(surface.Viewport, Is.EqualTo(stopped));
                Send(1, UnityEngine.InputSystem.TouchPhase.Ended, -28);
                yield return null;
                yield return null;
            }
            finally
            {
                if (touch?.added == true) InputSystem.RemoveDevice(touch);
                settings.updateMode = oldUpdate;
                settings.backgroundBehavior = oldBehavior;
#if UNITY_EDITOR
                settings.editorInputBehaviorInPlayMode = oldFocus;
#endif
                Application.runInBackground = oldBackground;
            }
            var field = GameObject.Find("Measurement").GetComponent<TMP_InputField>();
            field.text = "8.5";
            yield return PhoneLayoutTests.Press("Set length");
            Assert.That(TextContains("Tap two endpoints"), Is.True, "Neither gesture finger placed a mark.");
            yield return PhoneLayoutTests.Press("Known span");
            surface = Object.FindAnyObjectByType<PlanImportPreview>();
            Assert.That(surface.Viewport.scale, Is.EqualTo(1.9f).Within(.03f), "Rebuilding controls retains the preview zoom.");
            field = GameObject.Find("Measurement").GetComponent<TMP_InputField>();
            field.text = "8.5";
            foreach (var profile in new[]
            {
                new PhoneLayout.Profile(320, 568, 0, 0),
                new PhoneLayout.Profile(375, 667, 0, 0),
                new PhoneLayout.Profile(375, 812, 50, 34),
                new PhoneLayout.Profile(390, 844, 47, 34),
                new PhoneLayout.Profile(393, 852, 59, 34),
                new PhoneLayout.Profile(428, 926, 47, 34),
                new PhoneLayout.Profile(844, 390, 0, 21, 47, 47),
                new PhoneLayout.Profile(820, 1180, 24, 20),
                new PhoneLayout.Profile(1180, 820, 24, 20),
                new PhoneLayout.Profile(507, 820, 24, 20),
                new PhoneLayout.Profile(800, 1280, 24, 24),
                new PhoneLayout.Profile(1280, 800, 24, 24)
            })
            {
                overlay.PreviewProfile = profile;
                yield return null;
                yield return null;
                Assert.That(GameObject.Find("Measurement").GetComponent<TMP_InputField>(), Is.SameAs(field));
                Assert.That(field.text, Is.EqualTo("8.5"), "Changing the window must keep the in-progress length.");
                foreach (string name in new[] { "Fit", "2×", "4×", "Known span", "Set length", "Align page" })
                    PhoneLayoutTests.CheckTarget(GameObject.Find(name).GetComponent<Button>());
                PhoneLayoutTests.CheckTarget(field);
            }
            yield return PhoneLayoutTests.Press("Fit");
            Assert.That(surface.Viewport, Is.EqualTo((1f, Vector2.zero)));
            yield return PhoneLayoutTests.Press("Back");
            yield return PhoneLayoutTests.Press("Back");
            yield return Until(() => !Directory.Exists(selection.Workspace), "cleaning canceled import files");

            void Send(int id, UnityEngine.InputSystem.TouchPhase phase, float offset) =>
                InputSystem.QueueStateEvent(touch, new TouchState
                { touchId = id, phase = phase, position = center + Vector2.right * offset * scale });
        }

        [Test]
        public void PdfPreviewAcceptsOnlyBoundedProportionalDpiReduction()
        {
            Assert.That(WindowsPlanNative.MatchesPreview(2048, 1365, 1843, 1229, 2), Is.True);
            Assert.That(WindowsPlanNative.MatchesPreview(2048, 1365, 1843, 1229, 0), Is.False);
            Assert.That(WindowsPlanNative.MatchesPreview(2048, 1365, 1843, 1365, 2), Is.False);
            Assert.That(WindowsPlanNative.MatchesPreview(2048, 1365, 300, 200, 2), Is.False);
        }

        [UnityTest]
        public IEnumerator CottagePdfConfirmsDimensionsBeforeReviewAndCreation()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "FloorPlanFixtures",
                "fixtures", "01-vector-cottage.pdf"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(new RoomSaveStore(home));
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            selection = new NativeSelection(path);
            overlay.StartPlanImport(selection);
            yield return Until(() => GameObject.Find("Auto-detect rooms"), "loading the cottage PDF");
            yield return PhoneLayoutTests.Press("Auto-detect rooms");
            yield return Until(() => GameObject.Find("Known span"), "reading dimension labels");
            var dimensions = Object.FindAnyObjectByType<PlanImportPreview>().Dimensions;
            Assert.That(dimensions, Is.Not.Null);
            Assert.That(dimensions.Horizontal.Metres, Is.EqualTo(9.4).Within(.001));
            Assert.That(dimensions.Vertical.Metres, Is.EqualTo(5.225).Within(.001));
            Assert.That(GameObject.Find("Suggest").GetComponent<Button>().interactable, Is.False);
            var timer = Stopwatch.StartNew();
            yield return PhoneLayoutTests.Press("Confirm & detect rooms");
            string lastStage = null;
            var stalled = Stopwatch.StartNew();
            while (overlay.RecognizingPlan && stalled.Elapsed.TotalSeconds < 30 && timer.Elapsed.TotalSeconds < 90)
            {
                string stage = overlay.PlanReviewStatus;
                if (stage != lastStage)
                {
                    stalled.Restart();
                    Debug.Log($"Cottage {timer.ElapsedMilliseconds} ms, {stage}");
                }
                lastStage = stage;
                yield return null;
            }
            var review = overlay.CurrentPlanReview;
            string diagnostic = $"Cottage {timer.ElapsedMilliseconds} ms, {overlay.PlanReviewStatus}, last={lastStage}";
            if (review != null)
                diagnostic += $", engine={review.Result.Engine}, issues={string.Join(", ", review.Result.Issues)}, " +
                    $"build={review.Build.Error}, model={review.StructureIssue}, labels={review.TextIssue}, " +
                    string.Join(" | ", review.Diagnostics);
            Debug.Log(diagnostic);
            Assert.That(stalled.Elapsed.TotalSeconds, Is.LessThan(30), diagnostic);
            Assert.That(timer.Elapsed.TotalSeconds, Is.LessThan(90), diagnostic);
            Assert.That(review, Is.Not.Null, diagnostic);
            Assert.That(review.Result.Scale, Is.EqualTo(ScaleCheck.Verified), diagnostic);
            Assert.That(review.Result.Rooms.Count, Is.EqualTo(3), diagnostic);
            Assert.That(GameObject.Find("Use suggested floor"), Is.Not.Null, diagnostic);
            Assert.That(project.ImportedHouses(), Is.Empty);
            if (GameObject.Find("Omit undecided openings"))
                yield return PhoneLayoutTests.Press("Omit undecided openings");
            yield return PhoneLayoutTests.Press("Use suggested floor");
            Assert.That(TextContains("Ready"), Is.True, diagnostic + " " + overlay.PlanReviewStatus);
            yield return PhoneLayoutTests.Press("Create house");
            Assert.That(project.IsImportedHouse, Is.True, project.Status);
            Assert.That(project.Levels[0].Plan.Rooms.Count, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator JpegFailedScaleBlocksRecognitionAndCancelDiscardsReviewedProposal()
        {
            var jpeg = ReadFixtures()["11-jpeg-double-line"];
            var sheet = jpeg.Page(0);
            byte[] bytes = File.ReadAllBytes(jpeg.Path);
            string unit = MeasuredOverlay.UnitKey;
            bool hadUnit = PlayerPrefs.HasKey(unit);
            int oldUnit = PlayerPrefs.GetInt(unit);
            PlayerPrefs.SetInt(unit, 0);
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
                var previous = SeedPreviousProject(project);
                selection = new NativeSelection(jpeg.Path);
                preview.Overlay.StartPlanImport(selection);
                yield return Until(() => GameObject.Find("Review level 1"), "seeing the decoded JPEG in the level list");
                yield return PhoneLayoutTests.Press("Review level 1");
                yield return Until(() => GameObject.Find("Known span"), "decoding the JPEG preview");
                yield return PhoneLayoutTests.Press("Known span");
                yield return EnterSpan(sheet, "primary");
                yield return EnterSpan(sheet, "check", extraMetres: 1);
                Assert.That(TextContains("outside tolerance"), Is.True);
                yield return PhoneLayoutTests.Press("Suggest", requireEnabled: false);
                Assert.That(project.ImportedHouses(), Is.Empty);
                yield return PhoneLayoutTests.Press("Back");
                yield return PhoneLayoutTests.Press("Create house");
                Assert.That(TextContains("passing scale check"), Is.True);
                Assert.That(project.IsOpen, Is.False);

                yield return PhoneLayoutTests.Press("Review level 1");
                yield return Until(() => GameObject.Find("Known span"), "reopening the JPEG after a failed scale check");
                yield return PhoneLayoutTests.Press("Check span");
                yield return EnterSpan(sheet, "check");
                yield return Until(() => GameObject.Find("Use suggested floor"), "recognizing the calibrated JPEG");
                Assert.That(project.IsOpen, Is.False);
                Assert.That(project.ImportedHouses(), Is.Empty);
                PhoneLayoutTests.CheckTarget(GameObject.Find("Use suggested floor").GetComponent<Button>());
                yield return Capture("jpeg-opening-review-compact");
                preview.Overlay.PreviewProfile = new PhoneLayout.Profile(1180, 820, 24, 20);
                yield return null;
                yield return PhoneLayoutTests.Press("Inspect opening 1");
                yield return PhoneLayoutTests.Press("Opening 1 Omit");
                yield return Capture("jpeg-opening-review-wide");
                yield return PhoneLayoutTests.Press("Use suggested floor");
                Assert.That(TextContains("Ready"), Is.True, "Using the suggestion stages a reviewed floor.");
                Assert.That(project.ImportedHouses(), Is.Empty);
                yield return PhoneLayoutTests.Press("Back");
                yield return Until(() => !Directory.Exists(selection.Workspace), "canceling the reviewed JPEG plan");
                Assert.That(project.IsOpen, Is.False);
                Assert.That(project.ImportedHouses(), Is.Empty);
                CheckPreviousProject(previous);
                Assert.That(File.ReadAllBytes(jpeg.Path), Is.EqualTo(bytes));
            }
            finally { if (hadUnit) PlayerPrefs.SetInt(unit, oldUnit); else PlayerPrefs.DeleteKey(unit); }
        }

        IEnumerator FindProposal(PlanImportPage page, FixturePage sheet)
        {
            var timer = Stopwatch.StartNew();
            yield return Complete(pending = session.PrepareAsync(page));
            long previewMs = timer.ElapsedMilliseconds;
            Assert.That(page.Calibrate(sheet.Span("primary", page.Width, page.Height)), Is.Null);
            Assert.That(page.Verify(sheet.Span("check", page.Width, page.Height)), Is.Null);
            page.SetOrigin(sheet.Origin(page.Width, page.Height));
            timer.Restart();
            yield return Complete(pending = session.RecognizeAsync(page));
            var review = page.Recognition;
            Assert.That(review, Is.Not.Null);
            Debug.Log("Native recognition candidates " + page.DisplayName + ": " + string.Join(" | ", review.Diagnostics));
            RecordCandidateDiagnostics(page);
            Debug.Log($"Phase 13 {page.DisplayName}, page {page.PageIndex + 1}, {page.Width}×{page.Height}: " +
                $"preview {previewMs} ms, recognition {timer.ElapsedMilliseconds} ms, " +
                $"{review.Result.Rooms.Count} rooms, {review.Result.Walls.Count} walls, {review.Result.Openings.Count} opening candidates.");
            Assert.That(review.Result.Scale, Is.EqualTo(ScaleCheck.Verified));
            Assert.That(review.Result.Rooms.Count, Is.EqualTo(sheet.ExpectedRooms));
            // Learned openings intentionally require review. Exercise that decision
            // before the existing acceptance, count and save/reopen assertions.
            if (review.Result.Engine != PlanRecognitionResult.HeuristicEngine)
            {
                Assert.That(page.AcceptRecognition(), Does.Contain("undecided"));
                for (int i = 0; i < review.Result.Openings.Count; i++)
                    review.SetOpening(i, RecognitionFloorBuilder.Recommend(review.Result.Openings[i]));
            }
        }

        static void CheckOpeningKinds(IEnumerable<PlanOpening> openings)
        {
            Assert.That(openings.Any(opening => opening.Kind == OpeningKind.Doorway), Is.True);
            Assert.That(openings.Any(opening => opening.Kind == OpeningKind.Window), Is.True);
        }

        static void RecordCandidateDiagnostics(PlanImportPage page)
        {
            string folder = Environment.GetEnvironmentVariable("OIS_PLAN_DIAGNOSTICS");
            if (string.IsNullOrEmpty(folder)) return;
            Directory.CreateDirectory(folder);
            string name = string.Concat(page.DisplayName.Where(char.IsLetterOrDigit)) + "-" + page.PageIndex;
            File.Copy(page.RasterPath, Path.Combine(folder, name + ".png"), true);
            File.WriteAllText(Path.Combine(folder, name + ".json"), JObject.FromObject(new
            {
                page.Width, page.Height, page.Transform.MetresPerPixel,
                diagnostics = page.Recognition.Diagnostics,
                candidates = page.Recognition.Candidates.Select(candidate => new
                {
                    path = candidate.Key,
                    polygons = candidate.Value.Rooms.Select(room => room.Boundary.Select(candidate.Value.Frame.MetresToSource)
                        .Select(point => new[] { point.X, point.Y })),
                    lines = candidate.Value.LineEvidence.Select(line => new
                    {
                        a = candidate.Value.Frame.MetresToSource(line.Start),
                        b = candidate.Value.Frame.MetresToSource(line.End)
                    })
                })
            }).ToString());
        }

        static IEnumerator EnterSpan(FixturePage sheet, string name, double extraMetres = 0)
        {
            var span = sheet.Span(name, 1, 1);
            Tap(span.A);
            Tap(span.B);
            GameObject.Find("Measurement").GetComponent<TMP_InputField>().text =
                Measurement.Format(span.Metres + extraMetres, MeasurementUnit.Metres);
            yield return PhoneLayoutTests.Press("Set length");
        }

        static void Tap(PlanPixel point)
        {
            var image = GameObject.Find("Page raster").GetComponent<RawImage>().rectTransform;
            var surface = Object.FindAnyObjectByType<PlanImportPreview>();
            var scroll = surface.GetComponentInParent<ScrollRect>();
            Canvas.ForceUpdateCanvases();
            PhoneLayout.Reveal(scroll, surface.rectTransform);
            Canvas.ForceUpdateCanvases();
            var box = image.rect;
            var world = image.TransformPoint(new Vector2(Mathf.Lerp(box.xMin, box.xMax, (float)point.X),
                Mathf.Lerp(box.yMax, box.yMin, (float)point.Y)));
            var click = new PointerEventData(EventSystem.current)
                { position = RectTransformUtility.WorldToScreenPoint(null, world), button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(click, hits);
            Assert.That(hits.FirstOrDefault().gameObject, Is.SameAs(surface.gameObject));
            ExecuteEvents.Execute(surface.gameObject, click, ExecuteEvents.pointerClickHandler);
        }

        static bool TextContains(string part) => Object.FindObjectsByType<TMP_Text>().Any(label => label.text?.Contains(part) == true);

        static void CheckReference(RoomSaveStore store, PlanImportPage page, int order, string source)
        {
            var (saved, image) = ImportedPlanReference.Open(store.ReferenceDirectory, page.Id);
            try
            {
                Assert.That(saved.Kind, Is.EqualTo(page.Kind));
                Assert.That(saved.PageIndex, Is.EqualTo(page.PageIndex));
                Assert.That(saved.AssignedLevelOrder, Is.EqualTo(order));
                Assert.That(saved.AssignedLevelName, Is.EqualTo(page.Name));
                Assert.That(saved.RecognitionSource, Is.EqualTo(source));
                Assert.That(saved.PixelToLevel.Origin.X, Is.EqualTo(page.Transform.Origin.X).Within(1e-6));
                Assert.That(saved.PixelToLevel.Origin.Y, Is.EqualTo(page.Transform.Origin.Y).Within(1e-6));
                Assert.That(saved.PixelToLevel.MetresPerPixel, Is.EqualTo(page.Transform.MetresPerPixel).Within(1e-9));
            }
            finally { Object.Destroy(image); }
        }

        static void EditOpening(MeasuredProject project, PlanOpening opening, double sill)
        {
            var revised = new PlanOpening(opening.Id, opening.RoomId, opening.Edge, opening.OtherRoomId, opening.OtherEdge,
                opening.Kind, opening.Offset, opening.Width - .03, opening.Height, sill, opening.AtStart, opening.IntoAnchorRoom);
            Assert.That(project.ApplyOpening(revised), Is.True, project.Status);
        }

        Dictionary<string, byte[]> SeedPreviousProject(MeasuredProject project)
        {
            project.UseStore(new RoomSaveStore(home));
            Assert.That(project.Create(MeasuredProject.Sample), Is.True, project.Status);
            Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut)), Is.True, project.Status);
            Assert.That(project.Save(), Is.True, project.Status);
            Assert.That(project.StartDraft("Other room", RoomShape.Rectangle), Is.True, project.Status);
            project.SuspendDraft();
            Assert.That(project.IsOpen, Is.False);
            Assert.That(project.HasDraft, Is.True);
            var other = project.HomeStore.ForProject("existing-design");
            other.Save(new RoomHistory(MeasuredProject.Sample), 0);
            string otherPath = Path.Combine(Path.GetDirectoryName(other.ReferenceDirectory), "room.json");
            return new[] { Path.Combine(home, "room.json"), Path.Combine(home, "draft.json"), otherPath }
                .ToDictionary(path => path, File.ReadAllBytes);
        }

        static void CheckPreviousProject(Dictionary<string, byte[]> bytes)
        {
            foreach (var (path, previous) in bytes) Assert.That(File.ReadAllBytes(path), Is.EqualTo(previous), path);
        }

        static IEnumerator Complete(Task task)
        {
            yield return Until(() => task.IsCompleted, "finishing the import operation");
            task.GetAwaiter().GetResult();
        }

        static IEnumerator Until(Func<bool> done, string action)
        {
            float deadline = Time.realtimeSinceStartup + 30;
            while (!done() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(done(), Is.True, "Timed out while " + action + ".");
        }

        static IEnumerator Capture(string name)
        {
            string directory = Environment.GetEnvironmentVariable("OIS_PHASE13_CAPTURES");
            if (string.IsNullOrEmpty(directory) || (Application.isEditor && Application.isBatchMode)) yield break;
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(directory);
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            try
            {
                texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), texture.EncodeToPNG());
            }
            finally { Object.Destroy(texture); }
        }

        static string FixtureManifest()
        {
            string manifest = Environment.GetEnvironmentVariable("OIS_PHASE13_FIXTURE_MANIFEST");
            if (string.IsNullOrWhiteSpace(manifest))
            {
                manifest = Path.Combine(Path.GetTempPath(), "ois-phase13-fixtures", "manifest.json");
                if (!File.Exists(manifest))
                    Assert.Ignore("Generate the Phase 13 fixtures and set OIS_PHASE13_FIXTURE_MANIFEST for native recognition tests.");
            }
            Assert.That(File.Exists(manifest), Is.True, manifest);
            return manifest;
        }

        static Dictionary<string, Fixture> ReadFixtures()
        {
            string manifest = FixtureManifest();
            var contents = JObject.Parse(File.ReadAllText(manifest));
            Assert.That((int)contents["version"], Is.EqualTo(1));
            return contents["documents"].ToDictionary(item => (string)item["id"],
                item => new Fixture(Path.GetDirectoryName(Path.GetFullPath(manifest)), item));
        }

        sealed class Fixture
        {
            readonly JToken document;
            internal string Path { get; }
            internal Fixture(string folder, JToken document)
            {
                this.document = document;
                Path = System.IO.Path.Combine(folder, (string)document["path"]);
            }

            internal FixturePage Page(int index) => new(document["pages"].Single(page => (int)page["index"] == index));
        }

        sealed class FixturePage
        {
            readonly JToken page;
            internal int ExpectedRooms => (int)page["expectedRooms"];
            internal double PaperAspect => (int)page["width"] / (double)page["height"];
            internal (int Width, int Height) UprightSize =>
                ((int)page["normalization"]["uprightSourceSize"][0], (int)page["normalization"]["uprightSourceSize"][1]);
            internal FixturePage(JToken page) => this.page = page;
            internal PlanPixel Origin(int width, int height) => Position(page["metricOrigin"], width, height);

            internal PlanPixel[] NormalizedCorners()
            {
                var size = UprightSize;
                return page["normalization"]["quad"].Select(point =>
                    new PlanPixel((double)point[0] / size.Width, (double)point[1] / size.Height)).ToArray();
            }

            internal PlanSpan Span(string name, int width, int height)
            {
                var span = page["calibration"][name];
                return new PlanSpan
                {
                    A = Position(span["start"], width, height),
                    B = Position(span["end"], width, height),
                    Metres = (double)span["metres"]
                };
            }

            PlanPixel Position(JToken coordinates, int width, int height) => new(
                (double)coordinates[0] * width / (int)page["width"], (double)coordinates[1] * height / (int)page["height"]);
        }

        // Supply the paths the OS picker would return, and keep staging and all decoding in production code.
        sealed class NativeSelection : IPlanImportProvider
        {
            readonly string[] paths;
            readonly PlatformPlanImport native = new();
            internal string Workspace { get; private set; }
            internal NativeSelection(params string[] paths) => this.paths = paths;

            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
            {
                Workspace = stagingDirectory;
                cancellation.ThrowIfCancellationRequested();
                return Task.FromResult(new PlanPickResult
                {
                    Files = paths.Select(path => new PlanPickedFile { Path = path, DisplayName = Path.GetFileName(path) }).ToArray()
                });
            }

            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation) =>
                native.InspectAsync(localPath, kind, cancellation);

            public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng,
                CancellationToken cancellation) => native.RenderAsync(localPath, kind, pageIndex, maxSide, outputPng, cancellation);
        }
    }
}
#endif

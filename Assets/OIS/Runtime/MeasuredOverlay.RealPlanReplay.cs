#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.RecognitionFloor;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Local opt-in acceptance uses the same picker result, staging, rectification,
        // calibration, proposal review, project creation and editing used by the UI.
        // Expected rooms and labels are read only by the report after recognition.
        // A separately flagged manual route exercises ordinary source tracing;
        // its authored geometry is always reported separately from recognition.
        async void RunRealPlanReplay()
        {
            var args = Environment.GetCommandLineArgs();
            int argument = Array.IndexOf(args, "-oisVerifyRealPlans");
            int sideArgument = Array.IndexOf(args, "-oisLearnedSize");
            if (argument < 0) return;
            var report = new JArray();
            string reportPath = null;
            try
            {
                int save = Array.IndexOf(args, "-oisSaveDirectory");
                Check(save >= 0 && save + 1 < args.Length && Path.IsPathFullyQualified(args[save + 1]) &&
                    !Directory.Exists(args[save + 1]) && !File.Exists(args[save + 1]),
                    "A real-plan replay needs a new absolute save directory.");
                Check(argument + 1 < args.Length && Path.IsPathFullyQualified(args[argument + 1]),
                    "Specify the local real-plan manifest.");
                var manifestPath = args[argument + 1];
                Check(new FileInfo(manifestPath).Length < 5 * 1024 * 1024, "The case manifest is too large.");
                var manifest = JObject.Parse(File.ReadAllText(manifestPath));
                string root = Path.GetDirectoryName(manifestPath);
                if (manifest["root"]?.Value<string>() is string specifiedRoot)
                    root = Path.GetFullPath(Path.Combine(root, specifiedRoot));
                int output = Array.IndexOf(args, "-oisReplayReport");
                reportPath = output >= 0 && output + 1 < args.Length ? Path.GetFullPath(args[output + 1]) :
                    Path.Combine(args[save + 1], "real-plan-results.json");
                var cases = manifest["cases"] as JArray;
                Check(cases != null && cases.Count is > 0 and <= 100, "Choose from one to 100 real-plan cases.");
                Application.runInBackground = true;
                await Task.Yield();
                foreach (JObject item in cases)
                {
                    var result = new JObject { ["id"] = item.Value<string>("id"), ["floors"] = new JArray() };
                    result["runtime"] = new JObject { ["unity"] = Application.unityVersion,
                        ["gpu"] = SystemInfo.graphicsDeviceName, ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                        ["learnedRequested"] = Array.IndexOf(args, "-oisUseLearnedStructure") >= 0,
                        ["learnedEnabled"] = Array.IndexOf(args, "-oisDisableLearnedStructure") < 0,
                        ["learnedSize"] = sideArgument >= 0 && sideArgument + 1 < args.Length ? args[sideArgument + 1] : "512",
                        ["learnedRotations"] = Array.IndexOf(args, "-oisLearnedRotations4") >= 0 ? 4 : 1 };
                    var elapsed = Stopwatch.StartNew();
                    report.Add(result);
                    try { await ReplayRealPlan(item, root, result, reportPath); }
                    catch (Exception error)
                    {
                        result["error"] = error.Message;
                        result["disposition"] = "failed";
                        if (item["showcase"] != null && project.IsOpen && project.Editable)
                            result["partialAuthoringSaved"] = project.Save();
                        Debug.Log("Real plan " + result["id"] + ": " + error.Message);
                    }
                    finally
                    {
                        result["elapsedMs"] = elapsed.ElapsedMilliseconds;
                        if (planImport != null)
                        {
                            var session = planImport;
                            EndPlanImport();
                            try { await session.CloseAsync(null); }
                            catch (ObjectDisposedException) { }
                        }
                        if (project.IsOpen) project.Close(true);
                        WriteRealPlanReport(reportPath, report);
                    }
                }
                Debug.Log("OIS real-plan replay completed " + cases.Count + " cases. Report: " + reportPath);
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogError("OIS real-plan replay could not run: " + error);
                if (reportPath != null) WriteRealPlanReport(reportPath, report);
                Application.Quit(1);
            }
        }

        // Separate ordinary-player launch: open only the isolated store explicitly
        // named on the command line and compare the previous import/edit snapshot.
        // This route cannot manufacture recognition, labels, geometry or edits.
        async void RunRealPlanReopen()
        {
            var args = Environment.GetCommandLineArgs();
            int run = Array.IndexOf(args, "-oisReopenRealPlans");
            if (run < 0) return;
            try
            {
                int save = Array.IndexOf(args, "-oisSaveDirectory");
                int output = Array.IndexOf(args, "-oisReplayReport");
                Check(save >= 0 && save + 1 < args.Length && Path.IsPathFullyQualified(args[save + 1]) &&
                    Directory.Exists(args[save + 1]), "Specify the existing isolated import save directory.");
                Check(run + 1 < args.Length && Path.IsPathFullyQualified(args[run + 1]),
                    "Specify the completed import report.");
                Check(output >= 0 && output + 1 < args.Length && Path.IsPathFullyQualified(args[output + 1]) &&
                    !File.Exists(args[output + 1]), "Specify a new reopen report path.");
                Check(Array.IndexOf(args, "-oisVerifyRealPlans") < 0 &&
                    Array.IndexOf(args, "-oisVerifyPackagedSamples") < 0,
                    "Reopening and importing must use separate player processes.");
                string source = args[run + 1];
                Check(new FileInfo(source).Length < 5 * 1024 * 1024, "The import report is too large.");
                var entries = JArray.Parse(File.ReadAllText(source));
                Check(entries.Count is > 0 and <= 100, "The import report needs from one to 100 completed cases.");
                var results = new JArray();
                await Task.Yield();
                foreach (JObject entry in entries)
                {
                    Check(entry.Value<bool?>("savedReopened") == true && entry["error"] == null &&
                        entry["editedSnapshot"] != null, "This case has no completed edited snapshot.");
                    string id = entry.Value<string>("projectId");
                    Check(project.OpenSaved(project.HomeStore.ForProject(id)) && !project.Recovered,
                        "The edited house did not reopen from its committed save.");
                    Check(JToken.DeepEquals(JToken.FromObject(project.Levels), entry["editedSnapshot"]),
                        "Full-process reopen changed names, dimensions, geometry, furnishings or floor alignment.");
                    foreach (JObject expected in (JArray)entry["savedReferences"])
                    {
                        var (reference, texture) = ImportedPlanReference.Open(project.ReferenceDirectory, expected.Value<string>("id"));
                        try
                        {
                            Check(JToken.DeepEquals(JToken.FromObject(reference), expected["metadata"]),
                                "Full-process reopen changed the saved source recognition provenance.");
                        }
                        finally { Destroy(texture); }
                    }
                    SetView(RoomView.Plan);
                    SetView(RoomView.Orbit);
                    SetView(RoomView.Walk);
                    Check(!project.Editable, "Walk allowed geometry edits after reopen.");
                    SetView(RoomView.Orbit);
                    Check(project.Save() && project.Close(), "The reopened house could not save and close.");
                    results.Add(new JObject { ["projectId"] = id, ["fullProcessReopen"] = true,
                        ["snapshotEqual"] = true, ["referenceProvenanceEqual"] = true,
                        ["savedAfterReopen"] = true, ["unity"] = Application.unityVersion,
                        ["verifiedUtc"] = DateTime.UtcNow.ToString("O") });
                }
                File.WriteAllText(args[output + 1], results.ToString());
                Debug.Log("OIS real-plan full-process reopen PASS: " + results.Count + " edited houses.");
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogError("OIS real-plan full-process reopen FAILED: " + error);
                Application.Quit(1);
            }
        }

        async Task ReplayRealPlan(JObject item, string root, JObject result, string reportPath)
        {
            var files = item["files"] as JArray;
            var floors = item["floors"] as JArray;
            Check(files != null && files.Count is > 0 and <= 20 && floors != null && floors.Count is > 0 and <= 12,
                "A case needs source files and calibrated floor instructions.");
            var paths = files.Cast<JObject>().Select(file => Path.GetFullPath(Path.Combine(root, file.Value<string>("relativePath")))).ToArray();
            var previous = project.ImportedHouses().Select(house => house.Id).ToArray();
            StartPlanImport(new ReplaySelection(paths));
            await WaitForReplayImport();
            result["sourceErrors"] = JArray.FromObject(planImport.Errors);
            result["automaticLevels"] = JArray.FromObject(planImport.Assigned.Select(page => page.Name));
            if (item["showcase"] != null)
                await CaptureRealPlan(reportPath, item.Value<string>("id"), "multi-image-selection", "picker-result-ui");
            foreach (var page in planImport.Assigned.ToArray()) planImport.Toggle(page);
            var selected = new List<PlanImportPage>();
            var floorReports = (JArray)result["floors"];
            bool allAccepted = true;
            bool manuallyTraced = false;
            foreach (JObject floor in floors)
            {
                var floorReport = new JObject { ["id"] = floor.Value<string>("id") };
                floorReports.Add(floorReport);
                try
                {
                string file = floor.Value<string>("file");
                int index = floor.Value<int?>("fileIndex") ?? -1;
                if (index < 0) index = Array.FindIndex(files.Cast<JObject>().ToArray(),
                    source => source.Value<string>("relativePath") == file);
                Check(index >= 0 && index < paths.Length, "The floor source file was not found.");
                string basename = Path.GetFileName(paths[index]);
                int pageIndex = floor.Value<int?>("pageIndex0") ?? 0;
                var sourcePage = planImport.Pages.FirstOrDefault(page => page.DisplayName == basename && page.PageIndex == pageIndex);
                Check(sourcePage != null, "The source page was rejected or unavailable.");
                var page = selected.Contains(sourcePage) ? planImport.AddPageLevel(sourcePage) : sourcePage;
                if (!page.Selected) Check(planImport.Toggle(page) == null, "Cannot select this floor page.");
                selected.Add(page);
                await planImport.PrepareAsync(page);
                int turns = floor.Value<int?>("clockwiseQuarterTurns") ?? 0;
                var rect = floor["sourceRectNormalized"] as JArray;
                if (rect != null && (rect[0].Value<double>() != 0 || rect[1].Value<double>() != 0 ||
                    rect[2].Value<double>() != 1 || rect[3].Value<double>() != 1) || turns != 0)
                {
                    double left = rect?[0].Value<double>() ?? 0, top = rect?[1].Value<double>() ?? 0;
                    double right = rect?[2].Value<double>() ?? 1, bottom = rect?[3].Value<double>() ?? 1;
                    (left, top, right, bottom) = (turns & 3) switch
                    {
                        1 => (1 - bottom, left, 1 - top, right),
                        2 => (1 - right, 1 - bottom, 1 - left, 1 - top),
                        3 => (top, 1 - right, bottom, 1 - left),
                        _ => (left, top, right, bottom)
                    };
                    await planImport.CorrectAsync(page, turns, new[] { new PlanPixel(left, top),
                        new PlanPixel(right, top), new PlanPixel(right, bottom), new PlanPixel(left, bottom) },
                        floor.Value<double?>("paperAspect") ?? 0);
                }
                var spans = floor["calibrationSpans"] as JArray;
                Check(spans != null && spans.Count >= 2, "Two independently measured spans are required.");
                floorReport["pageIndex"] = pageIndex;
                floorReport["sourcePixels"] = new JArray(page.Width, page.Height);
                floorReport["expectedRooms"] = floor.Value<int?>("expectedEnclosedRooms") ??
                    floor.Value<int?>("expectedRooms");
                floorReport["expectedRoomsRange"] = floor["expectedEnclosedRoomsRange"]?.DeepClone();
                floorReport["expectedLabels"] = floor["rooms"]?.Count() ?? 0;
                var calibrationError = page.Calibrate(ReplaySpan((JObject)spans[0], page)) ??
                    page.Verify(ReplaySpan((JObject)spans[1], page));
                var images = Path.Combine(Path.GetDirectoryName(reportPath), Path.GetFileNameWithoutExtension(reportPath) + "-images");
                Directory.CreateDirectory(images);
                string prepared = Path.Combine(images, SafeReplayName(item.Value<string>("id")) + "-" +
                    SafeReplayName(floor.Value<string>("id")) + "-prepared.png");
                File.Copy(page.RasterPath, prepared, overwrite: true);
                floorReport["preparedImage"] = prepared;
                floorReport["checkErrorMetres"] = page.CheckError;
                if (calibrationError != null && floor.Value<bool?>("correctAnisotropyFromSpans") == true)
                {
                    floorReport["initialScaleErrorMetres"] = page.CheckError;
                    calibrationError = await planImport.CorrectProportionsAsync(page);
                    floorReport["proportionsCorrected"] = calibrationError == null;
                    floorReport["checkErrorMetres"] = page.CheckError;
                    File.Copy(page.RasterPath, prepared, overwrite: true);
                }
                Check(calibrationError == null, calibrationError);
                if (floor["alignmentPointNormalized"] is JArray alignment)
                {
                    Check(alignment.Count == 2 && alignment.All(value => value.Value<double>() >= 0 && value.Value<double>() <= 1),
                        "The reviewed common alignment point must lie on the source image.");
                    page.SetOrigin(new PlanPixel(alignment[0].Value<double>() * page.Width, alignment[1].Value<double>() * page.Height));
                    floorReport["reviewedAlignmentPointNormalized"] = alignment.DeepClone();
                }
                var time = Stopwatch.StartNew();
                await planImport.RecognizeAsync(page);
                var review = page.Recognition;
                Check(review != null, "The proposal became stale.");
                floorReport["recognizeMs"] = time.ElapsedMilliseconds;
                floorReport["rooms"] = review.Result.Rooms.Count;
                floorReport["layoutEngine"] = review.Result.Engine;
                floorReport["layoutInterpretation"] = review.Result.Interpretation;
                floorReport["interiorProjectionMode"] = review.InteriorProjection.Mode;
                floorReport["interiorProjectionScope"] = review.InteriorProjection.Scope;
                floorReport["observedFacades"] = JArray.FromObject(review.InteriorProjection.Facades);
                floorReport["walls"] = review.Result.Walls.Count;
                floorReport["deskewDegrees"] = review.Result.Frame.SourceAngleDegrees;
                floorReport["lineEvidence"] = JArray.FromObject(review.Result.LineEvidence.Select(wall => new
                {
                    a = new[] { review.RawPixel(wall.Start).X / page.Width, review.RawPixel(wall.Start).Y / page.Height },
                    b = new[] { review.RawPixel(wall.End).X / page.Width, review.RawPixel(wall.End).Y / page.Height }
                }));
                floorReport["openings"] = review.Result.Openings.Count;
                floorReport["issues"] = JArray.FromObject(review.Result.Issues.Select(issue => issue.ToString()));
                floorReport["buildError"] = review.Build.Error;
                floorReport["candidateDiagnostics"] = JArray.FromObject(review.Diagnostics);
                floorReport["candidateGeometry"] = JArray.FromObject(review.Candidates.Select(candidate => new
                {
                    path = candidate.Key,
                    issues = candidate.Value.Issues.Select(issue => issue.ToString()),
                    lineEvidence = candidate.Value.LineEvidence.Select(line => new
                    {
                        a = candidate.Value.Frame.MetresToSource(line.Start),
                        b = candidate.Value.Frame.MetresToSource(line.End)
                    }).Select(line => new
                    {
                        a = new[] { line.a.X / page.Width, line.a.Y / page.Height },
                        b = new[] { line.b.X / page.Width, line.b.Y / page.Height }
                    }),
                    polygons = candidate.Value.Rooms.Select(room => room.Boundary.Select(candidate.Value.Frame.MetresToSource)
                        .Select(point => new[] { point.X / page.Width, point.Y / page.Height }))
                }));
                floorReport["ocrIssue"] = review.TextIssue;
                floorReport["structureIssue"] = review.StructureIssue;
                if (review.StructureDiagnostics is Ois.Recognition.PlanStructuralEvidence structure)
                {
                    string prefix = Path.Combine(images, SafeReplayName(item.Value<string>("id")) + "-" +
                        SafeReplayName(floor.Value<string>("id")));
                    WriteStructuralConfidence(prefix + "-wall-confidence.png", structure.WallProbability, page.Width, page.Height);
                    WriteStructuralConfidence(prefix + "-door-confidence.png", structure.DoorProbability, page.Width, page.Height);
                    WriteStructuralConfidence(prefix + "-window-confidence.png", structure.WindowProbability, page.Width, page.Height);
                }
                floorReport["ocrLines"] = review.Text == null ? new JArray() : JArray.FromObject(review.Text.Lines.Select(line => new
                {
                    line.Text, line.AngleDegrees,
                    bounds = new[] { line.Bounds.Left / page.Width, line.Bounds.Top / page.Height,
                        line.Bounds.Right / page.Width, line.Bounds.Bottom / page.Height }
                }));
                floorReport["matchedLabels"] = JArray.FromObject(review.Labels.Select(label => new
                {
                    label.RoomIndex, label.Name, label.SourceText
                }));
                floorReport["proposedRegions"] = JArray.FromObject(review.Result.Rooms.Select((room, i) => new
                {
                    index = i, name = review.RoomName(i),
                    polygon = room.Boundary.Select(review.ToPixel).Select(p => new[] { p.X / page.Width, p.Y / page.Height })
                }));
                floorReport["proposedOpenings"] = JArray.FromObject(review.Result.Openings.Select((opening, i) => new
                {
                    index = i, kind = opening.Kind.ToString(),
                    a = new[] { review.ToPixel(opening.Start).X / page.Width, review.ToPixel(opening.Start).Y / page.Height },
                    b = new[] { review.ToPixel(opening.End).X / page.Width, review.ToPixel(opening.End).Y / page.Height }
                }));
                // Omission is a recorded review choice for uncertain or infeasible cuts.
                // Their candidates and reasons stay in the report.
                if (review.Result.Engine != Ois.Recognition.PlanRecognitionResult.HeuristicEngine)
                {
                    floorReport["openingReviewPolicy"] = "Review detected doorway/window types with normal model validation; omit uncertain or infeasible cuts.";
                    for (int i = 0; i < review.Result.Openings.Count; i++)
                        review.SetOpening(i, RecognitionFloorBuilder.Recommend(review.Result.Openings[i]));
                }
                var omitted = new JArray();
                // Each decision rebuilds validation and may expose a different
                // previously-conflicting proposal as pending. Review the current
                // state after every choice, bounded by the proposal count.
                for (int decision = 0; decision < review.Result.Openings.Count; decision++)
                {
                    var pendingChoices = review.Build.Openings.Where(candidate =>
                        candidate.Status is OpeningReviewStatus.Pending or OpeningReviewStatus.Unsupported).Take(1).ToArray();
                    if (pendingChoices.Length == 0) break;
                    var opening = pendingChoices[0];
                    omitted.Add(new JObject { ["index"] = opening.Index, ["reason"] = opening.Message });
                    review.SetOpening(opening.Index, OpeningDecision.Omit);
                }
                floorReport["omittedOpenings"] = omitted;
                if (review.Build.Floor != null)
                {
                    floorReport["roomNames"] = JArray.FromObject(review.Build.Floor.Rooms.Select(room => room.Name));
                    floorReport["regions"] = JArray.FromObject(review.Build.Floor.Rooms.Select(room => new
                    {
                        room.Id, room.Name,
                        polygon = room.Reference().Select(p => page.Transform.ToPixel(p)).Select(p => new[] { p.X / page.Width, p.Y / page.Height })
                    }));
                }
                var traces = floor["manualRoomOutlines"] as JArray;
                var acceptError = traces == null ? page.AcceptRecognition() : null;
                floorReport["acceptError"] = acceptError;
                page.Name = floor.Value<string>("name") ?? floor.Value<string>("id") ?? page.Name;
                // Visual report uses the actual source and accepted geometry in the production UI.
                ReviewPlanPage(page);
                await WaitForReplayImport();
                await CaptureRealPlan(reportPath, item.Value<string>("id"), floor.Value<string>("id"), "review");
                ReturnToPlanPages();
                Check(acceptError == null, acceptError);
                if (traces != null)
                {
                    Check(Array.IndexOf(Environment.GetCommandLineArgs(), "-oisApplySourceTraces") >= 0,
                        "Manual source outlines require the separate source-trace replay flag.");
                    Check(traces.Count is > 0 and <= FloorPlan.MaxRooms, "The manual room count exceeds the editing limit.");
                    manuallyTraced = true;
                    page.Recognition = null;
                    var corner = traces[0]["polygon"][0];
                    page.SetOrigin(new PlanPixel(corner[0].Value<double>() * page.Width, corner[1].Value<double>() * page.Height));
                    foreach (JObject trace in traces)
                    {
                        var polygon = trace["polygon"] as JArray;
                        Check(polygon != null && polygon.Count is >= 4 and <= PlanGeometry.MaxCorners, "The manual outline is invalid.");
                        foreach (JArray point in polygon)
                            Check(page.AddCorner(new PlanPixel(point[0].Value<double>() * page.Width,
                                point[1].Value<double>() * page.Height), .01) == null, "The source-trace corner was rejected.");
                        var traceError = page.AddRoom(trace.Value<string>("name"), trace.Value<double?>("height") ?? 2.5);
                        Check(traceError == null, traceError);
                    }
                    floorReport["route"] = "manual-source-trace-after-automatic-review";
                    floorReport["manualRoomCount"] = page.Rooms.Count;
                    floorReport["manualUnresolvedAreas"] = floor["manualUnresolvedAreas"]?.DeepClone();
                    floorReport["manualHeightBasis"] = "Authoring assumption; 2.5 m is editable and is not printed by this source.";
                    floorReport["manualRegions"] = JArray.FromObject(page.Rooms.Select(room => new
                    {
                        room.Name, polygon = room.Reference().Select(page.Transform.ToPixel)
                            .Select(point => new[] { point.X / page.Width, point.Y / page.Height })
                    }));
                }
                }
                catch (Exception error)
                {
                    allAccepted = false;
                    floorReport["error"] = error.Message;
                    if (importPage != null) ReturnToPlanPages();
                }
            }
            Check(allAccepted, "One or more floors need manual correction. See the per-floor results.");
            foreach (var other in planImport.Assigned.Where(page => !selected.Contains(page)).ToArray()) planImport.Toggle(other);
            for (int i = 0; i < selected.Count; i++)
            {
                int at = planImport.Assigned.ToList().IndexOf(selected[i]);
                while (at > i) { planImport.Move(at, -1); at--; }
            }
            Check(planImport.Validate() == null, planImport.Validate());
            FinishPlanImport();
            Check(project.IsImportedHouse && project.Levels.Count == selected.Count, project.Status);
            result["created"] = true;
            result["route"] = manuallyTraced ? "manual-source-trace" : "automatic-proposal-review";
            var imported = project.ImportedHouses().Single(house => !previous.Contains(house.Id));
            result["projectId"] = imported.Id;
            result["initialRoomDimensions"] = JArray.FromObject(project.Levels.Select(level => new
            {
                level = level.Name, rooms = level.Plan.Rooms.Select(room => new
                {
                    room.Id, room.Name, width = room.Interior.Width, depth = room.Interior.Depth,
                    height = room.Interior.Height
                })
            }));
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-oisPreserveUneditedImports") >= 0)
            {
                string source = Path.GetDirectoryName(project.ReferenceDirectory);
                string directory = Path.Combine(Path.GetDirectoryName(reportPath),
                    Path.GetFileNameWithoutExtension(reportPath) + "-unedited-projects", SafeReplayName(item.Value<string>("id")),
                    "projects", Path.GetFileName(source));
                Check(!Directory.Exists(directory), "The unedited audit copy already exists.");
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    string target = Path.Combine(directory, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target, false);
                }
                result["uneditedProjectDirectory"] = directory;
            }
            var originalNames = project.Levels.Select(level => level.Plan.Rooms.Select(room => room.Name).ToArray()).ToArray();
            if (item["showcase"] is JObject showcase)
            {
                await AuthorShowcase(showcase, result, reportPath);
                return;
            }
            var editReports = new JArray();
            result["edits"] = editReports;
            foreach (var level in project.Levels.ToArray())
            {
                Check(project.SelectLevel(level.Id) || project.ActiveLevel.Id == level.Id, "Cannot choose an imported level.");
                int levelIndex = project.Levels.ToList().FindIndex(item => item.Id == level.Id);
                if (manuallyTraced && floors[levelIndex]["manualOpenings"] is JArray manualOpenings)
                    ApplySourceTraceOpenings(selected[levelIndex], manualOpenings, (JObject)floorReports[levelIndex]);
                SetView(RoomView.Plan);
                await CaptureRealPlan(reportPath, item.Value<string>("id"), level.Name, "2d-imported");
                SetView(RoomView.Orbit);
                await CaptureRealPlan(reportPath, item.Value<string>("id"), level.Name, "3d-imported");
                SetView(RoomView.Orbit);
                foreach (var room in project.Floor.Rooms.ToArray())
                {
                    Check(project.SelectRoom(room.Id) || project.ActiveRoom.Id == room.Id, "Cannot choose an imported room.");
                    var before = project.State;
                    bool height = project.Apply(before.Resize(before.Width, before.Depth, Math.Min(4.8, before.Height + .05)));
                    var attempts = new JArray();
                    bool connected = false;
                    bool resized = TrySize(.05, 0, false) || TrySize(0, .05, false) ||
                        TrySize(.05, 0, true) || TrySize(0, .05, true) ||
                        TrySize(-.05, 0, false) || TrySize(0, -.05, false) ||
                        TrySize(-.05, 0, true) || TrySize(0, -.05, true);
                    bool sizeChanged = Math.Abs(project.State.Width - before.Width) >= .04999 ||
                        Math.Abs(project.State.Depth - before.Depth) >= .04999;
                    editReports.Add(new JObject { ["level"] = level.Name, ["id"] = room.Id, ["name"] = room.Name,
                        ["height"] = height, ["size"] = resized && sizeChanged,
                        ["connectedResize"] = connected, ["attempts"] = attempts,
                        ["before"] = new JArray(before.Width, before.Depth, before.Height),
                        ["after"] = new JArray(project.State.Width, project.State.Depth, project.State.Height) });
                    Check(height, project.Status);
                    Check(resized && sizeChanged, "The room did not accept a 50 mm width or depth change: " + project.Status);
                    Check(Math.Abs(project.State.Height - Math.Min(4.8, before.Height + .05)) < 1e-8,
                        "The selected room did not retain its requested ceiling height.");

                    bool TrySize(double width, double depth, bool reflow)
                    {
                        var target = project.State.Resize(project.State.Width + width, project.State.Depth + depth, project.State.Height);
                        bool accepted = reflow ? project.ResizeConnectedLayout(target.Width, target.Depth, target.Height) : project.Apply(target);
                        attempts.Add(new JObject { ["widthDelta"] = width, ["depthDelta"] = depth,
                            ["connected"] = reflow, ["accepted"] = accepted,
                            ["message"] = accepted ? null : project.Status });
                        if (accepted) connected = reflow;
                        return accepted;
                    }
                }
                SetView(RoomView.Plan);
                await CaptureRealPlan(reportPath, item.Value<string>("id"), level.Name, "2d");
                SetView(RoomView.Orbit);
                await CaptureRealPlan(reportPath, item.Value<string>("id"), level.Name, "3d");
                SetView(RoomView.Walk);
                Check(!project.Editable, "Walk allowed geometry editing.");
                SetView(RoomView.Orbit);
            }
            var edited = project.Levels.ToDictionary(level => level.Id, level => level.Plan.Rooms.ToDictionary(room => room.Id,
                room => (room.Interior.Width, room.Interior.Depth, room.Interior.Height)));
            Check(project.Save() && project.Close(), "The edited house did not save.");
            Check(project.OpenSaved(project.HomeStore.ForProject(imported.Id)), "The edited house did not reopen.");
            Check(project.Levels.Count == selected.Count &&
                project.Levels.Select((level, i) => level.Plan.Rooms.Select(room => room.Name).SequenceEqual(originalNames[i])).All(value => value),
                "Reopening changed room labels.");
            foreach (var page in selected)
            {
                var (reference, texture) = ImportedPlanReference.Open(project.ReferenceDirectory, page.Id);
                try
                {
                    var savedInsets = reference.ExteriorInsetMetres ?? Array.Empty<double>();
                    var reviewedInsets = page.ExteriorInsetMetres ?? Array.Empty<double>();
                    double insetError = savedInsets.Length == reviewedInsets.Length
                        ? savedInsets.Zip(reviewedInsets, (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Max()
                        : double.PositiveInfinity;
                    // JSON's decimal conversion need not retain the exact binary mantissa.
                    // This tolerance is one ten-millionth of a millimetre.
                    Check(reference.LayoutEngine == page.LayoutEngine &&
                        reference.LayoutInterpretation == page.LayoutInterpretation &&
                        reference.InteriorProjectionMode == page.InteriorProjectionMode &&
                        insetError < 1e-10,
                        "Reopening changed the source recognition or observed-face provenance (inset error " + insetError + " m).");
                }
                finally { Destroy(texture); }
            }
            result["referenceProvenanceReopened"] = true;
            result["savedReferences"] = new JArray();
            foreach (var page in selected)
            {
                var (reference, texture) = ImportedPlanReference.Open(project.ReferenceDirectory, page.Id);
                try
                {
                    ((JArray)result["savedReferences"]).Add(new JObject { ["id"] = page.Id,
                        ["metadata"] = JToken.FromObject(reference) });
                }
                finally { Destroy(texture); }
            }
            foreach (var level in project.Levels)
            foreach (var room in level.Plan.Rooms)
            {
                var span = edited[level.Id][room.Id];
                Check(Math.Abs(span.Width - room.Interior.Width) < 1e-8 &&
                    Math.Abs(span.Depth - room.Interior.Depth) < 1e-8 &&
                    Math.Abs(span.Height - room.Interior.Height) < 1e-8,
                    "Reopening changed an edited room dimension or ceiling height.");
            }
            result["savedReopened"] = true;
            result["editedSnapshot"] = JToken.FromObject(project.Levels);
            result["disposition"] = manuallyTraced ? "manually-traced-with-recorded-source-limitations" : floorReports.All(floor =>
                floor.Value<int?>("expectedRooms") is int exact && floor.Value<int>("rooms") == exact ||
                floor["expectedRoomsRange"] is JArray range && floor.Value<int>("rooms") >= range[0].Value<int>() &&
                    floor.Value<int>("rooms") <= range[1].Value<int>()) ?
                "counts-match-review-layout" : "partial-automatic";
            Check(project.Close(), "Cannot close the verified house.");
            Show(Page.Projects);
        }

        static PlanSpan ReplaySpan(JObject span, PlanImportPage page)
        {
            PlanPixel At(JToken value) => new(value[0].Value<double>() * page.Width, value[1].Value<double>() * page.Height);
            return new PlanSpan { A = At(span["p1Normalized"]), B = At(span["p2Normalized"]), Metres = span.Value<double>("lengthMetres") };
        }

        void ApplySourceTraceOpenings(PlanImportPage page, JArray instructions, JObject report)
        {
            Check(instructions.Count <= FloorPlan.MaxOpenings, "Too many source opening marks.");
            var outcomes = new JArray();
            report["manualOpeningReview"] = outcomes;
            report["manualOpeningHeightBasis"] = "Stock doorway/window heights and window sills; the source provides approximate 2D spans only.";
            SetView(RoomView.Plan);
            foreach (JObject instruction in instructions)
            {
                var outcome = new JObject { ["name"] = instruction.Value<string>("name") };
                outcomes.Add(outcome);
                try
                {
                    PlanPoint At(JToken point) => page.Transform.ToLevel(new PlanPixel(
                        point[0].Value<double>() * page.Width, point[1].Value<double>() * page.Height));
                    var a = At(instruction["p1Normalized"]);
                    var b = At(instruction["p2Normalized"]);
                    var names = instruction["rooms"].Values<string>().ToArray();
                    var wall = project.Walls.Where(item => names.All(name => item.Faces.Any(face => face.Room.Name == name)) &&
                        PlanGeometry.DistanceToSegment((a + b) * .5, item.A, item.B) < .015)
                        .OrderBy(item => PlanGeometry.DistanceToSegment(a, item.A, item.B) +
                            PlanGeometry.DistanceToSegment(b, item.A, item.B)).FirstOrDefault();
                    Check(wall != null, "The source span does not lie on one editable wall segment.");
                    var face = wall.Faces.First(item => item.Room.Name == names[0]);
                    double start = Math.Min(PlanGeometry.Along(a, wall.A, wall.Axis), PlanGeometry.Along(b, wall.A, wall.Axis));
                    double end = Math.Max(PlanGeometry.Along(a, wall.A, wall.Axis), PlanGeometry.Along(b, wall.A, wall.Axis));
                    double corner = PlanGeometry.Along(face.Room.Inside()[face.Edge], wall.A, wall.Axis);
                    bool window = instruction.Value<string>("kind") == "window";
                    var opening = PlanOpening.OnWall(Guid.NewGuid().ToString("N"), wall, face,
                        window ? OpeningKind.Window : OpeningKind.Doorway,
                        Math.Abs(corner - (face.Forward ? start : end)), end - start,
                        window ? RecognitionFloorBuilder.DefaultWindowHeightMetres : RecognitionFloorBuilder.DefaultDoorwayHeightMetres,
                        window ? RecognitionFloorBuilder.DefaultWindowSillMetres : 0);
                    string sourceFitError = project.Floor.WithOpening(opening).Validate();
                    if (sourceFitError != null && !window)
                    {
                        // A separate manual authoring choice: bounded fitting to the
                        // model's corner/frame clearance, never an automatic source claim.
                        var fitted = (from shrink in Enumerable.Range(0, 9)
                                      from step in Enumerable.Range(-10, 21)
                                      let width = opening.Width - .025 * shrink
                                      let offset = opening.Offset + .02 * step + .0125 * shrink
                                      where width >= .55 && offset >= 0
                                      orderby .025 * shrink + .02 * Math.Abs(step)
                                      select new PlanOpening(opening.Id, opening.RoomId, opening.Edge, opening.OtherRoomId,
                                          opening.OtherEdge, opening.Kind, offset, width, opening.Height, opening.Sill,
                                          opening.AtStart, opening.IntoAnchorRoom, opening.Casing, opening.VisualStyleId))
                            .FirstOrDefault(candidate => project.Floor.WithOpening(candidate).Validate() == null);
                        if (fitted != null)
                        {
                            outcome["sourceFitError"] = sourceFitError;
                            outcome["manualFit"] = true;
                            outcome["widthAdjustmentMetres"] = fitted.Width - opening.Width;
                            outcome["offsetAdjustmentMetres"] = fitted.Offset - opening.Offset;
                            opening = fitted;
                        }
                    }
                    Check(project.ApplyOpening(opening), project.Status);
                    outcome["applied"] = true;
                    outcome["widthMetres"] = opening.Width;
                }
                catch (Exception error) { outcome["applied"] = false; outcome["reason"] = error.Message; }
            }
        }

        static void WriteRealPlanReport(string path, JArray report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, report.ToString(Formatting.Indented));
        }

        static void WriteStructuralConfidence(string path, ReadOnlyMemory<byte> confidence, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                var pixels = new Color32[width * height];
                var values = confidence.Span;
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    byte value = values[y * width + x];
                    pixels[(height - 1 - y) * width + x] = new Color32(value, value, value, 255);
                }
                texture.SetPixels32(pixels);
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally { Destroy(texture); }
        }

        async Task CaptureRealPlan(string reportPath, string planId, string floorId, string mode)
        {
            await Task.Delay(80);
            string folder = Path.Combine(Path.GetDirectoryName(reportPath), Path.GetFileNameWithoutExtension(reportPath) + "-images");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, SafeReplayName(planId) + "-" + SafeReplayName(floorId) + "-" + mode + ".png");
            if (mode.StartsWith("2d", StringComparison.Ordinal) || mode.StartsWith("3d", StringComparison.Ordinal))
            {
                var texture = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
                var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                var previous = RenderTexture.active;
                try
                {
                    texture.Create();
                    var request = new RenderPipeline.StandardRequest { destination = texture };
                    Check(RenderPipeline.SupportsRenderRequest(preview.Camera, request), "The renderer does not support an image request.");
                    RenderPipeline.SubmitRenderRequest(preview.Camera, request);
                    RenderTexture.active = texture;
                    pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                    pixels.Apply();
                    var colors = pixels.GetPixels32();
                    int minimum = colors.Min(color => color.r + color.g + color.b);
                    int maximum = colors.Max(color => color.r + color.g + color.b);
                    Check(maximum - minimum > 15, "The rendered camera capture was blank.");
                    File.WriteAllBytes(path, pixels.EncodeToPNG());
                }
                finally
                {
                    RenderTexture.active = previous;
                    texture.Release();
                    Destroy(texture);
                    Destroy(pixels);
                }
            }
            else if (!Application.isBatchMode) ScreenCapture.CaptureScreenshot(path);
            await Task.Delay(100);
        }

        static string SafeReplayName(string text) => new((text ?? "page").Where(char.IsLetterOrDigit).Take(70).ToArray());
    }
}
#endif

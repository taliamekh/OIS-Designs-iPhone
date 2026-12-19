#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;
using Ois.RoomPreview.Scanning;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        async void RunScanStartup()
        {
            var args = Environment.GetCommandLineArgs();
            string[] modes = { "-oisScanReplay", "-oisVerifyScan", "-oisReopenScan" };
            string[] selected = args.Where(modes.Contains).ToArray();
            if (selected.Length == 0) return;
            string reportPath = null;
            try
            {
                RequireScan(selected.Length == 1, "Choose one scan startup route.");
                string Argument(string flag)
                {
                    int index = Array.IndexOf(args, flag);
                    RequireScan(index >= 0 && index + 1 < args.Length && Path.IsPathFullyQualified(args[index + 1]),
                        "Use an absolute path for " + flag + ".");
                    return args[index + 1];
                }
                string savePath = Argument("-oisSaveDirectory");
                Application.runInBackground = true;
                await Task.Yield();
                if (selected[0] == "-oisScanReplay")
                {
                    RequireScan(ReviewScanFile(Argument(selected[0])), scanReview.Error);
                    return;
                }
                reportPath = Argument(selected[0]);
                RequireScan(!File.Exists(reportPath), "Choose a new acceptance report path.");
                string evidence = Path.GetDirectoryName(reportPath);
                Directory.CreateDirectory(evidence);
                string expectedPath = Path.Combine(evidence, "expected-scan-levels.json");
                string projectPath = Path.Combine(evidence, "scan-project-id.txt");
                string homePath = Path.Combine(savePath, "room.json");
                var report = new JObject
                {
                    ["syntheticReplay"] = true, ["nativeIosTested"] = false,
                    ["physicalCaptureTested"] = false, ["referenceAccuracyTested"] = false
                };
                if (selected[0] == "-oisReopenScan")
                {
                    string id = File.ReadAllText(projectPath).Trim();
                    var target = project.HomeStore.ForProject(id);
                    string source = ScanProjectArchive.ReadVerified(target);
                    RequireScan(project.OpenSaved(target), project.Status);
                    RequireScan(JToken.DeepEquals(JToken.Parse(File.ReadAllText(expectedPath)), JArray.FromObject(project.Levels)),
                        "Fresh-process reopen changed the exact scan project.");
                    RequireScan(project.CanUndo, "Saved history was not restored.");
                    var before = JArray.FromObject(project.Levels);
                    project.Undo(false); project.Undo(true);
                    RequireScan(JToken.DeepEquals(before, JArray.FromObject(project.Levels)), "Undo/redo changed the saved scan project.");
                    RequireScan(ScanProjectArchive.ReadVerified(target) == source, "Source archive changed on reopen.");
                    preview.SetView(RoomView.Plan); Show(Page.Editor);
                    await CaptureScanEvidence(Path.Combine(evidence, "04-fresh-reopen.png"));
                    report["exactFreshProcessReopen"] = true;
                }
                else
                {
                    RequireScan(!Directory.Exists(savePath) && !File.Exists(expectedPath), "Acceptance requires a fresh isolated save directory.");
                    project.HomeStore.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(4, 3, 2.6))), 0);
                    byte[] homeBefore = File.ReadAllBytes(homePath);
                    RequireScan(ReviewScanFile(Argument("-oisScanFixture")), scanReview.Error);
                    RequireScan(!project.IsOpen && scanReview.Complete, "Review created a project before confirmation.");
                    await CaptureScanEvidence(Path.Combine(evidence, "01-scan-review.png"));
                    RequireScan(FinishScan(), project.Status);
                    var target = project.HomeStore.ForProject(project.LastScanProjectId);
                    string source = ScanProjectArchive.ReadVerified(target);
                    RequireScan(project.ApplySurfaces(RoomSurfaces.Default.WithWall(0,
                        new WallCoating(WallMaterial.SmoothPaint, "AABBCC", FinishSheen.Matte)), FloorFinish.Walnut), project.Status);
                    var walls = project.Walls.Where(w => !w.Shared).ToArray();
                    RequireScan(project.ApplyOpening(PlanOpening.OnWall("scan-door", walls[0], walls[0].Faces[0],
                        OpeningKind.SingleSwing, .6, .8, 2.04)), project.Status);
                    RequireScan(project.ApplyOpening(PlanOpening.OnWall("scan-window", walls[2], walls[2].Faces[0],
                        OpeningKind.Window, .8, .9, .8, 1)), project.Status);
                    var item = new FurnitureItem("known-stool", FurnitureAsset.Stool.Revision, new(-.5, -.5), 33)
                        .WithSize(new FurnitureSize(.6, .4, .6));
                    RequireScan(project.SetFurniture(project.Floor, item) && project.ToggleFurnitureLock(item.Id), project.Status);
                    await CaptureScanEvidence(Path.Combine(evidence, "02-edited-plan.png"));
                    preview.SetView(RoomView.Orbit); Show(Page.Editor);
                    await CaptureScanEvidence(Path.Combine(evidence, "03-edited-orbit.png"));
                    File.WriteAllText(expectedPath, JArray.FromObject(project.Levels).ToString(Formatting.Indented));
                    File.WriteAllText(projectPath, project.LastScanProjectId);
                    RequireScan(project.Save() && project.Close() && project.OpenSaved(target), project.Status);
                    RequireScan(JToken.DeepEquals(JToken.Parse(File.ReadAllText(expectedPath)), JArray.FromObject(project.Levels)),
                        "Save/reopen changed the exact scan project.");
                    RequireScan(homeBefore.SequenceEqual(File.ReadAllBytes(homePath)), "The existing home project changed.");
                    RequireScan(ScanProjectArchive.ReadVerified(target) == source, "Source archive changed during edits.");
                    report["reviewBeforeCreate"] = true;
                    report["materialsDoorWindowFurniture"] = true;
                    report["exactSaveReopen"] = true;
                    report["homeSavePreserved"] = true;
                    report["sourceArchivePreserved"] = true;
                }
                report["passed"] = true;
                File.WriteAllText(reportPath, report.ToString(Formatting.Indented));
                Debug.Log("OIS scan acceptance PASS: " + selected[0]);
                Application.Quit(0);
            }
            catch (Exception problem)
            {
                if (reportPath != null && !File.Exists(reportPath)) File.WriteAllText(reportPath,
                    new JObject { ["passed"] = false, ["error"] = problem.ToString() }.ToString(Formatting.Indented));
                Debug.LogError("OIS scan startup failed: " + problem);
                if (selected[0] != "-oisScanReplay") Application.Quit(1);
            }
        }

        static void RequireScan(bool valid, string message)
        { if (!valid) throw new InvalidDataException(message ?? "Scan acceptance failed."); }

        Task CaptureScanEvidence(string path) => RenderResizeEvidence(path, 1170, 2532);
    }
}
#endif

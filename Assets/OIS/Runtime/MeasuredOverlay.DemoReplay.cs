#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // No test runner or sockets in the portable release. Opt in with a fresh save folder
        // and only the three hash-pinned synthetic PDFs shipped alongside the application.
        async void RunPackagedSampleReplay()
        {
            var args = Environment.GetCommandLineArgs();
            string[] modes = { "-oisReviewShowcase", "-oisContinueShowcase", "-oisReopenRealPlans",
                "-oisVerifyRealPlans", "-oisVerifyPackagedSamples", "-oisVerifyObjectResizing", "-oisReopenObjectResizing", "-oisVerifyPhoneRepairs", "-oisVerifyCameraRepairs",
                "-oisVerifyEditorRedesign", "-oisReopenEditorRedesign" };
            var selected = args.Where(argument => modes.Contains(argument)).ToArray();
            if (selected.Length == 0) return;
            int store = Array.IndexOf(args, "-oisSaveDirectory");
            if (selected.Length != 1 || store < 0 || store + 1 >= args.Length ||
                !Path.IsPathFullyQualified(args[store + 1]))
            {
                Debug.LogError("OIS replay requires exactly one mode and an explicit absolute isolated save directory.");
                Application.Quit(1);
                return;
            }
            // Dispatch exactly one route before any async route can yield or open
            // a project. Ordinary startup has no mode and stays inert above.
            if (selected[0] is "-oisVerifyEditorRedesign" or "-oisReopenEditorRedesign")
            { RunEditorRedesignAcceptance(); return; }
            if (selected[0] is "-oisVerifyObjectResizing" or "-oisReopenObjectResizing" or "-oisVerifyPhoneRepairs" or "-oisVerifyCameraRepairs")
            { RunResizeAcceptanceReplay(); return; }
            if (selected[0] is "-oisReviewShowcase" or "-oisContinueShowcase") { RunShowcaseReview(); return; }
            if (selected[0] == "-oisReopenRealPlans") { RunRealPlanReopen(); return; }
            if (selected[0] == "-oisVerifyRealPlans") { RunRealPlanReplay(); return; }
            int run = Array.IndexOf(args, "-oisVerifyPackagedSamples");
            try
            {
                int save = Array.IndexOf(args, "-oisSaveDirectory");
                Check(save >= 0 && save + 1 < args.Length && Path.IsPathFullyQualified(args[save + 1]) &&
                    !Directory.Exists(args[save + 1]) && !File.Exists(args[save + 1]), "Specify a new absolute replay save directory.");
                Check(run + 1 < args.Length && Path.IsPathFullyQualified(args[run + 1]), "Specify the extracted Samples directory.");
                var root = args[run + 1];
                string river = Sample(root, "River Row.pdf", "D69F27A7031E03A6B0C51DE628B8E2B33DF30DD975F201E4E7070F25875F15C3");
                string ground = Sample(root, "A - Ground floor plan.pdf", "045F08154B9F003E964E065C5623D9F75602E98BA9627291ECECEFD2B4C0103B");
                string basement = Sample(root, "Z - Basement floor plan.pdf", "B6FD8B9257A59822F9D2E6AA71B66B621B609799592BA9226D3181B7AB6B3E0E");
                Application.runInBackground = true;
                await Task.Yield();
                await Replay(new[] { river }, new[]
                {
                    new ReplayScale(848, 657, 84, 109, 739.2, 584.92, 776.64, 548.2, 9.1, 6.1, 3, 5),
                    new ReplayScale(773, 617, 99, 115, 673.2, 551.26, 707.52, 517.6, 8.7, 6.1, 3, 5)
                }, "Ground floor", "Upper floor");
                await Replay(new[] { ground, basement }, new[]
                {
                    new ReplayScale(870, 677, 87, 116, 750.6, 598.69, 791.68, 558.4, 8.4, 5.6, 2, 4),
                    new ReplayScale(842, 608, 97, 108, 739.6, 540.48, 774.96, 505.8, 9.45, 5.85, 3, 5)
                }, "Basement", "Ground floor");
                StartPlanImport(new ReplaySelection(river));
                await WaitForReplayImport();
                EndPlanImport();
                Check(project.ImportedHouses().Count == 2 && !project.IsOpen, "Cancel changed the saved project list.");
                Debug.Log("OIS packaged sample replay PASS: 2 saved and reopened houses, 4 calibrated floors; cancel preserved both saves.");
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogError("OIS packaged sample replay FAILED: " + error);
                Application.Quit(1);
            }
        }

        async Task Replay(string[] paths, ReplayScale[] scripts, params string[] expectedNames)
        {
            var previous = project.ImportedHouses().Select(item => item.Id).ToArray();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            StartPlanImport(new ReplaySelection(paths));
            await WaitForReplayImport();
            Check(planImport.Errors.Count == 0, "One or more PDF samples failed to open.");
            Check(planImport.Assigned.Select(item => item.Name).SequenceEqual(expectedNames, StringComparer.OrdinalIgnoreCase),
                "Automatic level selection or order changed: " + string.Join(", ", planImport.Assigned.Select(item => item.Name)));
            if (paths.Length == 1) Check(planImport.Pages.Count == 3 && !planImport.Pages[0].Selected, "The cover sheet was selected.");
            for (int i = 0; i < scripts.Length; i++)
            {
                var item = planImport.Assigned[i];
                ReviewPlanPage(item);
                await WaitForReplayImport();
                Check(importRaster && item == importPage, "Page review did not load a raster.");
                var span = scripts[i];
                PlanPixel At(double x, double y) => new(x / span.Width * item.Width, y / span.Height * item.Height);
                Check(item.Calibrate(new PlanSpan { A = At(span.Left, span.Bottom), B = At(span.Right, span.Bottom), Metres = span.Known }) == null,
                    "Primary scale did not calibrate.");
                Check(item.Verify(new PlanSpan { A = At(span.CheckX, span.Top), B = At(span.CheckX, span.CheckY), Metres = span.Check }) == null,
                    "The independent span failed.");
                item.SetOrigin(At(span.Left, span.Top));
                ReturnToPlanPages();
            }
            RecognizeCalibratedLevels();
            await WaitForReplayImport();
            for (int i = 0; i < scripts.Length; i++)
            {
                var item = planImport.Assigned[i];
                Check(item.Recognition != null && item.AcceptRecognition() == null &&
                    item.Rooms.Count == scripts[i].Rooms && item.Openings.Count == scripts[i].Openings,
                    "Editable floor differed from the expected rooms or openings.");
            }
            FinishPlanImport();
            Check(project.IsImportedHouse && project.Levels.Count == 2 && preview.View == RoomView.Plan, "House did not open in 2D.");
            var groundId = project.ActiveLevel.Id;
            var second = project.Levels[1];
            Check(project.SelectLevel(second.Id) && project.ActiveLevel.Id == second.Id && preview.View == RoomView.Plan,
                "2D did not select the second level.");
            SetView(RoomView.Orbit);
            Check(project.SelectLevel(groundId) && project.ActiveLevel.Id == groundId && preview.View == RoomView.Orbit,
                "3D did not return to the first level.");
            Check(project.Apply(project.State.WithFinish(FloorFinish.Walnut)), project.Status);
            SetView(RoomView.Walk);
            Check(project.SelectLevel(second.Id) && preview.View == RoomView.Walk && project.Editable && project.ActiveLevel.Id == second.Id,
                "Walk did not select the upper level.");
            SetView(RoomView.Orbit);
            Check(project.SelectLevel(groundId) && project.Save() && project.Close(), "Could not save and close the edited house.");
            var slot = project.ImportedHouses().Single(item => !previous.Contains(item.Id));
            Check(project.OpenSaved(project.HomeStore.ForProject(slot.Id)) && project.ActiveLevel.Id == groundId &&
                project.State.Finish == FloorFinish.Walnut && project.Levels[1].Id == second.Id &&
                project.Levels.Select(level => level.Plan.Rooms.Count).SequenceEqual(scripts.Select(script => script.Rooms)) &&
                project.Levels.Select(level => level.Plan.Openings.Count).SequenceEqual(scripts.Select(script => script.Openings)),
                "Reopening changed the selected level, finish, rooms or openings.");
            Check(project.Close(), "Could not close the reopened house.");
            Show(Page.Projects);
            Debug.Log($"OIS packaged sample replay: {string.Join(" → ", expectedNames)}, real PDFs, calibrated, switched levels in 2D/3D/Walk, edited & reopened in {elapsed.ElapsedMilliseconds} ms (scripted, no human input).");
        }

        async Task WaitForReplayImport()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (importBusy && clock.Elapsed.TotalSeconds < 30) await Task.Delay(15);
            Check(!importBusy && planImport != null, "Import did not finish in 30 seconds.");
        }

        static string Sample(string root, string name, string expected)
        {
            string path = Path.Combine(root, name);
            var info = new FileInfo(path);
            Check(info.Exists && info.Length <= 2 * 1024 * 1024, "Missing packaged sample: " + name);
            using var sha = SHA256.Create();
            using var file = File.OpenRead(path);
            Check(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == expected, "Changed sample: " + name);
            return path;
        }

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        readonly struct ReplayScale
        {
            internal readonly int Width, Height, Rooms, Openings;
            internal readonly double Left, Top, Right, Bottom, CheckX, CheckY, Known, Check;
            internal ReplayScale(int width, int height, double left, double top, double right, double bottom,
                double checkX, double checkY, double known, double check, int rooms, int openings) =>
                (Width, Height, Left, Top, Right, Bottom, CheckX, CheckY, Known, Check, Rooms, Openings) =
                (width, height, left, top, right, bottom, checkX, checkY, known, check, rooms, openings);
        }

        sealed class ReplaySelection : IPlanImportProvider
        {
            readonly string[] paths;
            readonly PlatformPlanImport platform = new();
            internal ReplaySelection(params string[] files) => paths = files;
            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                return Task.FromResult(new PlanPickResult
                {
                    Files = paths.Select(path => new PlanPickedFile { Path = path, DisplayName = Path.GetFileName(path) }).ToArray()
                });
            }
            public Task<PlanDocumentInfo> InspectAsync(string path, PlanFileKind kind, CancellationToken cancellation) =>
                platform.InspectAsync(path, kind, cancellation);
            public Task RenderAsync(string path, PlanFileKind kind, int page, int size, string png, CancellationToken cancellation) =>
                platform.RenderAsync(path, kind, page, size, png, cancellation);
        }
    }
}
#endif

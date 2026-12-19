using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ois.Rooms;
using Ois.Rooms.Scanning;
using Ois.RoomPreview.Scanning;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        // A manually created house can contain imported pages alongside scanned levels.
        internal bool HasPlanReference => !DesigningLevel && Guid.TryParseExact(ActiveLevel?.SourceTag, "N", out _);

        internal bool AddScannedLevel(LevelPlacement placement, ScanReviewSession review)
        {
            if (!Editable || Draft != null || placement == null) return false;
            if (review == null || !review.Complete || review.CaptureJson == null)
                return Report("Review a complete capture before adding the level.");
            if (!ScanImporter.TryImportJson(review.CaptureJson, out var imported, out var error)) return Report(error);
            var level = new MeasuredLevel(Guid.NewGuid().ToString("N"), placement.Name, placement.Elevation,
                placement.Alignment, imported.Level.Plan, imported.Level.SourceTag);
            if (!CheckNewLevel(level)) return false;
            try
            {
                // Each capture needs its own archive, including repeated scans of the same room.
                var archive = new RoomSaveStore(Path.Combine(ReferenceDirectory, "levels", level.Id));
                ScanProjectArchive.Create(archive, review.CaptureJson, imported);
            }
            catch (Exception problem) when (IsStorageError(problem))
            { return Report("Could not save the scan. The review is still available."); }
            AppendLevels(new[] { level });
            return true;
        }

        internal bool AddImportedLevels(LevelPlacement placement, IReadOnlyList<PlanImportPage> pages)
        {
            if (!Editable || Draft != null || placement == null || pages == null || pages.Count == 0) return false;
            if (levels.Count + pages.Count > MeasuredLevel.MaxLevels)
                return Report($"Choose up to {MeasuredLevel.MaxLevels - levels.Count} more levels.");
            var additions = new List<MeasuredLevel>();
            double elevation = placement.Elevation;
            foreach (var page in pages)
            {
                if (page.Validate() is string error) return Report(error);
                additions.Add(new MeasuredLevel(page.Id, page.Name.Trim(), elevation, placement.Alignment,
                    page.EditableFloor(), page.Id));
                elevation += page.Rooms.Max(room => room.Interior.Height) + .15;
            }
            if (MeasuredLevel.ValidateHouse(Levels.Concat(additions).ToArray()) is string invalid) return Report(invalid);

            // Publish only fresh reference files. A failed batch must never overwrite
            // an existing reference or leave a partially appended set of levels.
            var staged = Path.Combine(ReferenceDirectory, ".pending-" + Guid.NewGuid().ToString("N"));
            var moved = new List<string>();
            try
            {
                for (int i = 0; i < pages.Count; i++) ImportedPlanReference.Save(staged, pages[i], levels.Count + i);
                foreach (string path in Directory.GetFiles(staged))
                {
                    string destination = Path.Combine(ReferenceDirectory, Path.GetFileName(path));
                    File.Move(path, destination);
                    moved.Add(destination);
                }
            }
            catch (Exception problem) when (PlanImportSession.IsPlanError(problem))
            {
                foreach (string path in moved)
                {
                    try { File.Delete(path); }
                    catch (Exception cleanup) when (IsStorageError(cleanup)) { }
                }
                return Report("Could not save the plan references. The review is still available.");
            }
            finally { PlanImportSession.TryDelete(staged); }
            AppendLevels(additions);
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ois.Rooms.Scanning;
using Ois.RoomPreview.Scanning;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        const string ScanProjectPrefix = "scan-";
        public string LastScanProjectId { get; private set; }

        public bool CreateScannedRoom(ScanReviewSession review, string title = null)
        {
            if (IsOpen || Draft != null) return Report("Close the open project before importing a scan.");
            if (review == null || !review.Complete || review.CaptureJson == null)
                return Report("Review a complete capture before creating the room.");
            // Reparse the immutable source at the commit boundary. UI review never bypasses validation.
            if (!ScanImporter.TryImportJson(review.CaptureJson, out var imported, out var error)) return Report(error);
            string id = ScanProjectPrefix + Guid.NewGuid().ToString("N");
            var target = HomeStore.ForProject(id);
            try
            {
                ScanProjectArchive.Create(target, review.CaptureJson, imported);
                if (!CreateHouse(target, new[] { imported.Level }, imported.Level.Id)) return false;
                title = Ois.Rooms.RoomSaveStore.NormalizeProjectTitle(title) ?? imported.Level.Plan.Rooms[0].Name;
                target.SaveProjectTitle(title);
                if (!Save()) { Close(true); return false; }
                LastScanProjectId = id;
                return true;
            }
            catch (Exception problem) when (IsStorageError(problem))
            {
                if (IsOpen && store == target) Close(true);
                return Report("Could not save the scanned room. The review is still available.");
            }
        }

        internal IReadOnlyList<ImportedHouse> ScannedProjects()
        {
            string root = Path.GetDirectoryName(SlotDirectory(HomeStore.ForProject(ScanProjectPrefix + "list")));
            if (!Directory.Exists(root)) return Array.Empty<ImportedHouse>();
            try
            {
                return Directory.EnumerateDirectories(root).Where(path =>
                    Path.GetFileName(path).StartsWith("p-" + ScanProjectPrefix, StringComparison.Ordinal) &&
                    Guid.TryParseExact(Path.GetFileName(path).Substring(2 + ScanProjectPrefix.Length), "N", out _))
                    .Select(path => (path, id: Path.GetFileName(path).Substring(2)))
                    .Where(item => HomeStore.ForProject(item.id).HasSave)
                    .Select(item => new ImportedHouse(item.id, HomeStore.ForProject(item.id).ReadProjectTitle("Scanned room"),
                        Directory.GetCreationTimeUtc(item.path), false)).OrderByDescending(item => item.Created).ToArray();
            }
            catch (Exception problem) when (IsStorageError(problem)) { return Array.Empty<ImportedHouse>(); }
        }
    }
}

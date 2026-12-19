using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        const string ImportedProjectPrefix = "plan-";

        internal bool IsImportedHouse => IsOpen &&
            IsImportSlot(Path.GetFileName(Path.GetDirectoryName(store.ReferenceDirectory)), out _);

        internal IReadOnlyList<ImportedHouse> ImportedHouses()
        {
            string projects = Path.GetDirectoryName(SlotDirectory(HomeStore.ForProject(ImportedProjectPrefix + "list")));
            if (!Directory.Exists(projects)) return Array.Empty<ImportedHouse>();
            try
            {
                var results = new List<ImportedHouse>();
                foreach (var path in Directory.EnumerateDirectories(projects))
                {
                    if (!IsImportSlot(Path.GetFileName(path), out string id)) continue;
                    var slot = HomeStore.ForProject(id);
                    if (!slot.HasSave && !slot.HasDraft) continue;
                    results.Add(new ImportedHouse(id, ReadTitle(path), Directory.GetCreationTimeUtc(path), slot.HasDraft));
                }
                return results.OrderByDescending(item => item.Created).ToArray();
            }
            catch (Exception error) when (PlanImportSession.IsPlanError(error)) { return Array.Empty<ImportedHouse>(); }
        }

        static bool IsImportSlot(string name, out string id)
        {
            id = name != null && name.StartsWith("p-" + ImportedProjectPrefix, StringComparison.Ordinal) ? name.Substring(2) : null;
            return id != null && Guid.TryParseExact(id.Substring(ImportedProjectPrefix.Length), "N", out _);
        }

        static string SlotDirectory(RoomSaveStore target) => Path.GetDirectoryName(target.ReferenceDirectory);

        static string ReadTitle(string path)
            => new RoomSaveStore(path).ReadProjectTitle("Imported house");

        internal sealed class ImportedHouse
        {
            internal string Id { get; }
            internal string Title { get; }
            internal DateTime Created { get; }
            internal bool HasDraft { get; }

            internal ImportedHouse(string id, string title, DateTime created, bool hasDraft) =>
                (Id, Title, Created, HasDraft) = (id, title, created, hasDraft);
        }

        internal bool CreateImportedHouse(IReadOnlyList<PlanImportPage> pages, string projectTitle = null)
        {
            if (IsOpen || Draft != null || pages == null || pages.Count is < 1 or > PlanImportLimits.MaxFloors)
                return Report($"Select 1 to {PlanImportLimits.MaxFloors} levels to create a new house.");
            double elevation = 0;
            var proposed = new List<MeasuredLevel>();
            foreach (var page in pages)
            {
                if (page.Validate() is string error) return Report(error);
                proposed.Add(new MeasuredLevel(page.Id, page.Name.Trim(), elevation, default, page.EditableFloor(),
                    sourceTag: page.Id));
                elevation += page.Rooms.Max(room => room.Interior.Height) + .15;
            }
            if (proposed.Select(level => level.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != proposed.Count)
                return Report("Give each level a distinct name.");
            if (MeasuredLevel.ValidateHouse(proposed) is string invalid) return Report(invalid);

            var target = HomeStore.ForProject(ImportedProjectPrefix + Guid.NewGuid().ToString("N"));
            string directory = SlotDirectory(target);
            if (Directory.Exists(directory)) return Report("Could not allocate a new project slot. Try creating the house again.");
            bool saved = false;
            string failure = "Could not create the imported house. The review is still open.";
            try
            {
                for (int i = 0; i < pages.Count; i++) ImportedPlanReference.Save(target.ReferenceDirectory, pages[i], i);
                string title = RoomSaveStore.NormalizeProjectTitle(projectTitle) ??
                    PlanImportSession.CleanName(Path.GetFileNameWithoutExtension(pages[0].DisplayName), "Imported house", 50);
                File.WriteAllText(Path.Combine(directory, "title.txt"), title);
                target.SaveProjectTitle(title);
                if (CreateHouse(target, proposed, proposed[0].Id) && Save()) return saved = true;
                failure = Status;
            }
            catch (Exception error) when (PlanImportSession.IsPlanError(error)) { }
            finally
            {
                if (!saved)
                {
                    if (IsOpen && store == target) Close(true);
                    if (Directory.Exists(directory)) PlanImportSession.TryDelete(directory);
                }
            }
            return Report(failure);
        }
    }
}

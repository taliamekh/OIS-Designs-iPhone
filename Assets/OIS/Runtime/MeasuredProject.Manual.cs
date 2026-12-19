using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        const string ManualProjectPrefix = "room-";

        // A new project must never reuse another project's committed save or draft.
        // Keep the empty legacy home slot for compatibility with existing installs.
        internal bool BeginManualProject(string title = null)
        {
            if (IsOpen || Draft != null) return Report("Close the open project before creating another project.");
            store = HomeStore.HasSave || HomeStore.HasDraft || HomeStore.IsProjectArchived
                ? HomeStore.ForProject(ManualProjectPrefix + Guid.NewGuid().ToString("N")) : HomeStore;
            revision = draftGeneration = 0;
            if (title != null && !RenameProject(store, title)) return false;
            ClearStatus();
            return true;
        }

        internal IReadOnlyList<ManualProject> ManualProjects()
        {
            string projects = Path.GetDirectoryName(SlotDirectory(HomeStore.ForProject(ManualProjectPrefix + "list")));
            if (!Directory.Exists(projects)) return Array.Empty<ManualProject>();
            try
            {
                var results = new List<ManualProject>();
                foreach (var path in Directory.EnumerateDirectories(projects))
                {
                    string name = Path.GetFileName(path);
                    if (!name.StartsWith("p-" + ManualProjectPrefix, StringComparison.Ordinal) ||
                        !Guid.TryParseExact(name.Substring(2 + ManualProjectPrefix.Length), "N", out _)) continue;
                    string id = name.Substring(2);
                    var target = HomeStore.ForProject(id);
                    bool draft = target.HasDraft;
                    if (!target.HasSave && !draft) continue;
                    string title = "Measured room";
                    try
                    {
                        title = (draft ? target.LoadDraft()?.Draft.Name : target.Load()?.Floor.Current.Rooms[0].Name) ?? title;
                    }
                    catch (Exception error) when (IsStorageError(error)) { }
                    results.Add(new ManualProject(id, target.ReadProjectTitle(title), Directory.GetCreationTimeUtc(path), draft));
                }
                return results.OrderByDescending(item => item.Created).ToArray();
            }
            catch (Exception error) when (IsStorageError(error)) { return Array.Empty<ManualProject>(); }
        }

        internal sealed class ManualProject
        {
            internal string Id { get; }
            internal string Title { get; }
            internal DateTime Created { get; }
            internal bool HasDraft { get; }

            internal ManualProject(string id, string title, DateTime created, bool hasDraft) =>
                (Id, Title, Created, HasDraft) = (id, title, created, hasDraft);
        }
    }
}

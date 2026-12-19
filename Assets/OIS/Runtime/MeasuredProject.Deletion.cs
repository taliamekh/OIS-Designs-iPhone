using System;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        internal bool DeleteProject(string stableId)
        {
            if (IsOpen || Draft != null) return Report("Close the open project before deleting a project.");
            try { HomeStore.ArchiveProject(stableId); ClearStatus(); return true; }
            catch (Exception error) when (IsStorageError(error) || error is ArgumentException) { return Report("Could not delete this project. Try again."); }
        }

    }
}

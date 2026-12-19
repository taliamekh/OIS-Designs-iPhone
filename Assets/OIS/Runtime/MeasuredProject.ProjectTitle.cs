using System;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        internal string ProjectTitle => (store ?? HomeStore).ReadProjectTitle(ActiveRoom?.Name ?? Draft?.Name ?? "Untitled project");

        internal bool RenameProject(RoomSaveStore target, string title)
        {
            if (target == null || RoomSaveStore.NormalizeProjectTitle(title) is not string clean)
                return Report("Use a project name with 1 to 80 characters on one line.");
            try
            {
                target.SaveProjectTitle(clean);
                ClearStatus();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                return Report("Could not save the project name. Your room files were kept.");
            }
        }
    }
}

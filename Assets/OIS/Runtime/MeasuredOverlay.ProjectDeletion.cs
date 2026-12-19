using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        RectTransform projectDeletionConfirmation;

        void ConfirmProjectDeletion(string stableId)
        {
            scroll.StopMovement();
            float offset = scroll.content.anchoredPosition.y;
            CloseProjectDeletionConfirmation();
            projectDeletionConfirmation = Place(layout, "Project deletion confirmation", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            Fill(projectDeletionConfirmation, new Color(0, 0, 0, .2f), raycast: true);
            float width = Mathf.Min(340, layout.rect.width - 24);
            var panel = Place(projectDeletionConfirmation, "Delete project dialog", Vector2.one * .5f, Vector2.one * .5f,
                new(-width / 2, -91), new(width / 2, 91));
            PanelSurface(panel);
            Label(panel, "Are you sure you want to delete this project?", 20, 74, 18, Ink, true, 20, center: true);
            var cancel = Place(panel, "Undo project deletion", Vector2.zero, new(.5f, 0), new(16, 16), new(-5, 60));
            Control(cancel, CloseProjectDeletionConfirmation);
            Label(cancel, "Undo", 0, 44, 14, Ink, true, center: true);
            var confirm = Place(panel, "Confirm project deletion", new(.5f, 0), Vector2.right, new(5, 16), new(-16, 60));
            bool committing = false;
            Control(confirm, () =>
            {
                if (committing) return;
                committing = true;
                if (!project.DeleteProject(stableId))
                {
                    committing = false;
                    CloseProjectDeletionConfirmation();
                    return;
                }
                ShowAtOffset(Page.Projects, offset);
            }, primary: true);
            confirm.GetComponent<Image>().color = Rgb(0x9d3739);
            confirm.Find("Fill").GetComponent<Image>().color = Rgb(0x9d3739);
            Label(confirm, "Confirm delete", 0, 44, 13, OnSolid, true, center: true);
        }

        void CloseProjectDeletionConfirmation()
        {
            if (projectDeletionConfirmation) Clear(projectDeletionConfirmation);
            projectDeletionConfirmation = null;
        }
    }
}

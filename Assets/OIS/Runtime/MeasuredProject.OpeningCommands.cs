using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        OpeningPreview activeOpeningPreview;
        bool CanEditOpenings => Editable && Draft == null && preview.View != RoomView.House;

        internal OpeningPreview BeginOpeningPreview()
        {
            CancelOpeningPreview(activeOpeningPreview);
            if (!CanEditOpenings) return null;
            return activeOpeningPreview = new OpeningPreview(Floor, ActiveLevel, activeRoom);
        }

        internal string PreviewOpening(OpeningPreview edit, PlanOpening proposal, PlanWall wall, WallFace face)
        {
            if (!OpeningContextValid(edit) || proposal == null || wall == null || face.Room == null)
                return "The opening edit is no longer current. Select the opening again.";
            if (edit.Proposal != null && edit.Proposal.Id != proposal.Id)
                return "Keep the same opening identity while editing.";
            if (SameOpeningProposal(edit.Proposal, proposal))
            {
                geometry.SetView(preview.View);
                return edit.Error;
            }
            edit.Proposal = proposal;
            edit.InvalidVisual?.Dispose();
            edit.InvalidVisual = null;
            var candidate = Floor.WithOpening(proposal);
            edit.Error = proposal.CheckData() ?? candidate.Validate();
            geometry.transform.position = LevelOffset;
            if (edit.Error == null) geometry.Show(candidate, ActiveRoom);
            else
            {
                // Invalid values remain a proposal. The committed wall/sweep is
                // restored, with a red real-pose marker instead of a bad cut.
                geometry.Show(Floor, ActiveRoom);
                edit.InvalidVisual = new OpeningProposalVisual(geometry.transform, proposal, wall, face);
            }
            geometry.SetView(preview.View);
            return edit.Error;
        }

        internal bool CommitOpeningPreview(OpeningPreview edit)
        {
            if (!OpeningContextValid(edit) || edit.Proposal == null || edit.Error != null) return false;
            var proposal = edit.Proposal;
            CloseOpeningPreview(edit);
            if (ApplyOpening(proposal)) return true;
            if (IsOpen && geometry) { geometry.Show(Floor, ActiveRoom); geometry.SetView(preview.View); }
            return false;
        }

        internal void CancelOpeningPreview(OpeningPreview edit)
        {
            if (edit == null || activeOpeningPreview != edit) return;
            CloseOpeningPreview(edit);
            if (IsOpen && geometry)
            {
                geometry.transform.position = LevelOffset;
                geometry.Show(Floor, ActiveRoom);
                geometry.SetView(preview.View);
            }
        }

        void CloseOpeningPreview(OpeningPreview edit)
        {
            activeOpeningPreview = null;
            edit.Closed = true;
            edit.InvalidVisual?.Dispose();
            edit.InvalidVisual = null;
        }

        bool OpeningContextValid(OpeningPreview edit) => edit != null && !edit.Closed && activeOpeningPreview == edit &&
            CanEditOpenings && Floor == edit.Before && ActiveLevel == edit.Level && activeRoom == edit.RoomId;

        static bool SameOpeningProposal(PlanOpening a, PlanOpening b) => a != null && b != null &&
            a.Id == b.Id && a.RoomId == b.RoomId && a.Edge == b.Edge && a.OtherRoomId == b.OtherRoomId && a.OtherEdge == b.OtherEdge &&
            a.Kind == b.Kind && a.Offset == b.Offset && a.Width == b.Width && a.Height == b.Height && a.Sill == b.Sill &&
            a.AtStart == b.AtStart && a.IntoAnchorRoom == b.IntoAnchorRoom && a.Casing == b.Casing && a.VisualStyleId == b.VisualStyleId;

        internal void ClearStaleOpeningPreview()
        {
            if (activeOpeningPreview != null && !OpeningContextValid(activeOpeningPreview)) CancelOpeningPreview(activeOpeningPreview);
        }

        void OnDestroy()
        {
            if (activeOpeningPreview != null) CloseOpeningPreview(activeOpeningPreview);
        }

        internal bool RemoveOpening(string id)
        {
            if (!CanEditOpenings || string.IsNullOrEmpty(id)) return false;
            CancelOpeningPreview(activeOpeningPreview);
            var legacy = Floor.Rooms.FirstOrDefault(room => id == "legacy:" + room.Id && room.Interior.DoorOffset.HasValue);
            var current = Floor.Openings.FirstOrDefault(opening => opening.Id == id);
            if (legacy == null && current == null) return false;
            var candidate = new FloorPlan(Floor.Rooms, Floor.Openings.Where(opening => opening.Id != id).ToArray());
            if (legacy != null) candidate = candidate.Edit(legacy.Edit(legacy.Interior.WithDoor(null)));
            if (!history.Apply(candidate, out var error)) return error == null || Report(error);
            Publish();
            return true;
        }

        internal sealed class OpeningPreview
        {
            internal readonly FloorPlan Before;
            internal readonly MeasuredLevel Level;
            internal readonly string LevelId, RoomId;
            internal PlanOpening Proposal;
            internal string Error;
            internal bool Closed;
            internal OpeningProposalVisual InvalidVisual;
            internal OpeningPreview(FloorPlan before, MeasuredLevel level, string roomId) =>
                (Before, Level, LevelId, RoomId) = (before, level, level.Id, roomId);
        }
    }
}

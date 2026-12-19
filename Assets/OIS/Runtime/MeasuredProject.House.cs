using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject
    {
        readonly List<LevelHistory> levels = new();
        readonly Dictionary<string, string> roomSelection = new();
        readonly Dictionary<string, MeasuredGeometry> houseGeometry = new();
        public MeasuredLevel ActiveLevel => history?.Current;
        public IReadOnlyList<MeasuredLevel> Levels => levels.Select(level => level.Current).ToArray();
        public bool Cutaway { get; private set; } = true;
        internal LevelPlacement DraftLevel { get; private set; }
        internal bool DesigningLevel => DraftLevel != null;
        internal Vector3 LevelOffset => DesigningLevel ? Vector3.zero : Offset(ActiveLevel);
        static Vector3 Offset(MeasuredLevel level) => level == null ? Vector3.zero :
            MeasuredGeometry.World(level.Alignment, level.Elevation);

        /// <summary>Open all measured levels together as an unsaved, editable project.</summary>
        public bool CreateHouse(IEnumerable<MeasuredLevel> levels, string activeLevelId = null) =>
            CreateHouse(HomeStore, levels, activeLevelId);

        /// <summary>Open the measured house in a separate store without modifying the default project.</summary>
        public bool CreateHouse(RoomSaveStore target, IEnumerable<MeasuredLevel> levels, string activeLevelId = null)
        {
            if (IsOpen || Draft != null) return Report("Close the open project before creating a house.");
            if (target == null) return Report("Choose a project folder for this house.");
            var proposed = levels?.Take(MeasuredLevel.MaxLevels + 1).ToArray();
            if (MeasuredLevel.ValidateHouse(proposed) is string error) return Report(error);
            activeLevelId ??= proposed[0].Id;
            if (!proposed.Any(level => level.Id == activeLevelId)) return Report("Choose a level in this house.");
            if (target.HasDraft) return Report("Resume or archive the existing room draft first.");
            if (!TryLoad(out var saved, target)) return false;
            if (saved != null) return Report("A project is already saved. Use an empty project store for a new house.");
            store = target;
            OpenHouse(proposed.Select(level => new LevelHistory(level)).ToArray(), activeLevelId, 0, false, null, true);
            return true;
        }

        public bool AddLevel(string name, double elevation, PlanPoint alignment, FloorPlan plan = null)
        {
            if (!Editable || Draft != null) return false;
            plan ??= FloorPlan.FromMeasured(Sample);
            var candidate = new MeasuredLevel(Guid.NewGuid().ToString("N"), name, elevation, alignment, plan);
            if (!CheckNewLevel(candidate)) return false;
            if (preview.View == RoomView.Walk && !preview.CanEnterWalk(plan, plan.Rooms[0]))
                return Report("There is no clear walking space in this level.");
            AppendLevels(new[] { candidate }, openPlan: false);
            return true;
        }

        bool CheckNewLevel(MeasuredLevel candidate)
        {
            if (levels.Count >= MeasuredLevel.MaxLevels) return Report("This house has the maximum number of levels.");
            if (candidate.Validate() is string error) return Report(error);
            return true;
        }

        void AppendLevels(IReadOnlyList<MeasuredLevel> additions, bool openPlan = true)
        {
            if (openPlan)
            {
                preview.SetToolBounds(null);
                preview.SetView(RoomView.Plan);
            }
            int first = levels.Count;
            levels.AddRange(additions.Select(level => new LevelHistory(level)));
            dirty = true;
            preview.InvalidateWalkContext();
            SelectLevelContext(levels[first]);
            preview.ResetView();
            ClearStatus();
        }

        internal bool DuplicateLevel(string sourceId, LevelPlacement placement, bool outlineOnly = false)
        {
            if (!Editable || Draft != null || placement == null) return false;
            var source = levels.Find(entry => entry.Current.Id == sourceId)?.Current.Plan;
            if (source == null) return Report("Choose a floor to duplicate.");
            if (outlineOnly)
            {
                if (HasDraft) return Report("Resume the existing room draft first.");
                if (levels.Count >= MeasuredLevel.MaxLevels) return Report("This house has the maximum number of levels.");
                if (placement.Validate() is string invalid) return Report(invalid);
                if (!source.TryExteriorDraft(out var draft, out var error)) return Report(error);
                return KeepDraft(draft, placement);
            }
            // Room and opening ids are local to a floor. Keep their links, including
            // shared openings and removed walls, without copying either furniture format.
            var rooms = source.Rooms.Select(room =>
            {
                var state = room.Interior;
                var empty = new RoomState(state.Width, state.Depth, state.Height, state.DoorOffset, finish: state.Finish);
                return new PlanRoom(room.Id, room.Name, room.Shape, room.Center, empty, room.Profile,
                    surfaces: room.Surfaces, wallGaps: room.WallGaps);
            }).ToArray();
            return AddDesignedPlan(placement, new FloorPlan(rooms, source.Openings));
        }

        internal bool AddDesignedRooms(IReadOnlyList<PlanRoom> rooms)
        {
            if (!DesigningLevel || Draft == null) return false;
            return AddDesignedPlan(DraftLevel, new FloorPlan(rooms));
        }

        bool AddDesignedPlan(LevelPlacement placement, FloorPlan plan)
        {
            if (!Editable || placement == null || (Draft != null && placement != DraftLevel)) return false;
            var candidate = new MeasuredLevel(Guid.NewGuid().ToString("N"), placement.Name, placement.Elevation,
                placement.Alignment, plan);
            if (!CheckNewLevel(candidate)) return false;
            if (Draft != null && !ClearRoomDraft(restoreScene: false)) return false;
            AppendLevels(new[] { candidate });
            return true;
        }

        public bool EditLevel(string name, double elevation, PlanPoint alignment)
        {
            if (!Editable || Draft != null) return false;
            if (!history.Apply(ActiveLevel.WithPlacement(name, elevation, alignment), out var error))
                return error == null || Report(error);
            Publish(true);
            return true;
        }

        public bool SelectLevel(string id)
        {
            if (!IsOpen || Draft != null || preview.View == RoomView.House) return false;
            var level = levels.Find(entry => entry.Current.Id == id);
            if (level == null) return false;
            if (history == level) return true;
            string remembered = roomSelection.GetValueOrDefault(level.Current.Id);
            var nextRoom = level.Current.Plan.Rooms.FirstOrDefault(room => room.Id == remembered) ?? level.Current.Plan.Rooms[0];
            if (preview.View == RoomView.Walk && !preview.CanEnterWalk(level.Current.Plan, nextRoom))
                return Report("There is no clear walking space in that level's selected room.");
            preview.InvalidateWalkContext();
            SelectLevelContext(level);
            preview.ResetView();
            Status = "";
            Notify();
            return true;
        }

        void SelectLevelContext(LevelHistory level, string roomId = null)
        {
            roomSelection[ActiveLevel.Id] = activeRoom;
            history = level;
            roomId ??= roomSelection.GetValueOrDefault(ActiveLevel.Id);
            activeRoom = Floor.Rooms.Any(room => room.Id == roomId) ? roomId : Floor.Rooms[0].Id;
            preview.ClearSelection();
            geometry.HideGhost();
            RenderFloor();
        }

        public void SetCutaway(bool value)
        {
            Cutaway = value;
            UpdateShell(preview.View, preview.Camera.transform.position);
            Notify();
        }

        internal void OnViewChanged(RoomView mode)
        {
            CancelFurnitureResize(activeFurnitureResize);
            CancelFurniturePose(activeFurniturePose);
            ClearHouseGeometry();
            if (mode != RoomView.House || !IsOpen) return;
            foreach (var level in levels.Select(entry => entry.Current).Where(level => level != ActiveLevel))
            {
                var renderer = geometry.CreateLevelRenderer(level.Id);
                renderer.transform.position = Offset(level);
                renderer.Show(level.Plan, level.Plan.Rooms[0]);
                houseGeometry.Add(level.Id, renderer);
            }
        }

        void ClearHouseGeometry()
        {
            foreach (var renderer in houseGeometry.Values)
            {
                renderer.Hide();
                Destroy(renderer.gameObject);
            }
            houseGeometry.Clear();
        }

        internal MeasuredGeometry RendererFor(string levelId) =>
            levelId == ActiveLevel?.Id ? geometry : houseGeometry.GetValueOrDefault(levelId);

        internal void UpdateShell(RoomView view, Vector3 eye)
        {
            if (!IsOpen) return;
            var finishing = preview.Overlay?.FinishingSurface;
            geometry.SetView(view, Cutaway, eye, finishing?.roomId, finishing?.edge);
            foreach (var renderer in houseGeometry.Values) renderer.SetView(view, Cutaway, eye);
        }

        internal UnityEngine.Bounds FitBounds(RoomFit scope)
        {
            bool house = scope == RoomFit.House;
            var bounds = new UnityEngine.Bounds();
            bool first = true;
            foreach (var entry in levels)
            {
                var level = entry.Current;
                if (!house && level != ActiveLevel) continue;
                var offset = Offset(level);
                foreach (var room in level.Plan.Rooms)
                {
                    if (scope == RoomFit.Room && room != ActiveRoom) continue;
                    foreach (var p in PlanGeometry.Offset(room.Reference(), -PlanGeometry.HalfWall))
                    {
                        Vector3 bottom = offset + MeasuredGeometry.World(p, -.12);
                        if (first) { bounds = new UnityEngine.Bounds(bottom, Vector3.zero); first = false; }
                        else bounds.Encapsulate(bottom);
                        bounds.Encapsulate(offset + MeasuredGeometry.World(p, room.Interior.Height + .06));
                    }
                }
            }
            return bounds;
        }
    }
}

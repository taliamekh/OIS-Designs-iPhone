using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredProject : MonoBehaviour
    {
        [SerializeField] RoomPreview preview;
        [SerializeField] MeasuredGeometry geometry;
        RoomSaveStore store, homeStore;
        public RoomSaveStore HomeStore => homeStore ??= DefaultStore();
        LevelHistory history;
        string activeRoom;
        long revision, draftGeneration;
        bool dirty;

        public static RoomState Sample => new(4, 3, 2.6);
        public FloorPlan Floor => history?.Current.Plan;
        static readonly PlanBounds BlankPlan = new(new[] { new PlanPoint(-2, -1.5), new PlanPoint(2, 1.5) });
        PlanBounds? floorBounds;
        public PlanBounds? Bounds { get => DesigningLevel ? BlankPlan : floorBounds; private set => floorBounds = value; }
        public double TallestRoom { get; private set; } = 2.6;
        public IReadOnlyList<PlanWall> Walls { get; private set; }
        public PlanRoom ActiveRoom => Floor?.Rooms.First(room => room.Id == activeRoom);
        public RoomState State => ActiveRoom?.Interior;
        internal FurnitureItem Furniture(string id) => ActiveRoom?.Furnishings.FirstOrDefault(item => item.Id == id);
        internal Transform FurnitureTransform(string id) => geometry ? geometry.FurnitureTransform(id) : null;
        internal bool SelectionBox(string id, bool pending, out Transform root, out Bounds bounds) =>
            geometry.SelectionBox(id, pending, out root, out bounds);
        internal void ShowGhost(FurnitureItem item) { if (geometry && ActiveRoom != null) geometry.ShowGhost(ActiveRoom, item); }
        internal bool HitGhost(Ray ray) => geometry && geometry.HitGhost(ray);
        internal void HideGhost() { if (geometry) geometry.HideGhost(); }
        internal bool GhostReady => geometry && geometry.GhostReady;
        internal bool GhostFailed => geometry && geometry.GhostFailed;
        internal bool FurnitureReady(string id) => geometry && geometry.FurnitureReady(id);
        internal bool FurnitureFailed(string id) => geometry && geometry.FurnitureFailed(id);

        internal string PreviewFurniture(FurnitureItem item)
        {
            if (item == null) return "Choose a furniture item.";
            var candidate = Floor.WithFurniture(activeRoom, item);
            if (ReferenceEquals(candidate, Floor) && !item.SameAs(Furniture(item.Id)))
                return "Unlock the object and its supported items before moving them.";
            return candidate.Validate();
        }

        internal bool SurfaceWallVisible(PlanWall wall) => wall != null && !wall.Removed && geometry &&
            geometry.WallVisual(wall).gameObject.activeInHierarchy;
        internal Color DefaultCeilingColour => geometry ? geometry.DefaultCeilingColour : Color.white;

        internal bool SetFurniture(FloorPlan before, FurnitureItem item)
        {
            if (!Editable || Draft != null || Floor != before || item == null) return false;
            var current = Furniture(item.Id);
            if (current?.Locked == true || (current != null && current.Revision != item.Revision) || item.Locked) return false;
            if (current != null) item = FurnitureConstraints.Constrain(Floor, activeRoom, current, item);
            if (item == null || item.SameAs(current)) return true;
            return ApplyFurniture(Floor.WithFurniture(activeRoom, item));
        }

        internal bool ToggleFurnitureLock(string id)
        {
            if (!Editable || Draft != null || Furniture(id) is not FurnitureItem item) return false;
            return ApplyFurniture(Floor.WithFurniture(activeRoom, item.ToggleLock()));
        }

        internal bool RemoveFurniture(string id)
        {
            if (!Editable || Draft != null) return false;
            if (ActiveRoom.Furnishings.Any(item => item.Support?.ItemId == id))
                return Report("Move the supported objects to another surface before deleting their support.");
            return ApplyFurniture(Floor.WithoutFurniture(activeRoom, id));
        }

        bool ApplyFurniture(FloorPlan floor)
        {
            if (!history.Apply(floor, out var error))
            {
                if (error != null) Report(error);
                return false;
            }
            dirty = true;
            Status = "";
            geometry.ShowFurniture(Floor);
            Notify();
            return true;
        }
        public RoomDraft Draft { get; private set; }
        public bool IsOpen => history != null;
        public bool Dirty => dirty;
        public bool HasSavedRoom => (store ??= HomeStore).HasSave;
        public bool HasDraft => (store ??= HomeStore).HasDraft;
        public bool Recovered { get; private set; }
        public bool CanUndo => history?.UndoEntries.Count > 0;
        public bool CanRedo => history?.RedoEntries.Count > 0;
        // View only protects the edit history, but existing unsaved changes still need Save and close.
        bool Writable => IsOpen && !Recovered && preview.View != RoomView.House;
        internal bool CanSave => Writable && Draft == null;
        public bool Editable => Writable && preview.Overlay?.ViewOnly != true;
        public string Status { get; private set; }
        public event Action Changed;

        public void Configure(RoomPreview camera, MeasuredGeometry renderer)
        {
            preview = camera;
            geometry = renderer;
        }

        void Awake()
        {
            store ??= HomeStore;
            geometry.Hide();
        }

        static RoomSaveStore DefaultStore()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-oisSaveDirectory");
            string directory = index >= 0 && index + 1 < args.Length && Path.IsPathRooted(args[index + 1])
                ? args[index + 1] : Path.Combine(Application.persistentDataPath,
                    PhoneLayout.DemoStorage ? "PhonePreviewDemo" : "MeasuredRoom");
            return new RoomSaveStore(directory);
        }

        public void UseStore(RoomSaveStore saveStore)
        {
            if (IsOpen || Draft != null) throw new InvalidOperationException("Close the open project before changing its home store.");
            store = homeStore = saveStore ?? throw new ArgumentNullException(nameof(saveStore));
        }

        public bool Create(RoomState room) => Create(PlanRoom.FromMeasured(room));

        bool Create(PlanRoom room)
        {
            if (IsOpen) return false;
            var floor = new FloorPlan(new[] { room });
            if (floor.Validate() is string error) return Report(error);
            if (!TryLoad(out var saved)) return false;
            if (saved != null) return Report("A project is already saved. Open it from Projects.");
            Open(new FloorHistory(floor), 0, false, room.Id, true);
            return true;
        }

        public bool OpenSaved() => OpenSaved(HomeStore);

        public bool OpenSaved(RoomSaveStore source)
        {
            if (IsOpen || Draft != null || source == null || !TryLoad(out var saved, source)) return false;
            if (saved == null) return Report("No saved room yet.");
            store = source;
            OpenHouse(saved.Levels, saved.ActiveLevelId, saved.Revision, saved.Recovered, null, false);
            return true;
        }

        void Open(FloorHistory restored, long savedRevision, bool recovered, string selected, bool unsaved)
        {
            OpenHouse(new[] { LevelHistory.FromFloor(restored) }, MeasuredLevel.GroundId,
                savedRevision, recovered, selected, unsaved);
        }

        void OpenHouse(IReadOnlyList<LevelHistory> restored, string levelId, long savedRevision,
            bool recovered, string selected, bool unsaved)
        {
            levels.Clear();
            levels.AddRange(restored);
            roomSelection.Clear();
            history = levels.First(level => level.Current.Id == levelId);
            activeRoom = selected ?? Floor.Rooms[0].Id;
            revision = savedRevision;
            Recovered = recovered;
            dirty = unsaved;
            Status = recovered ? "Opened the previous save. Close to protect the original files." : "";
            RenderFloor();
            preview.ResetForProject();
            Notify();
        }

        public bool Close(bool discard = false)
        {
            if (!IsOpen) return false;
            if (dirty && !discard) return Report("Save the room or discard the unsaved changes.");
            preview.InvalidateWalkContext();
            history = null;
            store = HomeStore;
            levels.Clear();
            roomSelection.Clear();
            ClearHouseGeometry();
            activeRoom = null;
            revision = 0;
            dirty = false;
            Recovered = false;
            Draft = null;
            DraftLevel = null;
            draftGeneration = 0;
            Status = "";
            preview.ClearSelection();
            geometry.Hide();
            Bounds = null;
            TallestRoom = 2.6;
            Notify();
            return true;
        }

        public bool Save()
        {
            if (!CanSave) return false;
            try
            {
                if (dirty) revision = store.SaveHouse(levels, ActiveLevel.Id, revision);
                dirty = false;
                if (preview && Floor != null)
                    ProjectCover.Capture(store, revision, preview.Camera, Floor, LevelOffset, (float)TallestRoom);
                Status = "Saved";
                Notify();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                Debug.LogWarning(error.Message);
                return Report(error is NotSupportedException ? error.Message :
                    "Could not save the room. Your edits are still open.");
            }
        }

        public bool SelectRoom(string id)
        {
            if (!IsOpen || preview.View == RoomView.House || !Floor.Rooms.Any(room => room.Id == id)) return false;
            if (activeRoom == id) return true;
            var next = Floor.Rooms.First(room => room.Id == id);
            if (preview.View == RoomView.Walk && !preview.CanEnterWalk(Floor, next))
                return Report("There is no clear walking space in that room.");
            preview.InvalidateWalkContext();
            activeRoom = id;
            preview.ClearSelection();
            geometry.SetLightFocus(activeRoom);
            geometry.Show(Floor, ActiveRoom);
            if (preview.View == RoomView.Walk) preview.ResetView();
            Status = "";
            Notify();
            return true;
        }

        public bool Apply(RoomState next) => ApplyRoomEdit(ActiveRoom?.Name, next);

        internal string ReferenceDirectory => store.ReferenceDirectory;

        internal bool ApplySurfaces(RoomSurfaces surfaces, FloorFinish? floorFinish = null)
        {
            if (!Editable || Draft != null) return false;
            var room = ActiveRoom;
            if ((surfaces ?? RoomSurfaces.Default).SameAs(room.Surfaces) &&
                (!floorFinish.HasValue || floorFinish.Value == room.Interior.Finish))
            {
                Status = "No changes";
                Notify();
                return true;
            }
            if (floorFinish.HasValue) room = room.Edit(room.Interior.WithFinish(floorFinish.Value));
            if (!history.Apply(Floor.Edit(room.WithSurfaces(surfaces)), out var error))
                return error == null || Report(error);
            Publish();
            return true;
        }

        public bool ApplyOpening(PlanOpening opening)
        {
            if (!Editable || Draft != null || opening == null) return false;
            var candidate = Floor.WithOpening(opening);
            if (ReferenceEquals(candidate, Floor))
            {
                Report("No changes");
                return true;
            }
            if (!history.Apply(candidate, out var error)) return Report(error);
            Publish();
            return true;
        }

        public void Undo(bool redo)
        {
            if (!Editable || Draft != null) return;
            var before = Floor;
            if (!(redo ? history.Redo() : history.Undo())) return;
            if (!Floor.Rooms.Any(room => room.Id == activeRoom))
            {
                activeRoom = Floor.Rooms[0].Id;
                preview.ClearSelection();
            }
            Publish(before.Rooms.Count != Floor.Rooms.Count);
        }

        public RoomMove BeginMove() =>
            Editable && Draft == null ? new RoomMove(Floor, Floor.Connected(activeRoom)) : null;

        public bool Move(RoomMove move, PlanPoint offset)
        {
            if (!Editable || Draft != null || move == null || move.Before != Floor) return false;
            if (!offset.IsValid) return Report("Enter a valid move offset.");
            if (offset.Length <= PlanGeometry.Epsilon) return true;
            if (Floor.Rooms.Any(room => move.Rooms.Contains(room.Id) && room.Furnishings.Any(item => item.Locked)))
                return Report("Unlock furniture in the connected rooms before moving them.");
            if (!history.Apply(move.Preview(offset), out var error)) return Report(error);
            Publish();
            return true;
        }

        public sealed class RoomMove
        {
            public FloorPlan Before { get; }
            public IReadOnlyCollection<string> Rooms => group;
            readonly HashSet<string> group;

            internal RoomMove(FloorPlan floor, HashSet<string> ids)
            {
                Before = floor;
                group = ids;
            }

            public FloorPlan Preview(PlanPoint offset) => Before.Translate(group, offset);
        }

        public bool StartDraft(string roomName, RoomShape shape, LevelPlacement newLevel = null)
        {
            if (IsOpen && !Editable) return false;
            if (Draft != null || HasDraft) return Report("Resume the existing room draft first.");
            if (newLevel != null)
            {
                if (!Editable) return false;
                if (levels.Count >= MeasuredLevel.MaxLevels) return Report("This house has the maximum number of levels.");
                if (newLevel.Validate() is string error) return Report(error);
            }
            else if (Floor?.Rooms.Count >= FloorPlan.MaxRooms) return Report("This floor plan is full.");
            var id = Guid.NewGuid().ToString("N");
            var draft = new RoomDraft(id, roomName, shape, Array.Empty<PlanPoint>(), null);
            if (shape != RoomShape.Drawn)
            {
                var size = shape == RoomShape.Square ? new RoomState(4, 4, 2.6) : Sample;
                var proposed = new PlanRoom(id, roomName, shape, default, size);
                draft = draft.WithRoom(newLevel == null ? PlaceBeside(proposed) : proposed);
            }
            return KeepDraft(draft, newLevel);
        }

        public bool ResumeDraft() => ResumeDraft(store);

        public bool ResumeDraft(RoomSaveStore source)
        {
            if ((IsOpen && (!Editable || store != source)) || source == null) return false;
            try
            {
                var saved = source.LoadDraft();
                if (saved == null) return Report("No room draft to resume.");
                if (IsOpen && Draft?.Id != saved.Draft.Id)
                    return Report("Close this project before reopening the draft.");
                store = source;
                Draft = saved.Draft;
                DraftLevel = saved.NewLevel;
                draftGeneration = saved.Generation;
                if (saved.Levels != null)
                    OpenHouse(saved.Levels, saved.ActiveLevelId, saved.Revision, false, saved.ActiveRoom, saved.Dirty);
                else if (saved.Floor != null)
                    Open(saved.Floor, saved.Revision, false, saved.ActiveRoom, saved.Dirty);
                else ClearStatus();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                return Report("The room draft could not be reopened. Its file was kept.");
            }
        }

        public bool AddCorner(PlanPoint point)
        {
            if (!CanDraw || !point.IsValid) return false;
            if (!WallDrawing.TryAppend(Draft, point, out var next, out var error)) return Report(error);
            return KeepDraft(next);
        }

        public bool RemoveCorner() => CanDraw && Draft.Corners.Count > 0 &&
            KeepDraft(WallDrawing.RemoveLast(Draft));

        bool CanDraw => Draft?.Shape == RoomShape.Drawn && (!IsOpen || Editable);

        public bool FinishOutline()
        {
            if (!CanDraw) return false;
            if (!WallDrawing.TryRooms(Draft, Sample.Height, out var rooms, out var error)) return Report(error);
            return rooms.Count == 1 ? KeepDraft(Draft.WithRoom(rooms[0])) : AddDraftRooms(rooms);
        }

        public PlanRoom SizeDraft(double width, double depth, double height)
        {
            if (Draft?.Proposed is not PlanRoom room) return null;
            var state = room.Interior.Resize(width, depth, height);
            var next = room.Edit(state);
            if ((width != room.Interior.Width || depth != room.Interior.Depth) && SteppedOutline(room) &&
                !TryResizeRoom(room, state, Array.Empty<PlanWall>(), true, out next, out var resizeError))
            {
                Report(resizeError);
                return null;
            }
            if (next.Validate() is string error)
            {
                Report(error);
                return null;
            }
            return room.Shape != RoomShape.Drawn && IsOpen && !DesigningLevel ? PlaceBeside(next) : next;
        }

        public bool PreviewDraft(PlanRoom room) => Draft != null && (!IsOpen || Editable) && KeepDraft(Draft.WithRoom(room));

        public bool AddDraftRoom(PlanRoom room) => AddDraftRooms(new[] { room });

        bool AddDraftRooms(IReadOnlyList<PlanRoom> rooms)
        {
            var room = rooms[0];
            if (Draft == null || Draft.Id != room.Id || (IsOpen && !Editable)) return false;
            if (DesigningLevel) return AddDesignedRooms(rooms);
            var candidate = Floor == null ? new FloorPlan(rooms) :
                new FloorPlan(Floor.Rooms.Concat(rooms).ToArray(), Floor.Openings);
            if (candidate.Validate() is string error) return Report(error);
            if (!DiscardDraft()) return false;
            if (!IsOpen)
            {
                Open(new FloorHistory(candidate), 0, false, room.Id, true);
                return true;
            }
            if (!history.Apply(candidate, out error)) return Report(error);
            activeRoom = room.Id;
            preview.ClearSelection();
            Publish(true);
            return true;
        }

        PlanRoom PlaceBeside(PlanRoom room)
        {
            if (!IsOpen) return room;
            var target = new PlanBounds(ActiveRoom.Reference());
            var source = new PlanBounds(room.Reference());
            var east = room.Translate(new PlanPoint(target.Max.X - source.Min.X, target.Min.Z - source.Min.Z));
            if (Floor.Add(east).Validate() == null) return east;
            var north = room.Translate(new PlanPoint(target.Min.X - source.Min.X, target.Max.Z - source.Min.Z));
            if (Floor.Add(north).Validate() == null) return north;
            var all = new PlanBounds(Floor.Rooms.SelectMany(item => item.Reference()));
            return room.Translate(new PlanPoint(all.Max.X + .5 - source.Min.X, all.Min.Z - source.Min.Z));
        }

        bool KeepDraft(RoomDraft next, LevelPlacement newLevel = null)
        {
            try
            {
                draftGeneration = store.SaveDraft(new RoomSaveStore.DraftSession(next, null, activeRoom,
                    revision, dirty, draftGeneration, IsOpen ? levels : null, ActiveLevel?.Id, newLevel ?? DraftLevel));
                Draft = next;
                if (newLevel != null)
                {
                    DraftLevel = newLevel;
                    preview.SetView(RoomView.Plan);
                    geometry.Hide();
                }
                ClearStatus();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                return Report("Could not save the draft. The previous draft was kept.");
            }
        }

        public bool DiscardDraft() => ClearRoomDraft(restoreScene: true);

        bool ClearRoomDraft(bool restoreScene)
        {
            if (Draft == null) return true;
            try
            {
                store.ClearDraft(Draft.Id, revision, draftGeneration);
                Draft = null;
                draftGeneration = 0;
                bool wasLevel = DesigningLevel;
                DraftLevel = null;
                if (restoreScene)
                {
                    if (wasLevel)
                    {
                        preview.SetToolBounds(null);
                        RenderFloor();
                        preview.ResetView();
                    }
                    ClearStatus();
                }
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                return Report("Could not close the draft. Its file was kept.");
            }
        }

        public void SuspendDraft()
        {
            Draft = null;
            DraftLevel = null;
            draftGeneration = 0;
            history = null;
            store = HomeStore;
            levels.Clear();
            roomSelection.Clear();
            ClearHouseGeometry();
            activeRoom = null;
            revision = 0;
            dirty = false;
            geometry.Hide();
            Bounds = null;
            TallestRoom = 2.6;
            ClearStatus();
        }

        public bool ArchiveDraft() => ArchiveDraft(store);

        public bool ArchiveDraft(RoomSaveStore source)
        {
            if (IsOpen || source == null) return false;
            try
            {
                source.ArchiveDraft();
                ClearStatus();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                return Report("Could not archive the room draft.");
            }
        }

        void Publish(bool fit = false)
        {
            dirty = true;
            Status = "";
            RenderFloor();
            if (fit) preview.ResetView();
            Notify();
        }

        void RenderFloor()
        {
            Bounds = Floor.Rooms.Count > 1 ? new PlanBounds(Floor.Rooms.SelectMany(room => room.Reference())) : null;
            TallestRoom = Floor.Rooms.Max(room => room.Interior.Height);
            Walls = Floor.Walls();
            if (DesigningLevel) { geometry.Hide(); return; }
            geometry.MeasuredShell = levels.Count > 1;
            geometry.transform.position = LevelOffset;
            geometry.SetLightFocus(activeRoom);
            geometry.Show(Floor, ActiveRoom);
            geometry.SetView(preview.View);
        }

        internal void ShowMoveReference(bool visible)
        {
            if (visible) geometry.Show(Floor, ActiveRoom);
            else geometry.Hide();
        }

        public bool Report(string message)
        {
            Status = message;
            Notify();
            return false;
        }

        public void ClearStatus() => Report("");
        void Notify()
        {
            ClearStaleFurnitureResizePreview();
            ClearStaleFurniturePosePreview();
            ClearStaleSurfacePreview();
            ClearStaleOpeningPreview();
            if (IsOpen) preview.ReconcileWalkingSpace();
            Changed?.Invoke();
        }

        bool TryLoad(out RoomSaveStore.Opened result, RoomSaveStore source = null)
        {
            result = null;
            try
            {
                result = (source ?? store).Load();
                return true;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                Debug.LogWarning(error.Message);
                return Report(error is NotSupportedException ? error.Message :
                    "The local room could not be opened. Its save files were kept.");
            }
        }

        static bool IsStorageError(Exception error) =>
            error is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException;
    }
}

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSupportTests
    {
        static PlanRoom Room() => PlanRoom.FromMeasured(new RoomState(6, 5, 3));
        static FurnitureItem Table() => new("table", FurnitureAsset.Table.Revision, default, 0);
        static FurnitureItem Small(string id = "decor") => new FurnitureItem(id, FurnitureAsset.Stool.Revision,
            default, 0).WithSize(new FurnitureSize(.15, .15, .2));
        static FurnitureItem On(FurnitureItem item, FurnitureItem support, int index = 0)
        {
            double height = FurnitureSupports.Height(support, index);
            return item.AtHeight(height, new FurnitureSupport(support.Id, index, height));
        }

        [Test]
        public void SupportedObjectFitsAndRejectsOverhangPenetrationAndMissingParent()
        {
            var room = Room();
            var table = Table();
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, table);
            var decor = On(Small(), table);
            Assert.That(plan.WithFurniture(room.Id, decor).Validate(), Is.Null);
            Assert.That(plan.WithFurniture(room.Id, decor.Pose(new(.3, 0), 0)).Validate(), Does.Contain("support"));
            Assert.That(plan.WithFurniture(room.Id, Small().AtHeight(.3)).Validate(), Does.Contain("support"));
            Assert.That(plan.WithFurniture(room.Id, decor).WithoutFurniture(room.Id, table.Id).Validate(), Does.Contain("support"));
            Assert.That(plan.WithFurniture(room.Id, decor).WithFurniture(room.Id, On(Small("second"), table)).Validate(), Does.Contain("overlap"));
        }

        [Test]
        public void SupportMovementRotationAndResizeMoveDescendantsAsOneHistoryEntry()
        {
            var room = Room(); var table = Table();
            var decor = On(Small().Pose(new(.1, 0), 0), table);
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, table).WithFurniture(room.Id, decor);
            var history = new FloorHistory(plan);
            var next = table.Pose(new(1, .5), 90).WithSize(new FurnitureSize(.7, .6, 1));
            Assert.That(history.Apply(plan.WithFurniture(room.Id, next), out var error), Is.True, error);
            var child = history.Current.Rooms[0].Furniture.Single(item => item.Id == decor.Id);
            Assert.That(child.Center.X, Is.EqualTo(1).Within(1e-8));
            Assert.That(child.Center.Z, Is.EqualTo(.4).Within(1e-8));
            Assert.That(child.Yaw, Is.EqualTo(90));
            Assert.That(child.Elevation, Is.EqualTo(1));
            Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current.Rooms[0].Furniture.Single(item => item.Id == decor.Id).SameAs(decor), Is.True);
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current.Rooms[0].Furniture.Single(item => item.Id == decor.Id).SameAs(child), Is.True);
        }

        [Test]
        public void LockedDescendantRejectsWholeSupportMovement()
        {
            var room = Room(); var table = Table();
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, table)
                .WithFurniture(room.Id, On(Small(), table).ToggleLock());
            Assert.That(plan.WithFurniture(room.Id, table.Pose(new(1, 0), 0)), Is.SameAs(plan));
        }

        [Test]
        public void LockThenUnlockPreservesPoseSupportAndIdentity()
        {
            var room = Room(); var table = Table(); var decor = On(Small(), table);
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, table).WithFurniture(room.Id, decor);
            var locked = plan.WithFurniture(room.Id, decor.ToggleLock());
            Assert.That(locked.Rooms[0].Furniture.Single(item => item.Id == decor.Id).Locked, Is.True);
            var unlocked = locked.WithFurniture(room.Id, locked.Rooms[0].Furniture.Single(item => item.Id == decor.Id).ToggleLock());
            Assert.That(unlocked.Rooms[0].Furniture.Single(item => item.Id == decor.Id).SameAs(decor), Is.True);
            Assert.That(unlocked.Validate(), Is.Null);
        }

        [Test]
        public void ShelfVoidAcceptsSupportAtInnerPlaneButRejectsSolidPanelInterpenetration()
        {
            var prior = FurnitureAsset.Browse.Where(asset => asset.Entry != null).Select(asset => asset.Entry).ToArray();
            var shelf = new CatalogueEntry { Id = "test-shelf", Version = "1", Sha256 = new string('a', 64), Name = "Shelf",
                Category = "Shelves", Width = 1, Depth = .5, Height = 1.2, MinX = -.5, MaxX = .5, MinZ = -.25, MaxZ = .25,
                Slots = Array.Empty<string>(), SupportSurfaces = new[] {
                    new FurnitureSupportSurface { MinX = -.45, MaxX = .45, MinZ = -.2, MaxZ = .2, Height = .3 },
                    new FurnitureSupportSurface { MinX = -.45, MaxX = .45, MinZ = -.2, MaxZ = .2, Height = .9 } },
                Solids = new[] { new FurnitureSolid { MinX = -.5, MaxX = .5, MinZ = -.25, MaxZ = .25, Bottom = .27, Top = .3 },
                    new FurnitureSolid { MinX = -.5, MaxX = .5, MinZ = -.25, MaxZ = .25, Bottom = .87, Top = .9 } } };
            try
            {
                FurnitureAsset.InstallCatalogue(prior.Append(shelf));
                var parent = new FurnitureItem("shelf", shelf.Revision, default, 0);
                var room = Room(); var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, parent);
                var decor = On(Small(), parent);
                Assert.That(plan.WithFurniture(room.Id, decor).Validate(), Is.Null);
                Assert.That(plan.WithFurniture(room.Id, decor.WithSize(new FurnitureSize(.15, .15, .7))).Validate(), Does.Contain("overlap"));
                Assert.That(plan.WithFurniture(room.Id, On(Small(), parent, 1)).Validate(), Is.Null);
            }
            finally { FurnitureAsset.InstallCatalogue(prior); }
        }

        [Test]
        public void SupportSchemaReopensExactPoseHistoryAndDraftWhileOldFloorItemsStayUnchanged()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-support-" + Guid.NewGuid().ToString("N"));
            try
            {
                var room = Room(); var table = Table(); var decor = On(Small(), table);
                var initial = new FloorPlan(new[] { room }).WithFurniture(room.Id, table);
                var history = new FloorHistory(initial);
                var store = new RoomSaveStore(folder);
                long revision = store.Save(history, 0);
                var old = File.ReadAllBytes(Path.Combine(folder, "room.json"));
                Assert.That(JObject.Parse(File.ReadAllText(Path.Combine(folder, "room.json")))["Version"].Value<int>(), Is.EqualTo(4));
                Assert.That(JsonConvert.SerializeObject(table), Does.Not.Contain("Support").And.Not.Contain("BottomHeight"));
                Assert.That(history.Apply(initial.WithFurniture(room.Id, decor), out var error), Is.True, error);
                revision = store.Save(history, revision);
                var opened = store.Load();
                Assert.That(JObject.Parse(File.ReadAllText(Path.Combine(folder, "room.json")))["Version"].Value<int>(), Is.EqualTo(8));
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.previous.json")), Is.EqualTo(old));
                Assert.That(opened.Floor.Current.Rooms[0].Furniture.Single(item => item.Id == decor.Id).SameAs(decor), Is.True);
                Assert.That(opened.Floor.Undo(), Is.True); Assert.That(opened.Floor.Redo(), Is.True);
                var draft = new RoomDraft("draft", "New room", RoomShape.Drawn, new[] { new PlanPoint(9, 9) }, null);
                store.SaveDraft(new RoomSaveStore.DraftSession(draft, opened.Floor, room.Id, revision, true));
                Assert.That(store.LoadDraft().Floor.Current.Rooms[0].Furniture.Single(item => item.Id == decor.Id).SameAs(decor), Is.True);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [Test]
        public void PermanentMultiWallDeletionKeepsFootprintMaterialsAndReopensWithUndo()
        {
            var room = Room(); var plan = new FloorPlan(new[] { room });
            var selected = plan.Walls().Where(wall => wall.Faces[0].Edge is 0 or 1).ToArray();
            var history = new FloorHistory(plan);
            var deleted = plan.WithoutWalls(selected);
            Assert.That(deleted.Validate(), Is.Null);
            Assert.That(deleted.Walls().Count(wall => wall.Removed), Is.EqualTo(2));
            Assert.That(deleted.Rooms[0].Inside(), Is.EqualTo(room.Inside()));
            Assert.That(deleted.Rooms[0].Surfaces, Is.SameAs(room.Surfaces));
            Assert.That(history.Apply(deleted, out var error), Is.True, error);
            string folder = Path.Combine(Path.GetTempPath(), "ois-wall-gap-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(folder); store.Save(history, 0);
                var opened = store.Load().Floor;
                Assert.That(opened.Current.Walls().Count(wall => wall.Removed), Is.EqualTo(2));
                Assert.That(opened.Undo(), Is.True); Assert.That(opened.Current.Walls().Any(wall => wall.Removed), Is.False);
                Assert.That(opened.Redo(), Is.True); Assert.That(opened.Current.Walls().Count(wall => wall.Removed), Is.EqualTo(2));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [Test]
        public void SharedWallDeletionRemovesBothFacesAndItsOpeningOnly()
        {
            var a = new PlanRoom("a", "A", RoomShape.Rectangle, default, new RoomState(4, 4, 3));
            var b = new PlanRoom("b", "B", RoomShape.Rectangle, new(4 + RoomState.WallThickness, 0), new RoomState(4, 4, 3));
            var floor = new FloorPlan(new[] { a, b });
            var shared = floor.Walls().Single(wall => wall.Shared);
            var door = PlanOpening.OnWall("door", shared, shared.Faces[0], OpeningKind.Doorway, 1, .9, 2.1);
            floor = floor.WithOpening(door);
            Assert.That(floor.Validate(), Is.Null);
            var next = floor.WithoutWalls(floor.Walls().Where(wall => wall.Shared));
            Assert.That(next.Validate(), Is.Null);
            Assert.That(next.Openings, Is.Empty);
            Assert.That(next.Rooms.All(room => room.WallGaps.Count == 1), Is.True);
            Assert.That(next.Walls().Single(wall => wall.Shared).Removed, Is.True);
        }
    }
}

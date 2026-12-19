using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class IndividualRoomEditingTests
    {
        [Test]
        public void NarrowImportedClosetAndWcKeepRealSpansAndFurnitureMustStillFit()
        {
            foreach (double width in new[] { .5, .72, 1.2 })
            {
                PlanPoint[] reference = { new(0, 0), new(width + .12, 0),
                    new(width + .12, 1.92), new(0, 1.92) };
                Assert.That(PlanRoom.TryDraw("wc", "WC", reference, 2.4, out var room, out var error), Is.True, error);
                Assert.That(room.Interior.Width, Is.EqualTo(width).Within(1e-9));
                Assert.That(new FloorPlan(new[] { room }).Validate(), Is.Null);
                RoomState bench = null;
                Assert.DoesNotThrow(() => bench = room.Interior.WithBench(0, 0, 0));
                if (width < RoomState.BenchWidth + .04) Assert.That(bench.Validate(), Does.Contain("bench needs more space"));
            }
            Assert.That(new RoomState(.49, 1.8, 2.4).Validate(), Does.Contain($"0.5 and {RoomState.MaximumSpan}"));
            var occupied = new PlanRoom("closet", "Closet", RoomShape.Rectangle, default,
                new RoomState(.5, 1.8, 2.4), furniture: new[]
                { new FurnitureItem("table", FurnitureAsset.Table.Revision, default, 0) });
            Assert.That(occupied.Validate(), Does.Contain("fit inside"));
        }

        [Test]
        public void FifteenMetreConcaveInteriorKeepsOpeningsFurnitureAndSafeHeightAfterSave()
        {
            PlanPoint[] outline = { new(0, 0), new(15.12, 0), new(15.12, 5),
                new(9, 5), new(9, 9), new(0, 9) };
            Assert.That(PlanRoom.TryDraw("large-import", "Living dining hall", outline, 3.2,
                out var drawn, out var error), Is.True, error);
            var stool = new FurnitureItem("large-stool", FurnitureAsset.Stool.Revision,
                new PlanPoint(14, 1) - drawn.Center, 0, locked: true);
            var room = new PlanRoom(drawn.Id, drawn.Name, drawn.Shape, drawn.Center,
                drawn.Interior.WithFinish(FloorFinish.Walnut), drawn.Profile, new[] { stool });
            var plan = new FloorPlan(new[] { room });
            var east = plan.Walls().Single(wall => wall.Faces.Single().Edge == 1);
            plan = plan.WithOpening(PlanOpening.OnWall("large-door", east, east.Faces.Single(),
                OpeningKind.Doorway, .8, 1, 2.3));
            var west = plan.Walls().Single(wall => wall.Faces.Single().Edge == 5);
            plan = plan.WithOpening(PlanOpening.OnWall("large-window", west, west.Faces.Single(),
                OpeningKind.Window, 1.5, 2, 1, 1));
            Assert.That(plan.Validate(), Is.Null);
            Assert.That(room.Interior.Width, Is.EqualTo(15).Within(1e-8));
            Assert.That(PlanGeometry.Contains(room.Inside(), new PlanPoint(12, 7)), Is.False);
            var history = new FloorHistory(plan);
            Assert.That(history.Apply(plan.Edit(room.Edit(room.Interior.Resize(15, 8.88, 2.2))), out error), Is.False);
            Assert.That(error, Does.Contain("ceiling"));
            Assert.That(history.Current, Is.SameAs(plan));
            Assert.That(history.Apply(plan.Edit(room.Edit(room.Interior.Resize(15, 8.88, 3.3))), out error), Is.True, error);
            string folder = Path.Combine(Path.GetTempPath(), "ois-large-room-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RoomSaveStore(folder);
                store.Save(history, 0);
                var reopened = store.Load().Floor.Current;
                Assert.That(reopened.Validate(), Is.Null);
                Assert.That(reopened.Rooms.Single().Interior.Width, Is.EqualTo(15).Within(1e-8));
                Assert.That(reopened.Rooms.Single().Interior.Height, Is.EqualTo(3.3));
                Assert.That(reopened.Rooms.Single().Furniture.Single().Id, Is.EqualTo(stool.Id));
                Assert.That(reopened.Rooms.Single().Furniture.Single().Locked, Is.True);
                Assert.That(reopened.Openings.Select(opening => opening.Id), Is.EqualTo(new[] { "large-door", "large-window" }));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

            Assert.That(PlanRoom.FromMeasured(new RoomState(RoomState.MaximumSpan, 2, 2.6)).Validate(), Is.Null);
            Assert.That(new RoomState(RoomState.MaximumSpan + .01, 2, 2.6).Validate(),
                Does.Contain($"{RoomState.MaximumSpan} m"));
        }

        [Test]
        public void ConcaveReferenceEditPreservesIdentityMaterialsAndWorldFurniturePose()
        {
            PlanPoint[] outline = { new(0, 0), new(5, 0), new(5, 2), new(3, 2), new(3, 4), new(0, 4) };
            Assert.That(PlanRoom.TryDraw("imported-l", "Library", outline, 2.6, out var drawn, out var error), Is.True, error);
            var surfaces = new RoomSurfaces(1.7, 35).WithWall(3,
                new WallCoating(WallMaterial.Brick, "AB805C", FinishSheen.Matte));
            var item = new FurnitureItem("stool", FurnitureAsset.Stool.Revision,
                new PlanPoint(1, 1) - drawn.Center, 25, locked: true);
            var room = new PlanRoom(drawn.Id, drawn.Name, drawn.Shape, drawn.Center,
                drawn.Interior.WithFinish(FloorFinish.Walnut), drawn.Profile, new[] { item }, surfaces);
            Assert.That(room.TryEditOutline(outline.Select(p => new PlanPoint(p.X * 1.2, p.Z)).ToArray(),
                room.Interior.Resize(5.88, 3.88, 2.9), out var edited, out error), Is.True, error);
            edited = edited.WithName("Reading room");
            Assert.That(edited.Id, Is.EqualTo(room.Id));
            Assert.That(edited.Interior.Finish, Is.EqualTo(FloorFinish.Walnut));
            Assert.That(edited.Surfaces, Is.SameAs(surfaces));
            Assert.That(edited.Profile.Count, Is.EqualTo(6));
            Assert.That(PlanGeometry.Contains(edited.Inside(), new PlanPoint(5, 3)), Is.False, "Keep the concave notch.");
            var kept = edited.Furniture.Single();
            Assert.That((edited.Center + kept.Center - room.Center - item.Center).Length, Is.LessThan(1e-9));
            Assert.That(kept.Id, Is.EqualTo(item.Id));
            Assert.That(kept.Locked, Is.True);
            Assert.That(kept.Yaw, Is.EqualTo(item.Yaw));
            Assert.That(room.Name, Is.EqualTo("Library"));

            var tooSmall = outline.Select(p => new PlanPoint(p.X * .13, p.Z)).ToArray();
            Assert.That(room.TryEditOutline(tooSmall, room.Interior, out _, out error), Is.False);
            Assert.That(error, Is.Not.Null);
            Assert.That(room.Furniture.Single(), Is.SameAs(item));
        }
    }
}

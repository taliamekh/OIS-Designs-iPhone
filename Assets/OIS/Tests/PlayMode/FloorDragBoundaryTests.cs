using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class FloorDragBoundaryTests
    {
        readonly FurnitureItem moving = new("moving", FurnitureAsset.Stool.Revision, default, 0);

        [Test]
        public void OffFloorPointerStopsAtFirstExitInsteadOfJumpingAcrossTheU()
        {
            var room = new PlanRoom("u", "Room", RoomShape.UShape, new(3, 2), new RoomState(6, 6, 3));
            var surfaces = new FurnitureDragSurfaces(room, moving);
            var floor = surfaces.Current(null);
            var ray = new PointerRay3(new(8, 10, 3), new(0, -1, 0));
            var result = surfaces.Resolve(ray, floor, double.PositiveInfinity, new(1, 3), default, out var target);
            Assert.That(result, Is.SameAs(floor));
            Assert.That(target.X, Is.EqualTo(2.1).Within(1e-6));
            Assert.That(target.Z, Is.EqualTo(3).Within(1e-6));
        }

        [Test]
        public void HeldFloorCannotBypassACloserSolidOrAcquireAHiddenSupport()
        {
            var table = new FurnitureItem("table", FurnitureAsset.Table.Revision, new(0, 1.3), 0);
            var room = new PlanRoom("r", "Room", RoomShape.Rectangle, default, new RoomState(4, 4, 3),
                furniture: new[] { table, moving });
            var surfaces = new FurnitureDragSurfaces(room, moving);
            var floor = surfaces.Current(null);
            // At the table's front edge the ray hits the vertical side of
            // its top, before reaching the wall or any support patch.
            var blocked = new PointerRay3(new(0, .5, 0), new(0, -.02, 1));
            Assert.That(surfaces.Resolve(blocked, floor, 2.001, default, default, out _), Is.Null);
            var above = new PointerRay3(new(0, 3, 1.3), new(0, -1, 0));
            var acquired = surfaces.Resolve(above, floor, double.PositiveInfinity, default, default, out _);
            Assert.That(acquired.Plane.ItemId, Is.EqualTo(table.Id));
            var behind = new PointerRay3(new(0, 3, 2.5), new(0, -1, 0));
            Assert.That(surfaces.Resolve(behind, acquired, 2, default, default, out _), Is.Null,
                "A held support cannot turn into a new floor placement through a wall.");
            Assert.That(surfaces.Resolve(behind, null, 2, default, default, out _), Is.Null);
        }
    }
}

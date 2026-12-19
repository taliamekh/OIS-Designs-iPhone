using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class FollowupGeometryConstraintTests
    {
        static PlanRoom Room(double width = 4, double depth = 4, double height = 3) =>
            PlanRoom.FromMeasured(new RoomState(width, depth, height));
        static FurnitureItem Bench(string id = "new", double width = 1, double depth = .46, double height = .521) =>
            new FurnitureItem(id, FurnitureAsset.Bench.Revision, default, 0).WithSize(new FurnitureSize(width, depth, height));

        [Test]
        public void NewOversizeFurnitureUsesLargestUniformScaleAndKeepsIdentityAndMaterial()
        {
            var room = Room(2, 2);
            var plan = new FloorPlan(new[] { room });
            var requested = Bench(width: 4, depth: 1, height: 1).WithColour("finish", "AABBCC");
            Assert.That(FurnitureConstraints.TryAutoFitNew(plan, room.Id, requested, out var fitted, out double scale), Is.True);
            Assert.That(scale, Is.EqualTo(.5).Within(1e-6));
            Assert.That(fitted.Width / requested.Width, Is.EqualTo(scale).Within(1e-10));
            Assert.That(fitted.Depth / requested.Depth, Is.EqualTo(scale).Within(1e-10));
            Assert.That(fitted.Height / requested.Height, Is.EqualTo(scale).Within(1e-10));
            Assert.That(fitted.Id, Is.EqualTo(requested.Id));
            Assert.That(fitted.Revision, Is.EqualTo(requested.Revision));
            Assert.That(fitted.SlotColours["finish"], Is.EqualTo("AABBCC"));
            Assert.That(plan.Rooms[0].Furniture, Is.Empty);
            Assert.That(plan.WithFurniture(room.Id, fitted).Validate(), Is.Null);
        }

        [Test]
        public void DefaultInsertionNeverGrowsOrChangesExistingObjectsAndCeilingIsPartOfFit()
        {
            var room = Room(); var plan = new FloorPlan(new[] { room });
            var normal = Bench();
            Assert.That(FurnitureConstraints.TryAutoFitNew(plan, room.Id, normal, out var same, out double full), Is.True);
            Assert.That(full, Is.EqualTo(1));
            Assert.That(same.SameAs(normal), Is.True);
            var placed = plan.WithFurniture(room.Id, normal);
            Assert.That(FurnitureConstraints.TryAutoFitNew(placed, room.Id, normal.WithSize(new FurnitureSize(8, 2, 1)), out _, out _), Is.False);
            Assert.That(placed.Rooms[0].Furniture.Single().SameAs(normal), Is.True);
            Assert.That(FurnitureConstraints.TryAutoFitNew(plan, room.Id, Bench("tall", 1, 1, 6), out var tall, out double scale), Is.True);
            Assert.That(scale, Is.EqualTo(.5).Within(1e-6));
            Assert.That(tall.Top, Is.LessThanOrEqualTo(room.Interior.Height + PlanGeometry.Epsilon));
        }

        [Test]
        public void ConcaveFitUsesInteriorInsteadOfBoundingBox()
        {
            var room = new PlanRoom("L", "L", RoomShape.LShape, default, new RoomState(6, 6, 3));
            var plan = new FloorPlan(new[] { room });
            Assert.That(FurnitureConstraints.TryAutoFitNew(plan, room.Id, Bench(width: 6, depth: 6, height: 1), out var fitted, out double scale), Is.True);
            Assert.That(scale, Is.EqualTo(.55).Within(1e-6));
            Assert.That(PlanGeometry.ContainsLoop(room.Inside(), fitted.Footprint(room.Center)), Is.True);
        }

        [Test]
        public void CrowdingDoesNotShrinkANormallySizedInsertion()
        {
            var room = Room(1, 1);
            var blocker = Bench("blocker", 1, 1, 1);
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, blocker);
            Assert.That(plan.Validate(), Is.Null);
            Assert.That(FurnitureConstraints.TryAutoFitNew(plan, room.Id, Bench(), out var fitted, out double scale), Is.False);
            Assert.That(fitted, Is.Null);
            Assert.That(scale, Is.EqualTo(1));
            Assert.That(plan.Rooms[0].Furniture.Single().SameAs(blocker), Is.True);
        }

        [Test]
        public void InvalidDragStopsAtNearestWallWithoutResizing()
        {
            var room = Room(); var item = Bench();
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, item);
            var result = FurnitureConstraints.Constrain(plan, room.Id, item, item.Pose(new PlanPoint(100, 0), 0));
            Assert.That(result.Center.X, Is.EqualTo(1.5).Within(1e-6));
            Assert.That(result.Center.Z, Is.EqualTo(0).Within(1e-6));
            Assert.That(result.Width, Is.EqualTo(item.Width));
            Assert.That(plan.WithFurniture(room.Id, result).Validate(), Is.Null);
            Assert.That(plan.Rooms[0].Furniture.Single().SameAs(item), Is.True);
        }

        [Test]
        public void CollisionCorrectionSelectsNearestContactAndKeepsLockedSupportTreeStill()
        {
            var room = Room();
            var table = new FurnitureItem("table", FurnitureAsset.Table.Revision, default, 0);
            var stool = new FurnitureItem("stool", FurnitureAsset.Stool.Revision, new PlanPoint(-1, 0), 0);
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, table).WithFurniture(room.Id, stool);
            var result = FurnitureConstraints.Constrain(plan, room.Id, stool, stool.Pose(default, 0));
            Assert.That(result.Center.Length, Is.EqualTo(.42).Within(1e-6));
            Assert.That(plan.WithFurniture(room.Id, result).Validate(), Is.Null);
            var child = new FurnitureItem("child", FurnitureAsset.Stool.Revision, default, 0, locked: true,
                size: new FurnitureSize(.1, .1, .1)).AtHeight(table.Height, new FurnitureSupport(table.Id, 0, table.Height));
            var supported = new FloorPlan(new[] { room }).WithFurniture(room.Id, table).WithFurniture(room.Id, child);
            var noOp = FurnitureConstraints.Constrain(supported, room.Id, table, table.Pose(new PlanPoint(1, 0), 0));
            Assert.That(noOp.SameAs(table), Is.True);
            Assert.That(supported.Rooms[0].Furniture.Single(item => item.Id == child.Id).SameAs(child), Is.True);
        }

        [Test]
        public void NearestIntersectionBeatsAnAlreadyValidFartherProjection()
        {
            var room = Room(8, 6);
            var horizontal = Bench("horizontal", 2, .2, 1);
            var vertical = Bench("vertical", .2, 2, 1).Pose(new PlanPoint(0, 1.1), 0);
            var mover = Bench("mover", .4, .4, .5).Pose(new PlanPoint(-2, -1), 0);
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, horizontal)
                .WithFurniture(room.Id, vertical).WithFurniture(room.Id, mover);
            Assert.That(plan.Validate(), Is.Null);
            var constrained = FurnitureConstraints.Constrain(plan, room.Id, mover, mover.Pose(new PlanPoint(0, .2), 0));
            Assert.That(Math.Abs(constrained.Center.X), Is.EqualTo(.3).Within(1e-6));
            Assert.That(constrained.Center.Z, Is.EqualTo(.3).Within(1e-6));
            Assert.That(plan.WithFurniture(room.Id, constrained).Validate(), Is.Null);
        }

        [Test]
        public void SupportedMovementStaysOnActualPlaneAndWithinSupportFootprint()
        {
            var room = Room();
            var table = new FurnitureItem("table", FurnitureAsset.Table.Revision, default, 0);
            var child = new FurnitureItem("child", FurnitureAsset.Stool.Revision, default, 0,
                size: new FurnitureSize(.1, .1, .1)).AtHeight(table.Height, new FurnitureSupport(table.Id, 0, table.Height));
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, table).WithFurniture(room.Id, child);
            var moved = FurnitureConstraints.Constrain(plan, room.Id, child, child.Pose(new PlanPoint(2, 0), 0));
            Assert.That(moved.Elevation, Is.EqualTo(table.Height));
            Assert.That(moved.Support.ItemId, Is.EqualTo(table.Id));
            Assert.That(FurnitureSupports.Contains(table, 0, moved, room.Center), Is.True);
            Assert.That(plan.WithFurniture(room.Id, moved).Validate(), Is.Null);
        }

        [Test]
        public void ExplicitResizeStopsBeforeCeilingAndDoesNotScaleItsSupportDescendant()
        {
            var room = Room(); var bench = Bench();
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, bench);
            var result = FurnitureConstraints.Constrain(plan, room.Id, bench, bench.WithSize(new FurnitureSize(1, .46, 6)));
            Assert.That(result.Height, Is.EqualTo(3).Within(2e-6));
            Assert.That(result.Width, Is.EqualTo(1));
            Assert.That(result.Depth, Is.EqualTo(.46));
            Assert.That(plan.WithFurniture(room.Id, result).Validate(), Is.Null);
        }

        [Test]
        public void MountedHeightEditStopsAtCeilingAndInsertionKeepsItsRequiredBottomHeight()
        {
            var previous = FurnitureAsset.Browse.Where(asset => asset.Entry != null).Select(asset => asset.Entry).ToArray();
            var entry = new CatalogueEntry { Id = "constraint-wall", Version = "1", Sha256 = new string('a', 64),
                Name = "Wall fixture", Category = "Decor", Width = 1, Depth = .1, Height = .5,
                MinX = -.5, MaxX = .5, MinZ = -.05, MaxZ = .05, WallMounted = true, Slots = Array.Empty<string>() };
            try
            {
                FurnitureAsset.InstallCatalogue(previous.Append(entry));
                var room = Room();
                var item = FurnitureMount.OnFace(new FurnitureItem("wall", entry.Revision, default, 0), room, 0, 2, 1);
                var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, item);
                var high = FurnitureMount.OnFace(item, room, 0, 2, 4);
                var constrained = FurnitureConstraints.Constrain(plan, room.Id, item, high);
                Assert.That(constrained.Elevation, Is.EqualTo(2.5).Within(2e-6));
                Assert.That(constrained.Mount.Edge, Is.EqualTo(0));
                Assert.That(plan.WithFurniture(room.Id, constrained).Validate(), Is.Null);
                var requested = new FurnitureItem("new-wall", entry.Revision, default, 0,
                    mount: new FurnitureMount(0, 2, 2), size: new FurnitureSize(1, .1, 2));
                Assert.That(FurnitureConstraints.TryAutoFitNew(new FloorPlan(new[] { room }), room.Id, requested, out var fitted, out double scale), Is.True);
                Assert.That(scale, Is.EqualTo(.5).Within(1e-6));
                Assert.That(fitted.Elevation, Is.EqualTo(2));
            }
            finally { FurnitureAsset.InstallCatalogue(previous); }
        }

        [TestCase(4)] [TestCase(5)] [TestCase(6)]
        public void NewProfilesKeepNormalizedBoundsCcwWindingAndRenderableOffset(int shape)
        {
            var loop = RoomShapeProfiles.Points((RoomShape)shape, 6, 5);
            var bounds = new PlanBounds(loop);
            Assert.That(bounds.Width, Is.EqualTo(6));
            Assert.That(bounds.Depth, Is.EqualTo(5));
            Assert.That(PlanGeometry.Area(loop), Is.GreaterThan(0));
            Assert.That(PlanGeometry.ValidLoop(loop), Is.True);
            Assert.That(PlanGeometry.ValidLoop(PlanGeometry.Offset(loop, -PlanGeometry.HalfWall)), Is.True);
            var indices = PlanGeometry.Triangulate(loop);
            Assert.That(indices.Length, Is.GreaterThan(0));
            Assert.That(indices.Length % 3, Is.EqualTo(0));
            double coveredArea = 0;
            var triangles = new System.Collections.Generic.List<PlanPoint[]>();
            for (int i = 0; i < indices.Length; i += 3)
            {
                var triangle = new[] { loop[indices[i]], loop[indices[i + 1]], loop[indices[i + 2]] };
                double area = PlanGeometry.Area(triangle);
                Assert.That(area, Is.GreaterThan(0), "Every rendered triangle must have positive winding and nonzero area.");
                Assert.That(PlanGeometry.Contains(loop, (triangle[0] + triangle[1] + triangle[2]) * (1d / 3)), Is.True);
                Assert.That(PlanGeometry.ContainsLoop(loop, triangle), Is.True, "A floor triangle must not bridge a concave notch.");
                Assert.That(triangles.Any(other => PlanGeometry.Overlaps(other, triangle)), Is.False,
                    "Floor triangles must not overlap and conceal an equal-area gap elsewhere.");
                triangles.Add(triangle);
                coveredArea += area;
            }
            Assert.That(coveredArea, Is.EqualTo(PlanGeometry.Area(loop)).Within(1e-9),
                "The mesh must cover the entire inside floor even when ear clipping discards a zero-area ear.");
            loop[0] = default;
            Assert.That(RoomShapeProfiles.Points((RoomShape)shape, 6, 5)[0].Length, Is.GreaterThan(0));
        }

        [TestCase(OpeningKind.SingleSwing)] [TestCase(OpeningKind.SurfaceSliding)] [TestCase(OpeningKind.PocketSliding)]
        public void CasingRoundtripsAndImmutableEditsKeepEveryOpeningField(OpeningKind kind)
        {
            var opening = new PlanOpening("door", "anchor", 2, "other", 0, kind, 1.23456789, .9, 2.1, 0,
                false, false, OpeningCasingStyle.Bevel);
            var changed = opening.WithOffset(1.4).WithSize(1, 2.2).WithHanding(true, false);
            Assert.That(changed.Casing, Is.EqualTo(OpeningCasingStyle.Bevel));
            Assert.That(changed.Id, Is.EqualTo(opening.Id));
            Assert.That(changed.OtherRoomId, Is.EqualTo(opening.OtherRoomId));
            Assert.That(changed.Kind, Is.EqualTo(kind));
            string saved = JsonConvert.SerializeObject(changed);
            Assert.That(JsonConvert.SerializeObject(JsonConvert.DeserializeObject<PlanOpening>(saved)), Is.EqualTo(saved));
            var old = JObject.Parse(JsonConvert.SerializeObject(opening));
            old.Remove("Casing");
            Assert.That(old.ToObject<PlanOpening>().Casing, Is.EqualTo(OpeningCasingStyle.Flat));
            Assert.That(opening.WithCasing(OpeningCasingStyle.None).CheckData(), Is.Null);
            Assert.That(opening.WithCasing((OpeningCasingStyle)100).CheckData(), Is.Not.Null);
            Assert.That(OpeningCasing.Section(OpeningCasingStyle.None), Is.Empty);
            Assert.That(OpeningCasing.Section(OpeningCasingStyle.Flat).Max(point => point.Z),
                Is.LessThan(OpeningCasing.Section(OpeningCasingStyle.Bevel).Max(point => point.Z)));
        }
    }
}

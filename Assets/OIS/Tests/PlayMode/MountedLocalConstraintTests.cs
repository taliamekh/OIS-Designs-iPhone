using System;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview.Tests
{
    // Pure immutable-model reproductions. Requires the shipped decor catalogue
    // and exact mesh occupancy cache; no scene, payload model or input is opened.
    public sealed class MountedLocalConstraintTests
    {
        const string ClockRevision = "ois.decor.wall-clock@2.0.0#189d7521948d491a58d55ca863e127341aba2b71a475e14e88ba3b9dac85e293";
        const string ShelfRevision = "ois.decor.floating-shelf@2.1.0#9b0c394bac2dae6538aad4d481582d598a7c4c3e7b0c2c6a0e0c2115f9974a4a";
        OccupancyGeometry clockGeometry, shelfGeometry;

        [SetUp]
        public void RequireActualClockAndShelfProfiles()
        {
            clockGeometry = Actual(ClockRevision);
            shelfGeometry = Actual(ShelfRevision);
            Assert.That(clockGeometry.Regions.Count, Is.GreaterThan(4), "The real clock's round occupied columns must replace a bounds-only proxy.");
        }
        static OccupancyGeometry Actual(string revision)
        {
            var asset = FurnitureAsset.Find(revision);
            Assert.That(asset, Is.Not.Null, "Install the shipped current decor catalogue before running " + nameof(MountedLocalConstraintTests));
            if (!FurnitureOccupancyGeometry.TryGet(revision, asset.Entry.Sha256, out var geometry))
            {
                var resource = Resources.Load<TextAsset>("OisFurnitureOccupancy");
                Assert.That(resource, Is.Not.Null, "The shipped exact-revision occupancy cache is required.");
                try { FurnitureOccupancyCache.InstallProfiles(resource.bytes); }
                finally { Resources.UnloadAsset(resource); }
                Assert.That(FurnitureOccupancyGeometry.TryGet(revision, asset.Entry.Sha256, out geometry), Is.True, revision);
            }
            Assert.That(geometry.Revision, Is.EqualTo(revision));
            Assert.That(geometry.PayloadSha256, Is.EqualTo(asset.Entry.Sha256));
            geometry.Prepare(); return geometry;
        }
        static PlanRoom Room() => new("local-wall-room", "Local wall room", RoomShape.Rectangle,
            new(1.3, -.8), new RoomState(6, 6, 3.4));
        static FurnitureItem Clock(PlanRoom room, double offset, double elevation) =>
            FurnitureMount.OnFace(new FurnitureItem("clock", ClockRevision, default, 0), room, 0, offset, elevation);
        static FurnitureItem Shelf(PlanRoom room, double offset, double elevation, FurnitureSize size = null) =>
            FurnitureMount.OnFace(new FurnitureItem("shelf", ShelfRevision, default, 0, size: size), room, 0, offset, elevation);
        static FloorPlan Plan(PlanRoom room, params FurnitureItem[] items)
        {
            var plan = new FloorPlan(new[] { room });
            foreach (var item in items) { Assert.That(item, Is.Not.Null, "The initial attachment must exist."); plan = plan.WithFurniture(room.Id, item); }
            Assert.That(plan.Validate(), Is.Null, "Every starting fixture must be physically valid."); return plan;
        }
        // A raw pointer intent may lie beyond a corner/floor. Do not commit it or
        // clamp it in the fixture: the constraint solver must find first contact.
        static FurnitureItem Intent(PlanRoom room, FurnitureItem before, double offset, double elevation)
        {
            var posed = FurnitureMount.OnFace(before, room, before.Mount.Edge, offset, elevation);
            if (posed != null) return posed;
            var loop = room.Inside(); var edge = loop[(before.Mount.Edge + 1) % loop.Length] - loop[before.Mount.Edge];
            return new FurnitureItem(before.Id, before.Revision,
                before.Center + edge * ((offset - before.Mount.Offset) / edge.Length), before.Yaw,
                before.Locked, before.SlotColours, new FurnitureMount(before.Mount.Edge, offset, elevation), before.Size);
        }
        static FurnitureItem Constrain(FloorPlan plan, PlanRoom room, FurnitureItem before, FurnitureItem requested)
        {
            var result = FurnitureConstraints.Constrain(plan, room.Id, before, requested);
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Id, Is.EqualTo(before.Id)); Assert.That(result.Revision, Is.EqualTo(before.Revision));
            Assert.That(result.Mount.Edge, Is.EqualTo(before.Mount.Edge), "A blocked local drag cannot acquire another wall.");
            Assert.That(result.Width, Is.EqualTo(before.Width)); Assert.That(result.Depth, Is.EqualTo(before.Depth));
            Assert.That(result.Height, Is.EqualTo(before.Height)); Assert.That(result.Yaw, Is.EqualTo(before.Yaw));
            Assert.That(result.Locked, Is.EqualTo(before.Locked)); Assert.That(result.SlotColours, Is.EqualTo(before.SlotColours));
            var next = plan.WithFurniture(room.Id, result);
            Assert.That(next.Validate(), Is.Null, "The entire returned transaction, including children, must validate.");
            Assert.That(next.Rooms.Single(r => r.Id == room.Id).Furnishings.Single(item => item.Id == result.Id).SameAs(result), Is.True);
            double dx = requested.Mount.Offset - before.Mount.Offset, dy = requested.Elevation - before.Elevation;
            double t = Math.Abs(dy) > 1e-10 ? (result.Elevation - before.Elevation) / dy :
                Math.Abs(dx) > 1e-10 ? (result.Mount.Offset - before.Mount.Offset) / dx : 0;
            Assert.That(t, Is.InRange(-1e-7, 1.0000001));
            Assert.That(result.Mount.Offset, Is.EqualTo(before.Mount.Offset + dx * t).Within(2e-6), "No lateral relocation outside the requested local path.");
            Assert.That(result.Elevation, Is.EqualTo(before.Elevation + dy * t).Within(2e-6));
            return result;
        }

        [TestCase(0.0)]
        [TestCase(1.3)]
        [TestCase(2.8)]
        public void DownwardClockStopsAtFirstLowMiddleOrHighShelfWithoutSeekingAnotherFreeZone(double elevation)
        {
            var room = Room(); var shelf = Shelf(room, 3, elevation);
            double top = shelf.Elevation + shelfGeometry.Bounds.Top * shelf.ScaleY;
            var clock = Clock(room, 3, top + .20);
            var plan = Plan(room, shelf, clock);
            var requested = Intent(room, clock, 3, elevation == 0 ? 0 : elevation - clock.Height - .15);
            if (elevation > 0)
                Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Null,
                    "The endpoint below this thin shelf really is clear: reaching it would tunnel through an intervening solid.");
            var result = Constrain(plan, room, clock, requested);
            Assert.That(result.Elevation, Is.EqualTo(top).Within(2e-6), "Stop at the first actual shelf surface, never below it or on the floor.");
            Assert.That(result.Mount.Offset, Is.EqualTo(clock.Mount.Offset).Within(1e-8));
            Assert.That(FurnitureOccupancyGeometry.Resolve(result), Is.SameAs(clockGeometry));
            var through = Intent(room, result, result.Mount.Offset, result.Elevation - .002);
            Assert.That(plan.WithFurniture(room.Id, through).Validate(), Is.Not.Null, "A further downward step must enter the measured shelf solid.");
            Assert.That(plan.Rooms[0].Furnishings.Single(item => item.Id == clock.Id).SameAs(clock), Is.True, "Solving does not mutate its source floor.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FloorAndCeilingRequestsStopAtTheirLocalBoundary(bool upward)
        {
            var room = Room(); var clock = Clock(room, 3, 1.4); var plan = Plan(room, clock);
            var requested = Intent(room, clock, 3, upward ? 5 : -.6);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Not.Null);
            var result = Constrain(plan, room, clock, requested);
            Assert.That(result.Elevation, Is.EqualTo(upward ? room.Interior.Height - clock.Height : 0).Within(2e-6));
            Assert.That(result.Mount.Offset, Is.EqualTo(clock.Mount.Offset));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WallCornerKeepsTheOriginalFaceAndStopsBeforeItsAttachmentClearance(bool far)
        {
            var room = Room(); var clock = Clock(room, 3, 1.4); var plan = Plan(room, clock);
            var requested = Intent(room, clock, far ? 7 : -1, clock.Elevation);
            var result = Constrain(plan, room, clock, requested);
            double span = (room.Inside()[1] - room.Inside()[0]).Length;
            double boundary = far ? span - .025 + clock.MinX : .025 + clock.MaxX;
            Assert.That(result.Mount.Offset, Is.EqualTo(boundary).Within(2e-6));
            Assert.That(result.Elevation, Is.EqualTo(clock.Elevation));
        }

        [Test]
        public void WindowFrameCannotBeCrossedEvenWhenTheFarSideEndpointIsValid()
        {
            var room = Room(); var initial = new FloorPlan(new[] { room });
            var wall = initial.Walls().Single(value => value.Faces.Any(face => face.Room.Id == room.Id && face.Edge == 0));
            var opening = PlanOpening.OnWall("frame-obstruction", wall, wall.Faces.Single(), OpeningKind.Window, 2.5, 1, 1.2, 1);
            var clock = Clock(room, 1.5, 1.35);
            var plan = initial.WithOpening(opening).WithFurniture(room.Id, clock);
            Assert.That(plan.Validate(), Is.Null);
            var requested = Intent(room, clock, 4.5, clock.Elevation);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Null);
            var cut = plan.Walls().SelectMany(value => value.Cuts).Single();
            var edge = room.Inside()[1] - room.Inside()[0];
            double frameStart = PlanGeometry.Along(cut.Point(cut.Start - WallOpening.FrameExtent), room.Inside()[0], edge * (1 / edge.Length));
            var result = Constrain(plan, room, clock, requested);
            Assert.That(result.Mount.Offset, Is.EqualTo(frameStart + clock.MinX).Within(2e-6), "Stop beside the real frame rather than jumping across its aperture.");
            Assert.That(result.Mount.Offset, Is.LessThan(3));
            Assert.That(plan.WithFurniture(room.Id, Intent(room, result, result.Mount.Offset + .002, result.Elevation)).Validate(), Is.Not.Null);
        }

        [Test]
        public void RemovedWallGapCannotBeCrossedToASeparateValidAttachmentZone()
        {
            var room = Room().WithWallGaps(new[] { new WallGap(0, .45, .55) });
            var clock = Clock(room, 1.8, 1.4); var plan = Plan(room, clock);
            var requested = Intent(room, clock, 4.2, clock.Elevation);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Null);
            var reference = room.Reference(); var referenceEdge = reference[1] - reference[0];
            var insideEdge = room.Inside()[1] - room.Inside()[0];
            double start = PlanGeometry.Along(reference[0] + referenceEdge * .45, room.Inside()[0], insideEdge * (1 / insideEdge.Length));
            var result = Constrain(plan, room, clock, requested);
            Assert.That(result.Mount.Offset, Is.EqualTo(start + clock.MinX).Within(2e-6));
            Assert.That(result.Mount.Offset, Is.LessThan(3));
            Assert.That(plan.WithFurniture(room.Id, Intent(room, result, result.Mount.Offset + .002, result.Elevation)).Validate(), Is.Not.Null);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ExplicitRemountRejectsOccupiedTargetWithoutFindingAnotherFreePose(int targetEdge)
        {
            var room = Room(); var clock = Clock(room, 3, 1.4);
            var obstruction = FurnitureMount.OnFace(new FurnitureItem("target-clock", ClockRevision, default, 0), room, targetEdge, 3, 1.4);
            var plan = Plan(room, clock, obstruction);
            var requested = FurnitureMount.OnFace(clock, room, targetEdge, 3, 1.4);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Not.Null);
            var free = FurnitureMount.OnFace(clock, room, targetEdge, 1, 1.4);
            Assert.That(plan.WithFurniture(room.Id, free).Validate(), Is.Null, "The wall has free space, but it was not the user's target.");
            Assert.That(FurnitureConstraints.Constrain(plan, room.Id, clock, requested).SameAs(clock), Is.True);
            Assert.That(FurnitureConstraints.Constrain(plan, room.Id, clock, free).SameAs(free), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExplicitShelfRemountMovesItsSupportedTreeOrRejectsLockedDescendant(bool locked)
        {
            var room = Room(); var shelf = Shelf(room, 3, 1);
            double height = FurnitureSupports.Height(shelf, 0);
            var child = new FurnitureItem("remount-child", FurnitureAsset.Stool.Revision, shelf.Center, shelf.Yaw,
                size: new FurnitureSize(.08, .08, .1), support: new FurnitureSupport(shelf.Id, 0, height));
            if (locked) child = child.ToggleLock();
            var plan = Plan(room, shelf, child);
            var requested = FurnitureMount.OnFace(shelf, room, 2, 3, 1.2);
            var result = FurnitureConstraints.Constrain(plan, room.Id, shelf, requested);
            if (locked) Assert.That(result.SameAs(shelf), Is.True);
            else
            {
                Assert.That(result.SameAs(requested), Is.True);
                var moved = plan.WithFurniture(room.Id, result).Rooms[0].Furnishings.Single(item => item.Id == child.Id);
                Assert.That(moved.Support.ItemId, Is.EqualTo(shelf.Id));
                Assert.That((moved.Center - requested.Center).Length, Is.EqualTo((child.Center - shelf.Center).Length).Within(1e-8));
                Assert.That(moved.Elevation, Is.EqualTo(FurnitureSupports.Height(requested, 0)).Within(1e-8));
            }
        }

        [Test]
        public void DiagonalContactPreservesIntentThenAllowsTangentialMotionAndRepeatedVerticalReversals()
        {
            var room = Room(); var shelf = Shelf(room, 3, 1.1); var clock = Clock(room, 2.8, 2);
            var plan = Plan(room, shelf, clock); var requested = Intent(room, clock, 3.15, .4);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Null);
            var contact = Constrain(plan, room, clock, requested);
            double top = shelf.Elevation + shelfGeometry.Bounds.Top;
            Assert.That(contact.Elevation, Is.EqualTo(top).Within(2e-6));
            Assert.That(contact.Mount.Offset, Is.GreaterThan(clock.Mount.Offset));
            Assert.That(contact.Mount.Offset, Is.LessThan(requested.Mount.Offset));
            plan = plan.WithFurniture(room.Id, contact);
            var tangent = Intent(room, contact, contact.Mount.Offset + .08, contact.Elevation);
            var current = Constrain(plan, room, contact, tangent);
            Assert.That(current.SameAs(tangent), Is.True, "Contact must allow local motion parallel to the shelf surface.");
            plan = plan.WithFurniture(room.Id, current);
            for (int i = 0; i < 6; i++)
            {
                var blocked = Constrain(plan, room, current, Intent(room, current, current.Mount.Offset, .4));
                Assert.That(blocked.Elevation, Is.EqualTo(current.Elevation).Within(2e-6), "Repeated blocked updates cannot creep through the shelf.");
                Assert.That(blocked.Mount.Offset, Is.EqualTo(current.Mount.Offset).Within(1e-8));
                var away = Intent(room, current, current.Mount.Offset, current.Elevation + .20);
                var reversed = Constrain(plan, room, current, away);
                Assert.That(reversed.SameAs(away), Is.True, "Reversing away from contact must respond immediately.");
                plan = plan.WithFurniture(room.Id, reversed);
                current = Constrain(plan, room, reversed, Intent(room, reversed, reversed.Mount.Offset, .4));
                Assert.That(current.Elevation, Is.EqualTo(top).Within(2e-6));
                Assert.That(current.Mount.Offset, Is.EqualTo(tangent.Mount.Offset).Within(1e-8));
                plan = plan.WithFurniture(room.Id, current);
            }
        }

        [Test]
        public void ActualRoundClockEmptyCornerDoesNotBecomeASolidBoundingRectangleDuringMovement()
        {
            var room = Room(); var clock = Clock(room, 3, 1.4);
            var tip = Shelf(room, 3.135, 1.405, new FurnitureSize(.02, .08, .015));
            var plan = Plan(room, clock, tip);
            var clockPose = FurnitureOccupancyGeometry.Pose(clock, room.Center);
            var tipPose = FurnitureOccupancyGeometry.Pose(tip, room.Center);
            Assert.That(PlanGeometry.Overlaps(clockPose.Footprint(clockPose.Geometry.Bounds), tipPose.Footprint(tipPose.Geometry.Bounds)), Is.True);
            Assert.That(Math.Min(clockPose.Bounds.Top, tipPose.Bounds.Top), Is.GreaterThan(Math.Max(clockPose.Bounds.Bottom, tipPose.Bounds.Bottom)));
            Assert.That(FurnitureOccupancyGeometry.Intersects(clockPose, tipPose), Is.False, "The real round clock leaves this lower outside corner empty.");
            var requested = Intent(room, clock, clock.Mount.Offset + .005, clock.Elevation);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Null);
            Assert.That(Constrain(plan, room, clock, requested).SameAs(requested), Is.True,
                "A narrow valid local translation cannot be rejected by a universal box proxy.");
        }

        [Test]
        public void SupportChildHitsAClockBeforeItsShelfAndTheCompleteTreeKeepsIdentityAndUndo()
        {
            var room = Room(); var shelf = Shelf(room, 2.3, 1); var clock = Clock(room, 3.4, 1.08);
            double plane = FurnitureSupports.Height(shelf, 0);
            // The child rests near the shelf's wall-side edge, inside its real
            // support patch and in the clock's depth band; the shelf centre is
            // farther into the room and would never actually touch this clock.
            var edge = room.Inside()[1] - room.Inside()[0];
            var childCenter = shelf.Center - edge.Left * (.06 / edge.Length);
            var child = new FurnitureItem("supported-object", FurnitureAsset.Stool.Revision, childCenter, shelf.Yaw,
                size: new FurnitureSize(.08, .08, .25), support: new FurnitureSupport(shelf.Id, 0, plane));
            var plan = Plan(room, shelf, child, clock);
            var requested = Intent(room, shelf, 4.3, shelf.Elevation);
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Null, "The far-side endpoint is clear for the entire tree.");
            var result = Constrain(plan, room, shelf, requested);
            Assert.That(result.Mount.Offset, Is.GreaterThan(shelf.Mount.Offset + .3));
            Assert.That(result.Mount.Offset, Is.LessThan(clock.Mount.Offset), "The child's obstruction cannot make its parent jump to the clear far side.");
            var next = plan.WithFurniture(room.Id, result);
            var moved = next.Rooms[0].Furnishings.Single(item => item.Id == child.Id);
            var delta = result.Center - shelf.Center;
            Assert.That((moved.Center - child.Center - delta).Length, Is.LessThan(1e-8));
            Assert.That(moved.Revision, Is.EqualTo(child.Revision)); Assert.That(moved.Support.ItemId, Is.EqualTo(shelf.Id));
            Assert.That(moved.Support.SurfaceIndex, Is.EqualTo(child.Support.SurfaceIndex));
            Assert.That(moved.Elevation, Is.EqualTo(FurnitureSupports.Height(result, 0)).Within(1e-8));
            Assert.That(moved.Width, Is.EqualTo(child.Width)); Assert.That(moved.Height, Is.EqualTo(child.Height));
            Assert.That(FurnitureSupports.Contains(result, 0, moved, room.Center), Is.True);
            Assert.That(next.Rooms[0].Furnishings.Single(item => item.Id == clock.Id).SameAs(clock), Is.True);
            Assert.That(plan.WithFurniture(room.Id, Intent(room, result, result.Mount.Offset + .002, result.Elevation)).Validate(), Is.Not.Null,
                "A further local move must enter the clock with the child, although the shelf itself clears below it.");
            var history = new FloorHistory(plan);
            Assert.That(history.Apply(next, out var error), Is.True, error); Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current.Rooms[0].Furnishings.Single(item => item.Id == child.Id).SameAs(child), Is.True);
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current.Rooms[0].Furnishings.Single(item => item.Id == child.Id).SameAs(moved), Is.True);
        }

        [Test]
        public void RaisedShelfStopsWhenItsUnscaledSupportChildFirstReachesTheCeiling()
        {
            var room = Room(); var shelf = Shelf(room, 2.3, 1.5);
            var child = new FurnitureItem("ceiling-child", FurnitureAsset.Stool.Revision, shelf.Center, shelf.Yaw,
                size: new FurnitureSize(.08, .08, .4), support: new FurnitureSupport(shelf.Id, 0, FurnitureSupports.Height(shelf, 0)));
            var plan = Plan(room, shelf, child);
            var requested = Intent(room, shelf, 2.9, 3.25);
            Assert.That(plan.WithoutFurniture(room.Id, child.Id).WithFurniture(room.Id, requested).Validate(), Is.Null,
                "The parent alone fits; its real descendant creates this earlier ceiling contact.");
            Assert.That(plan.WithFurniture(room.Id, requested).Validate(), Is.Not.Null);
            var result = Constrain(plan, room, shelf, requested);
            Assert.That(result.Elevation, Is.EqualTo(room.Interior.Height - shelf.Height - child.Height).Within(2e-6));
            var moved = plan.WithFurniture(room.Id, result).Rooms[0].Furnishings.Single(item => item.Id == child.Id);
            Assert.That(moved.Top, Is.EqualTo(room.Interior.Height).Within(2e-6));
            Assert.That(moved.Id, Is.EqualTo(child.Id)); Assert.That(moved.Revision, Is.EqualTo(child.Revision));
            Assert.That(moved.Width, Is.EqualTo(child.Width)); Assert.That(moved.Depth, Is.EqualTo(child.Depth));
            Assert.That(moved.Height, Is.EqualTo(child.Height), "Movement cannot shrink the child to make its parent's request fit.");
            Assert.That(moved.Support.ItemId, Is.EqualTo(shelf.Id));
            Assert.That(FurnitureSupports.Contains(result, 0, moved, room.Center), Is.True);
        }

        [Test]
        public void LockedSupportChildRejectsTheWholeMountedMoveWithoutChangingAnyIdentityOrPose()
        {
            var room = Room(); var shelf = Shelf(room, 2.3, 1);
            var child = new FurnitureItem("locked-child", FurnitureAsset.Stool.Revision, shelf.Center, shelf.Yaw, locked: true,
                size: new FurnitureSize(.08, .08, .1), support: new FurnitureSupport(shelf.Id, 0, FurnitureSupports.Height(shelf, 0)));
            var plan = Plan(room, shelf, child);
            var result = Constrain(plan, room, shelf, Intent(room, shelf, 3.1, 1.3));
            Assert.That(result.SameAs(shelf), Is.True);
            Assert.That(plan.WithFurniture(room.Id, result), Is.SameAs(plan));
            Assert.That(plan.Rooms[0].Furnishings.Single(item => item.Id == child.Id).SameAs(child), Is.True);
            Assert.That(child.Locked, Is.True);
        }
    }
}

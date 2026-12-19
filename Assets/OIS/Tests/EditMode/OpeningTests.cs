
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class OpeningTests
    {
        static PlanRoom Room(string id, double x = 0, double z = 0, double width = 5, double depth = 4, double height = 2.6) =>
            new(id, id, RoomShape.Rectangle, new PlanPoint(x, z), new RoomState(width, depth, height));

        static PlanOpening Opening(FloorPlan floor, OpeningKind kind, double offset, double width = .9,
            double height = 2.1, double sill = 0, int edge = 0, string id = "opening", bool atStart = true)
        {
            var wall = floor.Walls().First(item => item.Faces[0].Edge == edge);
            return PlanOpening.OnWall(id, wall, wall.Faces[0], kind, offset, width, height, sill, atStart);
        }

        [TestCase(OpeningKind.SingleSwing, 1)]
        [TestCase(OpeningKind.DoubleSwing, 2)]
        [TestCase(OpeningKind.SurfaceSliding, 1)]
        [TestCase(OpeningKind.PocketSliding, 1)]
        [TestCase(OpeningKind.Doorway, 0)]
        [TestCase(OpeningKind.Window, 0)]
        public void EachOpeningHasOneCutAndTheExpectedPanels(OpeningKind kind, int panels)
        {
            var floor = new FloorPlan(new[] { Room("Living") });
            bool window = kind == OpeningKind.Window;
            var opening = Opening(floor, kind, 1.23456789, height: window ? 1.10 : 2.10, sill: window ? .82 : 0);
            var next = floor.WithOpening(opening);
            Assert.That(next.Validate(), Is.Null);
            var cut = next.Walls().SelectMany(wall => wall.Cuts).Single();
            Assert.That(cut.Offsets(cut.Anchor).before, Is.EqualTo(opening.Offset));
            Assert.That(cut.End - cut.Start, Is.EqualTo(opening.Width).Within(1e-12));
            Assert.That(cut.Panels().Count(), Is.EqualTo(panels));
            Assert.That(cut.Motion().Count(), Is.EqualTo(panels));
            Assert.That(cut.WalkPortal, Is.EqualTo(!window));
            Assert.That(next.WithOpening(opening.WithOffset(opening.Offset)), Is.SameAs(next));
        }

        [Test]
        public void ReverseAnchorAndHingeReadFromEachRealCornerOnUnequalSharedFaces()
        {
            var large = Room("Living");
            var shortRoom = Room("Kitchen", 4.62, -.35, 4, 3, 2.4);
            var floor = new FloorPlan(new[] { large, shortRoom });
            var wall = floor.Walls().Single(item => item.Shared);
            var opening = PlanOpening.OnWall("shared", wall, wall.Faces[1], OpeningKind.SingleSwing, 1.65, .90, 2.10, atStart: false);
            var expanded = floor.WithOpening(opening);
            Assert.That(expanded.Validate(), Is.Null);
            var cut = expanded.Walls().Single(item => item.Shared).Cuts.Single();
            var (a, b) = cut.Offsets(cut.Wall.Faces[0]);
            var (c, d) = cut.Offsets(cut.Wall.Faces[1]);
            Assert.That(a, Is.EqualTo(.60).Within(1e-12));
            Assert.That(b, Is.EqualTo(2.50).Within(1e-12));
            Assert.That(c, Is.EqualTo(1.65));
            Assert.That(d, Is.EqualTo(.45).Within(1e-12));
            Assert.That(cut.Side, Is.EqualTo(-1));
            Assert.That(cut.TowardA, Is.True);
            Assert.That(cut.Panels().Single().All(p => p.X > 2.62 - 1e-6), Is.True);
            var translated = expanded.Translate(expanded.Connected("Kitchen"), new PlanPoint(.1234567, -.543219));
            Assert.That(translated.Validate(), Is.Null);
            var moved = translated.Walls().Single(item => item.Shared).Cuts.Single();
            Assert.That(moved.Opening, Is.SameAs(opening));
            Assert.That(moved.Offsets(moved.Anchor).before, Is.EqualTo(c));
            Assert.That(moved.Offsets(moved.Wall.Faces[0]).before, Is.EqualTo(a).Within(1e-12));
            Assert.That(expanded.Translate(new System.Collections.Generic.HashSet<string> { "Kitchen" },
                new PlanPoint(1, 0)).Validate(), Does.Contain("joined"));
        }

        [Test]
        public void InvalidFrameCeilingOverlapAndHiddenPocketLeaveHistoryIntact()
        {
            var floor = new FloorPlan(new[] { Room("Living"), Room("Kitchen", 4.62, -.35, 4, 3, 2.25) });
            var history = new FloorHistory(floor);
            var doorway = Opening(floor, OpeningKind.Doorway, .7, edge: 1);
            Assert.That(history.Apply(floor.WithOpening(doorway), out var error), Is.True, error);
            var current = history.Current;
            void Rejected(PlanOpening opening, string cause)
            {
                Assert.That(history.Apply(current.WithOpening(opening), out var issue), Is.False);
                Assert.That(issue, Does.Contain(cause));
                Assert.That(history.Current, Is.SameAs(current));
                Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
            }

            Rejected(doorway.WithOffset(.03), "corner or join");
            Rejected(Opening(floor, OpeningKind.Window, .7, height: 1.4, sill: 1, edge: 1), "lowest ceiling");
            Rejected(Opening(floor, OpeningKind.Window, 1.55, height: .8, sill: 1, edge: 1, id: "window"), "between openings");
            Rejected(Opening(floor, OpeningKind.PocketSliding, 1.8, edge: 1, id: "pocket"), "pocket crosses");
            Rejected(Opening(floor, OpeningKind.SurfaceSliding, .65), "full panel width");
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current, Is.SameAs(floor));
        }

        [Test]
        public void SwingRejectsOppositeWallBenchAndOtherSwing()
        {
            var narrow = new FloorPlan(new[] { Room("Narrow", depth: 1.5) });
            Assert.That(narrow.WithOpening(Opening(narrow, OpeningKind.SingleSwing, 1, 1.65)).Validate(),
                Does.Contain("swing crosses"));
            var furnished = Room("Living");
            furnished = furnished.Edit(furnished.Interior.WithBench(-.6, -1.40, 0));
            var floor = new FloorPlan(new[] { furnished });
            Assert.That(floor.WithOpening(Opening(floor, OpeningKind.SingleSwing, 1.65, 1.15)).Validate(),
                Does.Contain("bench"));
            var shortFloor = new FloorPlan(new[] { Room("Shallow", depth: 1.8) });
            var bottom = Opening(shortFloor, OpeningKind.SingleSwing, 1.4, 1.25);
            var top = Opening(shortFloor, OpeningKind.SingleSwing, 2.2, 1.25, edge: 2, id: "upper", atStart: false);
            Assert.That(shortFloor.WithOpening(bottom).Validate(), Is.Null);
            Assert.That(shortFloor.WithOpening(top).Validate(), Is.Null);
            Assert.That(shortFloor.WithOpening(bottom).WithOpening(top).Validate(), Does.Contain("areas overlap"));
        }

        [Test]
        public void VersionTwoFixtureAndDraftReopenThenVersionThreeKeepsMixedHistory()
        {
            var root = Path.Combine(Path.GetTempPath(), "ois-opening-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string save = Path.Combine(root, "room.json");
                File.Copy(Path.Combine("docs", "phase-6", "fixtures", "three-room", "room.json"), save);
                byte[] before = File.ReadAllBytes(save);
                var store = new RoomSaveStore(root);
                var legacy = store.Load();
                Assert.That(File.ReadAllBytes(save), Is.EqualTo(before));
                var floor = legacy.Floor.Current;
                var draft = new RoomDraft("new", "Dining", RoomShape.Drawn, new[] { new PlanPoint(10, 10) }, null);
                var generation = store.SaveDraft(new RoomSaveStore.DraftSession(draft, legacy.Floor, "living", legacy.Revision, false));
                Assert.That(store.LoadDraft().Floor.Current.Walls().SelectMany(wall => wall.Cuts).Single().Legacy, Is.True);
                store.ClearDraft(draft.Id, legacy.Revision, generation);
                var opening = Opening(floor, OpeningKind.Window, .83456789, 1.1, 1, .9);
                Assert.That(legacy.Floor.Apply(floor.WithOpening(opening), out var error), Is.True, error);
                Assert.That(legacy.Floor.Undo(), Is.True);
                Assert.That(store.Save(legacy.Floor, legacy.Revision), Is.EqualTo(2));
                var saved = store.Load();
                Assert.That(saved.Floor.Current.Openings, Is.Empty);
                Assert.That(saved.Floor.Redo(), Is.True);
                Assert.That(saved.Floor.Current.Openings.Single().Offset, Is.EqualTo(opening.Offset));
                Assert.That(saved.Floor.Current.Walls().SelectMany(wall => wall.Cuts).Count(), Is.EqualTo(2));
                Assert.That(File.ReadAllBytes(Path.Combine(root, "room.previous.json")), Is.EqualTo(before));
                store.SaveDraft(new RoomSaveStore.DraftSession(draft, saved.Floor, "living", saved.Revision, true));
                Assert.That(store.LoadDraft().Floor.Current.Openings.Single().Id, Is.EqualTo(opening.Id));
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void ReviewFixtureContainsSixValidatedOpenings()
        {
            string root = Path.Combine(Path.GetTempPath(), "ois-opening-fixture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                File.Copy(Path.Combine("docs", "phase-7", "fixtures", "openings", "room.json"), Path.Combine(root, "room.json"));
                var floor = new RoomSaveStore(root).Load().Floor.Current;
                Assert.That(floor.Validate(), Is.Null);
                Assert.That(floor.Openings.Select(opening => opening.Kind).Distinct().Count(), Is.EqualTo(6));
                Assert.That(floor.Walls().Where(wall => wall.Shared).SelectMany(wall => wall.Cuts).Count(), Is.EqualTo(2));
            }
            finally { Directory.Delete(root, true); }
        }
    }
}

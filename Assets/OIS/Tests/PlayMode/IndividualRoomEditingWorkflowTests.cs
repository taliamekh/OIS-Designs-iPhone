using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class IndividualRoomEditingWorkflowTests
    {
        string folder;
        bool hadUnit;
        int oldUnit;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-individual-edit-" + Guid.NewGuid().ToString("N"));
            hadUnit = PlayerPrefs.HasKey(MeasuredOverlay.UnitKey);
            oldUnit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey);
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
        }

        [TearDown]
        public void TearDown()
        {
            if (hadUnit) PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, oldUnit);
            else PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator ConcaveImportedRoomCanBeSelectedRenamedResizedAndReopenedThroughControls()
        {
            var room = Draw("imported-l", "Library", new PlanPoint[]
                { new(0, 0), new(5, 0), new(5, 2), new(3, 2), new(3, 4), new(0, 4) });
            var surfaces = new RoomSurfaces(1.7, 35).WithWall(3,
                new WallCoating(WallMaterial.Brick, "AB805C", FinishSheen.Matte));
            var stool = new FurnitureItem("kept-stool", FurnitureAsset.Stool.Revision,
                new PlanPoint(1, 1) - room.Center, 25, locked: true);
            room = new PlanRoom(room.Id, room.Name, room.Shape, room.Center,
                room.Interior.WithFinish(FloorFinish.Walnut), room.Profile, new[] { stool }, surfaces);
            var neighbor = Rect("neighbor", "WC", -2, 0, 2, 4);
            var floor = new FloorPlan(new[] { neighbor, room });
            var shared = floor.Walls().Single(wall => wall.Shared);
            floor = floor.WithOpening(PlanOpening.OnWall("shared-door", shared,
                shared.Faces.Single(face => face.Room.Id == room.Id), OpeningKind.Doorway, 1.2, .8, 2.1));
            var upper = new MeasuredLevel("upper", "Upper", 3.1, new PlanPoint(2, 1),
                new FloorPlan(new[] { Rect("up", "Bedroom", 0, 0, 3, 3) }), "import:upper");
            var ground = new MeasuredLevel("ground", "Ground", 0, default, floor, "import:concave");
            var store = new RoomSaveStore(folder);
            store.SaveHouse(new[] { new LevelHistory(ground), new LevelHistory(upper) }, "ground", 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(store);
            Object.FindAnyObjectByType<MeasuredOverlay>().PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
            yield return PhoneLayoutTests.Press("Open saved room");
            yield return PhoneLayoutTests.Press("All rooms");
            yield return PhoneLayoutTests.Press("Choose room ground/imported-l");
            yield return PhoneLayoutTests.Press("Close All rooms");
            var original = project.Floor;
            var originalUpper = project.Levels.Single(level => level.Id == "upper");
            var originalCut = project.Walls.SelectMany(wall => wall.Cuts).Single();
            var openingCenter = originalCut.Point((originalCut.Start + originalCut.End) / 2);
            yield return OpenDimensions();
            Assert.That(Input("Width input").interactable, Is.True);
            Assert.That(Input("Depth input").interactable, Is.True);
            Input("Room name input").text = "Reading lounge";
            Input("Width input").text = "5.38";
            Input("Depth input").text = "4.38";
            Input("Ceiling height input").text = "2.85";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.ActiveRoom.Id, Is.EqualTo("imported-l"));
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Reading lounge"));
            Assert.That(project.State.Width, Is.EqualTo(5.38).Within(1e-7));
            Assert.That(project.State.Depth, Is.EqualTo(4.38).Within(1e-7));
            Assert.That(project.State.Height, Is.EqualTo(2.85));
            Assert.That(project.ActiveRoom.Surfaces, Is.Not.Null);
            Assert.That(project.ActiveRoom.Surfaces.Wall(3).Colour, Is.EqualTo("AB805C"));
            Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Walnut));
            Assert.That(project.ActiveRoom.Profile.Count, Is.EqualTo(6));
            Assert.That(project.Floor.Rooms[0], Is.SameAs(original.Rooms[0]));
            Assert.That(project.Levels.Single(level => level.Id == "upper"), Is.SameAs(originalUpper));
            var kept = project.ActiveRoom.Furniture.Single();
            Assert.That(kept.Id, Is.EqualTo(stool.Id));
            Assert.That(kept.Locked, Is.True);
            Assert.That((project.ActiveRoom.Center + kept.Center - new PlanPoint(1, 1)).Length, Is.LessThan(1e-7));
            var cut = project.Walls.SelectMany(wall => wall.Cuts).Single();
            Assert.That((cut.Point((cut.Start + cut.End) / 2) - openingCenter).Length, Is.LessThan(1e-7));
            Assert.That(project.Floor.Validate(), Is.Null);
            yield return PhoneLayoutTests.Press("Undo");
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.CanUndo, Is.False, "Name and all three dimensions form one undo step.");
            yield return PhoneLayoutTests.Press("Redo");
            yield return PhoneLayoutTests.Press("Save");
            yield return PhoneLayoutTests.Press("Projects");
            yield return PhoneLayoutTests.Press("Open saved room");
            Assert.That(project.Floor.Rooms.Single(r => r.Id == room.Id).Name, Is.EqualTo("Reading lounge"));
            Assert.That(project.Floor.Rooms.Single(r => r.Id == room.Id).Interior.Width, Is.EqualTo(5.38).Within(1e-7));
            Assert.That(project.ActiveLevel.SourceTag, Is.EqualTo("import:concave"));
            Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo("shared-door"));
        }

        [UnityTest]
        public IEnumerator InteriorRoomUsesExplicitConnectedOptionAndInvalidOrCancelledEditsKeepSave()
        {
            var west = Rect("west", "Kitchen", -3, 0, 3, 4);
            var middle = Rect("middle", "Study", 0, 0, 3, 4);
            var east = Rect("east", "Dining", 3, 0, 3, 4);
            var detached = Rect("detached", "Store", 10, 0, .72, 2);
            var floor = new FloorPlan(new[] { west, middle, east, detached });
            var wall = floor.Walls().Single(w => w.Shared && w.Faces.Any(f => f.Room.Id == "east"));
            floor = floor.WithOpening(PlanOpening.OnWall("door", wall, wall.Faces.Single(f => f.Room.Id == "middle"),
                OpeningKind.Doorway, 1, .8, 2.3));
            var south = floor.Walls().Single(w => !w.Shared && w.Faces.Any(f => f.Room.Id == "middle" && f.Edge == 0));
            floor = floor.WithOpening(PlanOpening.OnWall("window", south, south.Faces.Single(), OpeningKind.Window, .8, .8, .8, 1));
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(floor), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(store);
            Object.FindAnyObjectByType<MeasuredOverlay>().PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
            yield return PhoneLayoutTests.Press("Open saved room");
            yield return PhoneLayoutTests.Press("All rooms");
            yield return PhoneLayoutTests.Press("Choose room ground/middle");
            yield return PhoneLayoutTests.Press("Close All rooms");
            var original = project.Floor;
            var bytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return OpenDimensions();
            Input("Room name input").text = "Study corrected";
            Input("Width input").text = "3.28";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Status, Does.Contain("Width").And.Contain("shared walls"));
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.CanUndo, Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(bytes));
            yield return PhoneLayoutTests.Press("Back");
            yield return PhoneLayoutTests.Press("Room dimensions");
            Assert.That(Input("Room name input").text, Is.EqualTo("Study"), "Cancel abandons the pending rename.");
            Input("Room name input").text = "Study corrected";
            Input("Width input").text = "3.28";
            yield return PhoneLayoutTests.Press("Resize connected layout");
            var names = Object.FindObjectsByType<TextMeshProUGUI>().Select(label => label.text).ToArray();
            Assert.That(names.Any(text => text.Contains("Study") && text.Contains("Dining")), Is.True,
                "The form identifies the two outlines affected by this boundary correction.");
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Study corrected"));
            Assert.That(project.State.Width, Is.EqualTo(3.28).Within(1e-7));
            Assert.That(project.Floor.Rooms[0], Is.SameAs(original.Rooms[0]), "The west neighbor does not move.");
            Assert.That(project.Floor.Rooms[2].Interior.Width, Is.EqualTo(2.48).Within(1e-7),
                "Only the adjoining room accommodates the shared boundary correction.");
            Assert.That(project.Floor.Rooms[3], Is.SameAs(original.Rooms[3]));
            Assert.That(project.Walls.Count(w => w.Shared), Is.EqualTo(2));
            Assert.That(project.Floor.Openings.Select(o => o.Id), Is.EqualTo(new[] { "door", "window" }));
            Assert.That(project.Floor.Openings.All(o => o.Width == .8), Is.True);
            Assert.That(project.Walls.SelectMany(w => w.Cuts).Single(c => c.Opening.Id == "door").Wall.A.X,
                Is.EqualTo(3.4).Within(1e-7));
            Assert.That(project.Floor.Validate(), Is.Null);
            yield return PhoneLayoutTests.Press("Undo");
            Assert.That(project.Floor, Is.SameAs(original));
            Assert.That(project.CanUndo, Is.False);
            yield return PhoneLayoutTests.Press("Redo");
            yield return PhoneLayoutTests.Press("Save");
            // Correct the adjoining room independently. Its exposed east boundary can
            // move without changing the Study measurement that was just accepted.
            yield return PhoneLayoutTests.Press("All rooms");
            yield return PhoneLayoutTests.Press("Choose room ground/east");
            yield return PhoneLayoutTests.Press("Close All rooms");
            yield return OpenDimensions();
            Input("Room name input").text = "Dining measured";
            Input("Width input").text = "2.68";
            Input("Ceiling height input").text = "2.75";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.State.Width, Is.EqualTo(2.68).Within(1e-7));
            Assert.That(project.Floor.Rooms.Single(r => r.Id == "middle").Interior.Width, Is.EqualTo(3.28).Within(1e-7));
            yield return PhoneLayoutTests.Press("Save");
            yield return PhoneLayoutTests.Press("Projects");
            yield return PhoneLayoutTests.Press("Open saved room");
            Assert.That(project.Floor.Rooms.Single(r => r.Id == "middle").Interior.Width, Is.EqualTo(3.28).Within(1e-7));
            Assert.That(project.Floor.Rooms.Single(r => r.Id == "east").Interior.Width, Is.EqualTo(2.68).Within(1e-7));
            Assert.That(project.Floor.Rooms.Single(r => r.Id == "east").Interior.Height, Is.EqualTo(2.75));
            yield return PhoneLayoutTests.Press("All rooms");
            yield return PhoneLayoutTests.Press("Choose room ground/middle");
            yield return PhoneLayoutTests.Press("Close All rooms");
            var corrected = project.Floor;
            bytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return OpenDimensions();
            Input("Room name input").text = "   ";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Status, Does.Contain("room name"));
            Input("Room name input").text = "Study corrected";
            Input("Ceiling height input").text = "2.20";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Status, Does.Contain("ceiling"));
            Assert.That(project.Floor, Is.SameAs(corrected));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(bytes));
            Input("Ceiling height input").text = "2.90";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.State.Height, Is.EqualTo(2.9));
            Assert.That(project.State.Width, Is.EqualTo(corrected.Rooms[1].Interior.Width));
            Assert.That(project.Floor.Rooms[0], Is.SameAs(corrected.Rooms[0]));
            Assert.That(project.Floor.Rooms[2], Is.SameAs(corrected.Rooms[2]));
        }

        [UnityTest]
        public IEnumerator CommonRotatedSharedRoomsKeepExactWorldSpansThroughUndoAndSave()
        {
            foreach (bool depthOnly in new[] { false, true })
            {
                var plan = SlantedFloor(-.2, depthOnly);
                string home = Path.Combine(folder, depthOnly ? "depth" : "width");
                var store = new RoomSaveStore(home);
                var ground = new MeasuredLevel("ground", "Ground", 0, default, plan, "import:slanted");
                var upper = new MeasuredLevel("upper", "Upper", 3.1, default,
                    new FloorPlan(new[] { Rect("up", "Bedroom", 0, 0, 3, 3) }), "import:upper");
                store.SaveHouse(new[] { new LevelHistory(ground), new LevelHistory(upper) }, "ground", 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(store);
                Object.FindAnyObjectByType<MeasuredOverlay>().PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
                yield return PhoneLayoutTests.Press("Open saved room");
                var before = project.Floor;
                var room = project.ActiveRoom;
                var beforeOutline = room.Reference();
                var beforeUpper = project.Levels.Single(level => level.Id == "upper");
                var pose = room.Center + room.Furniture.Single().Center;
                double target = (depthOnly ? room.Interior.Depth : room.Interior.Width) + .05;
                yield return OpenDimensions();
                Input(depthOnly ? "Depth input" : "Width input").text = target.ToString("R", CultureInfo.InvariantCulture);
                yield return PhoneLayoutTests.Press("Resize connected layout");
                yield return PhoneLayoutTests.Press("Apply");

                var edited = project.ActiveRoom;
                Assert.That(depthOnly ? edited.Interior.Depth : edited.Interior.Width, Is.EqualTo(target).Within(1e-7));
                double drift = Math.Abs(depthOnly ? edited.Interior.Width - room.Interior.Width : edited.Interior.Depth - room.Interior.Depth);
                Assert.That(drift, Is.LessThan(1e-7), "Both requested world spans remain exact in the common wall basis.");
                var afterOutline = edited.Reference();
                for (int i = 0; i < beforeOutline.Length; i++)
                {
                    var a = beforeOutline[(i + 1) % beforeOutline.Length] - beforeOutline[i];
                    var b = afterOutline[(i + 1) % afterOutline.Length] - afterOutline[i];
                    Assert.That(Math.Abs(PlanPoint.Cross(a, b)) / (a.Length * b.Length), Is.LessThan(1e-8));
                }
                var shared = project.Walls.Single(wall => wall.Shared);
                Assert.That(Math.Abs(shared.Axis.X), Is.GreaterThan(.0001));
                Assert.That(Math.Abs(shared.Axis.Z), Is.GreaterThan(.0001), "The actual slanted wall remains slanted.");
                Assert.That(project.Walls.SelectMany(wall => wall.Cuts).Count(), Is.EqualTo(2));
                Assert.That(project.Walls.SelectMany(wall => wall.Cuts).All(cut => cut.CheckFit() == null), Is.True);
                Assert.That(project.Floor.Openings.Select(opening => opening.Id), Is.EqualTo(new[] { "slanted-door", "slanted-window" }));
                Assert.That(project.Floor.Openings.Select(opening => opening.Width), Is.EqualTo(new[] { .3, .8 }));
                Assert.That(project.Floor.Openings[1].Sill, Is.EqualTo(1));
                Assert.That((edited.Center + edited.Furniture.Single().Center - pose).Length, Is.LessThan(1e-8));
                Assert.That(edited.Furniture.Single().Locked, Is.True);
                Assert.That(edited.Surfaces.Wall(1).Colour, Is.EqualTo("AB805C"));
                Assert.That(project.Floor.Rooms[2], Is.SameAs(before.Rooms[2]));
                Assert.That(project.Levels.Single(level => level.Id == "upper"), Is.SameAs(beforeUpper));
                Assert.That(project.Floor.Validate(), Is.Null);
                yield return PhoneLayoutTests.Press("Undo");
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.CanUndo, Is.False);
                yield return PhoneLayoutTests.Press("Redo");
                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(depthOnly ? project.State.Depth : project.State.Width, Is.EqualTo(target).Within(1e-7));
                Assert.That(project.Floor.Validate(), Is.Null);
                Assert.That(project.ActiveRoom.Furniture.Single().Id, Is.EqualTo("slanted-stool"));
                Assert.That(project.Floor.Openings.Count, Is.EqualTo(2));
                Assert.That(project.ActiveLevel.SourceTag, Is.EqualTo("import:slanted"));
            }
        }

        [UnityTest]
        public IEnumerator UneditedSpanDriftOverPointOneMillimetreRejectsWithoutChangingSavedGeometry()
        {
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(SlantedFloor(-5, false, mixedBasis: true)), 0);
            var bytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(store);
            yield return PhoneLayoutTests.Press("Open saved room");
            var before = project.Floor;
            yield return OpenDimensions();
            Input("Width input").text = (project.State.Width + .05).ToString("R", CultureInfo.InvariantCulture);
            yield return PhoneLayoutTests.Press("Resize connected layout");
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Status, Does.Contain("unedited span").And.Contain("0.1 mm"));
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.CanUndo, Is.False);
            Assert.That(project.Dirty, Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(bytes));
            Assert.That(project.Floor.Validate(), Is.Null);
        }

        [UnityTest]
        public IEnumerator RotatedConcaveComponentChangesLocalBoundariesAndKeepsOffAnchorRoomAndWorldDimensions()
        {
            const double angle = 7.5 * Math.PI / 180;
            PlanPoint Rotate(PlanPoint point) => new(point.X * Math.Cos(angle) - point.Z * Math.Sin(angle),
                point.X * Math.Sin(angle) + point.Z * Math.Cos(angle));
            var lounge = Draw("lounge", "Rotated lounge", new PlanPoint[]
                { new(0, 0), new(5, 0), new(5, 2), new(3, 2), new(3, 4), new(0, 4) }.Select(Rotate).ToArray());
            lounge = new PlanRoom(lounge.Id, lounge.Name, lounge.Shape, lounge.Center,
                lounge.Interior.WithFinish(FloorFinish.Walnut), lounge.Profile,
                new[] { new FurnitureItem("lounge-stool", FurnitureAsset.Stool.Revision,
                    Rotate(new PlanPoint(1, 1)) - lounge.Center, 0, locked: true) },
                new RoomSurfaces().WithWall(1, new WallCoating(WallMaterial.Brick, "AB805C", FinishSheen.Matte)));
            var neighbor = Draw("neighbor", "Adjoining room", new PlanPoint[]
                { new(5, 0), new(8, 0), new(8, 6), new(5, 6) }.Select(Rotate).ToArray());
            neighbor = new PlanRoom(neighbor.Id, neighbor.Name, neighbor.Shape, neighbor.Center,
                neighbor.Interior.WithFinish(FloorFinish.Slate), neighbor.Profile,
                new[] { new FurnitureItem("neighbor-stool", FurnitureAsset.Stool.Revision,
                    Rotate(new PlanPoint(6.7, 3)) - neighbor.Center, 0, locked: true) });
            var offAnchor = Draw("off-anchor", "Beyond fixed boundaries", new PlanPoint[]
                { new(8, 0), new(10, 0), new(10, 6), new(8, 6) }.Select(Rotate).ToArray());
            var plan = new FloorPlan(new[] { lounge, neighbor, offAnchor });
            var shared = plan.Walls().Single(wall => wall.Shared && wall.Faces.Any(face => face.Room.Id == "lounge"));
            plan = plan.WithOpening(PlanOpening.OnWall("rotated-door", shared,
                shared.Faces.Single(face => face.Room.Id == "lounge"), OpeningKind.Doorway, .4, .8, 2.1));
            var south = plan.Walls().Single(wall => wall.Faces.Any(face => face.Room.Id == "lounge" && face.Edge == 0));
            plan = plan.WithOpening(PlanOpening.OnWall("rotated-window", south, south.Faces.Single(),
                OpeningKind.Window, 1, 1, .8, 1));
            Assert.That(plan.Validate(), Is.Null);
            var store = new RoomSaveStore(folder);
            store.SaveHouse(new[]
            {
                new LevelHistory(new MeasuredLevel("ground", "Ground", 0, default, plan, "import:rotated-concave")),
                new LevelHistory(new MeasuredLevel("upper", "Upper", 3.1, default,
                    new FloorPlan(new[] { Rect("up", "Bedroom", 0, 0, 3, 3) }), "import:upper"))
            }, "ground", 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(store);
            Object.FindAnyObjectByType<MeasuredOverlay>().PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
            yield return PhoneLayoutTests.Press("Open saved room");
            var before = project.Floor;
            var beforeUpper = project.Levels.Single(level => level.Id == "upper");
            var poses = before.Rooms.Take(2).Select(room => room.Center + room.Furniture.Single().Center).ToArray();
            double width = project.State.Width + .1, depth = project.State.Depth + .07;
            yield return OpenDimensions();
            Input("Room name input").text = "Measured lounge";
            Input("Width input").text = width.ToString("R", CultureInfo.InvariantCulture);
            Input("Depth input").text = depth.ToString("R", CultureInfo.InvariantCulture);
            Input("Ceiling height input").text = "2.75";
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.Status, Does.Contain("Resize connected layout").And.Contain("wall directions"));
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.CanUndo, Is.False);
            yield return PhoneLayoutTests.Press("Resize connected layout");
            yield return PhoneLayoutTests.Press("Apply");
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Measured lounge"));
            Assert.That(project.State.Width, Is.EqualTo(width).Within(1e-7));
            Assert.That(project.State.Depth, Is.EqualTo(depth).Within(1e-7));
            Assert.That(project.State.Height, Is.EqualTo(2.75));
            Assert.That(project.ActiveRoom.Profile.Count, Is.EqualTo(6));
            Assert.That(project.Floor.Rooms[2], Is.SameAs(before.Rooms[2]), "The room beyond the fixed anchors stays exact.");
            Assert.That(project.Levels.Single(level => level.Id == "upper"), Is.SameAs(beforeUpper));
            for (int roomIndex = 0; roomIndex < 2; roomIndex++)
            {
                var room = project.Floor.Rooms[roomIndex];
                Assert.That((room.Center + room.Furniture.Single().Center - poses[roomIndex]).Length, Is.LessThan(1e-8));
                Assert.That(room.Furniture.Single().Locked, Is.True);
                var oldOutline = before.Rooms[roomIndex].Reference();
                var newOutline = room.Reference();
                for (int edge = 0; edge < oldOutline.Length; edge++)
                {
                    var a = oldOutline[(edge + 1) % oldOutline.Length] - oldOutline[edge];
                    var b = newOutline[(edge + 1) % newOutline.Length] - newOutline[edge];
                    Assert.That(Math.Abs(PlanPoint.Cross(a, b)) / (a.Length * b.Length), Is.LessThan(1e-8),
                        "Retain every actual wall direction, including the rotated concave notch.");
                }
            }
            Assert.That(project.Floor.Rooms[1].Interior.Finish, Is.EqualTo(FloorFinish.Slate));
            Assert.That(project.ActiveRoom.Surfaces.Wall(1).Colour, Is.EqualTo("AB805C"));
            Assert.That(project.Walls.Count(wall => wall.Shared), Is.EqualTo(2));
            Assert.That(project.Floor.Openings.Select(opening => opening.Width), Is.EqualTo(new[] { .8, 1 }));
            Assert.That(project.Floor.Validate(), Is.Null);
            yield return PhoneLayoutTests.Press("Undo");
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.CanUndo, Is.False);
            yield return PhoneLayoutTests.Press("Redo");
            yield return PhoneLayoutTests.Press("Save");
            yield return PhoneLayoutTests.Press("Projects");
            yield return PhoneLayoutTests.Press("Open saved room");
            Assert.That(project.State.Width, Is.EqualTo(width).Within(1e-7));
            Assert.That(project.State.Depth, Is.EqualTo(depth).Within(1e-7));
            Assert.That(project.State.Height, Is.EqualTo(2.75));
            Assert.That(project.ActiveRoom.Name, Is.EqualTo("Measured lounge"));
            Assert.That(project.Floor.Openings.Select(opening => opening.Id), Is.EqualTo(new[] { "rotated-door", "rotated-window" }));
            Assert.That(project.Floor.Validate(), Is.Null);
        }

        static FloorPlan SlantedFloor(double angle, bool swapAxes, bool mixedBasis = false)
        {
            double radians = (angle + (swapAxes ? 90 : 0)) * Math.PI / 180;
            PlanPoint Rotate(PlanPoint point) => new(point.X * Math.Cos(radians) - point.Z * Math.Sin(radians),
                point.X * Math.Sin(radians) + point.Z * Math.Cos(radians));
            var strip = Draw("strip", "Slanted strip", new PlanPoint[]
                { new(0, 0), new(1, 0), new(1, 8), new(0, 8) }.Select(Rotate).ToArray());
            var surfaces = new RoomSurfaces().WithWall(1, new WallCoating(WallMaterial.Brick, "AB805C", FinishSheen.Matte));
            strip = new PlanRoom(strip.Id, strip.Name, strip.Shape, strip.Center, strip.Interior, strip.Profile,
                new[] { new FurnitureItem("slanted-stool", FurnitureAsset.Stool.Revision,
                    Rotate(new PlanPoint(.5, 2)) - strip.Center, 0, locked: true) }, surfaces);
            var neighbor = Draw("neighbor", "Slanted closet", new PlanPoint[]
                { new(0, 8), new(.7, 8), new(mixedBasis ? .73 : .7, 8.7), new(0, 8.7) }.Select(Rotate).ToArray());
            var floor = new FloorPlan(new[] { strip, neighbor, Rect("detached", "Detached", 4, 0, 2, 2) });
            var shared = floor.Walls().Single(wall => wall.Shared);
            floor = floor.WithOpening(PlanOpening.OnWall("slanted-door", shared,
                shared.Faces.Single(face => face.Room.Id == "strip"), OpeningKind.Doorway, .4, .3, 2.1));
            var east = floor.Walls().Single(wall => wall.Faces.Any(face => face.Room.Id == "strip" && face.Edge == 1));
            floor = floor.WithOpening(PlanOpening.OnWall("slanted-window", east,
                east.Faces.Single(), OpeningKind.Window, 1, .8, .8, 1));
            Assert.That(floor.Validate(), Is.Null);
            return floor;
        }

        static IEnumerator OpenDimensions()
        {
            yield return PhoneLayoutTests.Press("Build");
            yield return PhoneLayoutTests.Press("Room dimensions");
        }

        static TMP_InputField Input(string name) => Object.FindObjectsByType<TMP_InputField>().Single(field => field.name == name);
        static PlanRoom Rect(string id, string name, double x, double z, double width, double depth) => Draw(id, name,
            new PlanPoint[] { new(x, z), new(x + width, z), new(x + width, z + depth), new(x, z + depth) });
        static PlanRoom Draw(string id, string name, PlanPoint[] reference)
        {
            Assert.That(PlanRoom.TryDraw(id, name, reference, 2.6, out var room, out var error), Is.True, error);
            return room;
        }
    }
}

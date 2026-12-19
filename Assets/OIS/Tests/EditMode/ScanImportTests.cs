using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using Ois.Rooms.Scanning;

namespace Ois.Rooms.Tests
{
    public sealed class ScanImportTests
    {
        [Test]
        public void OpeningsFinishesAndRemovedSpansStayOnSourceWallsAcrossReversal()
        {
            var forward = ScanFixtures.Import("asymmetric");
            var reverse = ScanFixtures.Import("reversed-winding");
            var plan = forward.Level.Plan;
            var room = plan.Rooms.Single();
            var door = plan.Openings.Single(o => o.Id == forward.Openings["door-a"]);
            Assert.That(door.Edge, Is.EqualTo(forward.Walls["w0"].Edge));
            Assert.That(door.Offset, Is.EqualTo(3.7).Within(1e-9));
            Assert.That(door.AtStart, Is.False);
            Assert.That(door.IntoAnchorRoom, Is.True);
            Assert.That(room.Surfaces.Wall(forward.Walls["w2"].Edge).Colour, Is.EqualTo("AABBCC"));
            Assert.That(room.Surfaces.Wall(forward.Walls["w2"].Edge).Material, Is.EqualTo(WallMaterial.Plaster));
            Assert.That(room.WallGaps.Single().Edge, Is.EqualTo(forward.Walls["w1"].Edge));
            foreach (var opening in plan.Openings)
            {
                var other = reverse.Level.Plan.Openings.Single(o => o.Id == opening.Id);
                Assert.That(other.Edge, Is.EqualTo(opening.Edge));
                Assert.That(other.Offset, Is.EqualTo(opening.Offset).Within(1e-9));
                Assert.That(other.Width, Is.EqualTo(opening.Width));
                Assert.That(other.Height, Is.EqualTo(opening.Height));
                Assert.That(other.Sill, Is.EqualTo(opening.Sill));
                Assert.That(other.AtStart, Is.EqualTo(opening.AtStart));
                Assert.That(other.IntoAnchorRoom, Is.EqualTo(opening.IntoAnchorRoom));
            }
            var gap = room.WallGaps.Single();
            var reversedGap = reverse.Level.Plan.Rooms.Single().WallGaps.Single();
            Assert.That(reversedGap.Start, Is.EqualTo(gap.Start).Within(1e-9));
            Assert.That(reversedGap.End, Is.EqualTo(gap.End).Within(1e-9));
            // Gap fractions are projected onto the longer reference edge, retaining the clear-edge physical endpoints.
            var reference = room.Reference();
            var referenceA = reference[gap.Edge];
            var referenceVector = reference[(gap.Edge + 1) % reference.Length] - referenceA;
            var clearA = room.Inside()[gap.Edge];
            var clearVector = room.Inside()[(gap.Edge + 1) % reference.Length] - clearA;
            var axis = clearVector * (1 / clearVector.Length);
            Assert.That(PlanPoint.Dot(referenceA + referenceVector * gap.Start - clearA, axis),
                Is.EqualTo(clearVector.Length * .6).Within(1e-9));
            Assert.That(PlanPoint.Dot(referenceA + referenceVector * gap.End - clearA, axis),
                Is.EqualTo(clearVector.Length * .8).Within(1e-9));
        }

        [Test]
        public void FullRemovedWallDoesNotLeaveCornerStubs()
        {
            var capture = ScanFixtures.Capture();
            capture.RemovedSpans = new[] { new ScanRemovedSpan { WallId = "w1", Start = 0, End = 1 } };
            var result = ScanFixtures.Import(capture);
            var room = result.Level.Plan.Rooms.Single();
            var gap = room.WallGaps.Single();
            Assert.That(gap.Start, Is.EqualTo(0));
            Assert.That(gap.End, Is.EqualTo(1));
            Assert.That(result.Level.Plan.Walls().Count(w => w.Removed), Is.EqualTo(1));
            Assert.That(result.Geometry.Area, Is.EqualTo(12).Within(1e-9));
        }

        [Test]
        public void OptionalSuggestionsRequireExplicitAcceptanceAndExactRevision()
        {
            var capture = ScanFixtures.Capture("asymmetric");
            capture.Furniture[0].Accepted = false;
            capture.Furniture[0].CatalogueRevision = "unknown-revision";
            var result = ScanFixtures.Import(capture);
            Assert.That(result.Level.Plan.Rooms.Single().Furniture, Is.Empty);
            Assert.That(result.Furniture, Is.Empty);
            capture.Furniture[0].Accepted = true;
            ScanFixtures.Reject(capture);
        }

        [Test]
        public void UnsupportedAssociationsAndInvalidFurnitureRejectAtomically()
        {
            Action<ScanCapture>[] mutations =
            {
                c => c.Openings[0].WallId = "missing",
                c => c.Openings[0].Offset = -.1,
                c => c.Openings[0].Width = double.NaN,
                c => c.Openings[0].Height = double.PositiveInfinity,
                c => c.Openings[0].Sill = double.NaN,
                c => c.Openings[0].Offset = 20,
                c => c.Openings[1].Id = c.Openings[0].Id,
                c => c.WallFinishes[0].WallId = "missing",
                c => c.WallFinishes[0].Coating = new WallCoating(WallMaterial.Plaster, "invalid", FinishSheen.Matte),
                c => c.RemovedSpans[0].Start = double.NaN,
                c => c.RemovedSpans[0].End = -1,
                c => c.RemovedSpans[0].WallId = "missing",
                c => c.Furniture[0].Center.X = 100,
                c => c.Furniture[0].Center.Y += .1,
                c => c.Furniture[0].Width = double.PositiveInfinity,
                c => c.Furniture[0].HeadingRadians = double.NaN,
                c => c.Furniture[0].BottomHeight = 1,
                c => c.Furniture[0].SlotColours = new Dictionary<string, string> { ["missing-slot"] = "AABBCC" },
                c => c.Furniture[0].Mount = new ScanFurnitureMount { WallId = "missing", Offset = .5, Elevation = 1 },
                c => c.Furniture[0].Support = new ScanFurnitureSupport { ItemId = "missing", SurfaceIndex = 0, Elevation = 1 }
            };
            foreach (var mutation in mutations)
            {
                var capture = ScanFixtures.Capture("asymmetric");
                mutation(capture);
                ScanFixtures.Reject(capture);
            }
        }

        [Test]
        public void CustomDimensionsSupportLocksAndColoursSurviveImport()
        {
            var capture = WithSupportedFurniture();
            var result = ScanFixtures.Import(capture);
            var room = result.Level.Plan.Rooms.Single();
            var parent = room.Furniture.Single(i => i.Id == result.Furniture["table"]);
            var child = room.Furniture.Single(i => i.Id == result.Furniture["top-item"]);
            Assert.That(parent.Width, Is.EqualTo(1.4));
            Assert.That(parent.Depth, Is.EqualTo(1));
            Assert.That(parent.Height, Is.EqualTo(.7));
            Assert.That(parent.Revision, Is.EqualTo(FurnitureAsset.Table.Revision));
            Assert.That(child.Support.ItemId, Is.EqualTo(parent.Id));
            Assert.That(child.Support.SurfaceIndex, Is.EqualTo(0));
            Assert.That(child.Support.Elevation, Is.EqualTo(.7));
            Assert.That(child.Locked, Is.True);
            Assert.That(child.SlotColours["finish"], Is.EqualTo("ABCDEF"));
        }

        [Test]
        public void GridRotationKeepsMountAtItsSourceOffsetAndElevation()
        {
            var previous = FurnitureAsset.Browse.Where(a => a.Entry != null).Select(a => a.Entry).ToArray();
            var fixture = new CatalogueEntry { Id = "scan-wall", Version = "1", Sha256 = new string('a', 64),
                Name = "Wall fixture", Category = "Decor", Width = 1, Depth = .1, Height = .5,
                MinX = -.5, MaxX = .5, MinZ = -.05, MaxZ = .05, WallMounted = true, Slots = Array.Empty<string>() };
            try
            {
                FurnitureAsset.InstallCatalogue(previous.Append(fixture));
                var capture = ScanFixtures.Capture();
                capture.Furniture = new[]
                {
                    new ScanFurniture { Id = "fixture", Accepted = true, CatalogueRevision = fixture.Revision,
                        Center = new ScanPosition { X = 11, Y = 1.2, Z = -3 + .051 }, HeadingRadians = 0,
                        Width = 1, Depth = .1, Height = .5,
                        Mount = new ScanFurnitureMount { WallId = "w0", Offset = 1, Elevation = 1.25 } }
                };
                ScanFixtures.TurnCapture(capture, .42);
                var result = ScanFixtures.Import(capture);
                var item = result.Level.Plan.Rooms.Single().Furniture.Single();
                Assert.That(item.Mount.Edge, Is.EqualTo(result.Walls["w0"].Edge));
                Assert.That(item.Mount.Offset, Is.EqualTo(3).Within(1e-9));
                Assert.That(item.Elevation, Is.EqualTo(1.25));
                Assert.That(item.Center.X, Is.EqualTo(-1).Within(1e-9));
                Assert.That(item.Center.Z, Is.EqualTo(1.449).Within(1e-9));
            }
            finally { FurnitureAsset.InstallCatalogue(previous); }
        }

        [Test]
        public void ImportEditsSaveAndExactReopenUseTheExistingHouseFormat()
        {
            var capture = WithSupportedFurniture();
            ScanFixtures.TurnCapture(capture, .24);
            var result = ScanFixtures.Import(capture);
            var room = result.Level.Plan.Rooms.Single();
            var editedRoom = room.WithSurfaces(room.Surfaces.WithWall(result.Walls["w3"].Edge,
                new WallCoating(WallMaterial.Brick, "C0FFEE", FinishSheen.Satin)))
                .Edit(room.Interior.WithFinish(FloorFinish.Marble));
            var editedPlan = result.Level.Plan.Edit(editedRoom);
            var addedWindow = new PlanOpening("manual-window", room.Id, result.Walls["w3"].Edge, null, 0,
                OpeningKind.Window, .4, .6, .5, 1.2, true, true);
            editedPlan = editedPlan.WithOpening(addedWindow);
            var history = new LevelHistory(result.Level);
            Assert.That(history.Apply(editedPlan, out var error), Is.True, error);
            string temporaryRoot = Path.GetFullPath(Path.GetTempPath());
            string folder = Path.GetFullPath(Path.Combine(temporaryRoot, "ois-scan-save-" + Guid.NewGuid().ToString("N")));
            Assert.That(folder.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase), Is.True);
            try
            {
                var store = new RoomSaveStore(folder);
                Assert.That(store.SaveHouse(new[] { history }, result.Level.Id, 0), Is.EqualTo(1));
                string path = Path.Combine(folder, "room.json");
                var bytes = File.ReadAllBytes(path);
                var reopened = new RoomSaveStore(folder).Load();
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
                Assert.That(reopened.Revision, Is.EqualTo(1));
                var savedHistory = reopened.Levels.Single();
                Assert.That(JsonConvert.SerializeObject(savedHistory.Current), Is.EqualTo(JsonConvert.SerializeObject(history.Current)));
                Assert.That(JsonConvert.SerializeObject(savedHistory.UndoEntries.Single()), Is.EqualTo(JsonConvert.SerializeObject(result.Level)));
                Assert.That(savedHistory.Undo(), Is.True);
                Assert.That(savedHistory.Redo(), Is.True);
                Assert.That(savedHistory.Current.SourceTag, Is.EqualTo(result.Level.SourceTag));
                Assert.That(savedHistory.Current.Plan.Openings.Count, Is.EqualTo(3));
                Assert.That(savedHistory.Current.Plan.Rooms.Single().Furniture.Single(i => i.Id == result.Furniture["top-item"])
                    .Support.ItemId, Is.EqualTo(result.Furniture["table"]));
            }
            finally
            {
                // This checked, unique temporary store is the only filesystem mutation in the test.
                if (folder.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase) &&
                    Path.GetFileName(folder).StartsWith("ois-scan-save-", StringComparison.Ordinal) && Directory.Exists(folder))
                    Directory.Delete(folder, true);
            }
        }

        static ScanCapture WithSupportedFurniture()
        {
            var capture = ScanFixtures.Capture("asymmetric");
            capture.Furniture = new[]
            {
                new ScanFurniture { Id = "table", Accepted = true, CatalogueRevision = FurnitureAsset.Table.Revision,
                    Center = new ScanPosition { X = 12.7, Y = 1.2, Z = -1.8 }, HeadingRadians = -.2,
                    Width = 1.4, Depth = 1, Height = .7 },
                new ScanFurniture { Id = "top-item", Accepted = true, CatalogueRevision = FurnitureAsset.Stool.Revision,
                    Center = new ScanPosition { X = 12.7, Y = 1.2, Z = -1.8 }, HeadingRadians = -.2,
                    Width = .1, Depth = .1, Height = .1, Locked = true,
                    SlotColours = new Dictionary<string, string> { ["finish"] = "ABCDEF" },
                    Support = new ScanFurnitureSupport { ItemId = "table", SurfaceIndex = 0, Elevation = .7 } }
            };
            return capture;
        }
    }
}

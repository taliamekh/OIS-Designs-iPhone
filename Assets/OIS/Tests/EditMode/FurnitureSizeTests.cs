using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSizeTests
    {
        CatalogueEntry[] previousCatalogue;
        FurnitureAsset asymmetric, wallAsset;

        [SetUp]
        public void InstallMeasuredTestAssets()
        {
            previousCatalogue = FurnitureAsset.Browse.Where(asset => asset.Entry != null).Select(asset => asset.Entry).ToArray();
            var floor = Entry("size-test-floor", false);
            var wall = Entry("size-test-wall", true);
            FurnitureAsset.InstallCatalogue(previousCatalogue.Concat(new[] { floor, wall }));
            asymmetric = FurnitureAsset.Find(floor.Revision);
            wallAsset = FurnitureAsset.Find(wall.Revision);
        }

        [TearDown]
        public void RestoreCatalogue() => FurnitureAsset.InstallCatalogue(previousCatalogue);

        static CatalogueEntry Entry(string id, bool mounted) => new()
        {
            Id = id, Version = "1", Sha256 = new string('a', 64), Name = id, Category = "Tables",
            Width = 1, Depth = .5, Height = .6, MinX = -.2, MaxX = .8, MinZ = -.1, MaxZ = .4,
            Slots = new[] { "wood" }, WallMounted = mounted, MountHeightReference = .3
        };

        static PlanRoom Room(double width = 6, double depth = 5, double height = 3) =>
            PlanRoom.FromMeasured(new RoomState(width, depth, height));

        static FurnitureItem Table(string id = "table", double x = 0, double z = 0) =>
            new(id, FurnitureAsset.Table.Revision, new PlanPoint(x, z), 0);

        [Test]
        public void IndependentInstancesScaleAboutAuthoredPivotAndPreserveEveryCopy()
        {
            var original = new FurnitureItem("first", asymmetric.Revision, new PlanPoint(.1, .2), 90,
                slotColours: new Dictionary<string, string> { ["wood"] = "AABBCC" });
            var other = new FurnitureItem("second", asymmetric.Revision, new PlanPoint(-1, 0), 0);
            var size = new FurnitureSize(2, 1.5, 1.2);
            var resized = original.WithSize(size);
            Assert.That(resized.Width, Is.EqualTo(2));
            Assert.That(resized.Depth, Is.EqualTo(1.5));
            Assert.That(resized.Height, Is.EqualTo(1.2));
            Assert.That(resized.ScaleX, Is.EqualTo(2));
            Assert.That(resized.ScaleY, Is.EqualTo(2));
            Assert.That(resized.ScaleZ, Is.EqualTo(3));
            Assert.That(resized.MinX, Is.EqualTo(-.4));
            Assert.That(resized.MaxX, Is.EqualTo(1.6));
            Assert.That(resized.MinZ, Is.EqualTo(-.3).Within(1e-12));
            Assert.That(resized.MaxZ, Is.EqualTo(1.2).Within(1e-12));
            var footprint = resized.Footprint(new PlanPoint(10, 20));
            Assert.That(footprint[0].X, Is.EqualTo(9.8).Within(1e-9));
            Assert.That(footprint[0].Z, Is.EqualTo(20.6).Within(1e-9));
            var bounds = new PlanBounds(footprint);
            Assert.That(bounds.Width, Is.EqualTo(1.5).Within(1e-9));
            Assert.That(bounds.Depth, Is.EqualTo(2).Within(1e-9));
            Assert.That(original.Size, Is.Null);
            Assert.That(other.Width, Is.EqualTo(asymmetric.Width));
            Assert.That(asymmetric.Width, Is.EqualTo(1));
            Assert.That(asymmetric.Entry.MinX, Is.EqualTo(-.2));
            Assert.That(resized.Revision, Is.EqualTo(original.Revision));
            Assert.That(resized.Pose(default, 35).Size, Is.SameAs(size));
            Assert.That(resized.ToggleLock().Size, Is.SameAs(size));
            Assert.That(resized.WithColour("wood", "112233").Size, Is.SameAs(size));
            Assert.That(resized.WithSize(new FurnitureSize(2, 1.5, 1.2)).SameAs(resized), Is.True);
            Assert.That(resized.SameAs(original), Is.False);
            Assert.That(resized.WithSize(null).SameAs(original), Is.True);
            Assert.That(resized.WithSize(new FurnitureSize(1, .5, .6)).Size, Is.Null);
        }

        [Test]
        public void UniformResizeUsesCanonicalRatiosWithoutAccumulatingScale()
        {
            var item = Table();
            var twice = item.WithSize(new FurnitureSize(item.Width * 2, item.Depth * 2, item.Height * 2));
            Assert.That(twice.ScaleX, Is.EqualTo(2));
            Assert.That(twice.ScaleY, Is.EqualTo(2));
            Assert.That(twice.ScaleZ, Is.EqualTo(2));
            var again = twice.WithSize(new FurnitureSize(item.Width * 3, item.Depth * 3, item.Height * 3));
            Assert.That(again.ScaleX, Is.EqualTo(3));
            Assert.That(again.ScaleY, Is.EqualTo(3));
            Assert.That(again.ScaleZ, Is.EqualTo(3));
            Assert.That(item.Size, Is.Null);
        }

        [Test]
        public void LockedInstancesCannotResizeAndResetRetainsIdentityAndFinishes()
        {
            var room = Room();
            var resized = new FurnitureItem("finished", asymmetric.Revision, default, 20,
                slotColours: new Dictionary<string, string> { ["wood"] = "123456" })
                .WithSize(new FurnitureSize(1.5, .8, .9));
            var locked = resized.ToggleLock();
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, locked);
            Assert.That(plan.WithFurniture(room.Id, locked.WithSize(new FurnitureSize(2, 1, 1))), Is.SameAs(plan));
            Assert.That(plan.WithFurniture(room.Id, locked.WithSize(null)), Is.SameAs(plan));
            var reset = resized.WithSize(null);
            Assert.That(reset.Id, Is.EqualTo(resized.Id));
            Assert.That(reset.Revision, Is.EqualTo(resized.Revision));
            Assert.That(reset.Yaw, Is.EqualTo(resized.Yaw));
            Assert.That(reset.SlotColours["wood"], Is.EqualTo("123456"));
            Assert.That(reset.Width, Is.EqualTo(asymmetric.Width));
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(.009)]
        [TestCase(100.001)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void InvalidDimensionsRejectTheWholeTransaction(double invalid)
        {
            var room = Room();
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, Table());
            var history = new FloorHistory(plan);
            foreach (var size in new[] { new FurnitureSize(invalid, .5, .5),
                new FurnitureSize(.5, invalid, .5), new FurnitureSize(.5, .5, invalid) })
            {
                Assert.That(size.IsValid(), Is.False);
                Assert.That(history.Apply(plan.WithFurniture(room.Id, Table().WithSize(size)), out var error), Is.False);
                Assert.That(error, Does.Contain("dimensions"));
                Assert.That(history.Current, Is.SameAs(plan));
                Assert.That(history.UndoEntries, Is.Empty);
            }
            Assert.That(new FurnitureSize(.01, 100, .01).IsValid(), Is.True);
        }

        [Test]
        public void ResizedExtentsReachWallsCeilingsConcaveWallsAndExistingOverlapChecks()
        {
            var room = Room(4, 4, 2.6);
            var plan = new FloorPlan(new[] { room });
            Assert.That(plan.WithFurniture(room.Id, Table(x: 1.4).WithSize(new FurnitureSize(1.3, .5, .5))).Validate(), Does.Contain("fit"));
            Assert.That(plan.WithFurniture(room.Id, Table().WithSize(new FurnitureSize(.5, .5, 2.7))).Validate(), Does.Contain("fit"));
            var first = Table("first", -.6);
            var second = Table("second", .5);
            var furnished = plan.WithFurniture(room.Id, first).WithFurniture(room.Id, second);
            Assert.That(furnished.Validate(), Is.Null);
            Assert.That(furnished.WithFurniture(room.Id, first.WithSize(new FurnitureSize(2, .5, .5))).Validate(), Does.Contain("overlap"));
            var concave = new PlanRoom("concave", "Concave", RoomShape.LShape, default, new RoomState(4, 4, 2.6));
            var lPlan = new FloorPlan(new[] { concave });
            var rotated = Table(x: -.8, z: .8).Pose(new PlanPoint(-.8, .8), 45);
            Assert.That(lPlan.WithFurniture(concave.Id, rotated).Validate(), Is.Null);
            Assert.That(lPlan.WithFurniture(concave.Id, rotated.WithSize(new FurnitureSize(3, .46, .52))).Validate(), Does.Contain("fit"));
        }

        [Test]
        public void ResizingKeepsDoorSwingAndTrimClearanceValidation()
        {
            var room = Room(4, 4, 2.6);
            var plan = new FloorPlan(new[] { room });
            var wall = plan.Walls().Single(edge => edge.Faces[0].Edge == 0);
            plan = plan.WithOpening(PlanOpening.OnWall("swing", wall, wall.Faces[0], OpeningKind.SingleSwing, 1.65, 1.15, 2.1));
            var nearDoor = Table(x: .65, z: -.7);
            Assert.That(plan.WithFurniture(room.Id, nearDoor).Validate(), Is.Null);
            Assert.That(plan.WithFurniture(room.Id, nearDoor.WithSize(new FurnitureSize(2.3, 1.5, .52))).Validate(), Does.Contain("swing"));
            var bare = Room(4, 3, 2.6);
            var trimmed = bare.WithSurfaces(RoomSurfaces.Default.WithTrim(null,
                new TrimSpec(TrimProfile.Flat, .1, .03, "FFFFFF", FinishSheen.Satin)));
            var stool = new FurnitureItem("stool", FurnitureAsset.Stool.Revision, new PlanPoint(0, -1.27), 0);
            var trimPlan = new FloorPlan(new[] { trimmed });
            Assert.That(trimPlan.WithFurniture(bare.Id, stool).Validate(), Is.Null);
            Assert.That(trimPlan.WithFurniture(bare.Id, stool.WithSize(new FurnitureSize(.4, .44, .44))).Validate(), Does.Contain("trim projection"));
        }

        [Test]
        public void WallResizeReanchorsScaledAsymmetricBackAndPreservesMountIdentity()
        {
            var room = Room();
            var original = FurnitureMount.OnFace(new FurnitureItem("wall", wallAsset.Revision, default, 0), room, 0, 3, 1);
            var size = new FurnitureSize(2, 1, 1.2);
            var resized = FurnitureMount.OnFace(original.WithSize(size), room, 0, 3, original.Elevation);
            Assert.That(resized.Size, Is.SameAs(size));
            Assert.That(resized.Mount.Edge, Is.EqualTo(original.Mount.Edge));
            Assert.That(resized.Mount.Offset, Is.EqualTo(original.Mount.Offset));
            Assert.That(resized.Elevation, Is.EqualTo(1));
            Assert.That(resized.Top, Is.EqualTo(2.2));
            Assert.That(resized.MountHeightReference, Is.EqualTo(.6));
            Assert.That(resized.Center.Z - original.Center.Z, Is.EqualTo(.4).Within(1e-9));
            Assert.That(new PlanBounds(resized.Footprint(default)).Min.Z, Is.EqualTo(-2.499).Within(1e-9));
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, resized);
            Assert.That(plan.Validate(), Is.Null);
            var furnishedRoom = plan.Rooms.Single();
            var outline = furnishedRoom.Reference();
            outline[1] += new PlanPoint(1, 0);
            outline[2] += new PlanPoint(1, 0);
            Assert.That(furnishedRoom.TryEditOutline(outline, furnishedRoom.Interior, out var edited, out var error), Is.True, error);
            var rebased = edited.Furniture.Single();
            Assert.That(rebased.Size, Is.SameAs(size));
            Assert.That((edited.Center + rebased.Center - room.Center - resized.Center).Length, Is.LessThan(1e-9));
            Assert.That(rebased.Mount.Edge, Is.EqualTo(resized.Mount.Edge));
            Assert.That(plan.WithFurniture(room.Id, original.WithSize(size)).Validate(), Does.Contain("attachment"));
            Assert.That(FurnitureMount.OnFace(resized, room, 0, 1.5, 1), Is.Null, "The scaled width must retain end clearance.");
            Assert.That(new FloorPlan(new[] { room }).WithFurniture(room.Id,
                FurnitureMount.OnFace(resized.WithSize(new FurnitureSize(2, 1, 2.1)), room, 0, 3, 1)).Validate(), Does.Contain("fit"));
            Assert.That(new FloorPlan(new[] { room }).WithFurniture(room.Id,
                new FurnitureItem("unsupported", wallAsset.Revision, default, 0, size: size)).Validate(), Does.Contain("support"));
            Assert.That(new FloorPlan(new[] { room }).WithFurniture(room.Id,
                new FurnitureItem("bad-floor", FurnitureAsset.Table.Revision, default, 0, mount: original.Mount, size: size)).Validate(), Does.Contain("support"));
        }

        [Test]
        public void MountedResizeStillClearsOpeningFramesAndCanRemainAboveFloorFurniture()
        {
            var room = Room();
            var plan = new FloorPlan(new[] { room });
            var wall = plan.Walls().Single(edge => edge.Faces[0].Edge == 0);
            plan = plan.WithOpening(PlanOpening.OnWall("window", wall, wall.Faces[0], OpeningKind.Window, 2.5, 1, 1, .8));
            var item = FurnitureMount.OnFace(new FurnitureItem("wall", wallAsset.Revision, default, 0), room, 0, 4.9, 1);
            Assert.That(plan.WithFurniture(room.Id, item).Validate(), Is.Null);
            var wide = FurnitureMount.OnFace(item.WithSize(new FurnitureSize(2.8, .5, .6)), room, 0, 4.9, 1);
            Assert.That(wide, Is.Not.Null);
            Assert.That(plan.WithFurniture(room.Id, wide).Validate(), Does.Contain("frames"));
            var higher = FurnitureMount.OnFace(item.WithSize(new FurnitureSize(1, 1, .6)), room, 0, 4.9, 1);
            var below = Table("below").Pose(higher.Center, 0);
            Assert.That(plan.WithFurniture(room.Id, higher).WithFurniture(room.Id, below).Validate(), Is.Null,
                "The existing vertical separation policy permits floor furniture below mounted furniture.");
        }

        [Test]
        public void LegacyBenchPromotionAndOutlineRebaseKeepSizeAndUndoHistory()
        {
            var room = PlanRoom.FromMeasured(new RoomState(6, 5, 3).WithBench(0, 0, 15));
            var plan = new FloorPlan(new[] { room });
            var bench = room.Furnishings.Single();
            var size = new FurnitureSize(1.5, .6, .7);
            var history = new FloorHistory(plan);
            Assert.That(history.Apply(plan.WithFurniture(room.Id, bench.WithSize(size)), out var error), Is.True, error);
            var promoted = history.Current.Rooms.Single();
            Assert.That(promoted.Interior.HasBench, Is.False);
            Assert.That(promoted.Furniture.Single().Id, Is.EqualTo(bench.Id));
            Assert.That(promoted.Furniture.Single().Size, Is.SameAs(size));
            var reference = promoted.Reference();
            reference[1] += new PlanPoint(1, 0);
            reference[2] += new PlanPoint(1, 0);
            Assert.That(promoted.TryEditOutline(reference, promoted.Interior, out var edited, out error), Is.True, error);
            Assert.That(edited.Furniture.Single().Size, Is.SameAs(size));
            Assert.That((edited.Center + edited.Furniture.Single().Center - promoted.Center - promoted.Furniture.Single().Center).Length,
                Is.LessThan(1e-9));
            Assert.That(history.Undo(), Is.True);
            Assert.That(history.Current.Rooms.Single().Interior.HasBench, Is.True);
            Assert.That(history.Current.Rooms.Single().Furnishings.Single().Size, Is.Null);
            Assert.That(history.Redo(), Is.True);
            Assert.That(history.Current.Rooms.Single().Furnishings.Single().Size, Is.SameAs(size));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void EveryEarlierSaveVersionLoadsCanonicalInstanceSizeWithoutRewriting(int version)
        {
            WithStore((store, path) =>
            {
                var state = new RoomState(6, 5, 3).WithBench(0, 0, 0);
                var room = PlanRoom.FromMeasured(state);
                var plan = new FloorPlan(new[] { room });
                if (version == 1) store.Save(new RoomHistory(state), 0);
                else
                {
                    if (version >= 4) plan = plan.WithFurniture(room.Id, room.Furnishings.Single().ToggleLock());
                    if (version == 3)
                    {
                        var wall = plan.Walls().Single(edge => edge.Faces[0].Edge == 0);
                        plan = plan.WithOpening(PlanOpening.OnWall("doorway", wall, wall.Faces[0], OpeningKind.Doorway, 1, .9, 2.1));
                    }
                    if (version == 5) plan = plan.Edit(plan.Rooms.Single().WithSurfaces(RoomSurfaces.Default));
                    if (version == 6) store.SaveHouse(new[] { new LevelHistory(new MeasuredLevel("upper", "Upper", 3, default, plan)) }, "upper", 0);
                    else store.Save(new FloorHistory(plan), 0);
                }
                Assert.That((int)JObject.Parse(File.ReadAllText(path))["Version"], Is.EqualTo(version));
                byte[] bytes = File.ReadAllBytes(path);
                var restored = store.Load().Floor.Current.Rooms.Single().Furnishings.Single();
                Assert.That(restored.Size, Is.Null);
                Assert.That(restored.Width, Is.EqualTo(restored.Asset.Width));
                Assert.That(restored.Depth, Is.EqualTo(restored.Asset.Depth));
                Assert.That(restored.Height, Is.EqualTo(restored.Asset.Height));
                Assert.That(restored.ScaleX, Is.EqualTo(1));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void VersionSevenPersistsResizedCurrentUndoRedoAndDraftForFloorOrHouse(bool house)
        {
            WithStore((store, path) =>
            {
                var room = Room();
                var original = Table();
                var floor = new FloorHistory(new FloorPlan(new[] { room }).WithFurniture(room.Id, original));
                var first = original.WithSize(new FurnitureSize(1.1, .7, .8));
                var second = first.WithSize(new FurnitureSize(1.4, .9, 1));
                Assert.That(floor.Apply(floor.Current.WithFurniture(room.Id, first), out _), Is.True);
                Assert.That(floor.Apply(floor.Current.WithFurniture(room.Id, second), out _), Is.True);
                Assert.That(floor.Undo(), Is.True);
                if (house)
                    store.SaveHouse(new[] { new LevelHistory(new MeasuredLevel("upper", "Upper", 3, default, floor.Current),
                        floor.UndoEntries.Select(p => new MeasuredLevel("upper", "Upper", 3, default, p)),
                        floor.RedoEntries.Select(p => new MeasuredLevel("upper", "Upper", 3, default, p))) }, "upper", 0);
                else store.Save(floor, 0);
                Assert.That((int)JObject.Parse(File.ReadAllText(path))["Version"], Is.EqualTo(7));
                var opened = store.Load();
                var restored = opened.Floor;
                Assert.That(restored.Current.Rooms.Single().Furniture.Single().SameAs(first), Is.True);
                Assert.That(restored.Undo(), Is.True);
                Assert.That(restored.Current.Rooms.Single().Furniture.Single().Size, Is.Null);
                Assert.That(restored.Redo(), Is.True);
                Assert.That(restored.Redo(), Is.True);
                Assert.That(restored.Current.Rooms.Single().Furniture.Single().SameAs(second), Is.True);
                var draft = new RoomDraft("draft", "Draft", RoomShape.Drawn, Array.Empty<PlanPoint>(), null);
                if (house) store.SaveDraft(new RoomSaveStore.DraftSession(draft, null, room.Id, opened.Revision, true,
                    levels: opened.Levels, activeLevelId: opened.ActiveLevelId));
                else store.SaveDraft(new RoomSaveStore.DraftSession(draft, restored, room.Id, opened.Revision, true));
                Assert.That(store.LoadDraft().Floor.Current.Rooms.Single().Furniture.Single().SameAs(house ? first : second), Is.True);
            });
        }

        [Test]
        public void LoadedExplicitCanonicalSizeNormalizesWithoutConsumingUndo()
        {
            WithStore((store, path) =>
            {
                var room = Room();
                var original = Table();
                store.Save(new FloorHistory(new FloorPlan(new[] { room }).WithFurniture(room.Id, original)), 0);
                var json = JObject.Parse(File.ReadAllText(path));
                json["Version"] = 7;
                json["Current"]["Rooms"][0]["Furniture"][0]["Size"] = JObject.FromObject(
                    new FurnitureSize(original.Width, original.Depth, original.Height));
                File.WriteAllText(path, json.ToString());
                var restored = store.Load().Floor;
                var item = restored.Current.Rooms.Single().Furniture.Single();
                Assert.That(item.Size, Is.Null);
                Assert.That(item.SameAs(original), Is.True);
                var candidate = restored.Current.WithFurniture(room.Id, item.WithSize(null));
                Assert.That(candidate, Is.SameAs(restored.Current));
                Assert.That(restored.Apply(candidate, out var error), Is.False);
                Assert.That(error, Is.Null);
                Assert.That(restored.UndoEntries, Is.Empty);
                Assert.That(restored.RedoEntries, Is.Empty);
                var unresolvedSize = new FurnitureSize(.55, .46, .52);
                var unresolved = new FurnitureItem("missing", "unavailable@1", default, 0, size: unresolvedSize);
                Assert.That(unresolved.Size, Is.SameAs(unresolvedSize));
                Assert.That(unresolved.SameAs(new FurnitureItem("missing", "unavailable@1", default, 0,
                    size: new FurnitureSize(.55, .46, .52))), Is.True);
            });
        }

        [Test]
        public void ResizeInRedoAloneStillRequiresVersionSevenAndMalformedSizeCannotLoad()
        {
            WithStore((store, path) =>
            {
                var room = Room();
                var floor = new FloorHistory(new FloorPlan(new[] { room }).WithFurniture(room.Id, Table()));
                Assert.That(floor.Apply(floor.Current.WithFurniture(room.Id, Table().WithSize(new FurnitureSize(1, 1, 1))), out _), Is.True);
                Assert.That(floor.Undo(), Is.True);
                store.Save(floor, 0);
                var json = JObject.Parse(File.ReadAllText(path));
                Assert.That((int)json["Version"], Is.EqualTo(7));
                json["Redo"][0]["Rooms"][0]["Furniture"][0]["Size"]["Width"] = 0;
                File.WriteAllText(path, json.ToString());
                Assert.Throws<InvalidDataException>(() => store.Load());
                json["Redo"][0]["Rooms"][0]["Furniture"][0]["Size"] = new JObject { ["Width"] = 1, ["Depth"] = 1 };
                File.WriteAllText(path, json.ToString());
                Assert.Throws<InvalidDataException>(() => store.Load());
            });
        }

        static void WithStore(Action<RoomSaveStore, string> action)
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-size-" + Guid.NewGuid().ToString("N"));
            try { action(new RoomSaveStore(folder), Path.Combine(folder, "room.json")); }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }
    }
}

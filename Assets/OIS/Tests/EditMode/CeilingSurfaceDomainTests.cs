using System;
using System.IO;
using Newtonsoft.Json;
using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class CeilingSurfaceDomainTests
    {
        static WallCoating Finish => new(WallMaterial.Limewash, "183742", FinishSheen.Matte);

        [Test]
        public void MissingCeilingKeepsLegacyRepresentationAndOtherSurfaceEditsPreserveIt()
        {
            var legacy = new RoomSurfaces(1.375, 23.5);
            string json = JsonConvert.SerializeObject(legacy);
            Assert.That(json, Does.Not.Contain("Ceiling"));
            var restored = JsonConvert.DeserializeObject<RoomSurfaces>(json);
            Assert.That(restored.Ceiling, Is.Null);
            Assert.That(restored.SameAs(legacy), Is.True);
            var ceiling = restored.WithCeiling(Finish);
            var variants = new[] { ceiling.WithFloor(2, 45), ceiling.WithWall(1, WallCoating.Default),
                ceiling.WithTrim(null, TrimSpec.Default), ceiling.WithTrim(0, TrimSpec.Default) };
            foreach (var variant in variants) Assert.That(variant.Ceiling.SameAs(Finish), Is.True);
            Assert.That(legacy.Ceiling, Is.Null);
            Assert.That(ceiling.SameAs(ceiling.WithCeiling(new WallCoating(Finish.Material, Finish.Colour, Finish.Sheen))), Is.True);
            Assert.That(ceiling.SameAs(legacy), Is.False);
        }

        [Test]
        public void CeilingHasItsOwnRoomScopeAndOneHistoryStepWithExactReopen()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-ceiling-domain-" + Guid.NewGuid().ToString("N"));
            try
            {
                var room = new PlanRoom("first", "First", RoomShape.Rectangle, default, new RoomState(5, 4, 3),
                    surfaces: RoomSurfaces.Default.WithWall(0, WallCoating.Default));
                var other = new PlanRoom("second", "Second", RoomShape.Rectangle, new(6, 0), new RoomState(4, 4, 3));
                var before = new FloorPlan(new[] { room, other });
                var history = new FloorHistory(before);
                var next = before.Edit(room.WithSurfaces(room.Surfaces.WithCeiling(Finish)));
                Assert.That(history.Apply(next, out var error), Is.True, error);
                Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
                Assert.That(history.Current.Rooms[1], Is.SameAs(other));
                Assert.That(history.Current.Rooms[0].Surfaces.Wall(0).SameAs(WallCoating.Default), Is.True);
                Assert.That(history.Current.Rooms[0].Interior.Finish, Is.EqualTo(room.Interior.Finish));
                Assert.That(history.Undo(), Is.True); Assert.That(history.Current, Is.SameAs(before));
                Assert.That(history.Redo(), Is.True); Assert.That(history.Current, Is.SameAs(next));
                var store = new RoomSaveStore(folder); store.Save(history, 0);
                byte[] bytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
                var reopened = store.Load();
                Assert.That(reopened.Floor.Current.Rooms[0].Surfaces.Ceiling.SameAs(Finish), Is.True);
                Assert.That(reopened.Floor.Current.Rooms[1].Surfaces, Is.Null);
                Assert.That(reopened.Floor.UndoEntries.Count, Is.EqualTo(1));
                Assert.That(reopened.Floor.Undo(), Is.True);
                Assert.That(reopened.Floor.Current.Rooms[0].Surfaces.Ceiling, Is.Null);
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(bytes));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [TestCase("bad", WallMaterial.SmoothPaint, FinishSheen.Matte)]
        [TestCase("FFFFFF", (WallMaterial)999, FinishSheen.Matte)]
        [TestCase("FFFFFF", WallMaterial.SmoothPaint, (FinishSheen)999)]
        public void InvalidCeilingIsRejectedWithoutChangingHistory(string hex, WallMaterial material, FinishSheen sheen)
        {
            var room = new PlanRoom("room", "Room", RoomShape.Rectangle, default, new RoomState(5, 4, 3));
            var before = new FloorPlan(new[] { room }); var history = new FloorHistory(before);
            Assert.That(history.Apply(before.Edit(room.WithSurfaces(RoomSurfaces.Default.WithCeiling(
                new WallCoating(material, hex, sheen)))), out _), Is.False);
            Assert.That(history.Current, Is.SameAs(before)); Assert.That(history.UndoEntries, Is.Empty);
        }
    }
}

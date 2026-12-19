using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Ois.Rooms.Tests
{
    public sealed class OpeningVisualStylePersistenceTests
    {
        static PlanRoom Room() => new("room", "Room", RoomShape.Rectangle, default, new RoomState(5, 4, 2.8));

        static PlanOpening OnWall(FloorPlan floor, OpeningKind kind, string style = null)
        {
            var wall = floor.Walls().First(w => w.Faces[0].Edge == 0);
            return PlanOpening.OnWall("opening", wall, wall.Faces[0], kind, 1.2, .9,
                kind == OpeningKind.Window ? 1.1 : 2.1, kind == OpeningKind.Window ? .85 : 0,
                visualStyleId: style);
        }

        [Test]
        public void MissingNullAndEmptyStylesLoadTheSameLegacyOpeningWithoutAddingAField()
        {
            var legacy = OnWall(new FloorPlan(new[] { Room() }), OpeningKind.Window);
            string original = JsonConvert.SerializeObject(legacy);
            Assert.That(original, Does.Not.Contain("VisualStyleId"));
            foreach (var value in new[] { JValue.CreateNull(), new JValue("") })
            {
                var data = JObject.Parse(original);
                data["VisualStyleId"] = value;
                var loaded = data.ToObject<PlanOpening>();
                Assert.That(loaded.VisualStyleId, Is.Null);
                Assert.That(loaded.CheckData(), Is.Null);
                Assert.That(JsonConvert.SerializeObject(loaded), Is.EqualTo(original));
            }
            var missing = JsonConvert.DeserializeObject<PlanOpening>(original);
            Assert.That(missing.VisualStyleId, Is.Null);
            Assert.That(missing.WithVisualStyle("").VisualStyleId, Is.Null);
        }

        [Test]
        public void OnlyTheMatchingExplicitStylesAreAcceptedAndCopiesKeepIdentity()
        {
            var floor = new FloorPlan(new[] { Room() });
            foreach (OpeningKind kind in Enum.GetValues(typeof(OpeningKind)))
            {
                Assert.That(PlanOpening.SupportsVisualStyle(kind, null), Is.True);
                var ids = kind == OpeningKind.Window
                    ? new[] { "window.fixed", "window.casement", "window.sliding" }
                    : kind == OpeningKind.Doorway ? Array.Empty<string>() : new[] { "door.plain", "door.panel", "door.glazed" };
                foreach (string id in ids)
                {
                    var opening = OnWall(floor, kind, id);
                    Assert.That(opening.CheckData(), Is.Null, id);
                    var changed = opening.WithOffset(1.4).WithSize(1, opening.Height, opening.Sill)
                        .WithHanding(false, false).WithCasing(OpeningCasingStyle.Bevel);
                    Assert.That(changed.VisualStyleId, Is.EqualTo(id));
                    Assert.That(changed.Id, Is.EqualTo(opening.Id));
                    Assert.That(changed.Kind, Is.EqualTo(opening.Kind));
                    Assert.That(changed.RoomId, Is.EqualTo(opening.RoomId));
                    Assert.That(changed.Edge, Is.EqualTo(opening.Edge));
                }
                var wrong = OnWall(floor, kind, kind == OpeningKind.Window ? "door.panel" : "window.fixed");
                Assert.That(wrong.CheckData(), Does.Contain("visual style"));
                Assert.That(OnWall(floor, kind, "unknown.style").CheckData(), Does.Contain("visual style"));
            }
            Assert.That(PlanOpening.SupportsVisualStyle((OpeningKind)999, null), Is.False);
        }

        [Test]
        public void StyleChangeIsOneUndoStepAndRoundTripsInSavedCurrentUndoAndRedo()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-opening-style-" + Guid.NewGuid().ToString("N"));
            try
            {
                var floor = new FloorPlan(new[] { Room() });
                var original = OnWall(floor, OpeningKind.SingleSwing);
                floor = floor.WithOpening(original);
                var history = new FloorHistory(floor);
                Assert.That(history.Apply(floor.WithOpening(original.WithVisualStyle("door.glazed")), out var error), Is.True, error);
                Assert.That(history.UndoEntries.Count, Is.EqualTo(1));
                Assert.That(history.Current.Openings.Single().Id, Is.EqualTo(original.Id));
                var store = new RoomSaveStore(folder);
                long revision = store.Save(history, 0);
                var current = store.Load().Floor;
                Assert.That(current.Current.Openings.Single().VisualStyleId, Is.EqualTo("door.glazed"));
                Assert.That(current.Undo(), Is.True);
                Assert.That(current.Current.Openings.Single().VisualStyleId, Is.Null);
                store.Save(current, revision);
                var reopened = store.Load().Floor;
                Assert.That(reopened.Current.Openings.Single().VisualStyleId, Is.Null);
                Assert.That(reopened.Redo(), Is.True);
                Assert.That(reopened.Current.Openings.Single().VisualStyleId, Is.EqualTo("door.glazed"));
                Assert.That(reopened.Undo(), Is.True);
                Assert.That(reopened.Current.Openings.Single().VisualStyleId, Is.Null);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [Test]
        public void AStyleDoesNotChangeMeasuredPanelsTravelOrFitValidation()
        {
            var floor = new FloorPlan(new[] { Room() });
            foreach (var kind in new[] { OpeningKind.SingleSwing, OpeningKind.DoubleSwing, OpeningKind.SurfaceSliding, OpeningKind.PocketSliding })
            {
                var original = OnWall(floor, kind);
                var before = floor.WithOpening(original).Walls().SelectMany(w => w.Cuts).Single();
                var after = floor.WithOpening(original.WithVisualStyle("door.panel")).Walls().SelectMany(w => w.Cuts).Single();
                Assert.That(after.Panels().SelectMany(p => p), Is.EqualTo(before.Panels().SelectMany(p => p)));
                Assert.That(after.Motion().SelectMany(p => p), Is.EqualTo(before.Motion().SelectMany(p => p)));
                Assert.That(after.CheckFit(), Is.EqualTo(before.CheckFit()));
                Assert.That(floor.WithOpening(original.WithVisualStyle("door.panel").WithOffset(.01)).Validate(),
                    Does.Contain("corner or join"));
            }
        }
    }
}

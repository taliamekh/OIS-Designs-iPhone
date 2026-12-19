using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class HouseWorkflowTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator PinnedDemoLoadsAllModelsAndOpeningsViaProjectsAndOverview()
        {
            string folder = Temp("fixture");
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                project.UseStore(new RoomSaveStore(folder));
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
                yield return PhoneLayoutTests.Press("Open demo house");
                Assert.That(project.Levels.Select(level => level.Id), Is.EqualTo(new[] { "ground", "upper" }), project.Status);
                Assert.That(project.Levels.Sum(level => level.Plan.Rooms.Count), Is.EqualTo(6));
                Assert.That(project.Levels.Sum(level => level.Plan.Openings.Count), Is.EqualTo(5));
                Assert.That(project.Levels.Select(level => level.Plan.Rooms.Sum(room => room.Furniture.Count)), Is.EqualTo(new[] { 21, 19 }));
                var ground = project.Levels[0];
                Assert.That(ground.Plan.Rooms[0].Reference().Select(p => p.X), Is.EqualTo(new[] { 0d, 4.8, 4.8, 0d }).Within(1e-8));
                Assert.That(project.Levels[1].Elevation, Is.EqualTo(3.15));
                Assert.That(project.Levels[1].Alignment.X, Is.EqualTo(4.2));
                foreach (var profile in new[] { PhoneLayoutTests.ProfileFor("320 stress"),
                    PhoneLayoutTests.ProfileFor("13"), new PhoneLayout.Profile(1180, 820, 24, 20) })
                {
                    preview.Overlay.PreviewProfile = profile;
                    yield return null;
                    yield return PhoneLayoutTests.Press("Levels");
                    yield return PhoneLayoutTests.Press("House overview");
                    Assert.That(preview.View, Is.EqualTo(RoomView.House));
                    Assert.That(project.Editable, Is.False);
                    Assert.That(project.Save(), Is.False);
                    Assert.That(project.AddLevel("Blocked", 7, default), Is.False);
                    Assert.That(project.EditLevel("Blocked", 7, default), Is.False);
                    Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut)), Is.False);
                    Assert.That(project.StartDraft("Blocked", RoomShape.Rectangle), Is.False);
                    CheckFramed(preview, project.FitBounds(RoomFit.House));

                    var expected = project.Levels.SelectMany(level => level.Plan.Rooms.SelectMany(room =>
                        room.Furnishings.Select(item => (level, room, item)))).ToArray();
                    yield return CatalogueImportTests.Until(() => expected.All(row =>
                        project.RendererFor(row.level.Id).FurnitureTransform(row.item.Id)?.GetComponentInChildren<MeshRenderer>()));
                    foreach (var row in expected)
                    {
                        var geometry = project.RendererFor(row.level.Id);
                        var local = row.room.Center + row.item.Center;
                        var location = geometry.FurnitureTransform(row.item.Id).position;
                        Assert.That(location.x, Is.EqualTo(row.level.ToWorld(local).X).Within(.0001));
                        Assert.That(location.z, Is.EqualTo(row.level.ToWorld(local).Z).Within(.0001));
                        Assert.That(location.y, Is.EqualTo(row.level.Elevation + row.item.Elevation).Within(.0001));
                    }
                    Assert.That(FurniturePayload.Shared.ModelCount,
                        Is.EqualTo(expected.Select(row => row.item.Revision).Distinct().Count()));
                    var exterior = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
                        .Where(t => t.name == "Exterior shell").ToArray();
                    Assert.That(exterior.Any(t => !t.gameObject.activeSelf), Is.True);
                    project.SetCutaway(false);
                    Assert.That(exterior.All(t => t.gameObject.activeSelf), Is.True);
                    project.SetCutaway(true);
                    yield return Capture(preview, "house-" + profile.Width);
                    yield return PhoneLayoutTests.Press("Exit house");
                    yield return PhoneLayoutTests.Press("Close All rooms");
                    Assert.That(project.RendererFor("upper"), Is.Null);
                    Assert.That(FurniturePayload.Shared.ModelCount,
                        Is.EqualTo(ground.Plan.Rooms.SelectMany(room => room.Furnishings).Select(item => item.Revision).Distinct().Count()));
                }
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Choose level upper");
                yield return PhoneLayoutTests.Press("Close All rooms");
                yield return PhoneLayoutTests.Press("2D");
                var center = project.ActiveRoom.Center;
                var world = project.LevelOffset + MeasuredGeometry.World(center);
                Assert.That(preview.TryFloorPoint(preview.Camera.WorldToScreenPoint(world), out var resolved), Is.True);
                Assert.That(resolved.x, Is.EqualTo(center.X).Within(.0001));
                Assert.That(resolved.z, Is.EqualTo(center.Z).Within(.0001));
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Reset floor view");
                yield return PhoneLayoutTests.Press("Close All rooms");
                CheckFramed(preview, project.FitBounds(RoomFit.Floor));
                yield return Capture(preview, "upper-plan");
                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                Assert.That(FurniturePayload.Shared.ModelCount, Is.Zero);
                yield return PhoneLayoutTests.Press("Open demo house");
                Assert.That(project.ActiveLevel.Id, Is.EqualTo("upper"));
                Assert.That(project.ActiveLevel.SourceTag, Is.EqualTo("fixture:upper"));
                Assert.That(project.HomeStore.HasSave, Is.False, "The demo uses its own project slot.");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [UnityTest]
        public IEnumerator EditSeparateLevelsThenWalkThroughOpeningAndKeepChosenLevel()
        {
            string folder = Temp("walk");
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                project.UseStore(new RoomSaveStore(folder));
                var floor = FloorPlan.FromMeasured(MeasuredProject.Sample);
                var ground = MeasuredLevel.Ground(floor);
                Assert.That(project.CreateHouse(new[] { ground, ground }), Is.False);
                Assert.That(project.IsOpen, Is.False);
                Assert.That(Directory.GetFiles(folder, "*.json"), Is.Empty);
                // Use the actual create UI on a compact shared layout.
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
                yield return PhoneLayoutTests.Press("Create room or floor plan");
                yield return PhoneLayoutTests.Press("Living room");
                yield return PhoneLayoutTests.Press("Rectangle");
                yield return PhoneLayoutTests.Press("Create room");
                Assert.That(project.ActiveLevel.Id, Is.EqualTo("ground"));
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Add level");
                GameObject.Find("Level name input").GetComponent<TMP_InputField>().text = "Second level";
                yield return PhoneLayoutTests.Press("Create room");
                yield return PhoneLayoutTests.Press("Office");
                yield return PhoneLayoutTests.Press("Rectangle");
                Assert.That(project.DesigningLevel, Is.True);
                Assert.That(project.Levels.Count, Is.EqualTo(1));
                yield return PhoneLayoutTests.Press("Create room");
                Assert.That(project.ActiveRoom.Name, Is.EqualTo("Office"));
                string added = project.ActiveLevel.Id;
                Assert.That(project.Levels.Count, Is.EqualTo(2));
                double oldY = project.ActiveLevel.Elevation;
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Edit alignment");
                GameObject.Find("Level name input").GetComponent<TMP_InputField>().text = "Updated level";
                preview.Overlay.PreviewProfile = new PhoneLayout.Profile(320, 568, 0, 333);
                yield return null;
                PhoneLayoutTests.CheckTarget(GameObject.Find("Z alignment input").GetComponent<TMP_InputField>());
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("320 stress");
                yield return PhoneLayoutTests.Press("Apply level");
                Assert.That(project.ActiveLevel.Name, Is.EqualTo("Updated level"));
                Assert.That(project.ActiveLevel.Elevation, Is.EqualTo(oldY));
                Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut)), Is.True);
                Assert.That(project.SelectLevel("ground"), Is.True);
                Assert.That(project.CanUndo, Is.False);
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.WhiteOak));
                Assert.That(project.SelectLevel(added), Is.True);
                project.Undo(false);
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.WhiteOak));
                project.Undo(false);
                Assert.That(project.ActiveLevel.Name, Is.EqualTo("Second level"));
                project.Undo(true);
                Assert.That(project.ActiveLevel.Name, Is.EqualTo("Updated level"));

                var west = new PlanRoom("west", "West", RoomShape.Rectangle, default, MeasuredProject.Sample);
                var east = new PlanRoom("east", "East", RoomShape.Rectangle, new PlanPoint(4.12, 0),
                    MeasuredProject.Sample.WithBench(0, -1.1, 0));
                var walkPlan = new FloorPlan(new[] { west, east });
                var wall = walkPlan.Walls().Single(w => w.Shared);
                var face = wall.Faces.Single(f => f.Room.Id == west.Id);
                var (low, high) = WallOpening.Span(wall, face);
                var mouth = new PlanPoint(2.06, -1.39);
                double start = PlanGeometry.Along(mouth, wall.A, wall.Axis);
                if (wall.Axis.Z < 0) start -= .82;
                double offset = face.Forward ? start - low : high - start - .82;
                walkPlan = walkPlan.WithOpening(PlanOpening.OnWall("passage", wall, face, OpeningKind.Doorway, offset, .82, 2.12));
                Assert.That(walkPlan.Validate(), Is.Null);
                Assert.That(project.AddLevel("Walk floor", 6.35, new(.38, -.52), walkPlan), Is.True);
                string walk = project.ActiveLevel.Id;
                Assert.That(project.SelectLevel(added), Is.True);
                yield return PhoneLayoutTests.Press("3D");
                preview.Fit(RoomFit.Room);
                CheckFramed(preview, project.FitBounds(RoomFit.Room));
                preview.Navigate(new Vector2(85, 7), false);
                preview.SetZoom(1.24f);
                yield return PhoneLayoutTests.Press("Walk");
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Choose level " + walk);
                yield return PhoneLayoutTests.Press("Close All rooms");
                Assert.That(preview.Camera.transform.position.y, Is.EqualTo(6.35 + 1.62).Within(.0001));
                var beforeWalkEdit=project.ActiveLevel;
                Assert.That(project.EditLevel("Walk editable", 5, default), Is.True);
                project.Undo(false); Assert.That(project.ActiveLevel,Is.SameAs(beforeWalkEdit));
                Assert.That(project.ApplyOpening(walkPlan.Openings[0].WithOffset(.3)), Is.True);
                project.Undo(false); Assert.That(project.ActiveLevel,Is.SameAs(beforeWalkEdit));
                // Fix this collision scenario's legal origin independently of the
                // open-looking spawn policy, which has separate coverage.
                typeof(RoomPreview).GetField("eye", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(preview, project.LevelOffset + new Vector3(1.65f, 1.62f, -1.1f));
                // A 90° heading from West crosses the opening, then stops at the bench in East.
                preview.Navigate(new Vector2(Mathf.DeltaAngle(preview.Camera.transform.eulerAngles.y, 90) / .16f, 0), false);
                for (int i = 0; i < 16; i++) preview.Step(1);
                var stopped = preview.Camera.transform.position;
                Assert.That(stopped.x - project.LevelOffset.x, Is.InRange(2.5f, 3.50f));
                preview.Step(1);
                Assert.That(preview.Camera.transform.position, Is.EqualTo(stopped));
                yield return Capture(preview, "walk-upper");
                preview.Navigate(new Vector2(90 / .16f, 0), false);
                for (int i = 0; i < 12; i++) preview.Step(1);
                Assert.That(preview.Camera.transform.position.z - project.LevelOffset.z, Is.GreaterThan(-1.34f));
                yield return PhoneLayoutTests.Press("Exit Walk");
                Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
                Assert.That(project.ActiveLevel.Id, Is.EqualTo(walk), "An explicit level choice must survive Exit Walk.");
                Assert.That(preview.Zoom, Is.Not.EqualTo(1.24f), "A different level receives its own editor framing.");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [UnityTest]
        public IEnumerator DuplicateChosenFloorKeepsOpeningsButNoFurnitureAndResumesLevelDraft()
        {
            string folder = Temp("duplicate");
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(new RoomSaveStore(folder));
                yield return PhoneLayoutTests.Press("Open demo house");
                var source = project.Levels[1];
                var original = project.ActiveLevel;
                Assert.That(original.Id, Is.Not.EqualTo(source.Id));
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Add level");
                yield return PhoneLayoutTests.Press("Duplicate floor");
                yield return PhoneLayoutTests.Press("Back");
                Assert.That(project.ActiveLevel, Is.SameAs(original));
                Assert.That(project.Levels.Count, Is.EqualTo(2));
                yield return PhoneLayoutTests.Press("Duplicate floor");
                yield return PhoneLayoutTests.Press("Duplicate all rooms");
                yield return PhoneLayoutTests.Press("Duplicate floor 2");
                Assert.That(project.Levels.Count, Is.EqualTo(3));
                var copy = project.ActiveLevel;
                Assert.That(copy.Id, Is.Not.EqualTo(source.Id));
                Assert.That(copy.Plan.Rooms.SelectMany(room => room.Reference()),
                    Is.EqualTo(source.Plan.Rooms.SelectMany(room => room.Reference())));
                Assert.That(copy.Plan.Openings.Select(opening => opening.Id),
                    Is.EqualTo(source.Plan.Openings.Select(opening => opening.Id)));
                Assert.That(copy.Plan.Rooms.SelectMany(room => room.Furnishings), Is.Empty);
                Assert.That(source.Plan.Rooms.SelectMany(room => room.Furnishings), Is.Not.Empty);
                Assert.That(project.CanUndo, Is.False);
                Assert.That(project.Save(), Is.True, project.Status);

                var placement = new LevelPlacement("Studio", 10, new PlanPoint(-2, 1));
                Assert.That(project.StartDraft("Office", RoomShape.Rectangle, placement), Is.True);
                Assert.That(project.DiscardDraft(), Is.True);
                Assert.That(project.ActiveLevel, Is.SameAs(copy));
                Assert.That(project.Dirty, Is.False);
                Assert.That(project.StartDraft("Office", RoomShape.Rectangle, placement), Is.True);
                project.SuspendDraft();
                var store = project.HomeStore.ForProject("phase11-demo");
                Assert.That(project.ResumeDraft(store), Is.True, project.Status);
                Assert.That(project.DesigningLevel, Is.True);
                Assert.That(project.LevelOffset, Is.EqualTo(Vector3.zero));
                Assert.That(project.AddDraftRoom(project.Draft.Proposed), Is.True, project.Status);
                Assert.That(project.Save() && project.Close() && project.OpenSaved(store), Is.True, project.Status);
                Assert.That(project.Levels.Count, Is.EqualTo(4));
                Assert.That(project.ActiveLevel.Name, Is.EqualTo(placement.Name));
                Assert.That(project.ActiveLevel.Alignment, Is.EqualTo(placement.Alignment));
                Assert.That(project.ActiveLevel.Elevation, Is.EqualTo(placement.Elevation));
                Assert.That(project.Levels[2].Plan.Rooms.SelectMany(room => room.Furnishings), Is.Empty);
                Assert.That(project.Levels[1].Plan.Rooms.SelectMany(room => room.Furnishings), Is.Not.Empty);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        [Test]
        public void OutlineKeepsPartialJoinRecessAndRejectsDisconnectedRooms()
        {
            PlanRoom Box(string id, double x, double z, double width, double depth)
            {
                var points = new[] { new PlanPoint(x, z), new PlanPoint(x + width, z),
                    new PlanPoint(x + width, z + depth), new PlanPoint(x, z + depth) };
                Assert.That(PlanRoom.TryDraw(id, id, points, 2.6, out var room, out var error), Is.True, error);
                return room;
            }
            var baseRoom = Box("base", -1, 1, 6, 3);
            var plan = new FloorPlan(new[] { baseRoom, Box("wing", -1, 4, 2, 3) });
            Assert.That(plan.TryExteriorDraft(out var draft, out var error), Is.True, error);
            Assert.That(draft.Edges.Count, Is.EqualTo(6));
            Assert.That(PlanGeometry.Area(draft.Corners), Is.EqualTo(24).Within(1e-6));
            Assert.That(PlanGeometry.Contains(draft.Corners, new PlanPoint(3, 5)), Is.False);
            Assert.That(WallDrawing.TryRooms(draft, 2.6, out var rooms, out error), Is.True, error);
            Assert.That(rooms.Count, Is.EqualTo(1));
            var separate = plan.Add(Box("island", 10, 10, 2, 2));
            Assert.That(separate.TryExteriorDraft(out draft, out error), Is.False);
            Assert.That(draft, Is.Null);
            Assert.That(error, Does.Contain("Disconnected"));
        }

        [UnityTest]
        public IEnumerator DuplicateOutlineOpensClosedDrawingAndSavesNewPartitions()
        {
            string folder = Temp("outline");
            try
            {
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(new RoomSaveStore(folder));
                yield return PhoneLayoutTests.Press("Open demo house");
                var source = project.Levels[0];
                yield return PhoneLayoutTests.Press("Levels");
                yield return PhoneLayoutTests.Press("Add level");
                GameObject.Find("Level name input").GetComponent<TMP_InputField>().text = "Studio";
                yield return PhoneLayoutTests.Press("Duplicate floor");
                yield return PhoneLayoutTests.Press("Duplicate house outline");
                yield return PhoneLayoutTests.Press("Duplicate floor 1");
                Assert.That(GameObject.Find("Draw wall"), Is.Not.Null);
                Assert.That(project.ActiveLevel, Is.SameAs(source));
                var placement = project.DraftLevel;
                var draft = project.Draft;
                var store = project.HomeStore.ForProject("phase11-demo");
                var saved = store.LoadDraft();
                Assert.That(saved.NewLevel.Name, Is.EqualTo("Studio"));
                Assert.That(saved.Draft.Edges, Is.EqualTo(draft.Edges));
                Assert.That(saved.ActiveLevelId, Is.EqualTo(source.Id));
                Assert.That(draft.Edges.Count, Is.EqualTo(4));
                Assert.That(PlanGeometry.Area(draft.Corners), Is.EqualTo(46.4).Within(1e-6));
                Assert.That(WallDrawing.TryPoint(draft, new PlanPoint(4, 0), null,
                    out var start, out int node, out var error), Is.True, error);
                Assert.That(WallDrawing.TryConnect(start, node, new PlanPoint(4, 5.8), null,
                    out var split, out error), Is.True, error);
                Assert.That(project.CorrectDraft(draft, split), Is.True, project.Status);
                yield return PhoneLayoutTests.Press("Finish outline");
                Assert.That(project.Floor.Rooms.Count, Is.EqualTo(2));
                Assert.That(project.Floor.Walls().Count(wall => wall.Shared), Is.EqualTo(1));
                Assert.That(project.Floor.Openings, Is.Empty);
                Assert.That(project.Floor.Rooms.SelectMany(room => room.Furnishings), Is.Empty);
                Assert.That(project.EditLevel("Changed", 8, default), Is.True);
                project.Undo(false);
                Assert.That(project.Save() && project.Close() && project.OpenSaved(store), Is.True, project.Status);
                Assert.That(project.ActiveLevel.Name, Is.EqualTo("Studio"));
                Assert.That(project.ActiveLevel.Elevation, Is.EqualTo(placement.Elevation));
                Assert.That(project.ActiveLevel.Alignment, Is.EqualTo(placement.Alignment));
                Assert.That(project.Levels[0].Plan.Rooms.Count, Is.EqualTo(source.Plan.Rooms.Count));
                Assert.That(project.Levels[0].Plan.Rooms.SelectMany(room => room.Furnishings), Is.Not.Empty);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        static IEnumerator Capture(RoomPreview preview, string name)
        {
            string folder = Environment.GetEnvironmentVariable("OIS_HOUSE_CAPTURES");
            if (string.IsNullOrEmpty(folder) || (Application.isEditor && Application.isBatchMode)) yield break;
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(folder);
            var frame = preview.Camera.pixelRect;
            var texture = new Texture2D((int)frame.width, (int)frame.height, TextureFormat.RGB24, false);
            texture.ReadPixels(frame, 0, 0);
            texture.Apply();
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
            Object.Destroy(texture);
        }

        static void CheckFramed(RoomPreview camera, Bounds b)
        {
            var visible = camera.Overlay.FramingStage;
            foreach (float x in new[] { b.min.x, b.max.x })
            foreach (float y in new[] { b.min.y, b.max.y })
            foreach (float z in new[] { b.min.z, b.max.z })
            {
                var screen = camera.Camera.WorldToScreenPoint(new Vector3(x, y, z));
                Assert.That(screen.z, Is.GreaterThan(camera.Camera.nearClipPlane));
                Assert.That(visible.Contains(screen), Is.True, $"Fit lost {x}, {y}, {z}: {screen} outside {visible}");
            }
        }

        static string Temp(string label) => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
            "ois-house-" + label + "-" + Guid.NewGuid().ToString("N"))).FullName;
    }
}

using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class CameraWallTests : CataloguePreferenceFixture
    {
        [TestCase(8, 0, 1, 3)]
        [TestCase(-8, 0, 3, 1)]
        [TestCase(0, 8, 2, 0)]
        [TestCase(0, -8, 0, 2)]
        public void ForegroundChangesWithCameraSideAndFarBoundaryRemains(float x, float z, int near, int far)
        {
            var room = PlanRoom.FromMeasured(MeasuredProject.Sample);
            var walls = new FloorPlan(new[] { room }).Walls();
            var samples = new[] { new Vector3(0, .12f, 0) };
            Assert.That(WallVisibilityPolicy.Visible(walls.Single(w => w.Faces[0].Edge == near), new(x, 2, z), samples, true), Is.False);
            Assert.That(WallVisibilityPolicy.Visible(walls.Single(w => w.Faces[0].Edge == far), new(x, 2, z), samples, true), Is.True);
        }

        [Test]
        public void SharedPartitionOccludesOnlyWhenBetweenEyeAndFocusedRoom()
        {
            var west = PlanRoom.FromMeasured(MeasuredProject.Sample);
            var east = new PlanRoom("east", "East", RoomShape.Rectangle, new(4.12, 0), MeasuredProject.Sample);
            var shared = new FloorPlan(new[] { west, east }).Walls().Single(w => w.Shared);
            var samples = new[] { new Vector3(0, .12f, 0) };
            Assert.That(WallVisibilityPolicy.Visible(shared, new(8, 2, 0), samples, true), Is.False);
            Assert.That(WallVisibilityPolicy.Visible(shared, new(-8, 2, 0), samples, false), Is.True);
            // A camera looking over the top is not obstructed by the wall plane.
            Assert.That(WallVisibilityPolicy.Visible(shared, new(8, 20, 0), samples, true), Is.True);
            var grazing = new Vector3((float)shared.A.X + .02f, 1.5f, 0);
            Assert.That(WallVisibilityPolicy.Visible(shared, grazing, samples, true), Is.True);
            Assert.That(WallVisibilityPolicy.Visible(shared, grazing, samples, false), Is.False);
        }

        [UnityTest]
        public IEnumerator SingleLevelFastFloorKeepsOriginsAndArchitectureWhileWallsTurn()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            string folder = Path.Combine(Application.temporaryCachePath, "camera-walls-" + Guid.NewGuid().ToString("N"));
            var center = new PlanPoint(5.3, -7.1);
            var room = new PlanRoom("offset", "Offset", RoomShape.Rectangle, center, MeasuredProject.Sample);
            try
            {
                Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] { new MeasuredLevel("ground", "Ground", 0, default, new FloorPlan(new[] { room })) }), Is.True, project.Status);
                preview.enabled = false;
                var geometry = project.RendererFor("ground");
                Assert.That(geometry.MeasuredShell, Is.False, "The repaired rectangular floor path is retained.");
                var meshes = geometry.GetComponentsInChildren<MeshFilter>(true);
                var vertexPositions = meshes.SelectMany(mesh => mesh.sharedMesh.vertices.Select(mesh.transform.TransformPoint)).ToArray();
                var furniture = room.Furnishings.ToArray();
                var poses = furniture.Select(item => project.FurnitureTransform(item.Id).localToWorldMatrix).ToArray();
                Assert.That(project.Save(), Is.True, project.Status);
                var bytes = File.ReadAllBytes(Path.Combine(folder, "room.json"));
                var floor = project.Floor;
                var walls = floor.Walls();
                var east = walls.Single(w => w.Faces[0].Edge == 1);
                var west = walls.Single(w => w.Faces[0].Edge == 3);
                geometry.SetView(RoomView.Orbit, true, MeasuredGeometry.World(center) + new Vector3(8, 2, 0));
                Assert.That(geometry.WallVisual(east).gameObject.activeInHierarchy, Is.False);
                Assert.That(geometry.WallVisual(west).gameObject.activeInHierarchy, Is.True);
                geometry.SetView(RoomView.Orbit, true, MeasuredGeometry.World(center) + new Vector3(-8, 2, 0));
                Assert.That(geometry.WallVisual(east).gameObject.activeInHierarchy, Is.True);
                Assert.That(geometry.WallVisual(west).gameObject.activeInHierarchy, Is.False);
                geometry.SetView(RoomView.Walk, true, MeasuredGeometry.World(center, 1.62));
                Assert.That(walls.All(w => geometry.WallVisual(w).gameObject.activeInHierarchy), Is.True);
                geometry.SetView(RoomView.Orbit, false, MeasuredGeometry.World(center) + new Vector3(8, 2, 0));
                Assert.That(walls.All(w => geometry.WallVisual(w).gameObject.activeInHierarchy), Is.True);
                Assert.That(geometry.GetComponentsInChildren<MeshFilter>(true), Is.EqualTo(meshes), "Turning the camera must not rebuild meshes.");
                Assert.That(meshes.SelectMany(mesh => mesh.sharedMesh.vertices.Select(mesh.transform.TransformPoint)), Is.EqualTo(vertexPositions));
                for (int i = 0; i < furniture.Length; i++) Assert.That(project.FurnitureTransform(furniture[i].Id).localToWorldMatrix, Is.EqualTo(poses[i]));
                Assert.That(project.Floor, Is.SameAs(floor));
                Assert.That(project.Dirty, Is.False);
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(bytes));
                var floorRoot = geometry.transform.Find("Floor");
                foreach (var mesh in floorRoot.GetComponentsInChildren<MeshFilter>(true))
                foreach (var vertex in mesh.sharedMesh.vertices)
                {
                    var world = mesh.transform.TransformPoint(vertex);
                    Assert.That(PlanGeometry.Contains(room.Inside(), new(world.x, world.z)), Is.True, mesh.name);
                }
            }
            finally
            {
                preview.enabled = true;
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator ConcaveSharedAndOffsetLevelsRestoreEveryOpeningAndTrim()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            string folder = Path.Combine(Application.temporaryCachePath, "camera-house-walls-" + Guid.NewGuid().ToString("N"));
            var west = PlanRoom.FromMeasured(MeasuredProject.Sample);
            var east = new PlanRoom("east", "East", RoomShape.Rectangle, new(4.12, 0), MeasuredProject.Sample);
            var floor = new FloorPlan(new[] { west, east });
            var partition = floor.Walls().Single(w => w.Shared);
            floor = floor.WithOpening(PlanOpening.OnWall("passage", partition, partition.Faces[0], OpeningKind.Doorway, .6, .9, 2.12));
            var concave = new PlanRoom("concave", "Concave", RoomShape.LShape, new(-3, 2), new RoomState(5, 4, 2.6));
            try
            {
                Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] {
                    new MeasuredLevel("ground", "Ground", 0, default, floor),
                    new MeasuredLevel("upper", "Upper", 3.15, new(2.4, -.8), new FloorPlan(new[] { concave })) }), Is.True, project.Status);
                preview.SetView(RoomView.House);
                preview.enabled = false;
                var geometry = project.RendererFor("ground");
                geometry.SetView(RoomView.Orbit, true, new(8, 2, 0));
                var group = geometry.WallVisual(partition);
                Assert.That(group.gameObject.activeInHierarchy, Is.False, "A foreground shared wall must not stay fixed in the way.");
                Assert.That(group.GetComponentsInChildren<MeshFilter>(true).Any(mesh => mesh.name.Contains("Doorway header")), Is.True);
                var upper = project.RendererFor("upper");
                foreach (var eye in new[] { new Vector3(9, 5, -9), new Vector3(-9, 5, 9), new Vector3(9, 5, 9) })
                    project.UpdateShell(RoomView.House, eye);
                project.SetCutaway(false);
                Assert.That(floor.Walls().All(w => geometry.WallVisual(w).gameObject.activeInHierarchy), Is.True);
                Assert.That(new FloorPlan(new[] { concave }).Walls().All(w => upper.WallVisual(w).gameObject.activeInHierarchy), Is.True);
                project.UpdateShell(RoomView.Walk, new(0, 1.62f, 0));
                Assert.That(floor.Walls().All(w => geometry.WallVisual(w).gameObject.activeInHierarchy), Is.True);
                Assert.That(project.ActiveLevel.Id, Is.EqualTo("ground"));
            }
            finally
            {
                preview.enabled = true;
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator TranslatedFastRoomRebindsWallsAcrossMoveUndoAndRedo()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            string folder = Path.Combine(Application.temporaryCachePath, "camera-wall-move-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] { new MeasuredLevel("ground", "Ground", 0, default,
                    FloorPlan.FromMeasured(MeasuredProject.Sample)) }), Is.True, project.Status);
                preview.enabled = false;
                var geometry = project.RendererFor("ground");
                var initial = project.Floor;
                var groups = project.Walls.Select(geometry.WallVisual).ToArray();
                var meshes = geometry.GetComponentsInChildren<MeshFilter>(true);
                Check();
                Assert.That(project.Move(project.BeginMove(), new PlanPoint(7.25, -4.6)), Is.True, project.Status);
                Assert.That(project.ActiveRoom.Center.X, Is.EqualTo(7.25).Within(.001));
                Check();
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(initial));
                Check();
                project.Undo(true);
                Assert.That(project.ActiveRoom.Center.X, Is.EqualTo(7.25).Within(.001));
                Check();

                void Check()
                {
                    Assert.That(project.Walls.Select(geometry.WallVisual), Is.EqualTo(groups), "Moving a room rebinds the same wall visuals.");
                    Assert.That(geometry.GetComponentsInChildren<MeshFilter>(true), Is.EqualTo(meshes), "Move/Undo/Redo must keep cached local meshes.");
                    var room = project.ActiveRoom;
                    var east = project.Walls.Single(w => w.Faces[0].Edge == 1);
                    var west = project.Walls.Single(w => w.Faces[0].Edge == 3);
                    foreach (float side in new[] { 8f, -8f })
                    {
                        geometry.SetView(RoomView.Orbit, true, MeasuredGeometry.World(room.Center) + new Vector3(side, 2, 0));
                        Assert.That(geometry.WallVisual(east).gameObject.activeInHierarchy, Is.EqualTo(side < 0));
                        Assert.That(geometry.WallVisual(west).gameObject.activeInHierarchy, Is.EqualTo(side > 0));
                    }
                    foreach (var mesh in geometry.transform.Find("Floor").GetComponentsInChildren<MeshFilter>(true))
                    foreach (var vertex in mesh.sharedMesh.vertices)
                    {
                        var world = mesh.transform.TransformPoint(vertex);
                        Assert.That(PlanGeometry.Contains(room.Inside(), new(world.x, world.z)), Is.True, mesh.name);
                    }
                }
            }
            finally
            {
                preview.enabled = true;
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator FinishingFaceAndRoomTrimStayVisibleThenReturnToNormalCutaway()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            string folder = Path.Combine(Application.temporaryCachePath, "camera-wall-finish-" + Guid.NewGuid().ToString("N"));
            try
            {
                project.UseStore(new RoomSaveStore(folder));
                Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] { new MeasuredLevel("ground", "Ground", 0, default,
                    FloorPlan.FromMeasured(new RoomState(4, 3, 2.6))) }), Is.True, project.Status);
                Assert.That(project.Save(), Is.True, project.Status);
                Assert.That(project.Close(), Is.True, project.Status);
                // Enter through the actual saved-project UI. Creating a model
                // directly does not itself navigate away from Projects.
                yield return PhoneLayoutTests.Press("Open saved room");
                preview.SetView(RoomView.Orbit);
                preview.enabled = false;
                var floor = project.Floor;
                var saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
                var geometry = project.RendererFor("ground");
                var south = project.Walls.Single(w => w.Faces[0].Edge == 0);
                var east = project.Walls.Single(w => w.Faces[0].Edge == 1);
                project.UpdateShell(RoomView.Orbit, new(0, 1.7f, -8));
                Assert.That(geometry.WallVisual(south).gameObject.activeInHierarchy, Is.False);
                yield return PhoneLayoutTests.Press("Surfaces");
                yield return PhoneLayoutTests.Press("Walls");
                foreach (var eye in new[] { new Vector3(0, 1.7f, -8), new Vector3(8, 2, -8), new Vector3(-8, 2, -8) })
                {
                    project.UpdateShell(RoomView.Orbit, eye);
                    Assert.That(geometry.WallVisual(south).gameObject.activeInHierarchy, Is.True, "The selected finish remains inspectable while orbiting.");
                }
                yield return PhoneLayoutTests.Press("Choose wall face");
                project.UpdateShell(RoomView.Orbit, new(0, 1.7f, -8));
                Assert.That(geometry.WallVisual(south).gameObject.activeInHierarchy, Is.False, "The previous face resumes ordinary cutaway.");
                project.UpdateShell(RoomView.Orbit, new(8, 1.7f, 0));
                Assert.That(geometry.WallVisual(east).gameObject.activeInHierarchy, Is.True);
                yield return PhoneLayoutTests.Press("Close Walls");
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Trim");
                project.UpdateShell(RoomView.Orbit, new(8, 1.7f, 0));
                Assert.That(project.Walls.All(w => geometry.WallVisual(w).gameObject.activeInHierarchy), Is.True, "Room-default trim previews every wall.");
                var inside = project.ActiveRoom.Inside();
                var midpoint = (inside[1] + inside[2]) * .5;
                Assert.That(preview.Overlay.PickSurfaceWall(preview.Camera.WorldToScreenPoint(MeasuredGeometry.World(midpoint))), Is.True);
                project.UpdateShell(RoomView.Orbit, new(8, 1.7f, 0));
                Assert.That(geometry.WallVisual(east).gameObject.activeInHierarchy, Is.True);
                yield return PhoneLayoutTests.Press("Close Trim");
                project.UpdateShell(RoomView.Orbit, new(8, 1.7f, 0));
                Assert.That(geometry.WallVisual(east).gameObject.activeInHierarchy, Is.False, "Leaving finishing clears the presentation override.");
                Assert.That(project.Floor, Is.SameAs(floor));
                Assert.That(project.Dirty, Is.False);
                Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(saved));
            }
            finally
            {
                preview.enabled = true;
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}

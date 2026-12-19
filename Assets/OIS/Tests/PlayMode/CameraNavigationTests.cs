using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class CameraNavigationTests : CataloguePreferenceFixture
    {
        RoomPreview preview;
        MeasuredProject project;
        string folder;

        [UnitySetUp]
        public IEnumerator OpenIsolatedHouse()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-camera-navigation-" + Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            preview = Object.FindAnyObjectByType<RoomPreview>();
            project = Object.FindAnyObjectByType<MeasuredProject>();
            project.UseStore(new RoomSaveStore(folder));
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            var left = new PlanRoom("left", "Left", RoomShape.Rectangle, default,
                new RoomState(5, 4, 2.6).WithBench(0, 0, 27));
            var right = new PlanRoom("right", "Right", RoomShape.Rectangle, new PlanPoint(5.12, 0),
                new RoomState(5, 4, 2.6));
            var floor = new FloorPlan(new[] { left, right });
            Assert.That(project.CreateHouse(new[] { MeasuredLevel.Ground(floor),
                new MeasuredLevel("upper", "Upper", 3.2, new PlanPoint(.4, -.6), floor) }), Is.True, project.Status);
            Assert.That(project.Save(), Is.True, project.Status);
            yield return null;
        }

        [TearDown]
        public void CloseIsolatedHouse()
        {
            if (project && project.IsOpen) project.Close(true);
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator NormalExitRestoresFitPoseLensAndSelection([Values(RoomView.Orbit, RoomView.Plan)] RoomView mode)
        {
            preview.SetView(mode);
            preview.Camera.fieldOfView = 57;
            preview.Camera.nearClipPlane = .14f;
            preview.Fit(RoomFit.Room);
            preview.Navigate(new Vector2(113, 19), mode == RoomView.Plan);
            preview.SetZoom(1.43f);
            string selected = project.ActiveRoom.Furnishings.First().Id;
            preview.SelectFurniture(selected);
            var pose = Pose();
            var lens = Lens();
            byte[] saved = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            var floor = project.Floor;

            preview.SetView(RoomView.Walk);
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            Assert.That(preview.FurnitureId, Is.Null);
            preview.Navigate(new Vector2(1870, -340), false);
            preview.MoveWalk(Vector2.up, .19f);
            preview.SetView(mode);
            yield return null;

            AssertPose(pose);
            Assert.That(Lens(), Is.EqualTo(lens));
            Assert.That(preview.FurnitureId, Is.EqualTo(selected));
            Assert.That(project.ActiveLevel.Id, Is.EqualTo("ground"));
            Assert.That(project.ActiveRoom.Id, Is.EqualTo("left"));
            Assert.That(project.Floor, Is.SameAs(floor));
            Assert.That(project.Dirty || project.CanUndo, Is.False);
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(Path.Combine(folder, "room.json")));
        }

        [UnityTest]
        public IEnumerator WalkLevelAlignmentAndUndoKeepRealEyeHeightAndLocalPosition()
        {
            Assert.That(project.SelectLevel("upper"),Is.True);
            preview.SetView(RoomView.Walk); yield return null;
            Vector3 local=preview.Camera.transform.position-project.LevelOffset;
            Assert.That(project.EditLevel("Moved upper",5.7,new PlanPoint(2,1)),Is.True); yield return null;
            Assert.That(preview.Camera.transform.position.y,Is.EqualTo(5.7f+1.62f).Within(.001f));
            project.Undo(false); yield return null;
            Assert.That(preview.View,Is.EqualTo(RoomView.Walk));
            Assert.That(preview.Camera.transform.position.y,Is.EqualTo(3.2f+1.62f).Within(.001f));
            Assert.That(Vector3.Distance(preview.Camera.transform.position-project.LevelOffset,local),Is.LessThan(.001f));
        }

        [UnityTest]
        public IEnumerator WalkProjectionFollowsActualCameraAspectAndHasBoundedLandscape()
        {
            var lens = Lens();
            preview.SetView(RoomView.Walk);
            foreach (float aspect in new[] { 390f / 844, 320f / 568, .35f, 1f, 1.5f, 2.5f })
            {
                preview.Camera.aspect = aspect;
                preview.Navigate(Vector2.zero, false);
                float vertical = preview.Camera.fieldOfView;
                float horizontal = UnityEngine.Camera.VerticalToHorizontalFieldOfView(vertical, aspect);
                Assert.That(vertical, Is.InRange(35f, 95f));
                Assert.That(horizontal, Is.LessThanOrEqualTo(90.01f));
                Assert.That(preview.Camera.nearClipPlane, Is.EqualTo(.035f));
                if (Mathf.Abs(aspect - 390f / 844) < .001f)
                {
                    Assert.That(vertical, Is.InRange(84f, 86f));
                    Assert.That(horizontal, Is.EqualTo(46f).Within(.01f));
                }
            }
            preview.Camera.ResetAspect();
            preview.SetView(RoomView.Orbit);
            Assert.That(Lens(), Is.EqualTo(lens));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ExplicitLevelAndRoomChoiceSurvivesExitAndDoesNotReviveOldSelection()
        {
            preview.SetZoom(1.41f);
            preview.SelectFurniture(project.ActiveRoom.Furnishings.First().Id);
            var lens = Lens();
            preview.SetView(RoomView.Walk);
            Assert.That(project.SelectLevel("upper"), Is.True, project.Status);
            Assert.That(project.SelectRoom("right"), Is.True, project.Status);
            Assert.That(preview.Camera.transform.position.y, Is.EqualTo(3.2f + 1.62f).Within(.0001f));
            preview.SetView(RoomView.Orbit);
            Assert.That(project.ActiveLevel.Id, Is.EqualTo("upper"));
            Assert.That(project.ActiveRoom.Id, Is.EqualTo("right"));
            Assert.That(preview.FurnitureId, Is.Null);
            Assert.That(preview.Zoom, Is.Not.EqualTo(1.41f));
            Assert.That(Lens(), Is.EqualTo(lens));
            yield return null;
        }

        [UnityTest]
        public IEnumerator RoomRoundTripDuringWalkDoesNotReviveOldSnapshot()
        {
            preview.SetZoom(1.41f);
            preview.SelectFurniture(project.ActiveRoom.Furnishings.First().Id);
            preview.SetView(RoomView.Walk);
            Assert.That(project.SelectRoom("right"), Is.True);
            Assert.That(project.SelectRoom("left"), Is.True);
            preview.SetView(RoomView.Orbit);
            Assert.That(project.ActiveRoom.Id, Is.EqualTo("left"));
            Assert.That(preview.FurnitureId, Is.Null);
            Assert.That(preview.Zoom, Is.Not.EqualTo(1.41f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FailedContextChoicesKeepTheReturnSnapshot()
        {
            preview.SetZoom(1.41f);
            var pose = Pose();
            preview.SetView(RoomView.Walk);
            Assert.That(project.SelectLevel("missing"), Is.False);
            Assert.That(project.SelectRoom("missing"), Is.False);
            preview.SetView(RoomView.Orbit);
            AssertPose(pose);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReopeningTheSameIdsCannotRestoreTheClosedProjectsCamera()
        {
            preview.SetZoom(1.41f);
            preview.SelectFurniture(project.ActiveRoom.Furnishings.First().Id);
            preview.SetView(RoomView.Walk);
            Assert.That(project.Close(true), Is.True);
            Assert.That(project.OpenSaved(), Is.True, project.Status);
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            Assert.That(preview.FurnitureId, Is.Null);
            Assert.That(preview.Zoom, Is.Not.EqualTo(1.41f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FullYawRemainsContinuousAndPitchSafe([Values(RoomView.Orbit, RoomView.Walk)] RoomView mode)
        {
            preview.SetView(mode);
            float rate = mode == RoomView.Walk ? .16f : .25f;
            var initial = preview.Camera.transform.rotation;
            preview.Navigate(new Vector2(180 / rate, 0), false);
            Assert.That(Quaternion.Angle(initial, preview.Camera.transform.rotation), Is.GreaterThan(179f));
            preview.Navigate(new Vector2(180 / rate, 0), false);
            Assert.That(Quaternion.Angle(initial, preview.Camera.transform.rotation), Is.LessThan(.01f));
            preview.Navigate(new Vector2(720 / rate, -100000), false);
            float pitch = Mathf.DeltaAngle(0, preview.Camera.transform.eulerAngles.x);
            Assert.That(pitch, Is.EqualTo(mode == RoomView.Walk ? 60f : 73f).Within(.01f));
            var pose = Pose();
            preview.Navigate(new Vector2(float.NaN, 0), false);
            preview.Navigate(new Vector2(0, float.PositiveInfinity), false);
            preview.MoveWalk(new Vector2(float.NaN, 0), .2f);
            preview.MoveWalk(Vector2.up, float.NaN);
            AssertPose(pose);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ConcaveFurnishedSpawnIsLegalAndLooksIntoClearSpace([Values(RoomShape.LShape, RoomShape.Drawn)] RoomShape shape)
        {
            var profile = shape == RoomShape.Drawn ? new[] { new PlanPoint(-.5, -.5), new PlanPoint(.5, -.5),
                new PlanPoint(.5, .5), new PlanPoint(.1, .5), new PlanPoint(.1, 0), new PlanPoint(-.5, 0) } : null;
            var item = new FurnitureItem("spawn-obstacle", FurnitureAsset.Bench.Revision, new PlanPoint(.8, -1.2), 37)
                .WithSize(new FurnitureSize(1.9, .85, .7));
            var room = new PlanRoom("concave", "Concave", shape, new PlanPoint(1.7, -.6),
                new RoomState(6, 5, 2.8), profile, new[] { item });
            var plan = new FloorPlan(new[] { room });
            Assert.That(plan.Validate(), Is.Null);
            Assert.That(project.Close(true), Is.True);
            string separate = Path.Combine(folder, "concave");
            Assert.That(project.CreateHouse(new RoomSaveStore(separate), new[] {
                new MeasuredLevel("elevated", "Elevated", 6.35, new PlanPoint(.38, -.52), plan) }), Is.True, project.Status);
            var before = project.Floor;
            preview.SetView(RoomView.Walk);
            Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
            var local = preview.Camera.transform.position - project.LevelOffset;
            Assert.That(local.y, Is.EqualTo(1.62f).Within(.0001f));
            Assert.That(PlanGeometry.Contains(room.Inside(), new PlanPoint(local.x, local.z), .17), Is.True);
            var method = typeof(RoomPreview).GetMethod("CanWalk", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method.Invoke(preview, new object[] { local }), Is.True);
            var position = preview.Camera.transform.position;
            preview.MoveWalk(Vector2.up, .2f);
            Assert.That(Vector3.Distance(position, preview.Camera.transform.position), Is.GreaterThan(.19f),
                "The starting heading must face legal open space.");
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.Furniture(item.Id).SameAs(item), Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FullyOccupiedRoomRefusesWalkWithoutAnIllegalFallback()
        {
            var item = new FurnitureItem("fills-room", FurnitureAsset.Bench.Revision, default, 0)
                .WithSize(new FurnitureSize(.5, .5, .7));
            var room = new PlanRoom("full", "Full", RoomShape.Rectangle, default,
                new RoomState(.5, .5, 2.6), furniture: new[] { item });
            var plan = new FloorPlan(new[] { room });
            Assert.That(plan.Validate(), Is.Null);
            Assert.That(project.Close(true), Is.True);
            Assert.That(project.CreateHouse(new RoomSaveStore(Path.Combine(folder, "full")),
                new[] { MeasuredLevel.Ground(FloorPlan.FromMeasured(new RoomState(4, 3, 2.6))),
                    new MeasuredLevel("full", "Full", 3.2, default, plan) }), Is.True, project.Status);
            var returnPose = Pose();
            preview.SetView(RoomView.Walk);
            Assert.That(project.SelectLevel("full"), Is.False, "An impossible spawn must fail before changing level.");
            Assert.That(project.ActiveLevel.Id, Is.EqualTo("ground"));
            preview.SetView(RoomView.Orbit);
            AssertPose(returnPose);
            Assert.That(project.SelectLevel("full"), Is.True);
            var pose = Pose();
            var lens = Lens();
            preview.SetView(RoomView.Walk);
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            AssertPose(pose);
            Assert.That(Lens(), Is.EqualTo(lens));
            Assert.That(project.Status, Does.Contain("no clear walking space"));
            yield return null;
        }

        (Vector3 position, Quaternion rotation, float zoom) Pose() =>
            (preview.Camera.transform.position, preview.Camera.transform.rotation, preview.Zoom);
        (float fov, float near, float far) Lens() =>
            (preview.Camera.fieldOfView, preview.Camera.nearClipPlane, preview.Camera.farClipPlane);
        void AssertPose((Vector3 position, Quaternion rotation, float zoom) expected)
        {
            Assert.That(Vector3.Distance(preview.Camera.transform.position, expected.position), Is.LessThan(.001f));
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation, expected.rotation), Is.LessThan(.01f));
            Assert.That(preview.Zoom, Is.EqualTo(expected.zoom).Within(.0001f));
        }
    }
}

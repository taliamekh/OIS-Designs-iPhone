using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class OpeningStyleIntegrationTests
    {
        [Test]
        public void DomainAndRenderingAcceptExactlyTheSameStyleIds()
        {
            var ids = new[] { null, "", "window.fixed", "window.casement", "window.sliding", "door.plain", "door.panel", "door.glazed", "unknown" };
            foreach (OpeningKind kind in Enum.GetValues(typeof(OpeningKind)))
            foreach (string id in ids)
                Assert.That(OpeningStyleVisuals.Supports(kind, id), Is.EqualTo(PlanOpening.SupportsVisualStyle(kind, id)), kind + ":" + id);
        }

        [UnityTest]
        public IEnumerator StyledWindowsReplaceOnlyThePaneAssemblyAndFollowEachWallAndLevelPose()
        {
            using var fixture = new Fixture();
            var room = new PlanRoom("room", "Room", RoomShape.Rectangle, new PlanPoint(1.2, -.4), new RoomState(5, 4, 3));
            var initial = new FloorPlan(new[] { room });
            foreach (int edge in new[] { 0, 1, 2, 3 })
            {
                var wall = initial.Walls().Single(w => w.Faces[0].Edge == edge);
                var opening = PlanOpening.OnWall("window", wall, wall.Faces[0], OpeningKind.Window, 1.1, 1.2, 1.1, .85);
                var legacy = initial.WithOpening(opening);
                fixture.Geometry.Show(legacy, room);
                var legacyTarget = fixture.Geometry.WallVisual(legacy.Walls().Single(w => w.Cuts.Count != 0));
                Assert.That(legacyTarget.GetComponentsInChildren<MeshFilter>(true).Count(m => m.name == "Window glazing"), Is.EqualTo(1));
                int legacyJambs = legacyTarget.GetComponentsInChildren<MeshFilter>(true).Count(m => m.name == "Window jamb");
                foreach (string id in new[] { "window.fixed", "window.casement", "window.sliding" })
                {
                    var model = initial.WithOpening(opening.WithVisualStyle(id));
                    Assert.That(model.Validate(), Is.Null);
                    fixture.Geometry.Show(model, room);
                    var cut = model.Walls().SelectMany(w => w.Cuts).Single();
                    var target = fixture.Geometry.WallVisual(cut.Wall);
                    var filters = target.GetComponentsInChildren<MeshFilter>(true);
                    Assert.That(filters.Count(m => m.name == "Window glazing" || m.name == "Window mullion" || m.name == "Window top rail"), Is.Zero,
                        "An explicit style must replace the legacy pane, not draw through it.");
                    Assert.That(filters.Count(m => m.name == "Window jamb"), Is.EqualTo(legacyJambs));
                    Assert.That(filters.Count(m => m.name == "Window sill"), Is.EqualTo(1));
                    Assert.That(filters.Count(m => m.name == "Opening head frame"), Is.EqualTo(1));
                    var pose = target.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Opening style pose window");
                    var origin = fixture.Geometry.transform.InverseTransformPoint(pose.position);
                    Assert.That(Vector3.Distance(origin, MeasuredGeometry.World(cut.Point(cut.Start), cut.Bottom)), Is.LessThan(.0001f));
                    var end = fixture.Geometry.transform.InverseTransformPoint(pose.TransformPoint(new Vector3((float)opening.Width, 0, 0)));
                    Assert.That(Vector3.Distance(end, MeasuredGeometry.World(cut.Point(cut.End), cut.Bottom)), Is.LessThan(.0001f));
                    Assert.That(pose.Find("Opening style " + id), Is.Not.Null);
                    yield return null;
                    Assert.That(pose.GetComponentsInChildren<Collider>(true), Is.Empty);
                }
            }
        }

        [UnityTest]
        public IEnumerator StyledDoorLeafVerticesStayInsideExistingSwingSlideAndPocketPanelFootprints()
        {
            using var fixture = new Fixture();
            var room = new PlanRoom("room", "Room", RoomShape.Rectangle, default, new RoomState(5, 4, 3));
            var initial = new FloorPlan(new[] { room });
            foreach (var kind in new[] { OpeningKind.SingleSwing, OpeningKind.DoubleSwing, OpeningKind.SurfaceSliding, OpeningKind.PocketSliding })
            foreach (int side in new[] { 0, 1, 2, 3 })
            {
                var wall = initial.Walls().Single(w => w.Faces[0].Edge == side);
                var opening = PlanOpening.OnWall("door", wall, wall.Faces[0], kind, 1.2, .9, 2.1,
                    atStart: side % 2 == 0, intoAnchorRoom: side < 2);
                // Some outward swings are deliberately outside their sole room;
                // rendering still must match the measured footprint exactly.
                var legacy = initial.WithOpening(opening);
                fixture.Geometry.Show(legacy, room);
                var legacyCut = legacy.Walls().SelectMany(w => w.Cuts).Single();
                var oldTarget = fixture.Geometry.WallVisual(legacyCut.Wall);
                int casingCount = oldTarget.GetComponentsInChildren<MeshFilter>(true).Count(m => m.name.Contains("door casing"));
                int revealCount = oldTarget.GetComponentsInChildren<MeshFilter>(true).Count(m => m.name.Contains(" reveal"));
                var model = initial.WithOpening(opening.WithVisualStyle(side % 3 == 0 ? "door.plain" : side % 3 == 1 ? "door.panel" : "door.glazed"));
                fixture.Geometry.Show(model, room);
                var cut = model.Walls().SelectMany(w => w.Cuts).Single();
                var target = fixture.Geometry.WallVisual(cut.Wall);
                var filters = target.GetComponentsInChildren<MeshFilter>(true);
                Assert.That(filters.Count(m => m.name == "Open door panel" || m.name == "Pocket door panel"), Is.Zero);
                Assert.That(filters.Count(m => m.name.Contains("door casing")), Is.EqualTo(casingCount));
                Assert.That(filters.Count(m => m.name.Contains(" reveal")), Is.EqualTo(revealCount));
                var poses = target.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Opening style pose door").ToArray();
                var panels = cut.Panels().ToArray();
                Assert.That(poses.Length, Is.EqualTo(panels.Length));
                for (int i = 0; i < poses.Length; i++) AssertPanel(fixture.Geometry, poses[i], panels[i], cut);
                if (cut.Pocket) Assert.That(filters.Count(m => m.name == "Pocket wall skin"), Is.EqualTo(2));
                yield return null;
                foreach (var pose in poses) Assert.That(pose.GetComponentsInChildren<Collider>(true), Is.Empty);
            }
        }

        [UnityTest]
        public IEnumerator SharedWallReverseAnchorKeepsTheStyleInTheSameWallVisibilityGroup()
        {
            using var fixture = new Fixture();
            var first = new PlanRoom("first", "First", RoomShape.Rectangle, default, new RoomState(5, 4, 3));
            var second = new PlanRoom("second", "Second", RoomShape.Rectangle, new PlanPoint(4.62, -.35), new RoomState(4, 3, 3));
            var initial = new FloorPlan(new[] { first, second });
            var wall = initial.Walls().Single(w => w.Shared);
            var opening = PlanOpening.OnWall("shared", wall, wall.Faces[1], OpeningKind.SingleSwing, 1.65, .9, 2.1,
                atStart: false, intoAnchorRoom: false, casing: OpeningCasingStyle.Bevel, visualStyleId: "door.glazed");
            var model = initial.WithOpening(opening);
            Assert.That(model.Validate(), Is.Null);
            fixture.Geometry.Show(model, second);
            var cut = model.Walls().Single(w => w.Shared).Cuts.Single();
            var target = fixture.Geometry.WallVisual(cut.Wall);
            var pose = target.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Opening style pose shared");
            AssertPanel(fixture.Geometry, pose, cut.Panels().Single(), cut);
            target.gameObject.SetActive(false);
            Assert.That(pose.gameObject.activeInHierarchy, Is.False);
            target.gameObject.SetActive(true);
            Assert.That(pose.gameObject.activeInHierarchy, Is.True);
            Assert.That(target.GetComponentsInChildren<MeshFilter>(true).Count(m => m.name.Contains(" reveal")), Is.EqualTo(6));
            yield return null;
        }

        static void AssertPanel(MeasuredGeometry geometry, Transform pose, PlanPoint[] footprint, WallOpening cut)
        {
            var first = footprint[1]-footprint[0];
            var second = footprint[3]-footprint[0];
            var vertices = pose.GetComponentsInChildren<MeshFilter>(true).SelectMany(filter => filter.sharedMesh.vertices
                .Select(v => geometry.transform.InverseTransformPoint(filter.transform.TransformPoint(v)))).ToArray();
            foreach (var vertex in vertices)
            {
                var relative = new PlanPoint(vertex.x, vertex.z)-footprint[0];
                Assert.That(PlanPoint.Dot(relative, first)/first.Length, Is.InRange(-.00002, first.Length+.00002));
                Assert.That(PlanPoint.Dot(relative, second)/second.Length, Is.InRange(-.00002, second.Length+.00002));
                Assert.That(vertex.y, Is.InRange(.012f-.00002f, (float)cut.Top-.018f+.00002f));
            }
            Assert.That(vertices.Min(v => v.y), Is.EqualTo(.012f).Within(.00002f));
            Assert.That(vertices.Max(v => v.y), Is.EqualTo((float)cut.Top-.018f).Within(.00002f));
        }

        sealed class Fixture : IDisposable
        {
            readonly GameObject root = new("Isolated opening visual fixture");
            readonly Material material;
            internal MeasuredGeometry Geometry { get; }
            internal Fixture()
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Assert.That(shader, Is.Not.Null);
                material = new Material(shader);
                Geometry = root.AddComponent<MeasuredGeometry>();
                Geometry.Configure(Child("Floor"), Child("Plan"), Child("Near"), Child("Far"), Child("Bench"),
                    new[] { material }, new[] { material }, material, material, material, material);
                root.transform.SetPositionAndRotation(new Vector3(3, 2.65f, -2), Quaternion.Euler(0, 37, 0));
            }
            Transform Child(string name)
            {
                var child = new GameObject(name).transform;
                child.SetParent(root.transform, false);
                return child;
            }
            public void Dispose()
            {
                Object.Destroy(root);
                Object.Destroy(material);
            }
        }
    }
}

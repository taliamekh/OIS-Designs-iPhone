using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FollowupOpeningGeometryTests
    {
        [UnityTest]
        public IEnumerator CasingStylesKeepPocketMouthOpenAndSharedRevealsUseTheirRoomFinish()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var geometry = Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var first = new PlanRoom("first", "First", RoomShape.Rectangle, default, new RoomState(5, 4, 3),
                surfaces: RoomSurfaces.Default.WithWall(1, new WallCoating(WallMaterial.SmoothPaint, "FF0000", FinishSheen.Matte)));
            var second = new PlanRoom("second", "Second", RoomShape.Rectangle, new PlanPoint(4.62, -.35), new RoomState(4, 3, 3),
                surfaces: RoomSurfaces.Default.WithWall(3, new WallCoating(WallMaterial.SmoothPaint, "0000FF", FinishSheen.Matte)));
            var initial = new FloorPlan(new[] { first, second });
            var wall = initial.Walls().Single(value => value.Shared);
            try
            {
                foreach (var kind in new[] { OpeningKind.Doorway, OpeningKind.SurfaceSliding, OpeningKind.PocketSliding })
                foreach (var style in new[] { OpeningCasingStyle.None, OpeningCasingStyle.Flat, OpeningCasingStyle.Bevel })
                {
                    var opening = PlanOpening.OnWall("opening", wall, wall.Faces[0], kind, 1.1, .9, 2.1, casing: style);
                    var model = initial.WithOpening(opening);
                    Assert.That(model.Validate(), Is.Null);
                    geometry.Show(model, first);
                    yield return null;
                    var target = geometry.WallVisual(model.Walls().Single(value => value.Shared));
                    var filters = target.GetComponentsInChildren<MeshFilter>(true);
                    var casings = filters.Where(filter => filter.name.Contains("door casing")).ToArray();
                    Assert.That(casings.Length, Is.EqualTo(style == OpeningCasingStyle.None ? 0 : 2));
                    foreach (var casing in casings)
                    {
                        var mesh = casing.sharedMesh;
                        Assert.That(mesh.triangles.Length, Is.GreaterThan(0));
                        Assert.That(mesh.vertices.All(vertex => float.IsFinite(vertex.x) && float.IsFinite(vertex.y) && float.IsFinite(vertex.z)), Is.True);
                    }
                    var reveals = filters.Where(filter => filter.name.Contains(" reveal")).ToArray();
                    Assert.That(reveals.Length, Is.EqualTo(6));
                    foreach (var reveal in reveals)
                    {
                        var colour = reveal.GetComponent<MeshRenderer>().sharedMaterial.color;
                        Assert.That(colour, Is.EqualTo(reveal.name.StartsWith("First") ? Color.red : Color.blue));
                    }
                    if (kind == OpeningKind.SurfaceSliding)
                    {
                        var cut = model.Walls().Single(value => value.Shared).Cuts.Single();
                        foreach (var vertex in casings.SelectMany(filter => filter.sharedMesh.vertices))
                        {
                            var point = new PlanPoint(vertex.x, vertex.z);
                            double normal = PlanPoint.Dot(point - cut.Wall.A, cut.Wall.Axis.Left) * cut.Side;
                            Assert.That(normal, Is.LessThanOrEqualTo(System.Math.Abs(cut.PanelNormal) - WallOpening.LeafThickness / 2 - .0009));
                        }
                    }
                    if (kind == OpeningKind.PocketSliding)
                    {
                        var cut = model.Walls().Single(value => value.Shared).Cuts.Single();
                        string lip = cut.TowardA ? "left reveal" : "right reveal";
                        foreach (var reveal in reveals.Where(filter => filter.name.EndsWith(lip)))
                        foreach (var vertex in reveal.sharedMesh.vertices)
                        {
                            var point = new PlanPoint(vertex.x, vertex.z);
                            double normal = PlanPoint.Dot(point - cut.Wall.A, cut.Wall.Axis.Left);
                            Assert.That(System.Math.Abs(normal), Is.GreaterThanOrEqualTo(WallOpening.PocketHalf - 1e-6));
                        }
                    }
                }
            }
            finally { geometry.Hide(); }
        }
    }
}

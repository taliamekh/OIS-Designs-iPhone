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
    public sealed class FloorFinishRenderTests
    {
        [UnityTest]
        public IEnumerator TenFinishesAndAllRoomPathsRespectMeasuredBoundaries()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var geometry = Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            preview.SetView(RoomView.Orbit);
            preview.enabled = false;
            preview.Overlay.enabled = false;
            preview.Overlay.GetComponent<Canvas>().enabled = false;
            Object.FindAnyObjectByType<RoomInput>().enabled = false;
            string output = Application.isEditor ? null : Environment.GetEnvironmentVariable("OIS_FINISH_REVIEW");
            var window = (Screen.width, Screen.height, Screen.fullScreenMode);
            try
            {
                if (output != null)
                {
                    Directory.CreateDirectory(output);
                    Screen.SetResolution(1200, 900, FullScreenMode.Windowed);
                    for (int i = 0; i < 30; i++) yield return null;
                }
                var camera = preview.Camera;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.orthographic = false;
                camera.fieldOfView = 43;
                var eye = new Vector3(4.5f, 5.4f, -6.2f);
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(new Vector3(0, .1f, 0) - eye));
                foreach (FloorFinish finish in Enum.GetValues(typeof(FloorFinish)))
                {
                    var room = new PlanRoom("sample", "Sample", RoomShape.Rectangle, default,
                        new RoomState(4, 3, 2.6, finish: finish), surfaces: new RoomSurfaces(SurfaceLibrary.Repeat(finish), 0));
                    geometry.Show(new FloorPlan(new[] { room }), room);
                    geometry.SetView(RoomView.Orbit);
                    yield return null;
                    CheckInside(room);
                    if (output != null) yield return Capture("finish-" + SurfaceLibrary.Id(finish));
                }
                var concave = new PlanRoom("concave", "Concave", RoomShape.LShape, default, new RoomState(4, 3, 2.6),
                    surfaces: new RoomSurfaces(2, 37));
                Assert.That(PlanRoom.TryDraw("angled", "Angled", new[] { new PlanPoint(-2.1, -1.7), new PlanPoint(2.8, -1.2),
                    new PlanPoint(2.2, 2.3), new PlanPoint(-1.4, 2.7) }, 2.6, out var angled, out var error), Is.True, error);
                angled = angled.WithSurfaces(new RoomSurfaces(1.5, 123));
                foreach (var room in new[] { concave, angled })
                {
                    geometry.Show(new FloorPlan(new[] { room }), room);
                    geometry.SetView(RoomView.Orbit);
                    yield return null;
                    CheckInside(room);
                    if (output != null) yield return Capture(room.Id);
                }
                var left = new PlanRoom("left", "Left", RoomShape.Rectangle, new PlanPoint(-2.06, 0), new RoomState(4, 3, 2.6),
                    surfaces: new RoomSurfaces(2, 37));
                var right = new PlanRoom("right", "Right", RoomShape.Rectangle, new PlanPoint(2.06, 0),
                    new RoomState(4, 3, 2.6, finish: FloorFinish.Herringbone), surfaces: new RoomSurfaces(2, 127));
                var shared = new FloorPlan(new[] { left, right });
                Assert.That(shared.Walls().Count(w => w.Shared), Is.EqualTo(1));
                geometry.Show(shared, left);
                geometry.SetView(RoomView.Orbit);
                yield return null;
                CheckInside(left, "Left floor"); CheckInside(right, "Right floor");
                if (output != null)
                {
                    eye = new Vector3(8, 8, -10);
                    camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(new Vector3(0, .1f, 0) - eye));
                    yield return Capture("shared-wall");
                }
                var outsidePlan = new FloorPlan(new[] { left });
                var south = outsidePlan.Walls().Single(w => w.Faces[0].Edge == 0);
                outsidePlan = outsidePlan.WithOpening(PlanOpening.OnWall("exterior", south, south.Faces[0],
                    OpeningKind.Doorway, 1.1, .9, 2.1));
                geometry.Show(outsidePlan, left);
                geometry.SetView(RoomView.Orbit, true, MeasuredGeometry.World(left.Center) + new Vector3(0, 1.7f, -8));
                yield return null;
                CheckInside(left);
                Assert.That(GameObject.Find("Floor").GetComponentsInChildren<MeshFilter>().Any(m => m.name.Contains("sill")), Is.False);
                var sill = Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include).Single(m => m.name == "Doorway sill");
                Assert.That(sill.gameObject.activeInHierarchy, Is.False, "The exterior sill must follow its hidden foreground wall.");
                geometry.SetView(RoomView.Walk, true, MeasuredGeometry.World(left.Center, 1.62));
                Assert.That(sill.gameObject.activeInHierarchy, Is.True, "The opening retains its architectural sill in Walk.");
                geometry.Hide();

                void CheckInside(PlanRoom room, string prefix = null)
                {
                    var root = GameObject.Find("Floor").transform;
                    var meshes = root.GetComponentsInChildren<MeshFilter>().Where(m => prefix == null || m.name.StartsWith(prefix)).ToArray();
                    Assert.That(meshes.Length, Is.GreaterThan(0));
                    foreach (var mesh in meshes)
                    foreach (var vertex in mesh.sharedMesh.vertices)
                    {
                        var world = mesh.transform.TransformPoint(vertex);
                        // The rectangular path's underlying slab is also inside the same polygon.
                        Assert.That(PlanGeometry.Contains(room.Inside(), new PlanPoint(world.x, world.z)), Is.True,
                            $"{room.Name} / {mesh.name} outside at {world}");
                    }
                    if (FloorBoards.IsWood(room.Interior.Finish))
                        Assert.That(meshes.Any(m => m.name.EndsWith("boards") && m.sharedMesh.vertexCount > 0), Is.True);
                }

                IEnumerator Capture(string name)
                {
                    for (int i = 0; i < 5; i++) yield return null;
                    yield return new WaitForEndOfFrame();
                    var pixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                    pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
                    Object.Destroy(pixels);
                }
            }
            finally { if (output != null) Screen.SetResolution(window.width, window.height, window.fullScreenMode); }
        }
    }
}

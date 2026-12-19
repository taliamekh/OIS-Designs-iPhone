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
    public sealed class FurnitureResizeGeometryTests
    {
        [UnityTest]
        public IEnumerator LegacyBenchResizesItsActualMeshAndColliderWithoutChangingOtherCopies()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var geometry = Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include,
                FindObjectsSortMode.None).Single();
            geometry.gameObject.SetActive(true);
            var canonical = new FurnitureItem("resized-bench", FurnitureAsset.Bench.Revision, new(.4, -.6), 0);
            var other = new FurnitureItem("other-bench", FurnitureAsset.Bench.Revision, new(-2, 1), 0);
            try
            {
                Show(canonical);
                var root = geometry.FurnitureTransform(canonical.Id);
                var sibling = geometry.FurnitureTransform(other.Id);
                var sourceMeshes = root.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).ToArray();
                var sourceMaterials = root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).ToArray();
                AssertDimensions(root, canonical);
                var resized = canonical.WithSize(new FurnitureSize(1.6, .30, .80));
                Show(resized);
                Show(resized); // A repeat must set absolute dimensions, not compound the scale.
                Assert.That(geometry.FurnitureTransform(resized.Id), Is.SameAs(root));
                AssertDimensions(root, resized);
                AssertFootprintAndCollider(root, Room(canonical, other), resized);
                AssertDimensions(sibling, other);
                CollectionAssert.AreEqual(sourceMeshes,
                    root.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).ToArray());
                CollectionAssert.AreEqual(sourceMaterials,
                    root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).ToArray());
                Show(resized.WithSize(null));
                AssertDimensions(root, canonical);
                AssertDimensions(sibling, other);

                void Show(FurnitureItem item)
                {
                    var room = Room(item, other);
                    geometry.ShowFurniture(new FloorPlan(new[] { room }));
                }
            }
            finally { geometry.Hide(); }
        }

        [UnityTest]
        public IEnumerator LiveSizePreviewChangesThePlacedMeshThenCancelRestoresTheCommittedFloor()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-resize-geometry-" + Guid.NewGuid().ToString("N"));
            var canonical = new FurnitureItem("preview-bench", FurnitureAsset.Bench.Revision, new(.4, -.6), 23);
            var other = new FurnitureItem("other-bench", FurnitureAsset.Bench.Revision, new(-2, 1), 0);
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(new FloorPlan(new[] { Room(canonical, other) })), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var geometry = Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include,
                FindObjectsSortMode.None).Single();
            try
            {
                project.UseStore(store);
                Assert.That(project.OpenSaved(), Is.True);
                var before = project.Floor;
                var root = project.FurnitureTransform(canonical.Id);
                var sibling = project.FurnitureTransform(other.Id);
                int modelCount = geometry.transform.childCount;
                var candidate = canonical.WithSize(new FurnitureSize(1.7, .25, .90));
                Assert.That(geometry.PreviewFurnitureSize(project.ActiveRoom, candidate), Is.True);
                Assert.That(project.FurnitureTransform(canonical.Id), Is.SameAs(root));
                AssertDimensions(root, candidate);
                AssertFootprintAndCollider(root, project.ActiveRoom, candidate);
                AssertDimensions(sibling, other);
                Assert.That(geometry.transform.childCount, Is.EqualTo(modelCount),
                    "Live preview must reuse the placed object without an overlapping ghost.");
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.Furniture(canonical.Id).SameAs(canonical), Is.True);
                Assert.That(project.Dirty, Is.False);
                Assert.That(project.CanUndo, Is.False);

                // This is the renderer restore path used by cancellation and sheet dismissal.
                geometry.ShowFurniture(project.Floor);
                Assert.That(project.FurnitureTransform(canonical.Id), Is.SameAs(root));
                AssertDimensions(root, canonical);
                AssertFootprintAndCollider(root, project.ActiveRoom, canonical);
                AssertDimensions(sibling, other);
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(project.Dirty, Is.False);
                Assert.That(project.CanUndo, Is.False);
            }
            finally
            {
                project.Close(true);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator WalkCollisionUsesResizedHeightAndRotatedFootprintThroughUndoRedo()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-resize-walk-" + Guid.NewGuid().ToString("N"));
            var low = new FurnitureItem("walk-bench", FurnitureAsset.Bench.Revision, new(.4, -.6), 37)
                .WithSize(new FurnitureSize(1, .46, .02));
            var room = Room(low);
            var wallAsset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.wall-fold-breakfast");
            var overhead = FurnitureMount.OnFace(new FurnitureItem("overhead", wallAsset.Revision, default, 0),
                room, 0, 2, 1.80);
            var atHeadLimit = FurnitureMount.OnFace(new FurnitureItem("head-limit", wallAsset.Revision, default, 0),
                room, 0, 4, 1.79);
            var plan = new FloorPlan(new[] { room }).WithFurniture(room.Id, overhead)
                .WithFurniture(room.Id, atHeadLimit);
            var store = new RoomSaveStore(folder);
            store.Save(new FloorHistory(plan), 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var canWalk = typeof(RoomPreview).GetMethod("CanWalk", BindingFlags.Instance | BindingFlags.NonPublic);
            try
            {
                Assert.That(canWalk, Is.Not.Null);
                project.UseStore(store);
                Assert.That(project.OpenSaved(), Is.True);
                var before = project.Floor;
                var center = project.ActiveRoom.Center + low.Center;
                double angle = low.Yaw * Math.PI / 180;
                var outerPoint = center + new PlanPoint(Math.Cos(angle), -Math.Sin(angle)) * .95;
                Assert.That(PlanGeometry.Contains(low.Footprint(project.ActiveRoom.Center), outerPoint), Is.False);
                Assert.That(Clear(center), Is.True, "An object below the existing 0.05 m cutoff remains walkable.");
                Assert.That(Clear(outerPoint), Is.True);
                Assert.That(Clear(project.ActiveRoom.Center + overhead.Center), Is.True,
                    "The existing policy ignores objects whose bottom is above 1.79 m.");
                Assert.That(Clear(project.ActiveRoom.Center + atHeadLimit.Center), Is.False,
                    "The 1.79 m policy boundary still blocks walking.");

                var heightEdit = project.BeginFurnitureResize(low.Id);
                Assert.That(project.ResizeFurniture(heightEdit, new FurnitureSize(1, .46, .5)), Is.True);
                var taller = project.Floor;
                Assert.That(Clear(center), Is.False, "Effective height must block the previously clear point.");
                Assert.That(Clear(outerPoint), Is.True, "This point is beyond the original footprint and walking clearance.");

                var widthEdit = project.BeginFurnitureResize(low.Id);
                Assert.That(project.ResizeFurniture(widthEdit, new FurnitureSize(2.4, .46, .5)), Is.True);
                var wider = project.Floor;
                Assert.That(PlanGeometry.Contains(project.Furniture(low.Id).Footprint(project.ActiveRoom.Center), outerPoint), Is.True);
                Assert.That(Clear(outerPoint), Is.False, "The enlarged rotated footprint must block its added area.");

                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(taller));
                Assert.That(Clear(center), Is.False);
                Assert.That(Clear(outerPoint), Is.True, "Undo width restores the smaller collision footprint.");
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(before));
                Assert.That(Clear(center), Is.True, "Undo height restores the low object's walkable state.");
                project.Undo(true);
                Assert.That(project.Floor, Is.SameAs(taller));
                Assert.That(Clear(center), Is.False);
                Assert.That(Clear(outerPoint), Is.True);
                project.Undo(true);
                Assert.That(project.Floor, Is.SameAs(wider));
                Assert.That(Clear(center), Is.False);
                Assert.That(Clear(outerPoint), Is.False, "Redo restores the enlarged collision footprint.");

                bool Clear(PlanPoint point) => (bool)canWalk.Invoke(preview,
                    new object[] { MeasuredGeometry.World(point, 1.62) });
            }
            finally
            {
                project.Close(true);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator RotatedAsymmetricGlbKeepsMeshGhostColliderAndFootprintInAgreement()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var geometry = Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include,
                FindObjectsSortMode.None).Single();
            geometry.gameObject.SetActive(true);
            var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.chaise-return-sofa");
            Assert.That(System.Math.Abs(asset.MinZ + asset.MaxZ), Is.GreaterThan(.1),
                "This fixture must exercise an off-centre authored bound.");
            var canonical = new FurnitureItem("chaise", asset.Revision, new(.7, -.3), 37);
            var other = new FurnitureItem("other-chaise", asset.Revision, new(-3, 2), 0);
            var resized = canonical.WithSize(new FurnitureSize(asset.Width * .8, asset.Depth * 1.4, asset.Height * 1.25));
            try
            {
                var room = Room(resized, other);
                geometry.ShowFurniture(new FloorPlan(new[] { room }));
                var root = geometry.FurnitureTransform(resized.Id);
                var sibling = geometry.FurnitureTransform(other.Id);
                geometry.ShowGhost(room, resized);
                // Apply again before asynchronous GLB attachment has completed.
                geometry.ShowFurniture(new FloorPlan(new[] { room }));
                geometry.ShowGhost(room, resized);
                yield return CatalogueImportTests.Until(() => HasMesh(root) && HasMesh(sibling) &&
                    (geometry.GhostReady || geometry.GhostFailed));
                Assert.That(geometry.GhostFailed, Is.False);
                var ghost = geometry.transform.Find("Furniture preview");
                AssertDimensions(root, resized);
                AssertDimensions(sibling, other);
                AssertDimensions(ghost, resized);
                Assert.That(geometry.SelectionBox(resized.Id, false, out _, out var selectedBounds), Is.True);
                Assert.That(geometry.SelectionBox(other.Id, false, out _, out var siblingLocalBounds), Is.True);
                Assert.That(geometry.SelectionBox(resized.Id, true, out _, out var ghostLocalBounds), Is.True);
                Assert.That(selectedBounds, Is.EqualTo(siblingLocalBounds));
                Assert.That(selectedBounds, Is.EqualTo(ghostLocalBounds), "Ghost and placed instances share canonical local bounds.");
                AssertSelectionContainsMesh(root, selectedBounds);
                AssertSelectionContainsMesh(ghost, ghostLocalBounds);
                AssertFootprintAndCollider(root, room, resized);
                AssertFootprintAndCollider(ghost, room, resized);
                var box = ghost.GetComponent<BoxCollider>();
                Assert.That(geometry.HitGhost(new Ray(box.bounds.center + Vector3.up * 5, Vector3.down)), Is.True);
                Assert.That(root.GetComponentsInChildren<MeshFilter>()[0].sharedMesh,
                    Is.SameAs(sibling.GetComponentsInChildren<MeshFilter>()[0].sharedMesh),
                    "Per-instance size must preserve the shared canonical mesh.");
                var siblingBounds = MeshBounds(sibling);
                var canonicalRoom = Room(canonical, other);
                geometry.ShowFurniture(new FloorPlan(new[] { canonicalRoom }));
                geometry.ShowGhost(canonicalRoom, canonical);
                Assert.That(geometry.FurnitureTransform(canonical.Id), Is.SameAs(root));
                Assert.That(geometry.transform.Find("Furniture preview"), Is.SameAs(ghost));
                AssertDimensions(root, canonical);
                AssertDimensions(ghost, canonical);
                Assert.That(geometry.SelectionBox(canonical.Id, false, out _, out var resetBounds), Is.True);
                Assert.That(resetBounds, Is.EqualTo(selectedBounds), "Instance resizing never mutates cached canonical bounds.");
                AssertSelectionContainsMesh(root, resetBounds);
                Assert.That((MeshBounds(sibling).size - siblingBounds.size).magnitude, Is.LessThan(.0001f));
            }
            finally { geometry.Hide(); }
        }

        [UnityTest]
        public IEnumerator ResizedWallModelRetainsItsSupportAndElevation()
        {
            var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.wall-fold-breakfast");
            var emptyRoom = Room();
            var sized = new FurnitureItem("wall-table", asset.Revision, default, 0)
                .WithSize(new FurnitureSize(asset.Width * 1.3, asset.Depth * .7, asset.Height * .8));
            var mounted = FurnitureMount.OnFace(sized, emptyRoom, 0, 4, .85);
            Assert.That(mounted, Is.Not.Null);
            var parent = new GameObject("Mounted resize geometry acceptance");
            var visuals = new FurnitureVisuals(null, null, null);
            FurnitureVisuals.Instance instance = null;
            try
            {
                instance = visuals.Create(asset, parent.transform);
                instance.Apply(mounted);
                MeasuredGeometry.PositionFurniture(instance.Root, emptyRoom, mounted);
                yield return CatalogueImportTests.Until(() => instance.Ready || instance.Failed);
                Assert.That(instance.Failed, Is.False);
                AssertDimensions(instance.Root, mounted);
                AssertSelectionContainsMesh(instance.Root, instance.LocalBounds);
                AssertFootprintAndCollider(instance.Root, emptyRoom, mounted);
                var vertices = Vertices(instance.Root);
                Assert.That(vertices.Min(p => p.y), Is.EqualTo(mounted.Elevation).Within(.001));
                Assert.That(vertices.Max(p => p.y), Is.EqualTo(mounted.Top).Within(.001));
                var edge = emptyRoom.Inside();
                double wallGap = mounted.Footprint(emptyRoom.Center)
                    .Min(point => PlanGeometry.DistanceToSegment(point, edge[0], edge[1]));
                Assert.That(wallGap, Is.EqualTo(.001).Within(.0001),
                    "Resizing depth must keep the back face against its supporting wall.");
            }
            finally
            {
                instance?.Dispose();
                Object.Destroy(parent);
            }
        }

        static PlanRoom Room(params FurnitureItem[] items) =>
            new("resize-room", "Resize room", RoomShape.Rectangle, new(1.2, -.8),
                new RoomState(12, 10, 3.5), furniture: items);

        static bool HasMesh(Transform root) => root && root.GetComponentsInChildren<MeshFilter>().Length != 0;

        static Vector3[] Vertices(Transform root) => root.GetComponentsInChildren<MeshFilter>()
            .SelectMany(filter => filter.sharedMesh.vertices.Select(filter.transform.TransformPoint)).ToArray();

        // Remove the pose while retaining physical scale, so dimensions are measured in furniture axes.
        static Bounds MeshBounds(Transform root)
        {
            var points = Vertices(root).Select(p => Quaternion.Inverse(root.rotation) * (p - root.position)).ToArray();
            Assert.That(points.Length, Is.GreaterThan(0), "The actual imported mesh must be present.");
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points) bounds.Encapsulate(point);
            return bounds;
        }

        static void AssertSelectionContainsMesh(Transform root, Bounds localBounds)
        {
            localBounds.Expand(.0005f);
            foreach (var world in Vertices(root))
                Assert.That(localBounds.Contains(root.InverseTransformPoint(world)), Is.True,
                    "The cached cage must enclose actual transformed model vertices, including pivots, resize and mounts.");
        }

        static void AssertDimensions(Transform root, FurnitureItem item)
        {
            var bounds = MeshBounds(root);
            Assert.That(bounds.min.x, Is.EqualTo(item.MinX).Within(.001), item.Id + " mesh left");
            Assert.That(bounds.max.x, Is.EqualTo(item.MaxX).Within(.001), item.Id + " mesh right");
            Assert.That(bounds.min.z, Is.EqualTo(item.MinZ).Within(.001), item.Id + " mesh front");
            Assert.That(bounds.max.z, Is.EqualTo(item.MaxZ).Within(.001), item.Id + " mesh back");
            Assert.That(bounds.min.y, Is.EqualTo(0).Within(.001), item.Id + " mesh bottom");
            Assert.That(bounds.size.x, Is.EqualTo(item.Width).Within(.001), item.Id + " mesh width");
            Assert.That(bounds.size.y, Is.EqualTo(item.Height).Within(.001), item.Id + " mesh height");
            Assert.That(bounds.size.z, Is.EqualTo(item.Depth).Within(.001), item.Id + " mesh depth");
        }

        static void AssertFootprintAndCollider(Transform root, PlanRoom room, FurnitureItem item)
        {
            Physics.SyncTransforms();
            var box = root.GetComponent<BoxCollider>();
            Assert.That(box, Is.Not.Null);
            var min = box.center - box.size * .5f;
            var max = box.center + box.size * .5f;
            var bottom = new Vector3[] { new(min.x, min.y, min.z), new(max.x, min.y, min.z),
                new(max.x, min.y, max.z), new(min.x, min.y, max.z) }.Select(root.TransformPoint).ToArray();
            var footprint = item.Footprint(room.Center);
            for (int i = 0; i < footprint.Length; i++)
            {
                var expected = MeasuredGeometry.World(footprint[i], item.Elevation);
                Assert.That((bottom[i] - expected).magnitude, Is.LessThan(.001f),
                    "The selection/plan footprint must trace the rotated physical collider.");
            }
            var footprintBounds = new PlanBounds(footprint);
            Assert.That(box.bounds.min.x, Is.EqualTo(footprintBounds.Min.X).Within(.001));
            Assert.That(box.bounds.max.x, Is.EqualTo(footprintBounds.Max.X).Within(.001));
            Assert.That(box.bounds.min.z, Is.EqualTo(footprintBounds.Min.Z).Within(.001));
            Assert.That(box.bounds.max.z, Is.EqualTo(footprintBounds.Max.Z).Within(.001));
            Assert.That(box.bounds.min.y, Is.EqualTo(item.Elevation).Within(.001));
            Assert.That(box.bounds.max.y, Is.EqualTo(item.Top).Within(.001));
        }
    }
}

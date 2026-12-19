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
    public sealed class GlobeBranchLampLifecycleTests : CataloguePreferenceFixture
    {
        MeasuredProject project;
        string folder;
        GlobeBranchLampEvidence.Capture capture;
        GameObject previewOwner;
        FurnitureVisuals.Instance visualPreview;

        [TearDown]
        public void ReleaseEvidenceResources()
        {
            capture?.Dispose(); capture = null;
            visualPreview?.Dispose(); visualPreview = null;
            if (previewOwner) Object.Destroy(previewOwner);
            if (project && project.IsOpen) project.Close(true);
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
            folder = null;
        }

        [UnityTest]
        public IEnumerator ExactFixtureSurvivesPlaceMoveResizeDeleteUndoAndSavedReopen()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            folder = Path.Combine(Application.temporaryCachePath, "globe-lifecycle-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(folder);
            var asset = GlobeBranchLampEvidence.Asset;
            var room = new PlanRoom("lamp-room", "Lamp room", RoomShape.Rectangle, default, new RoomState(6, 5, 2.6));
            var item = new FurnitureItem("a-exact-globe", asset.Revision, new PlanPoint(-.5, .7), 0);
            try
            {
                Assert.That(project.CreateHouse(store, new[] { new MeasuredLevel("ground", "Ground", 0, default,
                    new FloorPlan(new[] { room })) }), Is.True, project.Status);
                Assert.That(project.SetFurniture(project.Floor, item), Is.True, project.Status);
                yield return CatalogueImportTests.Until(() => project.FurnitureReady(item.Id) || project.FurnitureFailed(item.Id));
                Assert.That(project.FurnitureFailed(item.Id), Is.False);
                var root = project.FurnitureTransform(item.Id);
                var opal = GlobeBranchLampEvidence.Opal(root);
                var emitter = root.GetComponent<FurnitureLampEmitter>();
                GlobeBranchLampEvidence.AssertAligned(emitter);
                Assert.That(emitter.BudgetAllowed, Is.True, "This isolated level has three of four real practical lights.");
                AssertSourceGeometry(opal, root, emitter.Definition);

                preview.enabled = false;
                preview.Overlay.enabled = false;
                preview.Overlay.GetComponent<Canvas>().enabled = false;
                Object.FindAnyObjectByType<RoomInput>().enabled = false;
                var camera = preview.Camera;
                camera.orthographic = true; camera.orthographicSize = 2.05f;
                var focus = new Vector3(0, .9f, .7f);
                var eye = focus + new Vector3(3, 2.7f, -5);
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye));
                project.UpdateShell(RoomView.Orbit, eye);
                capture = new GlobeBranchLampEvidence.Capture(camera, GlobeBranchLampEvidence.Output("lifecycle"));
                yield return capture.Frame("01-placed");

                var edit = project.BeginFurniturePose(item.Id);
                Assert.That(project.ApplyFurniturePose(edit, new PlanPoint(.35, 1), 67, 0), Is.True, project.Status);
                Assert.That(project.FurnitureTransform(item.Id), Is.SameAs(root));
                GlobeBranchLampEvidence.AssertAligned(emitter);
                yield return capture.Frame("02-moved-rotated");

                var size = new FurnitureSize(asset.Width * 1.25, asset.Depth * 1.1, asset.Height * .85);
                Assert.That(project.ResizeFurniture(project.BeginFurnitureResize(item.Id), size), Is.True, project.Status);
                GlobeBranchLampEvidence.AssertAligned(emitter);
                yield return capture.Frame("03-resized");
                Assert.That(project.Save(), Is.True, project.Status);
                var saved = project.Furniture(item.Id);
                var savedPositions = emitter.Practicals.Select(light => light.transform.position).ToArray();

                Assert.That(project.RemoveFurniture(item.Id), Is.True, project.Status);
                Assert.That(root.gameObject.activeInHierarchy, Is.False, "Delete extinguishes the owned lights immediately.");
                Assert.That(emitter.Practicals.All(light => !light.enabled), Is.True);
                yield return capture.Frame("04-deleted");
                Assert.That(root == null, Is.True, "Delete must release its owned model and emitter.");

                project.Undo(false);
                yield return CatalogueImportTests.Until(() => project.FurnitureReady(item.Id) || project.FurnitureFailed(item.Id));
                emitter = project.FurnitureTransform(item.Id).GetComponent<FurnitureLampEmitter>();
                GlobeBranchLampEvidence.AssertAligned(emitter);
                Assert.That(project.Furniture(item.Id).SameAs(saved), Is.True);
                CollectionAssert.AreEqual(savedPositions, emitter.Practicals.Select(light => light.transform.position));
                yield return capture.Frame("05-undo-restored");
                Assert.That(project.Save(), Is.True, project.Status);

                Assert.That(project.Close(true), Is.True);
                yield return capture.Frame("06-closed");
                Assert.That(emitter == null, Is.True, "Closing cannot retain inactive practical lights.");
                Assert.That(project.OpenSaved(store), Is.True, project.Status);
                yield return CatalogueImportTests.Until(() => project.FurnitureReady(item.Id) || project.FurnitureFailed(item.Id));
                Assert.That(project.Furniture(item.Id).Revision, Is.EqualTo(GlobeBranchLampEvidence.Revision));
                Assert.That(project.Furniture(item.Id).SameAs(saved), Is.True);
                emitter = project.FurnitureTransform(item.Id).GetComponent<FurnitureLampEmitter>();
                GlobeBranchLampEvidence.AssertAligned(emitter);
                CollectionAssert.AreEqual(savedPositions, emitter.Practicals.Select(light => light.transform.position));
                // Opening may reset the production camera; restore the exact
                // controlled pose before comparison and let URP render two frames.
                camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye));
                camera.orthographic = true; camera.orthographicSize = 2.05f;
                project.UpdateShell(RoomView.Orbit, eye);
                yield return capture.Frame("07-reopened");
                emitter.SetBudgetAllowed(false);
                Assert.That(GlobeBranchLampEvidence.Opal(emitter.transform).sharedMaterial.name, Is.EqualTo("opal"));
                yield return capture.Frame("08-reopened-off");
                emitter.SetBudgetAllowed(true);
                yield return capture.Frame("09-reopened-on");
            }
            finally
            {
                ReleaseEvidenceResources();
            }
        }

        [UnityTest]
        public IEnumerator TwoThreeGlobeFixturesAndOneSingleSourceRespectFourRealLightLimit()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            var globe = GlobeBranchLampEvidence.Asset;
            var paper = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design.paper-rib-floor");
            var items = new[] { new FurnitureItem("a-globe", globe.Revision, new PlanPoint(-2, 0), 0),
                new FurnitureItem("b-globe", globe.Revision, new PlanPoint(0, 0), 0),
                new FurnitureItem("z-single", paper.Revision, new PlanPoint(2, 0), 0) };
            var room = new PlanRoom("budget-room", "Budget room", RoomShape.Rectangle, default, new RoomState(8, 6, 2.6), furniture: items);
            folder = Path.Combine(Application.temporaryCachePath, "globe-budget-" + Guid.NewGuid().ToString("N"));
            previewOwner = new GameObject("Exact lamp placement preview");
            visualPreview = new FurnitureVisuals(null, null, null).Create(globe, previewOwner.transform, true);
            try
            {
                Assert.That(project.CreateHouse(new RoomSaveStore(folder), new[] { new MeasuredLevel("ground", "Ground", 0, default,
                    new FloorPlan(new[] { room })) }), Is.True, project.Status);
                yield return CatalogueImportTests.Until(() => items.All(item => project.FurnitureReady(item.Id) || project.FurnitureFailed(item.Id)) &&
                    (visualPreview.Ready || visualPreview.Failed));
                Assert.That(items.Any(item => project.FurnitureFailed(item.Id)) || visualPreview.Failed, Is.False);
                var emitters = items.Select(item => project.FurnitureTransform(item.Id).GetComponent<FurnitureLampEmitter>()).ToArray();
                Assert.That(emitters.SelectMany(emitter => emitter.Practicals).Count(light => light.enabled), Is.EqualTo(4),
                    "Core must charge actual lights, skip a fixture that cannot fit, then allow the remaining one-light lamp.");
                Assert.That(emitters[0].BudgetAllowed, Is.True);
                Assert.That(emitters[1].BudgetAllowed, Is.False);
                Assert.That(emitters[2].BudgetAllowed, Is.True);
                Assert.That(GlobeBranchLampEvidence.Opal(emitters[1].transform).sharedMaterial.name, Is.EqualTo("opal"));
                Assert.That(previewOwner.GetComponentsInChildren<Light>(true), Is.Empty);
                Assert.That(GlobeBranchLampEvidence.Opal(visualPreview.Root).sharedMaterial.name, Is.EqualTo("opal"));
                var owned = GlobeBranchLampEvidence.Opal(emitters[0].transform).sharedMaterial;
                emitters[0].Dispose();
                Assert.That(GlobeBranchLampEvidence.Opal(project.FurnitureTransform(items[0].Id)).sharedMaterial.name, Is.EqualTo("opal"));
                yield return null;
                Assert.That(owned == null, Is.True, "The private emissive material is released on disposal.");
            }
            finally
            {
                ReleaseEvidenceResources();
            }
        }

        static void AssertSourceGeometry(MeshRenderer opal, Transform root, LampEmitterDefinition definition)
        {
            var mesh = opal.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.vertexCount, Is.EqualTo(969), "The three spheres share the source's one opal mesh.");
            var positions = mesh.vertices.Select(vertex => root.InverseTransformPoint(opal.transform.TransformPoint(vertex))).ToArray();
            // Compose positions into the root frame first, then inverse-transpose
            // the resulting linear transform. Composing an affine root inverse
            // after a normal matrix mixes its translation into the normal axes.
            var normalMatrix = (root.worldToLocalMatrix * opal.transform.localToWorldMatrix).inverse.transpose;
            var normals = mesh.normals.Select(normal => normalMatrix.MultiplyVector(normal).normalized).ToArray();
            for (int i = 0; i < positions.Length; i++)
            {
                var centre = definition.PracticalPositions.OrderBy(position => (position - positions[i]).sqrMagnitude).First();
                var radial = positions[i] - centre;
                Assert.That(radial.magnitude, Is.EqualTo(.11f).Within(.00001f), "Use model-to-root node scale/translation and handedness exactly once.");
                Assert.That(Vector3.Dot(radial.normalized, normals[i]), Is.GreaterThan(.999f),
                    "Outward opal normals explain why an internal point cannot illuminate the visible bulb surface.");
            }
        }
    }
}

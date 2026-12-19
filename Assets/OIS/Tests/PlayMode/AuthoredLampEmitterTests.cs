using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class AuthoredLampEmitterTests
    {
        [Test]
        public void EveryCurrentLampHasExactRevisionMetadataAndNoGenericLegacyGuess()
        {
            Assert.That(FurnitureLampEmitters.DefinitionCount, Is.EqualTo(15));
            foreach (var asset in FurnitureAsset.Browse.Where(asset => asset.Category == "lighting"))
            {
                Assert.That(FurnitureLampEmitters.TryGet(asset, out var definition), Is.True, asset.Revision);
                Assert.That(definition.Revision, Is.EqualTo(asset.Revision));
                Assert.That(definition.GlowPositions, Is.Not.Empty);
            }
            Assert.That(FurnitureLampEmitters.TryGet(FurnitureAsset.Table, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator ArcEmitterAlignsWithActualImportedShadeBeforeOutputIsEnabled()
        {
            var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.arc-shade-floor");
            var root = new GameObject("Authored arc emitter fixture");
            var lease = FurniturePayload.Shared.OpenModel(asset.Entry);
            try
            {
                yield return CatalogueImportTests.Until(() => lease.Ready.IsCompleted);
                Assert.That(lease.Ready.IsCompletedSuccessfully, Is.True, "Use the exact packaged GLB, not a proxy model.");
                var model = lease.Ready.Result.Instantiate(root.transform);
                var shade = model.GetComponentsInChildren<Renderer>().Single(renderer =>
                    renderer.sharedMaterials.Any(material => material && material.name == "linen"));
                Assert.That(FurnitureLampEmitters.TryGet(asset, out var definition), Is.True);
                Assert.That(definition.LocalPosition.x, Is.EqualTo(-.55f).Within(.0001f), "The stand at X0 is not the arc's bulb.");
                Assert.That(shade.bounds.Contains(root.transform.TransformPoint(definition.LocalPosition)), Is.True,
                    "Emitter must occupy the actual imported shade, including its node translation and handedness.");
                Assert.That(FurnitureLampEmitters.Attach(asset, root.transform, true), Is.Null);
                Assert.That(root.GetComponentsInChildren<Light>(true), Is.Empty, "Placement preview creates no practical light.");
                var emitter = FurnitureLampEmitters.Attach(asset, root.transform, false);
                Assert.That(emitter.Practical.enabled, Is.False, "Core must grant room budget explicitly.");
                emitter.SetBudgetAllowed(true);
                Assert.That(emitter.Practical.enabled, Is.True);
                Assert.That(emitter.Practical.shadows, Is.EqualTo(LightShadows.None));
                Assert.That(emitter.Practical.intensity, Is.InRange(0.001f, FurnitureLampEmitters.MaximumIntensity));
                Assert.That(emitter.Practical.range, Is.InRange(.1f, FurnitureLampEmitters.MaximumRange));
                var glow = root.GetComponentsInChildren<Transform>().Single(transform => transform.name == "Bulb glow");
                Assert.That(Vector3.Distance(glow.position, emitter.Practical.transform.position), Is.LessThan(.0001f));
                Assert.That(FurnitureLampEmitters.Attach(asset, root.transform, false), Is.SameAs(emitter));
                Assert.That(root.GetComponentsInChildren<Light>(true).Length, Is.EqualTo(1), "Repeated async adapter calls must be idempotent.");
                root.transform.SetPositionAndRotation(new Vector3(3, 2.65f, -4), Quaternion.Euler(0, 73, 0));
                root.transform.localScale = new Vector3(1.7f, 1.3f, .8f);
                Assert.That(Vector3.Distance(emitter.Practical.transform.position,
                    root.transform.TransformPoint(definition.LocalPosition)), Is.LessThan(.0001f));
                root.SetActive(false);
                Assert.That(emitter.Practical.enabled, Is.False);
                root.SetActive(true);
                Assert.That(emitter.Practical.enabled, Is.True);
                emitter.Dispose();
                Assert.That(root.GetComponentsInChildren<Light>().Length, Is.Zero, "Release disables its owned subtree immediately.");
                yield return null;
                Assert.That(root.GetComponentsInChildren<Light>(true), Is.Empty, "Dispose must not orphan an inactive light.");
            }
            finally
            {
                Object.Destroy(root);
                lease.Dispose();
            }
        }

        [UnityTest]
        public IEnumerator BudgetPreviewAndRecreatedRootsKeepOneBoundedLightPerCommittedLamp()
        {
            var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.paper-rib-floor");
            var first = new GameObject("Committed lamp A");
            var second = new GameObject("Committed lamp B");
            var owner = new GameObject("Room lamp fixture");
            first.transform.SetParent(owner.transform, false);
            second.transform.SetParent(owner.transform, false);
            try
            {
                var a = FurnitureLampEmitters.Attach(asset, first.transform, false);
                var b = FurnitureLampEmitters.Attach(asset, second.transform, false);
                a.SetBudgetAllowed(true);
                Assert.That(owner.GetComponentsInChildren<Light>().Count(light => light.enabled), Is.EqualTo(1));
                a.SetBudgetAllowed(false);
                b.SetBudgetAllowed(true);
                Assert.That(owner.GetComponentsInChildren<Light>().Count(light => light.enabled), Is.EqualTo(1));
                Assert.That(FurnitureLampEmitters.Attach(asset, second.transform, true), Is.Null);
                Assert.That(owner.GetComponentsInChildren<Light>().Count(light => light.enabled), Is.Zero);
                Object.Destroy(first);
                yield return null;
                var restored = new GameObject("Restored lamp A");
                restored.transform.SetParent(owner.transform, false);
                restored.transform.localPosition = new Vector3(-1, 2.65f, 1);
                restored.transform.localScale = Vector3.one * 1.25f;
                var reopened = FurnitureLampEmitters.Attach(asset, restored.transform, false);
                reopened.SetBudgetAllowed(true);
                Assert.That(Vector3.Distance(reopened.Practical.transform.position,
                    restored.transform.TransformPoint(reopened.Definition.LocalPosition)), Is.LessThan(.0001f));
                Object.Destroy(owner);
                yield return null;
                Assert.That(reopened == null, Is.True, "Delete/close removes the root-owned emitter without a global registry.");
            }
            finally { if (owner) Object.Destroy(owner); }
        }
    }
}

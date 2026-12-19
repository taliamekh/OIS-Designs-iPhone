using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class OpeningStyleVisualTests
    {
        [Test]
        public void StylesPreserveLegacyAndDoorMotionFamilies()
        {
            Assert.That(OpeningStyleVisuals.Supports(OpeningKind.Window, null), Is.True);
            Assert.That(OpeningStyleVisuals.Supports(OpeningKind.Window, "door.glazed"), Is.False);
            Assert.That(OpeningStyleVisuals.Supports(OpeningKind.SingleSwing, "window.fixed"), Is.False);
            Assert.That(OpeningStyleVisuals.StylesFor(OpeningKind.Doorway), Is.Empty);
            foreach (var kind in new[] { OpeningKind.SingleSwing, OpeningKind.DoubleSwing, OpeningKind.SurfaceSliding, OpeningKind.PocketSliding })
                Assert.That(OpeningStyleVisuals.StylesFor(kind).Select(style => style.Id),
                    Is.EqualTo(new[] { "door.plain", "door.panel", "door.glazed" }));
        }

        [UnityTest]
        public IEnumerator WindowStylesHaveDistinctSashesTracksAndGlazingAtTheCallersPose()
        {
            var parent = new GameObject("Posed window styles");
            parent.transform.SetPositionAndRotation(new Vector3(4, 2.65f, -3), Quaternion.Euler(0, 90, 0));
            try
            {
                Assert.That(OpeningStyleVisuals.BuildWindow(parent.transform, null, 1.2f, 1.1f, null, null), Is.Null);
                var fixedWindow = OpeningStyleVisuals.BuildWindow(parent.transform, "window.fixed", 1.2f, 1.1f, null, null);
                var casement = OpeningStyleVisuals.BuildWindow(parent.transform, "window.casement", 1.2f, 1.1f, null, null);
                var sliding = OpeningStyleVisuals.BuildWindow(parent.transform, "window.sliding", 1.2f, 1.1f, null, null);
                Assert.That(Named(fixedWindow, "Fixed glazing").Length, Is.EqualTo(1));
                Assert.That(Named(casement, "Casement glazing").Length, Is.EqualTo(2));
                Assert.That(Named(casement, "Casement hinge").Length, Is.EqualTo(4));
                Assert.That(Named(sliding, "Sliding bottom track").Length, Is.EqualTo(2));
                var panes = Named(sliding, "Sliding glazing");
                Assert.That(panes.Length, Is.EqualTo(2));
                Assert.That(Mathf.Abs(panes[0].localPosition.z-panes[1].localPosition.z), Is.GreaterThan(.03f));
                float rightOfFirst = panes[0].localPosition.x+panes[0].localScale.x/2;
                float leftOfSecond = panes[1].localPosition.x-panes[1].localScale.x/2;
                // The opaque sash meeting stiles overlap even though glazing stops at its frame.
                Assert.That(rightOfFirst-leftOfSecond, Is.GreaterThan(-.04f));
                foreach (var style in new[] { fixedWindow, casement, sliding })
                {
                    Assert.That(style.localPosition, Is.EqualTo(Vector3.zero));
                    Assert.That(style.localRotation, Is.EqualTo(Quaternion.identity));
                    Assert.That(style.parent, Is.SameAs(parent.transform));
                    foreach (var renderer in style.GetComponentsInChildren<MeshRenderer>())
                    {
                        Assert.That(renderer.transform.localScale.x, Is.GreaterThan(0));
                        Assert.That(renderer.transform.localScale.y, Is.GreaterThan(0));
                        Assert.That(renderer.transform.localScale.z, Is.GreaterThan(0));
                    }
                }
                yield return null;
                Assert.That(parent.GetComponentsInChildren<Collider>(), Is.Empty, "Style visuals must not add competing input/physical hit targets.");
            }
            finally { Object.Destroy(parent); }
        }

        [UnityTest]
        public IEnumerator PanelAndGlazedDoorsContainRealReliefAndAGlassAperture()
        {
            var parent = new GameObject("Posed door leaves");
            try
            {
                var plain = OpeningStyleVisuals.BuildDoorLeaf(parent.transform, "door.plain", .82f, 2.04f, .035f, null, null);
                var panel = OpeningStyleVisuals.BuildDoorLeaf(parent.transform, "door.panel", .82f, 2.04f, .035f, null, null);
                var glazed = OpeningStyleVisuals.BuildDoorLeaf(parent.transform, "door.glazed", .82f, 2.04f, .035f, null, null);
                Assert.That(Named(plain, "Plain slab").Length, Is.EqualTo(1));
                Assert.That(Named(panel, "Lower recessed panel").Single().localScale.z, Is.LessThan(.02f));
                Assert.That(Named(panel, "Upper recessed panel").Single().localScale.z, Is.LessThan(.02f));
                var glass = Named(glazed, "Door glazing").Single();
                Assert.That(glass.localScale.y, Is.GreaterThan(1));
                // No hidden full slab is allowed to occlude the glazing aperture.
                var p = new Vector3(glass.localPosition.x, glass.localPosition.y, 0);
                foreach (var renderer in glazed.GetComponentsInChildren<MeshRenderer>().Where(r => r.transform != glass))
                {
                    var local = renderer.transform.InverseTransformPoint(glazed.TransformPoint(p));
                    Assert.That(Mathf.Abs(local.x) <= .5f && Mathf.Abs(local.y) <= .5f && Mathf.Abs(local.z) <= .5f,
                        Is.False, "Opaque door geometry occludes the glass aperture.");
                }
                Assert.Throws<System.ArgumentException>(() => OpeningStyleVisuals.BuildDoorLeaf(parent.transform,
                    "window.sliding", .82f, 2.04f, .035f, null, null));
                yield return null;
                Assert.That(parent.GetComponentsInChildren<Collider>(), Is.Empty);
            }
            finally { Object.Destroy(parent); }
        }

        static Transform[] Named(Transform root, string name) => root.GetComponentsInChildren<Transform>()
            .Where(transform => transform.name == name).ToArray();
    }
}

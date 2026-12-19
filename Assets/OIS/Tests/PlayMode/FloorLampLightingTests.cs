using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FloorLampLightingTests
    {
        [UnityTest]
        public IEnumerator PlacedFloorLampLightsItsRoomAndReleasesWithItsModel()
        {
            var parent = new GameObject("Floor lamp lighting acceptance");
            var visuals = new FurnitureVisuals(null, null, null);
            var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design.paper-rib-floor");
            FurnitureVisuals.Instance instance = null;
            try
            {
                instance = visuals.Create(asset, parent.transform);
                yield return CatalogueImportTests.Until(() => instance.Ready || instance.Failed);
                Assert.That(instance.Failed, Is.False, "The actual packaged lamp must load.");
                var lights = instance.Root.GetComponentsInChildren<Light>();
                Assert.That(lights.Length, Is.EqualTo(1));
                var practical = lights[0];
                Assert.That(practical.type, Is.EqualTo(LightType.Point));
                Assert.That(practical.intensity, Is.GreaterThan(0));
                Assert.That(practical.range, Is.GreaterThan(2));
                Assert.That(practical.color.r, Is.GreaterThan(practical.color.b), "Interior light should be warm.");
                Assert.That(practical.transform.position.y, Is.InRange(.5f, (float)asset.Height));
                instance.Root.position = new Vector3(1, 2.65f, -3);
                Assert.That(practical.transform.position.y, Is.GreaterThan(2.65f), "Light must follow a lamp on an upper level.");
                instance.Dispose();
                instance = null;
                yield return null;
                Assert.That(parent.GetComponentsInChildren<Light>().Length, Is.Zero,
                    "Removing or closing a lamp must not leave an orphan light.");
            }
            finally
            {
                instance?.Dispose();
                Object.Destroy(parent);
            }
        }
    }
}

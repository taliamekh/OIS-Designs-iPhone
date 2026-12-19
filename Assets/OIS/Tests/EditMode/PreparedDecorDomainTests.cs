using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview.Tests
{
    public sealed class PreparedDecorDomainTests
    {
        CatalogueEntry[] previous, decor;
        [SetUp] public void SetUp()
        {
            previous = FurnitureAsset.Browse.Where(asset => asset.Entry != null).Select(asset => asset.Entry).ToArray();
            string file = Path.Combine(Application.streamingAssetsPath, "OisDecor", "manifest.json");
            decor = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(file)).Entries;
            FurnitureAsset.InstallCatalogue(decor);
        }
        [TearDown] public void TearDown() => FurnitureAsset.InstallCatalogue(previous);

        [Test] public void SixPreparedEntriesHaveValidFloorOrWallPoses()
        {
            Assert.That(decor.Length, Is.EqualTo(6));
            var room = PlanRoom.FromMeasured(new RoomState(6, 6, 3));
            foreach (var entry in decor)
            {
                var item = new FurnitureItem("decor", entry.Revision, default, 0);
                if (entry.WallMounted) item = FurnitureMount.OnFace(item, room, 0, 3, entry.MountElevation);
                Assert.That(item, Is.Not.Null, entry.Id);
                var floor = new FloorPlan(new[] { room }).WithFurniture(room.Id, item);
                Assert.That(floor.Validate(), Is.Null, entry.Id);
                Assert.That(entry.CountEligible, Is.False, "The separate additions preserve the pinned439 release accounting.");
            }
        }

        [Test] public void FlowersRestOnTheExplicitFloatingShelfPlaneWithoutSolidOverlap()
        {
            var room = PlanRoom.FromMeasured(new RoomState(6, 6, 3));
            var shelfAsset = decor.Single(entry => entry.Id == "ois.decor.floating-shelf");
            var flowersAsset = decor.Single(entry => entry.Id == "ois.decor.meadow-flowers");
            var shelf = FurnitureMount.OnFace(new FurnitureItem("shelf", shelfAsset.Revision, default, 0), room, 0, 3, shelfAsset.MountElevation);
            double height = FurnitureSupports.Height(shelf, 0);
            var flowers = new FurnitureItem("flowers", flowersAsset.Revision, shelf.Center, shelf.Yaw,
                support: new FurnitureSupport(shelf.Id, 0, height));
            var floor = new FloorPlan(new[] { room }).WithFurniture(room.Id, shelf).WithFurniture(room.Id, flowers);
            Assert.That(floor.Validate(), Is.Null);
            Assert.That(FurnitureSupports.Contains(shelf, 0, flowers, room.Center), Is.True);
            Assert.That(FurnitureSupports.Intersects(shelf, flowers, room.Center), Is.False);
        }
    }
}

using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureMountTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator WallAssetsPlaceAtMeasuredHeightsAndReopen()
        {
            var room = PlanRoom.FromMeasured(new RoomState(6, 5, 3));
            var plan = new FloorPlan(new[] { room });
            var wall = plan.Walls().Single(w => w.Faces[0].Edge == 0);
            plan = plan.WithOpening(PlanOpening.OnWall("window", wall, wall.Faces[0], OpeningKind.Window, 2.3, 1.4, 1, .9));
            var mounts = FurnitureAsset.Browse.Where(a => a.Entry?.WallMounted == true &&
                !a.CatalogueId.StartsWith("ois.decor.", StringComparison.Ordinal)).ToArray();
            Assert.That(mounts.Length, Is.EqualTo(7));
            foreach (var asset in mounts)
            {
                var item = new FurnitureItem(asset.CatalogueId, asset.Revision, default, 0);
                Assert.That(plan.WithFurniture(room.Id, item).Validate(), Does.Contain("support"));
                var mounted = FurnitureMount.OnFace(item, room, 0, 4.9, .75);
                Assert.That(mounted.Yaw, Is.EqualTo(180));
                Assert.That(plan.WithFurniture(room.Id, mounted).Validate(), Is.Null, asset.Name);
                var overWindow = FurnitureMount.OnFace(item, room, 0, 3, .95);
                Assert.That(plan.WithFurniture(room.Id, overWindow).Validate(), Does.Contain("frames"));
                var aboveCeiling = FurnitureMount.OnFace(item, room, 0, 4.9, 2.9);
                Assert.That(plan.WithFurniture(room.Id, aboveCeiling).Validate(), Does.Contain("fit"));
                var withStool = plan.WithFurniture(room.Id, mounted)
                    .WithFurniture(room.Id, new FurnitureItem("stool", FurnitureAsset.Stool.Revision,
                        mounted.Center + new PlanPoint(0, .17), 0));
                Assert.That(withStool.Validate(), Is.Null, "A floor piece may sit below a mounted piece.");
            }

            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ois-wall-" + Guid.NewGuid().ToString("N"))).FullName;
            string key = MeasuredOverlay.CataloguePreferenceKey;
            string prefs = PlayerPrefs.GetString(key, "");
            try
            {
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(plan), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
                project.UseStore(store);
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                yield return PhoneLayoutTests.Press("Furnish");
                GameObject.Find("Search furniture").GetComponent<TMP_InputField>().text = "wall-fold breakfast";
                yield return PhoneLayoutTests.Press("Preview Wall-fold breakfast table");
                string addedId = preview.Overlay.PendingFurniture.Id;
                yield return CatalogueImportTests.Until(() => project.FurnitureReady(addedId));
                Assert.That(project.Furniture(addedId), Is.Not.Null);
                var field = GameObject.Find("Mounting height").GetComponent<TMP_InputField>();
                var beforeInvalidHeight = project.Floor;
                field.text = "0";
                yield return null;
                Assert.That(project.Floor, Is.SameAs(beforeInvalidHeight), "Invalid mounting input cannot change the committed pose.");
                Assert.That(project.Furniture(addedId), Is.Not.Null);
                field.text = Measurement.Format(.75, PlayerPrefs.GetInt(MeasuredOverlay.UnitKey) == 1
                    ? MeasurementUnit.FeetAndInches : MeasurementUnit.Metres);
                var pending = preview.Overlay.PendingFurniture;
                Assert.That(pending.Elevation + pending.Asset.Entry.MountHeightReference, Is.EqualTo(.75).Within(.001));
                yield return PhoneLayoutTests.Press("2D");
                Assert.That(preview.Overlay.RotationHandlePoint, Is.Null);
                yield return PhoneLayoutTests.Press("3D");
                string id = pending.Id;
                yield return PhoneLayoutTests.TapAwayToKeepFurniture();
                Assert.That(preview.FurnitureId, Is.Null, "Placement ends unselected until the user explicitly selects an object.");
                Assert.That(project.Furniture(id).SameAs(pending), Is.True);
                Assert.That(project.FurnitureTransform(id).position.y, Is.EqualTo(pending.Elevation).Within(.001));
                yield return PhoneLayoutTests.Press("Save");
                yield return PhoneLayoutTests.Press("Projects");
                Assert.That(FurniturePayload.Shared.ModelCount, Is.Zero);
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.Furniture(id).SameAs(pending), Is.True);
            }
            finally
            {
                if (prefs.Length == 0) PlayerPrefs.DeleteKey(key); else PlayerPrefs.SetString(key, prefs);
                PlayerPrefs.Save();
                Directory.Delete(folder, true);
            }
        }
    }
}

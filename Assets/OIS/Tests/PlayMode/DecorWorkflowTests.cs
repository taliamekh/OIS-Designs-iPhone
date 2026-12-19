using System;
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
    public sealed class DecorWorkflowTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator ArchivedDecorKeepsExactSavedRevisionsDimensionsAndPayloads()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var index=Newtonsoft.Json.JsonConvert.DeserializeObject<CatalogueIndex>(Resources.Load<TextAsset>("OisDecorCatalogue").text);
            Assert.That(index.ArchivedEntries.Length,Is.EqualTo(7));
            foreach (var old in index.ArchivedEntries)
            {
                var asset=FurnitureAsset.Find(old.Revision);
                Assert.That(asset,Is.Not.Null); Assert.That(FurnitureAsset.Browse.Contains(asset),Is.False);
                var current=FurnitureAsset.Browse.Single(value=>value.CatalogueId==old.Id);
                Assert.That(current.Revision,Is.Not.EqualTo(asset.Revision));
                Assert.That(new[]{asset.Width,asset.Depth,asset.Height},Is.EqualTo(new[]{current.Width,current.Depth,current.Height}));
                using var lease=FurniturePayload.Shared.OpenModel(asset.Entry);
                yield return CatalogueImportTests.Until(()=>lease.Ready.IsCompleted);
                Assert.That(lease.Ready.IsCompletedSuccessfully,Is.True,old.Id);
            }
        }

        [UnityTest]
        public IEnumerator AdditiveDecorLoadsModelsPreviewsSlotsAndReadableSilhouettes()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var entries = FurnitureAsset.Browse.Where(asset => asset.CatalogueId.StartsWith("ois.decor.", StringComparison.Ordinal)).ToArray();
            Assert.That(entries.Length, Is.EqualTo(6));
            Assert.That(FurnitureAsset.Browse.Count(asset => asset.Entry != null && !asset.CatalogueId.StartsWith("ois.decor.", StringComparison.Ordinal)), Is.EqualTo(439));
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var canvas = preview.Overlay.GetComponent<Canvas>();
            foreach (var asset in entries)
            {
                using var lease = FurniturePayload.Shared.OpenModel(asset.Entry);
                using var thumbnail = FurniturePayload.Shared.OpenThumbnail(asset.Entry);
                yield return CatalogueImportTests.Until(() => lease.Ready.IsCompleted && thumbnail.Ready.IsCompleted);
                Assert.That(lease.Ready.IsCompletedSuccessfully && thumbnail.Ready.IsCompletedSuccessfully, Is.True, asset.Name);
                Assert.That(thumbnail.Ready.Result.width, Is.EqualTo(512), asset.Name);
                var root = new GameObject(asset.Name + " import check").transform;
                var image = new GameObject("Silhouette import check", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<FurnitureSelectionGraphic>();
                image.transform.SetParent(canvas.transform, false);
                try
                {
                    var instance = lease.Ready.Result.Instantiate(root);
                    var filters = instance.GetComponentsInChildren<MeshFilter>();
                    Assert.That(filters.All(filter => filter.sharedMesh.isReadable), Is.True, asset.Name);
                    Assert.That(filters.Sum(filter => filter.sharedMesh.triangles.Length / 3), Is.EqualTo(asset.Entry.Triangles), asset.Name);
                    var materials = instance.GetComponentsInChildren<Renderer>().SelectMany(renderer => renderer.sharedMaterials).ToArray();
                    CollectionAssert.IsSubsetOf(asset.Slots, materials.Select(material => material.name).ToArray(), asset.Name);
                    var bounds = FurnitureSelectionBounds.Calculate(root);
                    Assert.That(bounds.size.x, Is.EqualTo(asset.Width).Within(.001), asset.Name);
                    Assert.That(bounds.size.y, Is.EqualTo(asset.Height).Within(.001), asset.Name);
                    image.Show(preview.Camera, root, bounds, Color.cyan, 1);
                    Assert.That(image.HasSilhouetteGeometry, Is.True, asset.Name);
                    Canvas.ForceUpdateCanvases();
                }
                finally { Object.Destroy(root.gameObject); Object.Destroy(image.gameObject); }
                yield return null;
            }
            foreach (string id in new[] { "ois.design.bath-open-towel-shelf", "ois.design.ladder-reference-shelf" })
            {
                var asset = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == id);
                Assert.That(asset.Entry.SupportSurfaces.Length, Is.GreaterThan(1));
                var shelf = new FurnitureItem("existing-shelf", asset.Revision, default, 0);
                var vaseAsset = entries.Single(value => value.CatalogueId == "ois.decor.stoneware-vase");
                var room = PlanRoom.FromMeasured(new RoomState(6, 6, 3));
                foreach (int surface in Enumerable.Range(0, FurnitureSupports.Surfaces(shelf).Count))
                {
                    double height = FurnitureSupports.Height(shelf, surface);
                    var vase = new FurnitureItem("inner-vase", vaseAsset.Revision, shelf.Center, 0,
                        support: new FurnitureSupport(shelf.Id, surface, height), size: new FurnitureSize(.12, .12, .16));
                    var floor = new FloorPlan(new[] { room }).WithFurniture(room.Id, shelf).WithFurniture(room.Id, vase);
                    Assert.That(floor.Validate(), Is.Null, id + " surface " + surface);
                }
            }
        }
    }
}

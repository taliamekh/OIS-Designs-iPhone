using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.TestTools;

namespace Ois.RoomPreview.Tests
{
    public sealed class CatalogueImportTests
    {
        [UnityTest]
        public IEnumerator RepresentativeModelsImportWithTheirOwnDimensionsAndMaterials()
        {
            string[] names = { "chaise-return-sofa", "oval-trestle-coffee", "ladderback-dining",
                "glass-display-hutch", "cheval-dressing-mirror", "stair-storage-bunk", "kidney-hairpin-vanity",
                "triple-sleep-bunk", "desk-under-loft", "cane-head-bed", "cane-head-bed.size.king" };
            var assets = names.Select(name => FurnitureAsset.Browse.Single(a => a.CatalogueId == "ois.design." + name)).ToArray();
            Assert.That(assets.Last().Width - assets[^2].Width, Is.GreaterThan(.39));
            yield return VerifyModels(assets);
        }

        [UnityTest]
        public IEnumerator FullPackImportsEveryExactModelAndThumbnail()
        {
            var assets = FurnitureAsset.Browse.Where(asset => asset.Entry != null &&
                !asset.CatalogueId.StartsWith("ois.decor.", StringComparison.Ordinal)).ToArray();
            Assert.That(assets.Length, Is.EqualTo(439));
            Assert.That(assets.Count(asset => asset.Entry.CountEligible), Is.EqualTo(346));
            Assert.That(assets.Where(asset => asset.Entry.CountEligible).Select(asset => asset.Entry.FamilyId).Distinct().Count(), Is.EqualTo(346));
            Assert.That(assets.Select(asset => asset.Entry.Theme).Distinct().Count(), Is.EqualTo(5));
            Assert.That(assets.Select(asset => asset.Entry.Rooms[0]).Distinct().Count(), Is.EqualTo(10));
            Assert.That(FurnitureAsset.Find(assets[0].Revision + "0"), Is.Null);
            yield return VerifyModels(assets);
        }

        static IEnumerator VerifyModels(FurnitureAsset[] assets)
        {
            var payload = FurniturePayload.Shared;
            var anchor = new GameObject("Test pivot");
            try
            {
                foreach (var asset in assets)
                {
                    using var lease = payload.OpenModel(asset.Entry);
                    using var thumb = payload.OpenThumbnail(asset.Entry);
                    yield return Until(() => lease.Ready.IsCompleted && thumb.Ready.IsCompleted);
                    Assert.That(thumb.Ready.Result.width, Is.EqualTo(256));
                    GameObject instance = lease.Ready.Result.Instantiate(anchor.transform);
                    var filters = instance.GetComponentsInChildren<MeshFilter>();
                    Assert.That(filters.Sum(mesh => Enumerable.Range(0, mesh.sharedMesh.subMeshCount)
                        .Sum(index => (int)mesh.sharedMesh.GetIndexCount(index) / 3)), Is.EqualTo(asset.Entry.Triangles), asset.Name);
                    var vertices = filters.SelectMany(mesh => mesh.sharedMesh.vertices.Select(mesh.transform.TransformPoint)).ToArray();
                    Assert.That(vertices.Length, Is.GreaterThan(0), asset.Name);
                    Assert.That(vertices.Min(p => p.x), Is.EqualTo(asset.MinX).Within(.001), asset.Name);
                    Assert.That(vertices.Max(p => p.x), Is.EqualTo(asset.MaxX).Within(.001), asset.Name);
                    Assert.That(vertices.Min(p => p.y), Is.EqualTo(0).Within(.001), asset.Name);
                    Assert.That(vertices.Max(p => p.y), Is.EqualTo(asset.Height).Within(.001), asset.Name);
                    Assert.That(vertices.Min(p => p.z), Is.EqualTo(asset.MinZ).Within(.001), asset.Name);
                    Assert.That(vertices.Max(p => p.z), Is.EqualTo(asset.MaxZ).Within(.001), asset.Name);
                    var materials = instance.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).ToArray();
                    Assert.That(materials.All(m => m && m.shader.isSupported && m.HasProperty("baseColorFactor")), Is.True, asset.Name);
                    CollectionAssert.IsSubsetOf(asset.Entry.Slots, materials.Select(m => m.name).ToArray(), asset.Name);
                    if (asset.CatalogueId.EndsWith("glass-display-hutch"))
                        Assert.That(materials.Single(m => m.name == "glass").renderQueue, Is.GreaterThanOrEqualTo(3000));
                    if (asset.CatalogueId.EndsWith("chaise-return-sofa"))
                    {
                        Assert.That(vertices.Min(p => p.z), Is.LessThan(-.95), "The chaise points toward the declared front.");
                        var linen = instance.GetComponentsInChildren<MeshRenderer>().Single(r => r.sharedMaterial.name == "linen");
                        var position = anchor.transform.InverseTransformPoint(linen.transform.position);
                        Assert.That(position.x, Is.EqualTo(.65).Within(.001), "The glTF X translation is reflected once.");
                        Assert.That(position.z, Is.EqualTo(-.055).Within(.001), "The frontward translation keeps its sign.");
                    }
                    UnityEngine.Object.Destroy(instance);
                    yield return null;
                }
            }
            finally { UnityEngine.Object.Destroy(anchor); }
            Assert.That(payload.ModelCount, Is.Zero);
            Assert.That(payload.ThumbnailCount, Is.Zero);
        }

        internal static IEnumerator Until(Func<bool> done)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            while (!done() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(done(), Is.True, "Catalogue operation timed out.");
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;
using UnityEditor.Build;
using UnityEngine;

namespace Ois.RoomPreview.Editor
{
    static class CatalogueBuild
    {
        internal static void Verify()
        {
            const string indexFile = "Assets/Resources/OisFurnitureCatalogue.json";
            const string folder = "Assets/StreamingAssets/OisFurniture";
            if (!File.Exists(indexFile))
                throw new BuildFailedException("Run Tools/hydrate-furniture.py before building the catalogue.");
            var index = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(indexFile));
            if (index.Pilot || index.Version != "0.7.14" ||
                index.SourceCommit != "8608f9c94039874ba1cd6fe99f26af7fc1580b5c" ||
                index.ManifestSha256 != "edde7f8f2ba36c7757f555afdeed3f8da5715e886e8ae90952f40c1b20509fa0" ||
                index.Entries.Length != 439 || index.Entries.Count(x => x.CountEligible) != 346)
                throw new BuildFailedException("The complete pinned catalogue is required.");
            using var hash = SHA256.Create();
            foreach (var entry in index.Entries)
            {
                VerifyFile(entry.File + ".model", entry.ModelBytes, entry.Sha256);
                VerifyFile(entry.File + ".preview", entry.ThumbnailBytes, entry.ThumbnailSha256);
            }
            Debug.Log("Verified 439 model files and 439 independent thumbnail files.");
            const string decorFolder = "Assets/StreamingAssets/OisDecor";
            string manifest = File.ReadAllText(Path.Combine(decorFolder, "manifest.json"));
            if (manifest != File.ReadAllText("Assets/Resources/OisDecorCatalogue.json") ||
                File.ReadAllText(Path.Combine(decorFolder, "existing-shelf-support.json")) != File.ReadAllText("Assets/Resources/OisShelfSupports.json"))
                throw new BuildFailedException("The additive decor resource metadata differs from its source manifest.");
            var additions = JsonConvert.DeserializeObject<CatalogueIndex>(manifest);
            var archived = JObject.Parse(manifest)["archivedEntries"]?.ToObject<CatalogueEntry[]>();
            if (additions.Version != "2.1.0" || additions.Entries.Length != 6 || archived?.Length != 7 ||
                additions.Entries.Any(entry => !entry.Id.StartsWith("ois.decor.", StringComparison.Ordinal)))
                throw new BuildFailedException("The six additive original decor entries are required.");
            var frozenV2 = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(Path.Combine(decorFolder, "manifest-2.0.0.json")));
            var frozenV1 = JsonConvert.DeserializeObject<CatalogueIndex>(File.ReadAllText(Path.Combine(decorFolder, "manifest-1.0.0.json")));
            var oldShelf = archived.SingleOrDefault(entry => entry.Id == "ois.decor.floating-shelf" && entry.Version == "2.0.0");
            if (JsonConvert.SerializeObject(archived.Where(entry => entry.Version == "1.0.0")) != JsonConvert.SerializeObject(frozenV1.Entries) || oldShelf == null ||
                JsonConvert.SerializeObject(oldShelf) != JsonConvert.SerializeObject(frozenV2.Entries.Single(entry => entry.Id == oldShelf.Id)) ||
                additions.Entries.Where(entry => entry.Id != oldShelf.Id).Any(entry =>
                    JsonConvert.SerializeObject(entry) != JsonConvert.SerializeObject(frozenV2.Entries.Single(old => old.Id == entry.Id))))
                throw new BuildFailedException("The immutable decor v2 revisions differ from their frozen manifest.");
            foreach (var entry in additions.Entries.Concat(archived))
            {
                VerifyDecor(entry.File + ".model", entry.ModelBytes, entry.Sha256);
                VerifyDecor(entry.File + ".preview", entry.ThumbnailBytes, entry.ThumbnailSha256);
            }
            foreach (var entry in additions.Entries)
            {
                var previous = archived.SingleOrDefault(old => old.Id == entry.Id && old.Version == "1.0.0");
                string expectedVersion = entry.Id == "ois.decor.floating-shelf" ? "2.1.0" : "2.0.0";
                if (previous == null || entry.Version != expectedVersion || entry.File == previous.File ||
                    entry.Width != previous.Width || entry.Depth != previous.Depth || entry.Height != previous.Height ||
                    entry.MinX != previous.MinX || entry.MaxX != previous.MaxX || entry.MinZ != previous.MinZ || entry.MaxZ != previous.MaxZ ||
                    entry.WallMounted != previous.WallMounted || entry.MountElevation != previous.MountElevation ||
                    entry.MountHeightReference != previous.MountHeightReference || entry.MountHeightRequired != previous.MountHeightRequired ||
                    JsonConvert.SerializeObject(entry.SupportSurfaces) != JsonConvert.SerializeObject(previous.SupportSurfaces) ||
                    JsonConvert.SerializeObject(entry.Solids) != JsonConvert.SerializeObject(previous.Solids))
                    throw new BuildFailedException("Decor placement compatibility differs for " + entry.Id);
            }
            Debug.Log("Verified six current PBR decor models, derived previews and seven immutable saved revisions.");

            void VerifyDecor(string name, int size, string digest)
            {
                using var data = File.OpenRead(Path.Combine(decorFolder, name));
                string actual = BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                if (data.Length != size || actual != digest) throw new BuildFailedException("Additive decor digest differs for " + name);
            }

            void VerifyFile(string name, int size, string digest)
            {
                string path = Path.Combine(folder, name);
                if (!File.Exists(path)) throw new BuildFailedException("Missing catalogue file " + name);
                using var data = File.OpenRead(path);
                string actual = BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                if (data.Length != size || actual != digest)
                    throw new BuildFailedException("Catalogue file digest differs for " + name);
            }
        }
    }
}

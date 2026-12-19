using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using Newtonsoft.Json;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview
{
    // Catalogue metadata and immutable placement profiles load at launch.
    // Models and thumbnails retain independent, on-demand leases.
    sealed class FurniturePayload
    {
        const string IndexName = "OisFurnitureCatalogue";
        internal static FurniturePayload Shared { get; private set; } = new();
        readonly SharedFiles<Model> models = new();
        readonly SharedFiles<Texture2D> thumbnails = new();
        internal int ModelCount => models.Count;
        internal int ThumbnailCount => thumbnails.Count;
        internal int RetainedThumbnailCount => thumbnails.RetainedCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            Shared = new FurniturePayload();
            var metadata = Resources.Load<TextAsset>(IndexName);
            if (!metadata)
            {
                FurnitureAsset.InstallCatalogue(Array.Empty<CatalogueEntry>());
                return;
            }
            var index = JsonConvert.DeserializeObject<CatalogueIndex>(metadata.text);
            var entries = index.Entries.ToList();
            var archived = new List<CatalogueEntry>(index.ArchivedEntries ?? Array.Empty<CatalogueEntry>());
            var decor = Resources.Load<TextAsset>("OisDecorCatalogue");
            if (decor)
            {
                var decorIndex = JsonConvert.DeserializeObject<CatalogueIndex>(decor.text);
                entries.AddRange(decorIndex.Entries);
                archived.AddRange(decorIndex.ArchivedEntries ?? Array.Empty<CatalogueEntry>());
                Resources.UnloadAsset(decor);
            }
            var shelves = Resources.Load<TextAsset>("OisShelfSupports");
            if (shelves)
            {
                foreach (var extra in JsonConvert.DeserializeObject<CatalogueIndex>(shelves.text).Entries)
                {
                    var exact = entries.FirstOrDefault(entry => entry.Id == extra.Id && entry.Version == extra.Version && entry.Sha256 == extra.Sha256);
                    if (exact == null) continue;
                    exact.SupportSurfaces = extra.SupportSurfaces;
                    exact.Solids = extra.Solids;
                }
                Resources.UnloadAsset(shelves);
            }
            FurnitureAsset.InstallCatalogue(entries, archived);
            var occupancy = Resources.Load<TextAsset>("OisFurnitureOccupancy");
            if (occupancy)
            {
                FurnitureOccupancyCache.InstallProfiles(occupancy.bytes);
                Resources.UnloadAsset(occupancy);
            }
            Resources.UnloadAsset(metadata);
        }

        internal SharedFiles<Model>.Lease OpenModel(CatalogueEntry entry) =>
            models.Open(entry.Revision, token => ReadModel(entry, token), model => model.Dispose());

        internal SharedFiles<Texture2D>.Lease OpenThumbnail(CatalogueEntry entry) =>
            thumbnails.Open(entry.Revision, token => ReadThumbnail(entry, token), image => Object.Destroy(image));

        // Only a visible catalogue results page may keep a bounded set of completed previews.
        // Pending reads still cancel at their last lease; models never enable retention.
        internal IDisposable RetainCompletedThumbnails(int maximum) => thumbnails.RetainCompleted(maximum);

        static string UriFor(CatalogueEntry entry, string file)
        {
            string root = Application.streamingAssetsPath;
            return (root.Contains("://") ? root.TrimEnd('/') + "/" : new Uri(Path.GetFullPath(root) + Path.DirectorySeparatorChar).AbsoluteUri)
                + (entry.Id.StartsWith("ois.decor.", StringComparison.Ordinal) ? "OisDecor/" : "OisFurniture/") + Uri.EscapeDataString(file);
        }

        async Task<Model> ReadModel(CatalogueEntry entry, CancellationToken token)
        {
            var importer = new GltfImport();
            GameObject template = null;
            try
            {
                if (!await importer.Load(UriFor(entry, entry.File + ".model"), new ImportSettings { GenerateMipMaps = true }, token))
                    throw new IOException("The packaged model could not be read.");
                token.ThrowIfCancellationRequested();
                template = new GameObject(entry.Name + " source");
                template.hideFlags = HideFlags.HideInHierarchy;
                template.SetActive(false);
                if (!await importer.InstantiateMainSceneAsync(template.transform, token))
                    throw new IOException("The packaged model has no scene.");
                token.ThrowIfCancellationRequested();
                return new Model(importer, template);
            }
            catch
            {
                if (template) Object.Destroy(template);
                importer.Dispose();
                throw;
            }
        }

        static async Task<Texture2D> ReadThumbnail(CatalogueEntry entry, CancellationToken token)
        {
            using var request = UnityWebRequestTexture.GetTexture(UriFor(entry, entry.File + ".preview"), nonReadable: true);
            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            token.ThrowIfCancellationRequested();
            if (request.result != UnityWebRequest.Result.Success) throw new IOException(request.error);
            return DownloadHandlerTexture.GetContent(request);
        }

        internal sealed class Model
        {
            readonly GltfImport importer;
            readonly GameObject template;
            internal Bounds LocalBounds { get; }
            internal Model(GltfImport importer, GameObject template)
            {
                (this.importer, this.template) = (importer, template);
                LocalBounds = FurnitureSelectionBounds.Calculate(template.transform);
            }

            internal GameObject Instantiate(Transform parent)
            {
                var instance = Object.Instantiate(template, parent, false);
                instance.hideFlags = HideFlags.None;
                instance.name = "Model";
                instance.SetActive(true);
                return instance;
            }

            internal void Dispose()
            {
                Object.Destroy(template);
                importer.Dispose();
            }
        }

        internal sealed class SharedFiles<T> where T : class
        {
            readonly Dictionary<string, LeaseState> files = new();
            readonly LinkedList<string> retained = new();
            int maximumRetained, retentionVersion;
            // Distinct active leases and completed retained resources have separate counts.
            internal int Count => files.Count - retained.Count;
            internal int RetainedCount => retained.Count;

            internal IDisposable RetainCompleted(int maximum)
            {
                if (maximum <= 0) throw new ArgumentOutOfRangeException(nameof(maximum));
                EndRetention();
                maximumRetained = maximum;
                int version = retentionVersion;
                return new Retention(() => { if (version == retentionVersion) EndRetention(); });
            }

            internal Lease Open(string key, Func<CancellationToken, Task<T>> load, Action<T> dispose)
            {
                if (!files.TryGetValue(key, out var state))
                {
                    state = new LeaseState(load, dispose);
                    files.Add(key, state);
                }
                if (state.Retained != null)
                {
                    retained.Remove(state.Retained);
                    state.Retained = null;
                }
                state.Count++;
                return new Lease(state.Ready, () =>
                {
                    if (--state.Count != 0) return;
                    if (maximumRetained > 0 && state.Ready.Status == TaskStatus.RanToCompletion)
                    {
                        state.Retained = retained.AddLast(key);
                        while (retained.Count > maximumRetained) ReleaseOldestRetained();
                        return;
                    }
                    files.Remove(key);
                    state.Release();
                });
            }

            void EndRetention()
            {
                maximumRetained = 0;
                retentionVersion++;
                while (retained.Count > 0) ReleaseOldestRetained();
            }

            void ReleaseOldestRetained()
            {
                string key = retained.First.Value;
                retained.RemoveFirst();
                var state = files[key];
                state.Retained = null;
                files.Remove(key);
                state.Release();
            }

            sealed class Retention : IDisposable
            {
                Action release;
                internal Retention(Action release) => this.release = release;
                public void Dispose()
                {
                    var end = release;
                    release = null;
                    end?.Invoke();
                }
            }

            sealed class LeaseState
            {
                readonly CancellationTokenSource cancellation = new();
                readonly Action<T> dispose;
                internal readonly Task<T> Ready;
                internal int Count;
                internal LinkedListNode<string> Retained;

                internal LeaseState(Func<CancellationToken, Task<T>> load, Action<T> dispose)
                {
                    this.dispose = dispose;
                    Ready = load(cancellation.Token);
                }

                internal async void Release()
                {
                    cancellation.Cancel();
                    try { dispose(await Ready); }
                    catch (OperationCanceledException) { }
                    catch (Exception) { /* The caller observes the load error. */ }
                    finally { cancellation.Dispose(); }
                }
            }

            internal sealed class Lease : IDisposable
            {
                Action release;
                internal Task<T> Ready { get; }
                internal bool Released => release == null;

                internal Lease(Task<T> ready, Action release) => (Ready, this.release) = (ready, release);

                public void Dispose()
                {
                    var end = release;
                    release = null;
                    end?.Invoke();
                }
            }
        }
    }
}

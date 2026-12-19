using System;
using System.Collections.Generic;
using GLTFast.Materials;
using Ois.Rooms;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview
{
    // Models and colliders retain their authored dimensions; each placed root owns its size.
    sealed class FurnitureVisuals
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        readonly MaterialPropertyBlock seatFinish = new();
        readonly Transform bench;
        readonly Material oak, walnut;

        internal FurnitureVisuals(Transform bench, Material oak, Material walnut) =>
            (this.bench, this.oak, this.walnut) = (bench, oak, walnut);

        internal Instance Create(FurnitureAsset asset, Transform parent, bool isPreview = false)
        {
            if (asset.Entry == null) return new Instance(asset, CreateLegacy(asset, parent), isPreview: isPreview);
            var root = new GameObject(asset.Name).transform;
            root.SetParent(parent, false);
            var collider = root.gameObject.AddComponent<BoxCollider>();
            collider.size = new((float)asset.Width, (float)asset.Height, (float)asset.Depth);
            collider.center = new((float)(asset.MinX + asset.MaxX) / 2, (float)asset.Height / 2,
                (float)(asset.MinZ + asset.MaxZ) / 2);
            return new Instance(asset, root, FurniturePayload.Shared.OpenModel(asset.Entry), isPreview);
        }

        internal sealed class Instance : IDisposable
        {
            readonly FurniturePayload.SharedFiles<FurniturePayload.Model>.Lease lease;
            readonly Vector3 authoredScale;
            readonly bool isPreview;
            readonly MaterialPropertyBlock finish = new();
            readonly List<(Renderer renderer, int index, Material material)> slots = new();
            IReadOnlyDictionary<string, string> colours;
            internal FurnitureAsset Asset { get; }
            internal Transform Root { get; }
            internal Bounds LocalBounds { get; private set; }
            internal bool Ready { get; private set; }
            internal bool Failed { get; private set; }

            internal Instance(FurnitureAsset asset, Transform root,
                FurniturePayload.SharedFiles<FurniturePayload.Model>.Lease lease = null, bool isPreview = false)
            {
                (Asset, Root, this.lease) = (asset, root, lease);
                this.isPreview = isPreview;
                authoredScale = root.localScale;
                LocalBounds = lease == null ? FurnitureSelectionBounds.Calculate(root) :
                    new Bounds(new Vector3((float)(asset.MinX + asset.MaxX) / 2, (float)asset.Height / 2,
                        (float)(asset.MinZ + asset.MaxZ) / 2), new Vector3((float)asset.Width, (float)asset.Height, (float)asset.Depth));
                Ready = lease == null;
                if (lease == null)
                    foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    for (int i = 0; i < renderer.sharedMaterials.Length; i++)
                        if (renderer.sharedMaterials[i]) slots.Add((renderer, i, renderer.sharedMaterials[i]));
                if (lease != null) Attach();
            }

            async void Attach()
            {
                try
                {
                    var model = await lease.Ready;
                    if (lease.Released || !Root) return;
                    var instance = model.Instantiate(Root);
                    LocalBounds = model.LocalBounds;
                    foreach (var renderer in instance.GetComponentsInChildren<Renderer>())
                    {
                        var materials = renderer.sharedMaterials;
                        for (int i = 0; i < materials.Length; i++)
                        {
                            var material = materials[i];
                            if (material && material.HasProperty(MaterialProperty.BaseColor))
                                slots.Add((renderer, i, material));
                        }
                    }
                    UpdateColours();
                    FurnitureOccupancyCache.GetOrBuild(Asset, instance.transform);
                    FurnitureLampEmitters.Attach(Asset, Root, isPreview);
                    Ready = true;
                    Root.GetComponentInParent<MeasuredGeometry>()?.RefreshPracticalLightBudget();
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    if (lease.Released) return;
                    Failed = true;
                    Debug.LogWarning($"Could not load {Asset.Name}. {error.Message}");
                }
            }

            internal void Apply(FurnitureItem item)
            {
                // Set an absolute scale every time, including size-only previews and reset.
                // The model may attach asynchronously below this root; shared payloads stay canonical.
                Root.localScale = Vector3.Scale(authoredScale,
                    new Vector3((float)item.ScaleX, (float)item.ScaleY, (float)item.ScaleZ));
                if (ReferenceEquals(colours, item.SlotColours)) return;
                colours = item.SlotColours;
                UpdateColours();
            }

            void UpdateColours()
            {
                foreach (var (renderer, index, material) in slots)
                {
                    string slot = Asset.Entry == null ? "finish" : material.name;
                    if (colours == null || !colours.TryGetValue(slot, out var hex) ||
                        !ColorUtility.TryParseHtmlString("#" + hex, out var tint))
                    {
                        renderer.SetPropertyBlock(null, index);
                        continue;
                    }
                    // Match glTFast's sRGB vector representation and retain the source opacity.
                    int property = Asset.Entry == null ? BaseColor : MaterialProperty.BaseColor;
                    float opacity = material.HasProperty(property) ? material.GetVector(property).w : 1;
                    finish.SetVector(property, new Vector4(tint.r, tint.g, tint.b, opacity));
                    renderer.SetPropertyBlock(finish, index);
                }
            }

            public void Dispose()
            {
                if (Root)
                {
                    Root.gameObject.SetActive(false);
                    Object.Destroy(Root.gameObject);
                }
                slots.Clear();
                lease?.Dispose();
            }
        }

        Transform CreateLegacy(FurnitureAsset asset, Transform parent)
        {
            if (asset == FurnitureAsset.Bench)
            {
                var copy = Object.Instantiate(bench, parent);
                copy.name = asset.Name;
                return copy;
            }

            var model = new GameObject(asset.Name).transform;
            model.SetParent(parent, false);
            float w = (float)asset.Width, d = (float)asset.Depth, h = (float)asset.Height;
            if (asset == FurnitureAsset.Partition)
            {
                Box("Partition panel", new(0, h * .5f, 0), new(w, h, d), oak);
                var panel = model.gameObject.AddComponent<BoxCollider>();
                panel.size = new(w, h, d);
                panel.center = Vector3.up * h * .5f;
                return model;
            }
            bool table = asset == FurnitureAsset.Table;
            float top = table ? .046f : .060f;
            var topSurface = Box(table ? "Tabletop" : "Seat", new(0, h - top * .5f, 0), new(w, top, d), oak);
            if (table) Box("Lower shelf", new(0, .13f, 0), new(w - .076f, .026f, d - .047f), oak);
            else
            {
                seatFinish.SetColor(BaseColor, Color.Lerp(oak.GetColor(BaseColor), walnut.GetColor(BaseColor), .54f));
                topSurface.SetPropertyBlock(seatFinish);
            }
            float leg = table ? .042f : .052f;
            foreach (int x in new[] {-1, 1})
            foreach (int z in new[] {-1, 1})
                Box("Leg", new(x * (w * .5f - leg * .9f), (h - top) * .5f, z * (d * .5f - leg * .9f)),
                    new(leg, h - top, leg), walnut);
            var bounds = model.gameObject.AddComponent<BoxCollider>();
            bounds.size = new(w, h, d);
            bounds.center = Vector3.up * h * .5f;
            return model;

            MeshRenderer Box(string name, Vector3 position, Vector3 size, Material material)
            {
                var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                part.name = name;
                var collider = part.GetComponent<Collider>();
                collider.enabled = false;
                Object.Destroy(collider);
                part.transform.SetParent(model, false);
                part.transform.localPosition = position;
                part.transform.localScale = size;
                var renderer = part.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                return renderer;
            }
        }
    }
}

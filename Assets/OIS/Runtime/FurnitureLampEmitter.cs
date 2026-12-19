using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ois.RoomPreview
{
    // One component per placed root. Core budgets the actual Light count.
    // Parenting carries authored offsets through pose/size changes without Update.
    [DisallowMultipleComponent]
    public sealed class FurnitureLampEmitter : MonoBehaviour, IDisposable
    {
        public LampEmitterDefinition Definition { get; private set; }
        public Light Practical { get; private set; }
        public bool BudgetAllowed { get; private set; }
        public int PracticalLightCount => practicals.Count;
        public IReadOnlyList<Light> Practicals => practicals;
        readonly List<Light> practicals = new();
        readonly List<SurfaceGlow> surfaceGlows = new();
        readonly List<Material> surfaceMaterials = new();
        Transform owned;
        Material glowMaterial;
        Mesh glowMesh;
        bool disposed;

        internal void Configure(LampEmitterDefinition definition)
        {
            if (disposed || Definition == definition) return;
            ReleaseVisuals();
            Definition = definition;
            // Disabled until Core explicitly grants the room's light budget.
            BudgetAllowed = false;
            owned = new GameObject("Authored lamp emitter").transform;
            owned.SetParent(transform, false);
            var direction = definition.LocalDirection;
            foreach (var position in definition.PracticalPositions)
            {
                var practical = new GameObject("Practical", typeof(Light)).GetComponent<Light>();
                practical.transform.SetParent(owned, false);
                practical.transform.localPosition = position;
                practical.transform.localRotation = Quaternion.LookRotation(direction,
                    Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > .99f ? Vector3.forward : Vector3.up);
                practical.type = definition.Type;
                practical.color = definition.Colour;
                // Colour already encodes the temperature; do not tint twice.
                practical.useColorTemperature = false;
                practical.colorTemperature = definition.TemperatureKelvin;
                practical.intensity = definition.Intensity / definition.PracticalPositions.Count;
                practical.range = definition.Range;
                practical.spotAngle = definition.SpotAngle;
                practical.innerSpotAngle = definition.SpotAngle * .65f;
                practical.shadows = LightShadows.None;
                practical.renderMode = LightRenderMode.Auto;
                practicals.Add(practical);
            }
            Practical = practicals[0];
            BuildGlow(definition);
            Refresh();
        }

        public void SetBudgetAllowed(bool allowed)
        {
            BudgetAllowed = !disposed && allowed;
            Refresh();
        }

        void Refresh()
        {
            bool lit = BudgetAllowed && isActiveAndEnabled;
            foreach (var practical in practicals) if (practical) practical.enabled = lit;
            foreach (var surface in surfaceGlows) surface.SetLit(lit);
            // Glow remains tied to the same grant; an unlit item must not appear on.
            if (owned)
                foreach (var renderer in owned.GetComponentsInChildren<MeshRenderer>(true))
                    renderer.enabled = BudgetAllowed && isActiveAndEnabled;
        }

        void BuildGlow(LampEmitterDefinition definition)
        {
            if (!string.IsNullOrEmpty(definition.GlowSurfaceMaterial))
            {
                BuildSurfaceGlow(definition);
                return;
            }
            // Resource inclusion keeps the small bulb shader present in players;
            // Shader.Find-only built-ins can be stripped from mobile builds.
            var shader = Resources.Load<Shader>("OisLampBulbGlow");
            if (!shader) return;
            glowMaterial = new Material(shader) { name = "Lamp bulb glow (owned)" };
            glowMaterial.SetColor(glowMaterial.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", definition.Colour);
            // A six-vertex bulb marker, never a screen halo or a duplicate Light.
            glowMesh = new Mesh { name = "Lamp bulb octahedron (owned)" };
            glowMesh.vertices = new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            glowMesh.triangles = new[] { 0,4,3, 0,2,4, 0,5,2, 0,3,5, 1,3,4, 1,4,2, 1,2,5, 1,5,3 };
            glowMesh.RecalculateNormals();
            glowMesh.RecalculateBounds();
            foreach (var position in definition.GlowPositions)
            {
                var bulb = new GameObject("Bulb glow", typeof(MeshFilter), typeof(MeshRenderer));
                bulb.transform.SetParent(owned, false);
                bulb.transform.localPosition = position;
                bulb.transform.localScale = Vector3.one * definition.GlowRadius;
                bulb.GetComponent<MeshFilter>().sharedMesh = glowMesh;
                var renderer = bulb.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = glowMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }

        void BuildSurfaceGlow(LampEmitterDefinition definition)
        {
            // The exact authored opal mesh includes all three globes. An internal
            // marker is depth-occluded and its outward normals cannot be lit by a
            // point inside it. Use its existing PBR surface plus local emission;
            // retain source geometry, shadows, roughness, tint overrides and UVs.
            int emission = Shader.PropertyToID("emissiveFactor");
            var clones = new Dictionary<Material, Material>();
            foreach (var renderer in GetComponentsInChildren<MeshRenderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                {
                    var source = materials[index];
                    if (!source || source.name != definition.GlowSurfaceMaterial || !source.HasProperty(emission)) continue;
                    if (!clones.TryGetValue(source, out var glowing))
                    {
                        glowing = new Material(source) { name = source.name + " (lamp owned)" };
                        glowing.EnableKeyword("_EMISSIVE");
                        glowing.SetColor(emission, definition.GlowEmission);
                        clones.Add(source, glowing);
                        surfaceMaterials.Add(glowing);
                    }
                    surfaceGlows.Add(new SurfaceGlow(renderer, index, source, glowing));
                }
            }
        }

        sealed class SurfaceGlow
        {
            readonly MeshRenderer renderer;
            readonly int index;
            readonly Material source, glowing;
            internal SurfaceGlow(MeshRenderer renderer, int index, Material source, Material glowing) =>
                (this.renderer, this.index, this.source, this.glowing) = (renderer, index, source, glowing);

            internal void SetLit(bool lit)
            {
                if (!renderer) return;
                var materials = renderer.sharedMaterials;
                if (index >= materials.Length || (materials[index] != source && materials[index] != glowing)) return;
                var next = lit ? glowing : source;
                if (materials[index] == next) return;
                materials[index] = next;
                renderer.sharedMaterials = materials;
            }
        }

        void OnEnable() => Refresh();
        void OnDisable() => Refresh();
        void OnDestroy() => ReleaseVisuals();

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            BudgetAllowed = false;
            ReleaseVisuals();
            Destroy(this);
        }

        void ReleaseVisuals()
        {
            foreach (var surface in surfaceGlows) surface.SetLit(false);
            surfaceGlows.Clear();
            foreach (var material in surfaceMaterials) if (material) Destroy(material);
            surfaceMaterials.Clear();
            if (owned)
            {
                owned.gameObject.SetActive(false);
                Destroy(owned.gameObject);
            }
            if (glowMaterial) Destroy(glowMaterial);
            if (glowMesh) Destroy(glowMesh);
            owned = null;
            Practical = null;
            practicals.Clear();
            glowMaterial = null;
            glowMesh = null;
        }
    }
}

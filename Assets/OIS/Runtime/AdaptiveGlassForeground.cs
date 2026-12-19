using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Opt in only neutral text/vector glyphs, never coloured swatches, photos, or solid-button OnSolid copy.
    // IMaterialModifier preserves the original material/atlas, stencil and Graphic input components.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Graphic))]
    internal sealed class AdaptiveGlassForeground : MonoBehaviour, IMaterialModifier
    {
        Graphic graphic;
        GlassPlate plate;
        Material source, adaptive;
        bool neutral;
        static readonly int Area = Shader.PropertyToID("_OisAdaptArea");
        static readonly int Density = Shader.PropertyToID("_OisAdaptDensity");
        static readonly int Layer = Shader.PropertyToID("_OisAdaptLayer");
        static readonly int Fill = Shader.PropertyToID("_OisAdaptFill");

        void OnEnable()
        {
            graphic = GetComponent<Graphic>();
            neutral = IsNeutral(graphic.color);
            Canvas.preWillRenderCanvases += Refresh;
            graphic.SetMaterialDirty();
        }

        void OnDisable()
        {
            Canvas.preWillRenderCanvases -= Refresh;
            if (graphic) graphic.SetMaterialDirty();
        }

        void OnDestroy() { if (adaptive) Destroy(adaptive); }

        void OnTransformParentChanged() { plate = null; if (graphic) graphic.SetMaterialDirty(); }

        void Refresh()
        {
            if (!graphic) return;
            bool nextNeutral = IsNeutral(graphic.color);
            if (neutral != nextNeutral) { neutral = nextNeutral; graphic.SetMaterialDirty(); }
            var next = FindPlate(graphic.transform);
            if (plate != next) { plate = next; graphic.SetMaterialDirty(); }
            if (!adaptive || !plate) return;
            plate.RefreshSamplingArea();
            adaptive.SetVector(Area, plate.SamplingArea);
            adaptive.SetFloat(Density, plate.Density);
            adaptive.SetFloat(Layer, plate.BackdropLayer);
            adaptive.SetVector(Fill, InterveningFill(graphic.transform, plate));
        }

        internal static bool IsNeutral(Color color) => Mathf.Max(color.r, Mathf.Max(color.g, color.b)) -
            Mathf.Min(color.r, Mathf.Min(color.g, color.b)) <= .14f;

        internal static Vector4 InterveningFill(Transform from, GlassPlate glass)
        {
            Color combined = Color.clear;
            var boundary = glass.transform.parent;
            while (boundary && !from.IsChildOf(boundary)) boundary = boundary.parent;
            for (var parent = from.parent; parent && parent != boundary; parent = parent.parent)
            {
                // Border uses an inset sibling Fill in front of its edge Image, including .86 primary buttons.
                var inset = parent.Find("Fill");
                if (inset && !from.IsChildOf(inset) && inset.TryGetComponent<Image>(out var body)) Add(body);
                if (parent.TryGetComponent<Image>(out var image)) Add(image);
            }
            if (combined.a > .001f) { combined.r /= combined.a; combined.g /= combined.a; combined.b /= combined.a; }
            return combined;

            void Add(Image image)
            {
                if (!image.isActiveAndEnabled || image.color.a <= .001f) return;
                Color color = QualitySettings.activeColorSpace == ColorSpace.Linear ? image.color.linear : image.color;
                float contribution = (1 - combined.a) * color.a;
                combined.r += contribution * color.r; combined.g += contribution * color.g; combined.b += contribution * color.b;
                combined.a += contribution;
            }
        }

        internal static GlassPlate FindPlate(Transform from)
        {
            for (var parent = from.parent; parent; parent = parent.parent)
            {
                // GlassPlate is the background child inserted by ApplyGlass, preceding its foreground siblings.
                for (int i = 0; i < parent.childCount; ++i)
                {
                    var child = parent.GetChild(i);
                    if (child.TryGetComponent<GlassPlate>(out var value) && value.isActiveAndEnabled) return value;
                    // FloatingControl's Border helper places glass in hit/Fill/Glass, while its caption and
                    // glyph are siblings of Fill. Search only that known background slot, never other controls.
                    if (child.name == "Fill" && child.TryGetComponent<Image>(out var background) && background.isActiveAndEnabled)
                    {
                        for (int j = 0; j < child.childCount; ++j)
                            if (child.GetChild(j).TryGetComponent<GlassPlate>(out value) && value.isActiveAndEnabled) return value;
                        if (background.color.a >= .8f) return null;
                    }
                }
                // An intervening visible solid button/card owns its own foreground contrast.
                if (parent.TryGetComponent<Image>(out var fill) && fill.color.a >= .9f) return null;
            }
            return null;
        }

        public Material GetModifiedMaterial(Material baseMaterial)
        {
            if (!isActiveAndEnabled || !baseMaterial || !graphic || !IsNeutral(graphic.color)) return baseMaterial;
            plate = FindPlate(graphic.transform);
            if (!plate) return baseMaterial;
            string resource = graphic is TMP_Text ? "OisGlassText" : "OisGlassForeground";
            var shader = Resources.Load<Shader>(resource);
            if (!shader || !shader.isSupported) return baseMaterial;
            if (source != baseMaterial || !adaptive)
            {
                if (adaptive) Destroy(adaptive);
                source = baseMaterial;
                adaptive = new Material(baseMaterial) { name = "OIS adaptive " + baseMaterial.name,
                    hideFlags = HideFlags.HideAndDontSave, shader = shader };
            }
            else { adaptive.CopyPropertiesFromMaterial(baseMaterial); adaptive.shader = shader; }
            adaptive.SetVector(Area, plate.SamplingArea);
            adaptive.SetFloat(Density, plate.Density);
            adaptive.SetFloat(Layer, plate.BackdropLayer);
            adaptive.SetVector(Fill, InterveningFill(graphic.transform, plate));
            return adaptive;
        }
    }
}

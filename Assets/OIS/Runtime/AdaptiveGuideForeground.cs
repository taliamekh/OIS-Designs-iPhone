using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Scene-based ink only: no panel, outline, per-control capture, blur, or CPU readback.
    [DisallowMultipleComponent, RequireComponent(typeof(Graphic))]
    internal sealed class AdaptiveGuideForeground : MonoBehaviour, IMaterialModifier
    {
        static readonly HashSet<AdaptiveGuideForeground> active = new();
        static readonly int Area = Shader.PropertyToID("_OisGuideArea");
        readonly Vector3[] corners = new Vector3[4];
        Graphic graphic;
        Material source, adaptive;

        internal static void Bind(Graphic value)
        {
            if (value && !value.TryGetComponent<AdaptiveGuideForeground>(out _)) value.gameObject.AddComponent<AdaptiveGuideForeground>();
        }
        internal static bool HasActiveGuides(Canvas canvas)
        {
            foreach (var value in active)
                if (value && value.graphic && value.graphic.isActiveAndEnabled && value.graphic.canvas == canvas) return true;
            return false;
        }
        void OnEnable()
        {
            graphic = GetComponent<Graphic>(); active.Add(this);
            Canvas.preWillRenderCanvases += Refresh;
            graphic.SetMaterialDirty();
        }
        void OnDisable()
        {
            active.Remove(this); Canvas.preWillRenderCanvases -= Refresh;
            if (graphic) graphic.SetMaterialDirty();
        }
        void OnDestroy() { active.Remove(this); if (adaptive) Destroy(adaptive); }
        void OnTransformParentChanged() { if (graphic) graphic.SetMaterialDirty(); }
        void Refresh()
        {
            if (!graphic || !adaptive || !graphic.canvas) return;
            var canvas = graphic.canvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            graphic.rectTransform.GetWorldCorners(corners);
            Vector2 low = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            Vector2 high = low;
            for (int i = 1; i < corners.Length; ++i)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
                low = Vector2.Min(low, point); high = Vector2.Max(high, point);
            }
            adaptive.SetVector(Area, new Vector4((low.x + high.x) / (2 * Mathf.Max(1, Screen.width)),
                (low.y + high.y) / (2 * Mathf.Max(1, Screen.height)), (high.x - low.x) / Mathf.Max(1, Screen.width),
                (high.y - low.y) / Mathf.Max(1, Screen.height)));
        }
        public Material GetModifiedMaterial(Material baseMaterial)
        {
            if (!isActiveAndEnabled || !graphic || !baseMaterial) return baseMaterial;
            var shader = Resources.Load<Shader>(graphic is TMP_Text or TMP_SubMeshUI ? "OisGuideText" : "OisGuideForeground");
            if (!shader || !shader.isSupported) return baseMaterial;
            if (source != baseMaterial || !adaptive)
            {
                if (adaptive) Destroy(adaptive);
                source = baseMaterial;
                adaptive = new Material(baseMaterial) { name = "OIS adaptive guide " + baseMaterial.name,
                    hideFlags = HideFlags.HideAndDontSave, shader = shader };
            }
            else { adaptive.CopyPropertiesFromMaterial(baseMaterial); adaptive.shader = shader; }
            adaptive.DisableKeyword("OUTLINE_ON"); adaptive.DisableKeyword("UNDERLAY_ON"); adaptive.DisableKeyword("UNDERLAY_INNER");
            if (adaptive.HasProperty("_OutlineWidth")) adaptive.SetFloat("_OutlineWidth", 0);
            if (adaptive.HasProperty("_OutlineSoftness")) adaptive.SetFloat("_OutlineSoftness", 0);
            if (adaptive.HasProperty("_UnderlayColor")) adaptive.SetColor("_UnderlayColor", Color.clear);
            // Preserve Core's decimal-stem strengthening without adding another contour.
            if (graphic is TMP_Text && adaptive.HasProperty("_FaceDilate"))
                adaptive.SetFloat("_FaceDilate", Mathf.Max(.08f, adaptive.GetFloat("_FaceDilate")));
            Refresh();
            return adaptive;
        }
    }
}

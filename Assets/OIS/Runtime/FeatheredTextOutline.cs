using TMPro;
using UnityEngine;

namespace Ois.RoomPreview
{
    // A dark core keeps white labels readable over light rooms; a wider soft
    // underlay feathers the outer edge without adding an opaque background.
    // Each label owns one material. Shared font assets are never modified.
    [DisallowMultipleComponent]
    internal sealed class FeatheredTextOutline : MonoBehaviour
    {
        TextMeshProUGUI target;
        Material sourceMaterial, outlineMaterial;
        internal static void Apply(TextMeshProUGUI label)
        {
            if (!label) return;
            var effect = label.GetComponent<FeatheredTextOutline>();
            if (!effect) effect = label.gameObject.AddComponent<FeatheredTextOutline>();
            effect.Configure(label);
        }

        void Configure(TextMeshProUGUI label)
        {
            if (target == label && outlineMaterial && label.fontSharedMaterial == outlineMaterial) return;
            Release();
            target = label;
            sourceMaterial = label.fontSharedMaterial;
            if (!sourceMaterial) return;
            outlineMaterial = new Material(sourceMaterial)
            {
                name = sourceMaterial.name + " (Feathered label)",
                hideFlags = HideFlags.DontSave
            };
            outlineMaterial.EnableKeyword("OUTLINE_ON");
            outlineMaterial.SetColor("_OutlineColor", new Color(.035f, .05f, .065f, .92f));
            outlineMaterial.SetFloat("_OutlineWidth", .24f);
            outlineMaterial.SetFloat("_OutlineSoftness", .08f);
            if (outlineMaterial.HasProperty("_UnderlayColor"))
            {
                outlineMaterial.EnableKeyword("UNDERLAY_ON");
                outlineMaterial.SetColor("_UnderlayColor", new Color(.035f, .05f, .065f, .42f));
                outlineMaterial.SetFloat("_UnderlayOffsetX", 0);
                outlineMaterial.SetFloat("_UnderlayOffsetY", 0);
                outlineMaterial.SetFloat("_UnderlayDilate", .06f);
                outlineMaterial.SetFloat("_UnderlaySoftness", .30f);
            }
            label.fontSharedMaterial = outlineMaterial;
            label.UpdateMeshPadding();
        }

        void OnDestroy() => Release();
        void Release()
        {
            if (target && outlineMaterial && target.fontSharedMaterial == outlineMaterial)
            {
                target.fontSharedMaterial = sourceMaterial;
                target.UpdateMeshPadding();
            }
            if (outlineMaterial)
            {
                if (Application.isPlaying) Destroy(outlineMaterial);
                else DestroyImmediate(outlineMaterial);
            }
            target = null;
            sourceMaterial = outlineMaterial = null;
        }
    }
}

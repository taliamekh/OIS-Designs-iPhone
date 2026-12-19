using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    internal enum MeasurementGuideKind
    {
        BeforeClearance, AfterClearance, FloorClearance, CeilingClearance, AlongWallClearance,
        PositiveXClearance, NegativeXClearance, PositiveZClearance, NegativeZClearance,
        RoomWidth, RoomDepth, ObjectWidth, ObjectHeight, ObjectDepth
    }

    [DisallowMultipleComponent]
    internal sealed class MeasurementGuideLabel : MonoBehaviour
    {
        internal MeasurementGuideKind Kind { get; private set; }
        internal static bool IsObjectSize(MeasurementGuideKind kind) => kind is MeasurementGuideKind.ObjectWidth or
            MeasurementGuideKind.ObjectHeight or MeasurementGuideKind.ObjectDepth;

        internal static void Configure(TMP_Text text, MeasurementGuideKind kind)
        {
            var binding = text.GetComponent<MeasurementGuideLabel>() ?? text.gameObject.AddComponent<MeasurementGuideLabel>();
            binding.Kind = kind;
            AdaptiveGuideForeground.Bind(text);
        }

        // One stroke with ordinary alpha antialiasing only. No second contour or halo.
        internal static void Stroke(VertexHelper mesh, Vector2 a, Vector2 b, Color ink, float width = 1)
        {
            int start = mesh.currentVertCount;
            MeasuredIcon.Stroke(mesh, a, b, Color.white, width);
            UIVertex vertex = default;
            for (int i = start; i < mesh.currentVertCount; ++i)
            {
                mesh.PopulateUIVertex(ref vertex, i);
                vertex.uv1 = new Vector4(a.x, a.y, b.x, b.y);
                vertex.uv2 = new Vector4(0, 0, 0, 1);
                mesh.SetUIVertex(vertex, i);
            }
        }
    }
}

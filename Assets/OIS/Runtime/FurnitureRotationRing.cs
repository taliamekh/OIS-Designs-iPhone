using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [DefaultExecutionOrder(100), RequireComponent(typeof(CanvasRenderer))]
    internal sealed class FurnitureRotationRing : MaskableGraphic
    {
        readonly RectTransform[] labels = new RectTransform[8];
        RectTransform keypad;
        Vector2 area;
        float radius;
        Transform model;
        Vector2 halfFootprint;
        Quaternion drawnRotation;
        Camera framedCamera;
        Vector3 localCenter, framedCenter;
        internal double Yaw { get; private set; }

        internal void Configure(TMP_FontAsset font, RectTransform sheet)
        {
            keypad = sheet;
            raycastTarget = false;
            AdaptiveGuideForeground.Bind(this);
            for (int i = 0; i < labels.Length; ++i)
            {
                var label = labels[i] = RoomOverlay.Child("Angle " + i * 45, transform);
                label.sizeDelta = new Vector2(44, 22);
                var text = label.gameObject.AddComponent<TextMeshProUGUI>();
                text.font = font;
                text.text = i * 45 + "°";
                text.fontSize = 14;
                text.fontStyle = FontStyles.Bold;
                text.alignment = TextAlignmentOptions.Center;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.raycastTarget = false;
                AdaptiveGuideForeground.Bind(text);
            }
            Resize();
        }

        internal void SetYaw(double degrees)
        {
            if (Yaw == degrees) return;
            Yaw = degrees;
            SetVerticesDirty();
        }

        void Resize()
        {
            var size = ((RectTransform)transform.parent).rect.size;
            if (area == size) return;
            area = size;
            bool side = size.x > size.y && size.x >= 500;
            float width = Mathf.Min(464, side ? size.x * .5f : size.x - 20);
            float height = Mathf.Max(1, Mathf.Min(353, size.y - (side ? 16 : 180)));
            keypad.anchorMin = keypad.anchorMax = side ? new Vector2(1, .5f) : new Vector2(.5f, 0);
            keypad.sizeDelta = new Vector2(width, height);
            keypad.anchoredPosition = side ? new Vector2(-10 - width / 2, 0) : new Vector2(0, 8 + height / 2);

            var reserved = side ? new Vector2(width + 12, 0) : new Vector2(0, height + 12);
            Vector2 free = size - reserved;
            radius = Mathf.Clamp(Mathf.Min(free.x, free.y) * .5f - 52, 30, 146);
            rectTransform.sizeDelta = Vector2.one * (radius * 2);
            rectTransform.anchoredPosition = new Vector2(-reserved.x, reserved.y) * .5f;
            for (int i = 0; i < labels.Length; ++i)
            {
                labels[i].gameObject.SetActive(i % 2 == 0 || radius >= 60);
                labels[i].anchoredPosition = Direction(i * 45) * (radius + 26);
            }
        }

        internal void Frame(Camera camera, Transform root, Bounds bounds)
        {
            Resize();
            // Fit the actual model, including off-centre pivots and resized items.
            float x = root.TransformVector(Vector3.right * bounds.extents.x).magnitude;
            float z = root.TransformVector(Vector3.forward * bounds.extents.z).magnitude;
            float extent = Mathf.Max(.01f, Mathf.Sqrt(x * x + z * z));
            // Leave a visible strip of floor even when a long item points at the ring.
            float fitRadius = radius - Mathf.Min(28, radius * .45f);
            float metresPerUnit = extent / fitRadius;
            float metresPerPixel = metresPerUnit / canvas.scaleFactor;
            Vector2 half = new Vector2(x, z) / metresPerUnit;
            if (model != root || halfFootprint != half || drawnRotation != root.rotation)
            {
                model = root;
                halfFootprint = half;
                SetVerticesDirty();
            }
            Vector2 shift = (Vector2)rectTransform.position - camera.pixelRect.center;
            framedCamera = camera;
            localCenter = bounds.center;
            framedCenter = root.TransformPoint(localCenter);
            var eye = framedCenter + Vector3.up * (bounds.extents.y + 6);
            eye -= new Vector3(shift.x, 0, shift.y) * metresPerPixel;
            camera.orthographic = true;
            camera.orthographicSize = camera.pixelRect.height * .5f * metresPerPixel;
            camera.transform.SetPositionAndRotation(eye, Quaternion.Euler(90, 0, 0));
        }

        void LateUpdate()
        {
            // The pose preview can rotate an off-centre pivot after the camera ran.
            if (framedCamera && model)
            {
                var delta = model.TransformPoint(localCenter) - framedCenter;
                if (delta != Vector3.zero) framedCamera.transform.position += delta;
                if (drawnRotation != model.rotation) SetVerticesDirty();
            }
            framedCamera = null;
        }

        // Furniture yaw is clockwise from world +Z, towards +X.
        static Vector2 Direction(float degrees) =>
            new(Mathf.Sin(degrees * Mathf.Deg2Rad), Mathf.Cos(degrees * Mathf.Deg2Rad));

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            for (int i = 0; i < 144; ++i)
            {
                Vector2 direction = Direction(i * 2.5f);
                MeasurementGuideLabel.Stroke(mesh, direction * radius, Direction((i + 1) * 2.5f) * radius, color, 1.5f);
                if (i % 6 == 0)
                    MeasurementGuideLabel.Stroke(mesh, direction * radius, direction * (radius + (i % 18 == 0 ? 6 : 3)), color);
            }
            if (!model) return;
            Vector2 heading = Direction((float)Yaw);
            // The preview can rotate after Frame in LateUpdate. Clip against its
            // current footprint, allowing for the shaft width and antialiasing.
            drawnRotation = model.rotation;
            var local = Quaternion.Inverse(drawnRotation) * new Vector3(heading.x, 0, heading.y);
            float rayStart = Mathf.Min((halfFootprint.x + 3) / Mathf.Max(.0001f, Mathf.Abs(local.x)),
                                       (halfFootprint.y + 3) / Mathf.Max(.0001f, Mathf.Abs(local.z)));
            float length = Mathf.Min(10, (radius - rayStart) * .5f);
            Vector2 neck = heading * (radius - length);
            Vector2 wing = new Vector2(-heading.y, heading.x) * (length * .6f);
            int shaft = mesh.currentVertCount;
            MeasurementGuideLabel.Stroke(mesh, heading * rayStart, neck, color, 3);

            // Carry the shaft's adaptive ink and sample area through the solid tip.
            UIVertex vertex = default;
            mesh.PopulateUIVertex(ref vertex, shaft);
            int tip = mesh.currentVertCount;
            vertex.position = neck - wing;
            mesh.AddVert(vertex);
            vertex.position = heading * radius;
            mesh.AddVert(vertex);
            vertex.position = neck + wing;
            mesh.AddVert(vertex);
            mesh.AddTriangle(tip, tip + 1, tip + 2);
        }
    }
}

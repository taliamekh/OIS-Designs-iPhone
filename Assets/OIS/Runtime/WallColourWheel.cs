using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class WallColourWheel : MaskableGraphic, IPointerDownHandler, IDragHandler
    {
        internal System.Action<Color> Changed;
        float hue, saturation, value;
        bool wheel;

        internal void SetColour(Color colour)
        {
            Color.RGBToHSV(colour, out hue, out saturation, out value);
            SetVerticesDirty();
        }

        public void OnPointerDown(PointerEventData data)
        {
            if (!Point(data, out var point)) return;
            wheel = point.magnitude > .68f;
            Change(point);
        }

        public void OnDrag(PointerEventData data)
        {
            if (Point(data, out var point)) Change(point);
        }

        bool Point(PointerEventData data, out Vector2 point)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position, data.pressEventCamera, out point))
                return false;
            point = (point - rectTransform.rect.center) / (Mathf.Min(rectTransform.rect.width, rectTransform.rect.height) * .5f);
            return true;
        }

        void Change(Vector2 point)
        {
            if (wheel) hue = (Mathf.Atan2(point.y, point.x) / (2 * Mathf.PI) + 1) % 1;
            else
            {
                saturation = Mathf.Clamp01(point.x + .5f);
                value = Mathf.Clamp01(point.y + .5f);
            }
            SetVerticesDirty();
            Changed?.Invoke(Color.HSVToRGB(hue, saturation, value));
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            const int count = 40;
            for (int i = 0; i < count; i++)
            {
                float a = (float)i / count, b = (float)(i + 1) / count;
                var low = Direction(a);
                var high = Direction(b);
                var c1 = Color.HSVToRGB(a, 1, 1);
                var c2 = Color.HSVToRGB(b % 1, 1, 1);
                Quad(low * .74f, low, high, high * .74f, c1, c1, c2, c2);
            }
            Quad(new(-.5f, -.5f), new(-.5f, .5f), new(.5f, .5f), new(.5f, -.5f),
                Color.black, Color.white, Color.HSVToRGB(hue, 1, 1), Color.black);
            Dot(Direction(hue) * .87f);
            Dot(new Vector2(saturation - .5f, value - .5f));

            void Dot(Vector2 p)
            {
                var r = new Vector2(.045f, .045f);
                Quad(p - r, p + new Vector2(-r.x, r.y), p + r, p + new Vector2(r.x, -r.y),
                    Color.white, Color.white, Color.white, Color.white);
            }

            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color aColour, Color bColour, Color cColour, Color dColour)
            {
                int start = mesh.currentVertCount;
                Add(a, aColour);
                Add(b, bColour);
                Add(c, cColour);
                Add(d, dColour);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }

            void Add(Vector2 position, Color colour)
            {
                var rect = rectTransform.rect;
                var vertex = UIVertex.simpleVert;
                vertex.position = rect.center + position * (Mathf.Min(rect.width, rect.height) * .48f);
                vertex.color = colour;
                mesh.AddVert(vertex);
            }

            static Vector2 Direction(float h) => new(Mathf.Cos(h * 2 * Mathf.PI), Mathf.Sin(h * 2 * Mathf.PI));
        }
    }
}

using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // Small stroke icons drawn in a 24-point view box.
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class MeasuredIcon : MaskableGraphic
    {
        internal enum Kind { Angle, Back, Settings, Close, Chevron, Down, Layout, Upload, Scan, Home, Undo, Redo,
            Save, Fit, Bench, Roller, Door, Rotate, Expand, Search, Room, Lock, Unlock, Table, Stool, Heart, Trash, Add, More, Share,
            BackChevron, Move, ScaleTriangle, Duplicate, Height, Position, Backspace, Shift, Check }
        Kind shape;
        internal Kind Shape
        {
            get => shape;
            set { if (shape == value) return; shape = value; SetVerticesDirty(); }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            switch (Shape)
            {
                case Kind.Angle:
                    Line(mesh, 19, 18, 4, 18, 16, 5);
                    Line(mesh, 11, 11, 13, 14, 14, 18);
                    break;
                case Kind.Check: Line(mesh, 5, 12, 10, 17, 20, 6); break;
                case Kind.Add: Line(mesh, 5, 12, 19, 12); Line(mesh, 12, 5, 12, 19); break;
                case Kind.Backspace:
                    Line(mesh, 9, 5, 21, 5, 21, 19, 9, 19, 2, 12, 9, 5);
                    Line(mesh, 12, 9, 18, 15); Line(mesh, 12, 15, 18, 9); break;
                case Kind.Shift:
                    Line(mesh, 3, 12, 12, 3, 21, 12, 16, 12, 16, 21, 8, 21, 8, 12, 3, 12); break;
                case Kind.ScaleTriangle:
                    // A set square, with ticks on the straight edges rather than
                    // crossing the diagonal where they merged at toolbar size.
                    Line(mesh, 4, 20, 20, 4, 20, 20, 4, 20);
                    Line(mesh, 12, 16, 16, 12, 16, 16, 12, 16);
                    Line(mesh, 9, 20, 9, 18); Line(mesh, 14, 20, 14, 18);
                    Line(mesh, 20, 9, 18, 9); Line(mesh, 20, 14, 18, 14); break;
                case Kind.Duplicate:
                    Line(mesh, 7, 3, 3, 3, 3, 17); Line(mesh, 7, 7, 21, 7, 21, 21, 7, 21, 7, 7);
                    Line(mesh, 11, 14, 17, 14); Line(mesh, 14, 11, 14, 17); break;
                case Kind.Height:
                    Line(mesh, 12, 3, 12, 21); Line(mesh, 8, 7, 12, 3, 16, 7);
                    Line(mesh, 8, 17, 12, 21, 16, 17); break;
                case Kind.Position:
                    Line(mesh, 3, 8, 21, 8); Line(mesh, 17, 4, 21, 8, 17, 12);
                    Line(mesh, 8, 3, 8, 21); Line(mesh, 4, 17, 8, 21, 12, 17);
                    Line(mesh, 15, 16, 19, 16, 19, 20, 15, 20, 15, 16); break;
                case Kind.BackChevron: Line(mesh, 14, 5, 7, 12, 14, 19); break;
                case Kind.More:
                    Line(mesh, 5, 12, 5.5f, 12); Line(mesh, 12, 12, 12.5f, 12); Line(mesh, 19, 12, 19.5f, 12);
                    break;
                case Kind.Share:
                    Line(mesh, 12, 16, 12, 3); Line(mesh, 8, 7, 12, 3, 16, 7);
                    Line(mesh, 7, 10, 4, 10, 4, 21, 20, 21, 20, 10, 17, 10);
                    break;
                case Kind.Back: Line(mesh, 11, 5, 4, 12, 11, 19); Line(mesh, 4, 12, 21, 12); break;
                case Kind.Close: Line(mesh, 6, 6, 18, 18); Line(mesh, 6, 18, 18, 6); break;
                case Kind.Chevron: Line(mesh, 9, 5, 16, 12, 9, 19); break;
                case Kind.Trash:
                    Line(mesh, 4, 6, 20, 6); Line(mesh, 9, 6, 9, 3, 15, 3, 15, 6);
                    Line(mesh, 6, 8, 7, 21, 17, 21, 18, 8);
                    Line(mesh, 10, 10, 10, 17); Line(mesh, 14, 10, 14, 17); break;
                case Kind.Heart: Line(mesh, 12, 20, 4, 12, 3, 8, 6, 5, 9, 5, 12, 8,
                    15, 5, 18, 5, 21, 8, 20, 12, 12, 20); break;
                case Kind.Down: Line(mesh, 6, 9, 12, 15, 18, 9); break;
                case Kind.Settings:
                    Line(mesh, 4, 6, 8, 6); Line(mesh, 12, 6, 20, 6); Line(mesh, 10, 3, 10, 9);
                    Line(mesh, 4, 12, 14, 12); Line(mesh, 18, 12, 20, 12); Line(mesh, 16, 9, 16, 15);
                    Line(mesh, 4, 18, 8, 18); Line(mesh, 12, 18, 20, 18); Line(mesh, 10, 15, 10, 21); break;
                case Kind.Layout:
                    Line(mesh, 3, 4, 21, 4, 21, 20, 3, 20, 3, 4); Line(mesh, 3, 9, 21, 9);
                    Line(mesh, 9, 9, 9, 20); break;
                case Kind.Room: Line(mesh, 3, 6, 21, 6, 21, 18, 3, 18, 3, 6); break;
                case Kind.Upload:
                    Line(mesh, 7, 3, 16, 3, 20, 7, 20, 21, 4, 21, 4, 3, 7, 3);
                    Line(mesh, 8, 13, 12, 9, 16, 13); Line(mesh, 12, 9, 12, 18); break;
                case Kind.Scan:
                case Kind.Fit:
                    Line(mesh, 4, 9, 4, 4, 9, 4); Line(mesh, 15, 4, 20, 4, 20, 9);
                    Line(mesh, 20, 15, 20, 20, 15, 20); Line(mesh, 9, 20, 4, 20, 4, 15);
                    if (Shape == Kind.Scan) Line(mesh, 6, 12, 18, 12);
                    break;
                case Kind.Home:
                    Line(mesh, 2, 11, 12, 3, 22, 11); Line(mesh, 5, 9, 5, 21, 10, 21, 10, 15, 15, 15, 15, 21, 19, 21, 19, 9); break;
                case Kind.Undo:
                case Kind.Redo:
                    HistoryArrow(mesh); break;
                case Kind.Save:
                    Line(mesh, 3, 3, 17, 3, 21, 7, 21, 21, 3, 21, 3, 3);
                    Line(mesh, 7, 3, 7, 9, 16, 9, 16, 3); Line(mesh, 7, 21, 7, 14, 17, 14, 17, 21); break;
                case Kind.Bench:
                    Line(mesh, 3, 14, 3, 10, 6, 9, 7, 12, 17, 12, 18, 9, 21, 10, 21, 18, 3, 18, 3, 14);
                    Line(mesh, 6, 9, 7, 5, 17, 5, 18, 9); Line(mesh, 6, 18, 6, 21); Line(mesh, 18, 18, 18, 21); break;
                case Kind.Lock:
                case Kind.Unlock:
                    Line(mesh, 5, 10, 19, 10, 19, 21, 5, 21, 5, 10);
                    Line(mesh, 12, 14, 12, 17);
                    if (Shape == Kind.Lock) Line(mesh, 8, 10, 8, 6, 10, 4, 14, 4, 16, 6, 16, 10);
                    else Line(mesh, 8, 10, 8, 6, 10, 4, 14, 4, 16, 6);
                    break;
                case Kind.Table:
                case Kind.Stool:
                    Line(mesh, 3, 7, 21, 7, 21, 10, 3, 10, 3, 7);
                    Line(mesh, 6, 10, 6, 20);
                    Line(mesh, 18, 10, 18, 20);
                    if (Shape == Kind.Table) Line(mesh, 6, 16, 18, 16);
                    break;
                case Kind.Roller:
                    Line(mesh, 3, 4, 16, 4, 16, 9, 3, 9, 3, 4); Line(mesh, 16, 6, 21, 6, 21, 13, 11, 13, 11, 21); break;
                case Kind.Door:
                    Line(mesh, 3, 20, 5, 20, 5, 3, 19, 3, 19, 20, 22, 20);
                    Line(mesh, 5, 3, 15, 6, 15, 22, 5, 20); Line(mesh, 11, 13, 12, 13); break;
                case Kind.Rotate:
                    RotationArrow(mesh); break;
                case Kind.Move:
                    Line(mesh, 12, 3, 12, 21); Line(mesh, 3, 12, 21, 12);
                    Line(mesh, 9, 6, 12, 3, 15, 6); Line(mesh, 9, 18, 12, 21, 15, 18);
                    Line(mesh, 6, 9, 3, 12, 6, 15); Line(mesh, 18, 9, 21, 12, 18, 15); break;
                case Kind.Expand:
                    Line(mesh, 3, 9, 3, 3, 9, 3); Line(mesh, 15, 21, 21, 21, 21, 15);
                    Line(mesh, 3, 3, 9, 9); Line(mesh, 21, 21, 15, 15); break;
                case Kind.Search:
                    Line(mesh, 14, 4, 8, 3, 4, 7, 4, 13, 8, 17, 14, 16, 17, 12, 17, 7, 14, 4);
                    Line(mesh, 16, 16, 21, 21); break;
            }
        }

        void HistoryArrow(VertexHelper mesh)
        {
            // A continuous vector curve, tessellated at the current canvas
            // resolution rather than a small raster or a font-dependent glyph.
            Line(mesh, 8, 4, 3.5f, 8.5f, 8, 13);
            Line(mesh, 3.5f, 8.5f, 13, 8.5f);
            const int segments = 24;
            var points = new float[(segments + 1) * 2];
            var a = new Vector2(13, 8.5f); var b = new Vector2(24, 8.5f);
            var c = new Vector2(22, 21); var d = new Vector2(11, 20);
            for (int i = 0; i <= segments; i++)
            {
                float t = (float)i / segments, u = 1 - t;
                Vector2 p = u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
                points[2 * i] = p.x; points[2 * i + 1] = p.y;
            }
            Line(mesh, points);
        }

        void RotationArrow(VertexHelper mesh)
        {
            const int segments = 32;
            const float start = 40, sweep = 285, radius = 7.5f;
            var points = new float[(segments + 1) * 2];
            for (int i = 0; i <= segments; i++)
            {
                float angle = (start + i * sweep / segments) * Mathf.Deg2Rad;
                points[i * 2] = 12 + radius * Mathf.Cos(angle);
                points[i * 2 + 1] = 12 + radius * Mathf.Sin(angle);
            }
            Line(mesh, points);
            // The head meets the actual arc endpoint and follows its tangent.
            // The previous detached chevron read as an unrelated second mark.
            float end = (start + sweep) * Mathf.Deg2Rad;
            var tip = new Vector2(points[segments * 2], points[segments * 2 + 1]);
            var tangent = new Vector2(-Mathf.Sin(end), Mathf.Cos(end));
            var normal = new Vector2(-tangent.y, tangent.x);
            var first = tip - tangent * 4 + normal * 2.7f;
            var last = tip - tangent * 4 - normal * 2.7f;
            Line(mesh, first.x, first.y, tip.x, tip.y, last.x, last.y);
        }

        void Line(VertexHelper mesh, params float[] points)
        {
            var rect = GetPixelAdjustedRect();
            float scale = Mathf.Min(rect.width, rect.height) / 24;
            bool resolved = Shape is Kind.Undo or Kind.Redo or Kind.Backspace or Kind.Shift;
            float pixelsPerPoint = canvas ? Mathf.Max(.01f, canvas.scaleFactor) : 1;
            float width = resolved ? Mathf.Max(1, Mathf.Round(1.9f * scale * pixelsPerPoint)) / pixelsPerPoint : 1.7f * scale;
            float fringe = resolved ? .75f / pixelsPerPoint : .6f;
            Vector2 p = Position(points[0], points[1]);
            for (int i = 2; i < points.Length; i += 2)
            {
                Vector2 q = Position(points[i], points[i + 1]);
                // Retain the established square caps: very short strokes such as
                // the More dots must not collapse below a pixel after projection.
                var cap = (q - p).normalized * width * .5f;
                Stroke(mesh, p - cap, q + cap, color, width, fringe);
                p = q;
            }
            Vector2 Position(float x, float y) =>
                rect.center + scale * new Vector2(Shape == Kind.Redo ? 12 - x : x - 12, 12 - y);
        }

        internal static void Stroke(VertexHelper mesh, Vector2 a, Vector2 b, Color ink, float width, float fringe = .6f)
        {
            var along = (b - a).normalized;
            var normal = new Vector2(-along.y, along.x);
            float half = width * .5f;
            Quad(a - normal * half, b - normal * half, b + normal * half, a + normal * half, ink, ink);
            var transparent = new Color(ink.r, ink.g, ink.b, 0);
            Quad(a - normal * (half + fringe), b - normal * (half + fringe), b - normal * half, a - normal * half, transparent, ink);
            Quad(a + normal * half, b + normal * half, b + normal * (half + fringe), a + normal * (half + fringe), ink, transparent);
            void Quad(Vector2 p, Vector2 q, Vector2 r, Vector2 s, Color outer, Color inner)
            {
                int start = mesh.currentVertCount;
                mesh.AddVert(p, outer, Vector2.zero); mesh.AddVert(q, outer, Vector2.zero);
                mesh.AddVert(r, inner, Vector2.zero); mesh.AddVert(s, inner, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }
}

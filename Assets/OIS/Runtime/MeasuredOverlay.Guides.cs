using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        static readonly string[] DrawingSteps =
        {
            "Tap Draw, then tap the grid.",
            "Drag from the point to draw a wall.",
            "Tap two endpoints to join them.",
            "Tap Anchor, then tap a wall and slide the anchor.",
            "Close the shape, then tap Finish outline."
        };

        internal static string DrawGuideKey => PhoneLayout.DemoStorage ? "Ois.Demo.DrawGuide" : "Ois.DrawGuide";

        RectTransform guideCard;
        int guideIndex = -1;

        void SetUpGuide(bool entering)
        {
            guideCard = null;
            if (page != Page.Draw)
            {
                guideIndex = -1;
                return;
            }

            var info = Right(layout.Find("App header"), "Guide info", 12, 11, 44, 44);
            Control(info, () => RenderGuide(-2), bare: true);
            var disc = Left(info, "Info circle", 9, 9, 26, 26);
            MeasuredDisc.Add(disc, Surface).Keyline = Ink;
            Label(disc, "i", 0, 26, 16, Ink, true, center: true);

            if (entering)
            {
                string key = DrawGuideKey;
                guideIndex = PlayerPrefs.GetInt(key) == 0 ? 0 : -1;
                if (guideIndex == 0)
                {
                    PlayerPrefs.SetInt(key, 1);
                    PlayerPrefs.Save();
                }
            }
            RenderGuide(guideIndex);
        }

        void RenderGuide(int index)
        {
            Clear(guideCard);
            guideCard = null;
            guideIndex = index;
            if (index == -1) return;
            bool replay = index == -2;
            guideCard = Top(layout, "Feature guide", HeaderHeight + FloatMargin + 6, replay ? 94 : 146, FloatMargin + 50);
            Border(guideCard, Surface, true);
            if (replay)
            {
                Label(guideCard, "Watch the guide again?", 3, 38, 15, Ink, true, center: true);
                ActionAt(guideCard, "No", 42, () => RenderGuide(-1), 0, .5f);
                ActionAt(guideCard, "Yes", 42, () => RenderGuide(0), .5f, 1, true);
                return;
            }

            var steps = DrawingSteps;
            var demo = Top(guideCard, "Guide animation", 5, 46).gameObject.AddComponent<GuideMotion>();
            demo.Configure(index, Ink, Accent);
            Label(Span(guideCard, "Instruction", 8, 8), steps[index], 51, 40, 13, Ink, center: true);
            ActionAt(guideCard, "Cancel", 94, () => RenderGuide(-1), 0, .5f);
            bool last = index + 1 == steps.Length;
            ActionAt(guideCard, last ? "Done" : "Next step", 94,
                () => RenderGuide(last ? -1 : index + 1), .5f, 1, true);
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class GuideMotion : MaskableGraphic
    {
        int step;
        Color ink, accent;
        float start;

        internal void Configure(int index, Color line, Color point)
        {
            raycastTarget = false;
            step = index;
            ink = line;
            accent = point;
            start = Time.unscaledTime;
        }

        void Update() => SetVerticesDirty();

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float t = Mathf.Repeat((Time.unscaledTime - start) / 2.4f, 1);
            float progress = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.17f, .78f, t));
            var a = new Vector2(-26, -14);
            var b = new Vector2(26, -14);
            var c = new Vector2(26, 14);
            var d = new Vector2(-26, 14);
            var centre = rectTransform.rect.center;
            void Line(Vector2 from, Vector2 to, Color color, float width = 2)
            {
                var n = Vector2.Perpendicular((to - from).normalized) * (width / 2);
                int i = mesh.currentVertCount;
                mesh.AddVert(centre + from - n, color, Vector2.zero);
                mesh.AddVert(centre + from + n, color, Vector2.zero);
                mesh.AddVert(centre + to + n, color, Vector2.zero);
                mesh.AddVert(centre + to - n, color, Vector2.zero);
                mesh.AddTriangle(i, i+1, i+2);
                mesh.AddTriangle(i, i+2, i+3);
            }
            void Dot(Vector2 pos, float radius, Color color)
            {
                int i = mesh.currentVertCount;
                mesh.AddVert(centre + pos, color, Vector2.zero);
                for (int j = 0; j <= 20; j++)
                {
                    float angle = -j * Mathf.PI / 10;
                    mesh.AddVert(centre + pos + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, color, Vector2.zero);
                    if (j > 0) mesh.AddTriangle(i, i+j, i+j+1);
                }
            }
            void Touch(Vector2 pos)
            {
                float pulse = Mathf.Repeat(t * 2, 1);
                Dot(pos, 5 + 4 * pulse, new Color(accent.r, accent.g, accent.b, .36f * (1 - pulse)));
                Dot(pos, 4, accent);
            }

            if (step == 4)
            {
                Line(a, b, ink); Line(b, c, ink); Line(c, d, ink);
                var point = Vector2.Lerp(d, a, progress);
                Line(d, point, accent); Dot(a, 3, ink); Touch(point);
            }
            else
            {
                a.y = b.y = 0;
                if (step == 0)
                {
                    for (int i = -1; i <= 1; i++)
                    {
                        Line(new(-25, i * 14), new(25, i * 14), new Color(ink.r, ink.g, ink.b, .18f), 1);
                        Line(new(i * 17, -20), new(i * 17, 20), new Color(ink.r, ink.g, ink.b, .18f), 1);
                    }
                    Touch(Vector2.zero);
                }
                if (step == 1) { var point = Vector2.Lerp(a, b, progress); Line(a, point, ink); Dot(a, 3, ink); Touch(point); }
                if (step == 2)
                {
                    Dot(a, 3, ink); Dot(b, 3, ink);
                    if (t > .5f) Line(a, b, ink);
                    Touch(t < .5f ? a : b);
                }
                if (step == 3)
                {
                    Line(a, b, ink); Dot(a, 3, ink); Dot(b, 3, ink);
                    Touch(Vector2.Lerp(a, b, .28f + progress * .44f));
                }
            }
        }
    }
}

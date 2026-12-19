using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    internal static class PlanGrid
    {
        // Pair crossings separately for each polygon. A scan line across a U can
        // enter the room twice, with a visible stretch of grid between the arms.
        internal static void Draw(VertexHelper mesh, Rect clip, Vector2 origin, float spacing, Color ink, Vector2[][] rooms)
        {
            if (spacing < 1 || ink.a <= 0) return;
            var crossings = new List<float>();
            var covered = new List<(float start, float end)>();
            for (float x = clip.xMin + Mathf.Repeat(origin.x - clip.xMin, spacing); x < clip.xMax; x += spacing)
                Scan(x, clip.yMin, clip.yMax, true);
            for (float y = clip.yMin + Mathf.Repeat(origin.y - clip.yMin, spacing); y < clip.yMax; y += spacing)
                Scan(y, clip.xMin, clip.xMax, false);

            void Scan(float at, float min, float max, bool vertical)
            {
                covered.Clear();
                foreach (var room in rooms)
                {
                    crossings.Clear();
                    for (int i = 0; i < room.Length; i++)
                    {
                        var a = room[i];
                        var b = room[(i + 1) % room.Length];
                        float from = vertical ? a.x : a.y;
                        float to = vertical ? b.x : b.y;
                        if ((from > at) == (to > at)) continue;
                        crossings.Add(Mathf.Lerp(vertical ? a.y : a.x, vertical ? b.y : b.x, (at - from) / (to - from)));
                    }
                    crossings.Sort();
                    for (int i = 0; i + 1 < crossings.Count; i += 2)
                        covered.Add((Mathf.Clamp(crossings[i], min, max), Mathf.Clamp(crossings[i + 1], min, max)));
                }
                covered.Sort();
                float previous = min;
                foreach (var (start, end) in covered)
                {
                    if (start > previous) Stroke(previous, start);
                    previous = Mathf.Max(previous, end);
                }
                if (previous < max) Stroke(previous, max);

                void Stroke(float start, float end)
                {
                    var a = vertical ? new Vector2(at, start) : new Vector2(start, at);
                    var b = vertical ? new Vector2(at, end) : new Vector2(end, at);
                    var half = vertical ? new Vector2(.5f, 0) : new Vector2(0, -.5f);
                    int index = mesh.currentVertCount;
                    mesh.AddVert(a - half, ink, Vector2.zero);
                    mesh.AddVert(b - half, ink, Vector2.zero);
                    mesh.AddVert(b + half, ink, Vector2.zero);
                    mesh.AddVert(a + half, ink, Vector2.zero);
                    mesh.AddTriangle(index, index + 1, index + 2);
                    mesh.AddTriangle(index, index + 2, index + 3);
                }
            }
        }
    }
}

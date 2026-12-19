using Ois.Rooms;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    // A top-down material sample uses the same board layout and grain axes as the room.
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class FloorSwatch : MaskableGraphic
    {
        Texture texture;
        FloorFinish finish;
        public override Texture mainTexture => texture ? texture : s_WhiteTexture;

        internal void Configure(FloorFinish selected, Texture source)
        {
            finish = selected;
            texture = source;
            raycastTarget = false;
            SetAllDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var rect = GetPixelAdjustedRect();
            var loop = new[] { new PlanPoint(0, 0), new PlanPoint(1.8, 0), new PlanPoint(1.8, 1.0), new PlanPoint(0, 1.0) };
            // Match DrawFloor's material repeat, grain rotation and physical board
            // dimensions rather than stretching a generic thumbnail over the tile.
            bool oak = finish is FloorFinish.WhiteOak or FloorFinish.Herringbone or FloorFinish.Ash;
            foreach (var piece in FloorBoards.Clip(loop, finish, SurfaceLibrary.Repeat(finish), 0, .009))
            {
                int start = vh.currentVertCount;
                foreach (var p in piece.Polygon)
                {
                    var grain = piece.AlongGrain(p) * (oak ? 2 : 1);
                    float u = (piece.Seed & 1023) / 1024f, v = ((piece.Seed >> 10) & 1023) / 1024f;
                    var uv = oak ? new Vector2((float)-grain.Z + u, (float)grain.X + v)
                        : new Vector2((float)grain.X + u, (float)grain.Z + v);
                    vh.AddVert(new Vector3(rect.xMin + (float)(p.X / 1.8) * rect.width,
                        rect.yMin + (float)p.Z * rect.height, 0), Color.white * (1 + ((int)(piece.Seed % 5) - 2) * .018f), uv);
                }
                for (int i = 1; i + 1 < piece.Polygon.Length; i++) vh.AddTriangle(start, start + i, start + i + 1);
            }
        }
    }
}

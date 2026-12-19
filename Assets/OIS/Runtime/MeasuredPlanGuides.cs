using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class MeasuredPlanGuides : MaskableGraphic
    {
        Rect room, drawnArea;
        float step;
        PlanRoom projectedRoom;
        readonly Vector2[][] outlines = new Vector2[1][];
        Color guide;

        internal void Configure(TMP_FontAsset font)
        {
            raycastTarget = false;
            AdaptiveGuideForeground.Bind(this);
        }

        internal void Show(Camera camera, PlanRoom roomState, MeasurementUnit unit, Color ink, Color grid, Vector3 floorOffset = default)
        {
            var state = roomState.Interior;
            var center = floorOffset + MeasuredGeometry.World(roomState.Center);
            Vector3 half = new((float)state.Width / 2, 0, (float)state.Depth / 2);
            Vector2 low = Project(camera, center - half), high = Project(camera, center + half);
            if (low.x >= high.x || low.y >= high.y) return;
            var next = Rect.MinMaxRect(low.x, low.y, high.x, high.y);
            if (projectedRoom != roomState || next != room || drawnArea != rectTransform.rect || guide != ink || color != grid)
            {
                room = next;
                drawnArea = rectTransform.rect;
                float pixelsPerMetre = room.width / (float)state.Width;
                step = Mathf.Max(9, pixelsPerMetre * .20f);
                projectedRoom = roomState;
                var outer = PlanGeometry.Offset(roomState.Inside(), -RoomState.WallThickness);
                outlines[0] = System.Array.ConvertAll(outer, p => Project(camera, floorOffset + MeasuredGeometry.World(p)));
                guide = ink;
                color = grid;
                SetVerticesDirty();
            }
        }

        Vector2 Project(Camera camera, Vector3 point)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, camera.WorldToScreenPoint(point), null, out var local);
            return local;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (step < 1) return;
            var clip = drawnArea;
            var grid = color;
            grid.a = .55f;
            PlanGrid.Draw(mesh, clip, room.min, step, grid, outlines);
        }
    }
}

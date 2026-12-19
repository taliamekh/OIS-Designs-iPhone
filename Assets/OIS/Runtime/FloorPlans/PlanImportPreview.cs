using System;
using System.Collections.Generic;
using Ois.RecognitionFloor;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class PlanImportPreview : MaskableGraphic, IPointerDownHandler, IPointerUpHandler,
        IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        Texture2D raster;
        RawImage image;
        float zoom = 1;
        Vector2 pan;
        IReadOnlyList<PlanPixel> marks = Array.Empty<PlanPixel>();
        PlanImportPage page;
        bool sourceMode, closeMarks, scrollDrag, suppressClick, waitForRelease;
        readonly Dictionary<int, Vector2> pointers = new(2);
        Rect picture;
        Action<PlanPixel, double> tapped;
        ScrollRect parentScroll;
        Color line;
        PlanRecognitionReview suggestion;
        int openingFocus = -1;
        internal PlanDimensions Dimensions { get; set; }

        internal void Configure(Texture2D texture, PlanImportPage current, bool source, ScrollRect scroll, Color ink,
            Action<PlanPixel, double> tap)
        {
            (raster, page, sourceMode, parentScroll, line, tapped) = (texture, current, source, scroll, ink, tap);
            var child = RoomOverlay.Child("Page raster", transform.parent);
            child.SetAsFirstSibling();
            image = child.gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            Fit();
        }

        internal void Marks(IReadOnlyList<PlanPixel> values, bool closed = false)
        {
            marks = values;
            closeMarks = closed;
            SetVerticesDirty();
        }

        internal void Suggestion(PlanRecognitionReview value, int focus)
        {
            suggestion = value;
            openingFocus = focus;
            SetVerticesDirty();
        }

        internal void Zoom(float next)
        {
            Restore(next, next <= 1 ? Vector2.zero : pan);
        }

        internal (float scale, Vector2 pan) Viewport => (zoom, pan);

        internal void Restore(float next, Vector2 offset)
        {
            zoom = Mathf.Clamp(next, 1, 4);
            pan = offset;
            if (zoom == 1) pan = Vector2.zero;
            Fit();
        }

        void LateUpdate() => Fit();

        void Fit()
        {
            if (!raster || !image) return;
            Rect rect = rectTransform.rect;
            if (rect.width <= 0 || rect.height <= 0) return;
            float factor = Mathf.Min(rect.width / raster.width, rect.height / raster.height) * zoom;
            Vector2 size = new(raster.width * factor, raster.height * factor);
            Vector2 limit = Vector2.Max((size - rect.size) / 2, Vector2.zero);
            pan = new Vector2(Mathf.Clamp(pan.x, -limit.x, limit.x), Mathf.Clamp(pan.y, -limit.y, limit.y));
            var next = new Rect(rect.center + pan - size / 2, size);
            if (next == picture) return;
            picture = next;
            var child = image.rectTransform;
            child.anchorMin = child.anchorMax = new Vector2(.5f, .5f);
            child.sizeDelta = size;
            child.anchoredPosition = pan;
            SetVerticesDirty();
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            if (pointers.Count == 0) suppressClick = waitForRelease = false;
            pointers[e.pointerId] = e.position;
            if (pointers.Count <= 1) return;
            suppressClick = true;
            if (scrollDrag) EndScroll(e);
            if (parentScroll) parentScroll.StopMovement();
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            if (pointers.Remove(e.pointerId) && suppressClick) waitForRelease = true;
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left || suppressClick || tapped == null ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position, e.pressEventCamera, out var p) ||
                !picture.Contains(p)) return;
            tapped(new PlanPixel((p.x - picture.xMin) * raster.width / picture.width,
                (picture.yMax - p.y) * raster.height / picture.height), raster.width / (double)picture.width);
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left || suppressClick || zoom > 1 || !parentScroll) return;
            scrollDrag = true;
            parentScroll.OnBeginDrag(e);
        }

        public void OnDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left || !pointers.TryGetValue(e.pointerId, out var previous)) return;
            pointers[e.pointerId] = e.position;
            if (suppressClick)
            {
                // Both touches must begin on the plan. Once one lifts, ignore movement until both lift.
                if (waitForRelease || pointers.Count != 2) return;
                foreach (var other in pointers)
                    if (other.Key != e.pointerId) { Pinch(previous, e.position, other.Value, e.pressEventCamera); break; }
                return;
            }
            if (zoom <= 1)
            {
                if (scrollDrag && parentScroll) parentScroll.OnDrag(e);
                return;
            }
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position, e.pressEventCamera, out var to) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position - e.delta, e.pressEventCamera, out var from))
                return;
            pan += to - from;
            Fit();
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left && scrollDrag) EndScroll(e);
        }

        void EndScroll(PointerEventData e)
        {
            scrollDrag = false;
            if (parentScroll) parentScroll.OnEndDrag(e);
        }

        void Pinch(Vector2 from, Vector2 to, Vector2 other, Camera eventCamera)
        {
            float before = Vector2.Distance(from, other);
            if (before < 1 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,
                    (from + other) * .5f, eventCamera, out var oldCenter) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,
                    (to + other) * .5f, eventCamera, out var newCenter)) return;
            float next = Mathf.Clamp(zoom * Vector2.Distance(to, other) / before, 1, 4);
            var anchor = oldCenter - rectTransform.rect.center - pan;
            Restore(next, newCenter - rectTransform.rect.center - anchor * (next / zoom));
        }

        Vector2 Place(PlanPixel pixel) => new(
            picture.xMin + (float)(picture.width * pixel.X / raster.width),
            picture.yMax - (float)(picture.height * pixel.Y / raster.height));

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!raster) return;
            if (!sourceMode)
            {
                var doorInk = new Color(.07f, .43f, .25f, .98f);
                var windowInk = new Color(.09f, .35f, .78f, .98f);
                if (suggestion != null)
                {
                    foreach (var wall in suggestion.Result.Walls)
                        Stroke(Place(suggestion.ToPixel(wall.Start)), Place(suggestion.ToPixel(wall.End)), 3, line);
                    for (int i = 0; i < suggestion.Result.Openings.Count; i++)
                    {
                        var opening = suggestion.Result.Openings[i];
                        var choice = suggestion.Choice(i);
                        var color = choice switch
                        {
                            OpeningDecision.Doorway => doorInk,
                            OpeningDecision.Window => windowInk,
                            OpeningDecision.Omit => new Color(.35f, .36f, .39f, .75f),
                            _ => new Color(.83f, .33f, .06f, 1)
                        };
                        var a = Place(suggestion.ToPixel(opening.Start));
                        var b = Place(suggestion.ToPixel(opening.End));
                        if (i == openingFocus) { Dot(a, 5, color); Dot(b, 5, color); }
                        Stroke(a, b, i == openingFocus ? 6 : 4, color);
                    }
                }
                foreach (var room in page.Rooms)
                {
                    var loop = Array.ConvertAll(room.Reference(), point => Place(page.Transform.ToPixel(point)));
                    for (int i = 0; i < loop.Length; i++) Stroke(loop[i], loop[(i + 1) % loop.Length], 3, line);
                }
                if (page.Openings.Count > 0)
                    foreach (var wall in page.EditableFloor().Walls())
                    foreach (var cut in wall.Cuts)
                        Stroke(Place(page.Transform.ToPixel(cut.Point(cut.Start))), Place(page.Transform.ToPixel(cut.Point(cut.End))),
                            4, cut.Opening.Kind == OpeningKind.Window ? windowInk : doorInk);
                var draft = page.Draft;
                for (int i = 0; i < draft.Count; i++)
                {
                    var a = Place(page.Transform.ToPixel(draft[i]));
                    Dot(a, 4, line);
                    if (i > 0) Stroke(Place(page.Transform.ToPixel(draft[i - 1])), a, 2, line);
                }
                if (Dimensions != null)
                {
                    foreach (var span in new[] { Dimensions.Horizontal, Dimensions.Vertical })
                    {
                        var start = Place(span.A);
                        var end = Place(span.B);
                        Stroke(start, end, 2, line);
                        Dot(start, 4, line);
                        Dot(end, 4, line);
                    }
                }
                if (page.Transform.MetresPerPixel > 0)
                {
                    var a = Place(page.Primary.A);
                    var b = Place(page.Primary.B);
                    var scaleInk = new Color(.09f, .39f, .68f, .9f);
                    Stroke(a, b, 1.5f, scaleInk);
                    Dot(a, 3, scaleInk);
                    Dot(b, 3, scaleInk);
                    if (page.Check.Metres > 0)
                        Stroke(Place(page.Check.A), Place(page.Check.B), 2, page.Verified ? new Color(.1f, .49f, .27f, 1) : Color.red);
                    var origin = Place(page.Transform.Origin);
                    Stroke(origin + Vector2.left * 5, origin + Vector2.right * 5, 1.5f, scaleInk);
                    Stroke(origin + Vector2.down * 5, origin + Vector2.up * 5, 1.5f, scaleInk);
                }
            }
            for (int i = 0; i < marks.Count; i++)
            {
                var point = Place(marks[i]);
                Dot(point, 4, line);
                if (i > 0) Stroke(Place(marks[i - 1]), point, 2, line);
            }
            if (closeMarks && marks.Count == 4) Stroke(Place(marks[3]), Place(marks[0]), 2, line);

            void Dot(Vector2 p, float radius, Color ink) => Quad(p + new Vector2(-radius, -radius),
                p + new Vector2(-radius, radius), p + new Vector2(radius, radius), p + new Vector2(radius, -radius), ink);

            void Stroke(Vector2 a, Vector2 b, float width, Color ink)
            {
                var axis = (b - a).normalized;
                var normal = new Vector2(-axis.y, axis.x) * (width * .5f);
                Quad(a - normal, a + normal, b + normal, b - normal, ink);
            }

            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ink)
            {
                int start = mesh.currentVertCount;
                mesh.AddVert(a, ink, Vector2.zero);
                mesh.AddVert(b, ink, Vector2.zero);
                mesh.AddVert(c, ink, Vector2.zero);
                mesh.AddVert(d, ink, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }
}

#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms.Scanning;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ois.RoomPreview.Scanning
{
    // The desktop camera looks into an open-sided room. Pointer rays stand in for
    // the camera's centre ray. World units, constraints and capture schema match iOS.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class ScanSimulator : MaskableGraphic, IPointerClickHandler, IDragHandler,
        IBeginDragHandler, IEndDragHandler
    {
        internal const float Ceiling = 2.65f;
        internal static readonly Vector3[] Room = {
            new(-1.8f,0,3), new(1.8f,0,3), new(1.8f,0,0), new(-1.8f,0,0)
        };
        readonly List<Vector3> points = new();
        readonly Stack<(Vector3[],float,bool)> past = new(), future = new();
        internal Action Changed;
        internal IReadOnlyList<Vector3> Points => points;
        internal bool Closed { get; private set; }
        internal bool Square { get; private set; }
        internal bool Editing => editingHeight || moving >= 0;
        bool editingHeight;
        internal bool AimingTop => points.Count > 0 && (height == 0 || editingHeight);
        internal bool Crosshair => height > 0 && !Editing && !Closed;
        internal bool CanUndo => past.Count > 0 && !Editing;
        internal bool CanRedo => future.Count > 0 && !Editing;
        // Point maps a hit anywhere on the first vertical to its exact base.
        bool TargetsFirst => Crosshair && points.Count >= 3 && raw == points[0];
        bool BlockedTurn => TargetsFirst && Square &&
            Mathf.Abs(Vector3.Dot((points[^1]-points[^2]).normalized,(points[0]-points[^1]).normalized)) > .0001f;
        internal bool Snapped => TargetsFirst && !BlockedTurn;
        internal float PreviewHeight => AimingTop ? raw.y-points[0].y : height;
        internal bool Ready => Message == null && (!Closed || Editing) &&
            (points.Count > 0 || Offset < 1.35f) && (!AimingTop || PreviewHeight is >= 2.2f and <= 5f);
        internal string Message { get; private set; }
        internal float Offset { get; private set; }
        float height;
        int moving = -1;
        Vector3 raw = Room[0];
        Vector2 dragOffset;
        internal Vector3 Aim
        {
            get
            {
                if (AimingTop || moving >= 0) return raw;
                if (Snapped) return points[0];
                if (!Square || points.Count < 2) return raw;
                var last = points[^1];
                var normal = Vector3.Cross(Vector3.up,(last-points[^2]).normalized);
                float run = Vector3.Dot(raw-last,normal);
                float close = Vector3.Dot(points[0]-last,normal);
                if (points.Count >= 3 && Mathf.Abs(run-close) < .08f) run = close;
                return last + normal * run;
            }
        }
        internal void AimAt(Vector3 value)
        {
            if (AimingTop) raw = new Vector3(points[0].x,value.y,points[0].z);
            else raw = new Vector3(value.x,points.Count == 0 ? Offset : points[0].y,value.z);
            UpdateView();
        }
        internal void Level(float delta)
        {
            if (points.Count != 0 || !float.IsFinite(delta)) return;
            Offset += delta;
            AimAt(raw);
        }
        void UpdateView(string warning = null)
        {
            Message = BlockedTurn ? "Align the last corner or switch to Free to close." : warning;
            SetVerticesDirty();
            Changed?.Invoke();
        }
        internal void Toggle() { if (!Crosshair) return; Square = !Square; UpdateView(); }
        internal void EditHeight()
        {
            if (height == 0 || Editing) return;
            editingHeight = true;
            NextTarget();
        }
        internal void CancelEdit()
        {
            moving = -1;
            editingHeight = false;
            NextTarget();
        }
        internal void Restart()
        {
            points.Clear(); past.Clear(); future.Clear();
            height = Offset = 0;
            Closed = Square = editingHeight = false;
            moving = -1;
            NextTarget();
        }
        void NextTarget()
        {
            if (AimingTop) AimAt(Vector3.up * (height > 0 ? points[0].y + height : Ceiling));
            else if (points.Count >= Room.Length) AimAt(points[0]);
            else AimAt(Room[points.Count]);
        }
        (Vector3[],float,bool) Snapshot() => (points.ToArray(),height,Closed);
        internal void History(bool undo)
        {
            var from = undo ? past : future;
            if (Editing || from.Count == 0) return;
            (undo ? future : past).Push(Snapshot());
            var (items,h,closed) = from.Pop();
            points.Clear(); points.AddRange(items);
            height = h; Closed = closed;
            Offset = points.Count > 0 ? points[0].y : 0;
            NextTarget();
        }
        internal void PlacePoint()
        {
            if (!Ready) return;
            var p = Aim;
            var before = Snapshot();
            if (AimingTop)
            {
                height = PreviewHeight;
                editingHeight = false;
            }
            else if (moving >= 0)
            {
                points[moving] = p;
            }
            else if (Snapped)
            {
                Closed = true;
            }
            else
            {
                if (points.Count >= 32) { UpdateView("Corner limit reached. Close the room or undo."); return; }
                points.Add(p);
            }
            string error = ValidateTrace();
            if (error != null)
            {
                points.Clear(); points.AddRange(before.Item1);
                height = before.Item2; Closed = before.Item3;
                UpdateView(error); return;
            }
            moving = -1;
            past.Push(before); future.Clear();
            NextTarget();
        }
        string ValidateTrace()
        {
            if (Closed)
            {
                if (Vector3.Distance(points[0],points[^1]) < .15f) return "Move the lines farther apart.";
                return ScanGeometry.TryProcess(RawCapture(),out _,out var error) ? null : error;
            }
            for (int i = 1; i < points.Count; ++i)
            {
                var a = points[i-1]; var b = points[i];
                if (Vector3.Distance(a,b) < .15f) return "Move the lines farther apart.";
                for (int j = 1; j < i-1; ++j)
                {
                    var c = points[j-1]; var d = points[j];
                    if (Side(a,b,c)*Side(a,b,d) <= 0 && Side(c,d,a)*Side(c,d,b) <= 0 &&
                        Overlap(a.x,b.x,c.x,d.x) && Overlap(a.z,b.z,c.z,d.z))
                        return "Keep walls from crossing or touching.";
                }
            }
            return null;
            static float Side(Vector3 a,Vector3 b,Vector3 c) => Vector3.Cross(b-a,c-a).y;
            static bool Overlap(float a,float b,float c,float d) =>
                Mathf.Max(Mathf.Min(a,b),Mathf.Min(c,d)) <= Mathf.Min(Mathf.Max(a,b),Mathf.Max(c,d));
        }
        internal string AcceptCapture()
        {
            if (Editing) throw new InvalidOperationException("Confirm or cancel the edit first.");
            var capture=RawCapture();
            capture.Reviewed=new ScanReview {
                Accepted=true,Method="capture-review",Height=capture.Raw.Height,
                Corners=capture.Raw.Corners,Walls=capture.Raw.Walls
            };
            return ScanCaptureJson.Write(capture);
        }
        ScanCapture RawCapture()
        {
            if (!Closed) throw new InvalidOperationException("Close the room first.");
            var corners = points.Select((p,i) => new ScanCorner { Id="c"+i,X=p.x,Y=p.y,Z=-p.z }).ToArray();
            var walls = corners.Select((c,i) => new ScanWall { Id="w"+i,StartCornerId=c.Id,
                EndCornerId=corners[(i+1)%corners.Length].Id }).ToArray();
            return new ScanCapture {
                SchemaVersion=ScanCapture.CurrentVersion,SessionId=Guid.NewGuid().ToString("N"),CaptureId=Guid.NewGuid().ToString("N"),
                SourceRevision="unity-simulator",Units="m",CoordinateSystem="arkit-gravity-right-handed",
                BoundaryKind="clear-interior",ScaleStatus="unverified",Origin=new ScanPosition { X=corners[0].X,Y=corners[0].Y,Z=corners[0].Z },
                Raw=new ScanOutline { Height=height,Corners=corners,Walls=walls }
            };
        }

        // Reserve the navigation, guide and dock before fitting the open side of the room.
        float Lens => Mathf.Max(1,Mathf.Min((rectTransform.rect.width-30)*1.10f,
            (rectTransform.rect.height-234)*1.55f));
        Vector2 Horizon => rectTransform.rect.center - Vector2.up*14;
        internal Vector2 Project(Vector3 p) => Horizon + new Vector2(p.x,p.y-1.4f) * (Lens/(4.6f+p.z));
        void Point(PointerEventData e)
        {
            if (Closed && !Editing || e.button != PointerEventData.InputButton.Left) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,e.position,e.pressEventCamera,out var pos)
                || !rectTransform.rect.Contains(pos)) return;
            pos += dragOffset;
            var ray = (pos - Horizon) / Lens;
            if (AimingTop)
            {
                float y = 1.4f + ray.y * (4.6f + points[0].z);
                if (Mathf.Abs(Project(points[0]+Vector3.up*(Ceiling-points[0].y)).y-pos.y)<7) y=Ceiling;
                AimAt(Vector3.up*y);
                return;
            }
            if (points.Count >= 3 && moving < 0 && NearLine(pos,0)) { AimAt(points[0]); return; }
            float plane = points.Count == 0 ? Offset : points[0].y;
            foreach (var c in Room)
                if (Vector2.Distance(Project(c+Vector3.up*plane),pos)<10) { AimAt(c); return; }
            if (ray.y >= -.035f) { UpdateView("Aim at the floor."); return; }
            float depth = (plane - 1.4f) / ray.y;
            if (depth < 1 || depth > 30) { UpdateView("Aim closer to the room."); return; }
            AimAt(new Vector3(ray.x * depth,0,depth-4.6f));
        }
        bool NearLine(Vector2 p,int i)
        {
            var a = Project(points[i]); var b = Project(points[i]+Vector3.up*height);
            return Mathf.Abs(p.x-a.x) < 9 && p.y >= a.y-9 && p.y <= b.y+9;
        }
        // Moving the mouse to the dock must never change the selected target.
        public void OnPointerClick(PointerEventData e)
        {
            if (!e.dragging) Point(e);
        }
        public void OnBeginDrag(PointerEventData e)
        {
            e.eligibleForClick = false;
            dragOffset = Vector2.zero;
            if (height == 0 || editingHeight || e.button != PointerEventData.InputButton.Left) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,e.pressPosition,e.pressEventCamera,out var pos);
            float nearest = float.PositiveInfinity;
            for (int i=0;i<points.Count;i++)
            {
                if (!NearLine(pos,i) || points[i].z >= nearest) continue;
                moving=i;
                raw=points[i];
                nearest=points[i].z;
                dragOffset=Project(points[i])-pos;
            }
            if (moving>=0) UpdateView();
        }
        public void OnDrag(PointerEventData e) => Point(e);
        public void OnEndDrag(PointerEventData e)
        {
            Point(e);
            dragOffset=Vector2.zero;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var bounds = rectTransform.rect;
            var up = Vector3.up * Ceiling;
            var a = Project(Room[0]); var b = Project(Room[1]);
            var c = Project(Room[1]+up); var d = Project(Room[0]+up);
            float l=bounds.xMin, r=bounds.xMax, t=bounds.yMax, bottom=bounds.yMin;
            var left=Project(Room[3]); var right=Project(Room[2]);
            var leftTop=Project(Room[3]+up); var rightTop=Project(Room[2]+up);
            var edge = new Color32(17,55,83,255);
            var blue = new Color32(0,102,222,255);
            var green = new Color32(0,148,74,255);
            Quad(new(l,bottom),new(r,bottom),new(r,t),new(l,t),new Color32(239,237,231,255));
            Quad(left,a,d,leftTop,new Color32(196,191,180,255));
            Quad(b,right,rightTop,c,new Color32(206,211,205,255));
            Quad(a,b,c,d,new Color32(229,226,216,255));
            // Window, reveal and sill on the far wall.
            void Panel(float x,float y,float width,float h,Color color)
            {
                Vector2 At(float u,float v) => Project(new Vector3(u,v,3));
                Quad(At(x,y),At(x+width,y),At(x+width,y+h),At(x,y+h),color);
            }
            Panel(-1.19f,.78f,1.58f,1.47f,new Color32(171,168,159,255));
            Panel(-1.14f,.8f,1.52f,1.42f,Color.white);
            for(int i=0;i<2;i++)
            {
                float x=-1.08f+i*.73f;
                Panel(x,.87f,.67f,1.29f,new Color32(193,220,232,255));
                Panel(x,.87f,.67f,.38f,new Color32(166,187,173,255));
            }
            Panel(-1.24f,.76f,1.68f,.08f,Color.white);
            Quad(left,right,b,a,new Color32(205,177,144,255));
            for(int i=-7;i<=7;i++)
            {
                float x=i*.24f;
                Line(Project(new Vector3(x,0,3)),Project(new Vector3(x,0,0)),.8f,new Color(.27f,.18f,.09f,.19f));
            }
            for(int i=0;i<3;i++)
            {
                var p=Room[(i+3)%4]; var q=Room[i];
                var trim=Vector3.up*.08f;
                Quad(Project(p),Project(q),Project(q+trim),Project(p+trim),Color.white);
                Line(Project(p),Project(q),1,new Color(0,0,0,.22f));
            }
            Line(a,d,1,new Color(0,0,0,.12f)); Line(b,c,1,new Color(0,0,0,.12f));
            if (points.Count==0) { Grid(Aim); return; }
            if (height==0)
            {
                Grid(points[0]);
                Line(Project(points[0]),Project(points[0]+Vector3.up*5),1,edge);
                if (PreviewHeight>0)
                {
                    Line(Project(points[0]),Project(raw),2,blue);
                    Grid(raw);
                }
                return;
            }
            if (PreviewHeight<=0) return;
            var lift=Vector3.up*PreviewHeight;
            Vector3 Base(int i) => moving==i ? raw : points[i];
            for (int i=0;i<points.Count;i++)
            {
                int next=(i+1)%points.Count;
                if (next!=0 || Closed)
                    Wall(Base(i),Base(next),i==moving || next==moving?blue:edge,.17f);
            }
            if (Crosshair && Ready)
            {
                Wall(points[^1],Aim,Snapped?green:blue,.26f);
                if (!Snapped) Line(Project(Aim),Project(Aim+lift),2,blue);
            }
            for (int i=0;i<points.Count;i++)
            {
                var p=Base(i);
                var ink=i==moving?blue:Snapped && i==0?green:edge;
                Line(Project(p),Project(p+lift),2,ink);
                Dot(Project(p),ink);
                Dot(Project(p+lift),ink);
            }
            if (Editing || Crosshair && Ready)
            {
                var focus=editingHeight?points[0]:Aim;
                Grid(focus);
                Grid(focus+lift);
            }
            if (Crosshair && Ready)
            {
                var center=Project(Aim);
                Line(center-Vector2.right*10,center+Vector2.right*10,2.5f,Snapped?Color.yellow:green);
                Line(center-Vector2.up*10,center+Vector2.up*10,2.5f,Snapped?Color.yellow:green);
            }
            void Dot(Vector2 center,Color ink)
            {
                Vector2 At(float angle) => center+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*4;
                for(int i=0;i<16;i+=2)
                    Quad(center,At(i*Mathf.PI/8),At((i+1)*Mathf.PI/8),At((i+2)*Mathf.PI/8),ink);
            }
            void Wall(Vector3 p,Vector3 q,Color ink,float opacity)
            {
                Quad(Project(p),Project(q),Project(q+lift),Project(p+lift),new Color(.15f,.72f,1,opacity));
                Line(Project(p),Project(q),1.5f,ink); Line(Project(p+lift),Project(q+lift),1.5f,ink);
            }
            void Grid(Vector3 p)
            {
                // Keep the native nine-line radial fade legible from a distant virtual camera.
                // Magnify around the projected foot so the selected world point stays exact.
                var center=Project(p);
                float depth=4.6f+p.z;
                float scale=Mathf.Max(Lens/depth,130);
                float pitch=Mathf.Clamp(Mathf.Abs(p.y-1.4f)/depth,.44f,1);
                Vector2 GridPoint(float x,float z)
                {
                    float y=p.y>1.4f ? -z : z;
                    return center+new Vector2(x-p.x/depth*z,y*pitch)*(scale*depth/(depth+z));
                }
                for(int axis=0;axis<2;axis++)
                for(int i=-4;i<=4;i++)
                for(int j=-24;j<24;j++)
                {
                    float u=i*.061f,v=j*.0125f;
                    float radius=Mathf.Sqrt(u*u+(v+.00625f)*(v+.00625f))/.30f;
                    if(radius>=1 || radius<.12f) continue;
                    var color=(Color)blue;
                    color.a=.76f*(radius<.45f?1-.2f*radius/.45f:.8f*(1-radius)/.55f);
                    Vector2 At(float offset) => axis==0?GridPoint(u,offset):GridPoint(offset,u);
                    Line(At(v),At(v+.0125f),1.1f,color);
                }
                for(int i=0;i<40;i++)
                {
                    Vector2 Ring(float angle) => center+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle)*.55f)*5;
                    Line(Ring(i*Mathf.PI/20),Ring((i+1)*Mathf.PI/20),1.7f,blue);
                }
            }
            void Line(Vector2 p,Vector2 q,float width,Color ink)
            {
                var n=Vector2.Perpendicular(q-p).normalized*(width*.5f);
                Quad(p+n,p-n,q-n,q+n,ink);
            }
            void Quad(Vector2 p,Vector2 q,Vector2 v,Vector2 w,Color ink)
            {
                int i=vh.currentVertCount;
                vh.AddVert(p,ink,Vector2.zero); vh.AddVert(q,ink,Vector2.zero);
                vh.AddVert(v,ink,Vector2.zero); vh.AddVert(w,ink,Vector2.zero);
                vh.AddTriangle(i,i+1,i+2); vh.AddTriangle(i,i+2,i+3);
            }
        }
    }
}
#endif

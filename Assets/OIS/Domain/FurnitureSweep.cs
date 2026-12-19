using System;
using System.Collections.Generic;

namespace Ois.Rooms
{
    // Continuous translation of the same cached physical regions used by placement.
    // Returns the first contact fraction, so a large pointer step cannot cross a thin solid.
    public static class FurnitureSweep
    {
        public static double Limit(OccupiedPose moving, GeometryPoint3 delta, OccupiedPose obstacle)
        {
            double limit = 1;
            Visit(moving.Geometry.Tree, obstacle.Geometry.Tree);
            return limit;

            void Visit(OccupancyNode a, OccupancyNode b)
            {
                if (!Bounds(moving.WorldBounds(a.Bounds), delta, obstacle.WorldBounds(b.Bounds), limit)) return;
                if (a.Leaves == null && (b.Leaves != null || Volume(a.Bounds) >= Volume(b.Bounds)))
                { Visit(a.Left,b); Visit(a.Right,b); return; }
                if (b.Leaves == null) { Visit(a,b.Left); Visit(a,b.Right); return; }
                foreach (var ar in a.Leaves)
                foreach (var br in b.Leaves)
                {
                    double enter = 0, exit = limit;
                    if (!Clip(moving.Elevation + ar.Bottom * moving.ScaleY, moving.Elevation + ar.Top * moving.ScaleY,
                        obstacle.Elevation + br.Bottom * obstacle.ScaleY, obstacle.Elevation + br.Top * obstacle.ScaleY,
                        delta.Y, ref enter, ref exit)) continue;
                    var ac = moving.WorldPoint((ar.MinX+ar.MaxX)/2,(ar.MinZ+ar.MaxZ)/2);
                    var bc = obstacle.WorldPoint((br.MinX+br.MaxX)/2,(br.MinZ+br.MaxZ)/2);
                    if (Axis(moving.Right) && Axis(moving.Forward) && Axis(obstacle.Right) && Axis(obstacle.Forward) &&
                        exit > 1e-12 && enter < limit) limit = Math.Max(0,enter);

                    bool Axis(PlanPoint axis)
                    {
                        double center = PlanPoint.Dot(ac,axis), other = PlanPoint.Dot(bc,axis);
                        double radius = Radius(moving,ar,axis), reach = Radius(obstacle,br,axis);
                        return Clip(center-radius,center+radius,other-reach,other+reach,PlanPoint.Dot(delta.Plan,axis),ref enter,ref exit);
                    }
                }
            }
        }

        public static double Limit(OccupiedPose moving, GeometryPoint3 delta, IReadOnlyList<PlanPoint> polygon, double bottom, double top)
        {
            if (polygon == null || polygon.Count < 3 || top <= bottom) return 1;
            var box = new PlanBounds(polygon);
            var bounds = new OccupancyRegion(box.Min.X,box.Max.X,box.Min.Z,box.Max.Z,bottom,top);
            if (!Bounds(moving.Bounds,delta,bounds,1)) return 1;
            var triangles = PlanGeometry.Triangulate(polygon);
            double limit = 1;
            Visit(moving.Geometry.Tree);
            return limit;

            void Visit(OccupancyNode node)
            {
                if (!Bounds(moving.WorldBounds(node.Bounds),delta,bounds,limit)) return;
                if (node.Leaves == null) { Visit(node.Left); Visit(node.Right); return; }
                foreach (var region in node.Leaves)
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    double enter = 0, exit = limit;
                    if (!Clip(moving.Elevation+region.Bottom*moving.ScaleY,moving.Elevation+region.Top*moving.ScaleY,
                        bottom,top,delta.Y,ref enter,ref exit)) continue;
                    var a=polygon[triangles[i]]; var b=polygon[triangles[i+1]]; var c=polygon[triangles[i+2]];
                    var center=moving.WorldPoint((region.MinX+region.MaxX)/2,(region.MinZ+region.MaxZ)/2);
                    if (Axis(moving.Right) && Axis(moving.Forward) && Edge(a,b) && Edge(b,c) && Edge(c,a) &&
                        exit > 1e-12 && enter < limit) limit=Math.Max(0,enter);

                    bool Edge(PlanPoint from,PlanPoint to)
                    {
                        var edge=to-from;
                        return edge.Length < 1e-12 || Axis(edge.Left*(1/edge.Length));
                    }
                    bool Axis(PlanPoint axis)
                    {
                        double origin=PlanPoint.Dot(center,axis), radius=Radius(moving,region,axis);
                        double p=PlanPoint.Dot(a,axis), q=PlanPoint.Dot(b,axis), r=PlanPoint.Dot(c,axis);
                        return Clip(origin-radius,origin+radius,Math.Min(p,Math.Min(q,r)),Math.Max(p,Math.Max(q,r)),
                            PlanPoint.Dot(delta.Plan,axis),ref enter,ref exit);
                    }
                }
            }
        }

        static double Radius(OccupiedPose pose,OccupancyRegion region,PlanPoint axis) =>
            (region.MaxX-region.MinX)*pose.ScaleX*.5*Math.Abs(PlanPoint.Dot(pose.Right,axis)) +
            (region.MaxZ-region.MinZ)*pose.ScaleZ*.5*Math.Abs(PlanPoint.Dot(pose.Forward,axis));
        static double Volume(OccupancyRegion region) => (region.MaxX-region.MinX)*(region.MaxZ-region.MinZ)*(region.Top-region.Bottom);
        static bool Clip(double low,double high,double otherLow,double otherHigh,double speed,ref double enter,ref double exit)
        {
            if (Math.Abs(speed)<1e-12) return high>otherLow+PlanGeometry.Epsilon && otherHigh>low+PlanGeometry.Epsilon;
            double a=(otherLow+PlanGeometry.Epsilon-high)/speed, b=(otherHigh-PlanGeometry.Epsilon-low)/speed;
            enter=Math.Max(enter,Math.Min(a,b)); exit=Math.Min(exit,Math.Max(a,b));
            return enter<exit;
        }
        static bool Bounds(OccupancyRegion a,GeometryPoint3 delta,OccupancyRegion b,double limit) =>
            Math.Min(a.MinX,a.MinX+delta.X*limit)<=b.MaxX && Math.Max(a.MaxX,a.MaxX+delta.X*limit)>=b.MinX &&
            Math.Min(a.MinZ,a.MinZ+delta.Z*limit)<=b.MaxZ && Math.Max(a.MaxZ,a.MaxZ+delta.Z*limit)>=b.MinZ &&
            Math.Min(a.Bottom,a.Bottom+delta.Y*limit)<=b.Top && Math.Max(a.Top,a.Top+delta.Y*limit)>=b.Bottom;
    }
}

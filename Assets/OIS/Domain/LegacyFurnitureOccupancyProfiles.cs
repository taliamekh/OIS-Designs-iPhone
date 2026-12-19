using System.Collections.Generic;

namespace Ois.Rooms
{
    // Exact primitives from FurnitureVisuals.CreateLegacy and tools/new_bench_fixture.py.
    // Current Stool is a box seat with box legs; it has no cylindrical/curved renderer.
    public static class LegacyFurnitureOccupancyProfiles
    {
        public static void Install()
        {
            var divider = FurnitureAsset.Partition;
            if (!FurnitureOccupancyGeometry.TryGet(divider.Revision, out _))
                FurnitureOccupancyGeometry.Register(new OccupancyGeometry(divider.Revision, "", new[] {
                    new OccupancyRegion(divider.MinX, divider.MaxX, divider.MinZ, divider.MaxZ, 0, divider.Height) }));
            Add(FurnitureAsset.Table,true);
            Add(FurnitureAsset.Stool,false);
            if (FurnitureOccupancyGeometry.TryGet(FurnitureAsset.Bench.Revision,out _)) return;
            var bench = new List<OccupancyRegion>();
            foreach (double x in new[] { -.44,.37 })
            foreach (double z in new[] { -.185,.125 }) GlbBox(x,0,z,.065,.39,.065);
            GlbBox(-.47,.34,-.18,.94,.08,.35);
            GlbBox(-.5,.40,-.23,1,.055,.46);
            GlbBox(.295,.455,-.23,.205,.026,.46);
            GlbBox(-.475,.455,-.201,.738,.066,.402);
            GlbBox(.33,.481,-.149,.134,.038,.232);
            FurnitureOccupancyGeometry.Register(new OccupancyGeometry(FurnitureAsset.Bench.Revision,"",bench));
            FurnitureSupportProxy.Register(FurnitureAsset.Bench.Revision,new[] {
                new AuthoredSupportPatch(-.253,.465,-.191,.191,.521),
                new AuthoredSupportPatch(-.454,-.34,-.139,.073,.519) });
            void GlbBox(double x,double y,double z,double width,double height,double depth) =>
                bench.Add(new OccupancyRegion(-x - width,-x,z,z + depth,y,y + height));
        }

        static void Add(FurnitureAsset asset,bool table)
        {
            if (FurnitureOccupancyGeometry.TryGet(asset.Revision,out _)) return;
            double w = asset.Width,d = asset.Depth,h = asset.Height,top = table ? .046 : .060,leg = table ? .042 : .052;
            var regions = new List<OccupancyRegion> { new(-w / 2,w / 2,-d / 2,d / 2,h - top,h) };
            if (table) regions.Add(new OccupancyRegion(-(w - .076) / 2,(w - .076) / 2,-(d - .047) / 2,(d - .047) / 2,.117,.143));
            foreach (int x in new[] { -1,1 })
            foreach (int z in new[] { -1,1 })
            {
                double cx = x * (w / 2 - leg * .9),cz = z * (d / 2 - leg * .9);
                regions.Add(new OccupancyRegion(cx - leg / 2,cx + leg / 2,cz - leg / 2,cz + leg / 2,0,h - top));
            }
            FurnitureOccupancyGeometry.Register(new OccupancyGeometry(asset.Revision,"",regions));
            var supports = new List<AuthoredSupportPatch> { new(-w / 2 + .01,w / 2 - .01,-d / 2 + .01,d / 2 - .01,h) };
            if (table) supports.Add(new AuthoredSupportPatch(-(w - .076) / 2 + .01,(w - .076) / 2 - .01,
                -(d - .047) / 2 + .01,(d - .047) / 2 - .01,.143));
            FurnitureSupportProxy.Register(asset.Revision,supports);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview.Tests
{
    public sealed class PhoneEditingGeometryTests
    {
        const string ChaiseRevision = "ois.design.chaise-return-sofa@0.7.0#092f78a0d5ee57148beffe6a60d822d6081581a6f7dac15a3dbf8c30edd226bd";
        const string CrescentRevision = "ois.design.curved-seven-sofa@0.7.0#ee3f79ad7b666e92f4ea9e9fe59f96f4076ad5a033f90952e9a3742cc0b97de5";
        static bool installed;
        static OccupancyGeometry Actual(string revision)
        {
            if (!installed || !FurnitureOccupancyGeometry.TryGet(revision, out _))
            {
                using var file = File.OpenRead(Path.Combine(Application.dataPath, "Resources/OisFurnitureOccupancy.bytes"));
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                FurnitureOccupancyProfiles.InstallProfiles(gzip);
                installed = true;
            }
            Assert.That(FurnitureOccupancyGeometry.TryGet(revision, out var geometry), Is.True, revision);
            return geometry;
        }
        static OccupancyGeometry Box(string id, double width, double depth, double height) => new(id, "", new[] {
            new OccupancyRegion(-width / 2, width / 2, -depth / 2, depth / 2, 0, height) });
        static PlanPoint[] Rect(double minX, double maxX, double minZ, double maxZ) => new[] {
            new PlanPoint(minX,minZ), new PlanPoint(maxX,minZ), new PlanPoint(maxX,maxZ), new PlanPoint(minX,maxZ) };

        [Test]
        public void OpenTowelShelfAllowsWallContactAndRecessedPlinthButRejectsPenetration()
        {
            var geometry = Actual("ois.design.bath-open-towel-shelf@0.7.0#ae032600cd9cdd8b088408a36774ef5db7845858629317e537626467ced411cc");
            var room = Rect(-4, 4, -4, 4);
            var flush = new OccupiedPose(geometry, new(0, 3.85), 0, 0);
            Assert.That(FurnitureOccupancyGeometry.ContainedBy(flush, room), Is.True);
            Assert.That(FurnitureOccupancyGeometry.ContainedBy(new OccupiedPose(geometry, new(0, 3.851), 0, 0), room), Is.False);
            var trim = Rect(-4, 4, 3.98, 4);
            Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(flush, trim, 0, .10), Is.False);
            Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(flush, trim, 0, .15), Is.True);
            var other = new OccupiedPose(Box("obstacle", .2, .2, .9), new(0, 3.67), 0, 0);
            Assert.That(FurnitureOccupancyGeometry.Intersects(flush, other), Is.True);
            var rotated = new OccupiedPose(geometry, new(0, 3.725), 0, 90);
            Assert.That(FurnitureOccupancyGeometry.ContainedBy(rotated, room), Is.True);
        }

        [Test]
        public void ActualChaiseRecessAcceptsTableWhileChaiseAndSeatRejectSolidPenetration()
        {
            var sofa = new OccupiedPose(Actual(ChaiseRevision), default, 0, 0);
            var tableGeometry = Box("recess-table", .30, .30, .52);
            var inRecess = new OccupiedPose(tableGeometry, new(.65,-.75), 0, 0);
            Assert.That(FurnitureOccupancyGeometry.Intersects(sofa,inRecess), Is.False,
                "The actual empty return recess must remain usable.");
            Assert.That(FurnitureOccupancyGeometry.Intersects(sofa,new OccupiedPose(tableGeometry,new(-.45,-.75),0,0)), Is.True);
            Assert.That(FurnitureOccupancyGeometry.Intersects(sofa,new OccupiedPose(tableGeometry,new(.65,0),0,0)), Is.True);
            Assert.That(PlanGeometry.Overlaps(sofa.Footprint(sofa.Geometry.Bounds),inRecess.Footprint(tableGeometry.Bounds)), Is.True,
                "This is the former universal rectangle false-positive reproduction.");
            // Same model geometry must drive resized and rotated instances, including exact revision identity.
            var scaledSofa = new OccupiedPose(sofa.Geometry,new(2,1),0,90,1.3,1,1.3);
            var scaledRecess = scaledSofa.WorldPoint(.65,-.75);
            Assert.That(FurnitureOccupancyGeometry.Intersects(scaledSofa,new OccupiedPose(tableGeometry,scaledRecess,0,90)), Is.False);
        }

        [Test]
        public void ActualCrescentFitsCutCornerRoomAndLeavesEmptyCornerOutsideItsBoundsUsable()
        {
            var sofa = new OccupiedPose(Actual(CrescentRevision), default, 0, 0);
            var cutCorner = new[] { new PlanPoint(-2,-2),new PlanPoint(2,-2),new PlanPoint(2,-.65),
                new PlanPoint(.65,.7),new PlanPoint(-2,.7) };
            Assert.That(FurnitureOccupancyGeometry.ContainedBy(sofa,cutCorner), Is.True);
            Assert.That(PlanGeometry.ContainsLoop(cutCorner,sofa.Footprint(sofa.Geometry.Bounds)), Is.False,
                "The previous rectangular containment restriction rejects this real clear corner.");
            Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(sofa,Rect(1.21,1.29,.26,.34),.1,.6), Is.False);
            Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(sofa,Rect(-.04,.04,-.44,-.36),.1,.6), Is.True);
            Assert.That(FurnitureOccupancyGeometry.ContainedBy(new OccupiedPose(sofa.Geometry,new(.12,0),0,0),cutCorner), Is.False);
        }

        [Test]
        public void PhysicalRaycastMissesChaiseRecessAndReturnsNearestSolidAfterYawAndNonuniformResize()
        {
            var profile = Actual(ChaiseRevision);
            var sofa = new OccupiedPose(profile,default,0,0);
            Assert.That(FurnitureOccupancyGeometry.Raycast(sofa,new(.65,2,-.75),new(0,-1,0),out _), Is.False);
            Assert.That(FurnitureOccupancyGeometry.Raycast(sofa,new(-.45,2,-.75),new(0,-1,0),out double hit), Is.True);
            Assert.That(hit, Is.GreaterThan(1)); Assert.That(hit, Is.LessThan(2));
            var posed = new OccupiedPose(profile,new(3,2),.4,123,1.4,1.2,.8);
            var clear = posed.WorldPoint(.65,-.75);
            Assert.That(FurnitureOccupancyGeometry.Raycast(posed,new(clear.X,3,clear.Z),new(0,-2,0),out _), Is.False);
            var solid = posed.WorldPoint(-.45,-.75);
            Assert.That(FurnitureOccupancyGeometry.Raycast(posed,new(solid.X,3,solid.Z),new(0,-2,0),out double scaledHit), Is.True);
            Assert.That(scaledHit, Is.EqualTo(3 - (.4 + (2 - hit) * 1.2)).Within(1e-6));
            var layers = new OccupancyGeometry("ray-layers","",new[] { new OccupancyRegion(-1,1,-1,1,0,.1),
                new OccupancyRegion(-1,1,-1,1,.9,1) });
            Assert.That(FurnitureOccupancyGeometry.Raycast(new OccupiedPose(layers,default,0,0),new(0,2,0),new(0,-1,0),out double nearest), Is.True);
            Assert.That(nearest, Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void MeshExtractionUnionsOverlappingComponentsAndPreservesTheOpenSpaceBetweenShelfBoards()
        {
            var low = Cuboid(-.5,.5,-.25,.25,.27,.3);
            var high = Cuboid(-.5,.5,-.25,.25,.87,.9);
            var upright = Cuboid(-.5,-.46,-.25,.25,0,1.2);
            var geometry = OccupancyMeshBuilder.Build("mesh-shelf","",new[] { low,high,upright });
            var shelf = new OccupiedPose(geometry,default,0,0);
            var small = Box("decor",.15,.15,.2);
            Assert.That(FurnitureOccupancyGeometry.Intersects(shelf,new OccupiedPose(small,default,.3,0)), Is.False);
            Assert.That(FurnitureOccupancyGeometry.Intersects(shelf,new OccupiedPose(small,default,.8,0)), Is.True);
            Assert.That(FurnitureOccupancyGeometry.Intersects(shelf,new OccupiedPose(small,new(-.47,0),.4,0)), Is.True);
            // Oppositely overlapping component boundaries must not make a solid interior turn into air.
            var overlapping = OccupancyMeshBuilder.Build("overlap","",new[] { Cuboid(-.5,.2,-.5,.5,0,1),Cuboid(-.2,.5,-.5,.5,0,1) });
            Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(new OccupiedPose(overlapping,default,0,0),Rect(-.05,.05,-.05,.05),.4,.6), Is.True);
            var bottom = Cuboid(-.5,.2,-.5,.5,0,1); var upper = Cuboid(-.2,.5,-.5,.5,.2,1);
            var joined = new OccupancyMesh(bottom.Vertices.Concat(upper.Vertices),bottom.Triangles.Concat(upper.Triangles.Select(i => i + bottom.Vertices.Count)));
            var commonTop = OccupancyMeshBuilder.Build("overlapping-common-top","",new[] { joined });
            Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(new OccupiedPose(commonTop,default,0,0),Rect(-.05,.05,-.05,.05),.4,.6), Is.True,
                "Overlapping components sharing one cap must not become hollow from collapsed crossing multiplicity.");
            Assert.That(geometry.Regions.Count, Is.LessThan(100), "Adjacent identical columns must merge.");
        }

        [Test]
        public void BuiltInTableStoolAndBenchUseTheirActualPartsBeforeAnyVisualModelLoads()
        {
            LegacyFurnitureOccupancyProfiles.Install();
            foreach (var asset in FurnitureAsset.All)
            {
                Assert.That(FurnitureOccupancyGeometry.TryGet(asset.Revision,out var geometry), Is.True);
                Assert.That(geometry.PayloadSha256, Is.Empty);
                Assert.That(geometry.Regions.Count, Is.GreaterThan(1));
                var pose = new OccupiedPose(geometry,default,0,0);
                Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(pose,Rect(-.025,.025,-.025,.025),.20,.30), Is.False,
                    "The space between the real legs remains clear before first visual attachment.");
                Assert.That(FurnitureOccupancyGeometry.Raycast(pose,new(0,2,0),new(0,-1,0),out double hit), Is.True);
                Assert.That(hit, Is.EqualTo(2 - asset.Height).Within(1e-6));
            }
            Assert.That(FurnitureSupportProxy.TryGet(FurnitureAsset.Table.Revision,out var patches), Is.True);
            Assert.That(patches[0].Height, Is.EqualTo(.52));
            Assert.That(patches[1].Height, Is.EqualTo(.143));
        }

        [Test]
        public void RegistryKeepsTheAcceptedExactRevisionProfileAfterLaterVisualLoadAndRejectsWrongPayloadIdentity()
        {
            string revision = "fixture-registry@1#" + new string('c',64);
            var source = new[] { new OccupancyRegion(-1,0,-1,1,0,1) };
            var accepted = new OccupancyGeometry(revision,new string('c',64),source);
            source[0] = new OccupancyRegion(-2,2,-2,2,0,2);
            FurnitureOccupancyGeometry.Register(accepted);
            FurnitureOccupancyGeometry.Register(new OccupancyGeometry(revision,new string('c',64),source));
            Assert.That(FurnitureOccupancyGeometry.TryGet(revision,new string('c',64),out var retained), Is.True);
            Assert.That(retained, Is.SameAs(accepted));
            Assert.That(retained.Regions[0].MaxX, Is.EqualTo(0));
            Assert.That(FurnitureOccupancyGeometry.TryGet(revision,new string('d',64),out _), Is.False);
            Assert.Throws<ArgumentException>(() => new OccupancyGeometry(revision,new string('d',64),source));
        }

        [Test]
        public void PointerUsesActualTabletopAndKeepsExplicitLowMiddleAndHighShelfContactPlanes()
        {
            var table = new SupportPlaneCandidate("table",0,.75,Rect(-1,1,-1,1));
            var ray = new PointerRay3(new(0,2,2),new(.3,-1.25,-2));
            var hit = SupportPointerSolver.Resolve(ray,new[] { table });
            Assert.That(hit, Is.Not.Null);
            Assert.That(hit.Point.X, Is.EqualTo(.3).Within(1e-8));
            Assert.That(hit.Point.Z, Is.EqualTo(0).Within(1e-8));
            Assert.That(hit.Height, Is.EqualTo(.75));
            var floorIntersection = ray.At(-ray.Origin.Y / ray.Direction.Y).Plan;
            Assert.That((floorIntersection - hit.Point).Length, Is.GreaterThan(.5), "Reproduces the previous floor-ray grab error.");
            var planes = new[] { new SupportPlaneCandidate("shelf",0,.3,Rect(-.5,.5,-.3,.3)),
                new SupportPlaneCandidate("shelf",1,.9,Rect(-.5,.5,-.3,.3)),new SupportPlaneCandidate("shelf",2,1.5,Rect(-.5,.5,-.3,.3)) };
            for (int selected = 0; selected < planes.Length; selected++)
            {
                var chosen = SupportPointerSolver.Resolve(new PointerRay3(new(0,2,2),new(0,-1,-2)),planes,"shelf",selected);
                Assert.That(chosen.SurfaceIndex, Is.EqualTo(selected));
                Assert.That(chosen.Height, Is.EqualTo(planes[selected].Height));
            }
            Assert.That(SupportPointerSolver.Resolve(ray,planes,"missing",0), Is.Null,
                "A vanished chosen support must not silently jump to another shelf.");
        }

        [Test]
        public void ActualGridBookcaseSuppliesLowMiddleHighPatchesAtRealBoardContactsWithOpenAirAbove()
        {
            const string revision = "ois.design.office-grid-bookcase@0.7.0#93dac20c66125b3d4c5aa0adea491e282301f314c2f51cc5602ebaabe601d802";
            var geometry = Actual(revision);
            Assert.That(FurnitureSupportProxy.TryGet(revision,out var patches), Is.True);
            Assert.That(patches.Count, Is.GreaterThanOrEqualTo(3));
            var shelf = new OccupiedPose(geometry,default,0,0);
            var indices = new[] { 0,patches.Count / 2,patches.Count - 1 };
            foreach (int index in indices)
            {
                var patch = patches[index];
                double x = (patch.MinX + patch.MaxX) / 2,z = (patch.MinZ + patch.MaxZ) / 2;
                Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(shelf,Rect(x - .01,x + .01,z - .01,z + .01),patch.Height - .01,patch.Height - .001), Is.True);
                Assert.That(FurnitureOccupancyGeometry.IntersectsPrism(shelf,Rect(x - .01,x + .01,z - .01,z + .01),patch.Height + .001,patch.Height + .02), Is.False);
            }
        }

        [Test]
        public void DiagonalWallDragPreservesGrabOffsetAndFaceWhileUpdatingHorizontalAndVerticalPose()
        {
            var plane = new WallDragPlane("room",2,new(0,0),new(1,0));
            var start = new PointerRay3(new(1.3,1.6,3),new(0,0,-1));
            var capture = WallPointerSolver.Capture(start,plane,1,1);
            var moved = WallPointerSolver.Resolve(new PointerRay3(new(2.1,2.2,3),new(0,0,-1)),capture);
            Assert.That(moved.Offset, Is.EqualTo(1.8).Within(1e-8));
            Assert.That(moved.Elevation, Is.EqualTo(1.6).Within(1e-8));
            Assert.That(moved.RoomId, Is.EqualTo("room")); Assert.That(moved.Edge, Is.EqualTo(2));
            Assert.That(WallPointerSolver.Resolve(new PointerRay3(new(2,2,3),new(1,0,0)),capture), Is.Null);
            Assert.That(capture.HeightGrabOffset, Is.EqualTo(.6).Within(1e-8));
        }

        [Test]
        public void CardinalMagnetAcquiresHoldsReleasesAndCrossesZeroWithoutLosingIntent()
        {
            var snap = CardinalRotationSnap.Step(359);
            Assert.That(snap.Snapped, Is.True); Assert.That(snap.Angle, Is.EqualTo(0));
            snap = CardinalRotationSnap.Step(365,snap);
            Assert.That(snap.Snapped, Is.True); Assert.That(snap.Angle, Is.EqualTo(0)); Assert.That(snap.Intent, Is.EqualTo(365));
            snap = CardinalRotationSnap.Step(370,snap);
            Assert.That(snap.Snapped, Is.False); Assert.That(snap.Angle, Is.EqualTo(10));
            snap = CardinalRotationSnap.Step(447,snap);
            Assert.That(snap.Snapped, Is.True); Assert.That(snap.Angle, Is.EqualTo(90));
            snap = CardinalRotationSnap.Step(458,snap);
            Assert.That(snap.Snapped, Is.True);
            snap = CardinalRotationSnap.Step(460,snap);
            Assert.That(snap.Snapped, Is.False); Assert.That(snap.Angle, Is.EqualTo(100));
            Assert.That(CardinalRotationSnap.Step(-2).Angle, Is.EqualTo(0));
            Assert.That(CardinalRotationSnap.Step(360).Angle, Is.EqualTo(0));
        }

        [Test]
        public void OpeningPickingUsesFiniteWallHeightAndGapsAndKeepsExplicitRoomSide()
        {
            var a = new OpeningPlaneCandidate(new WallDragPlane("a",0,default,new(1,0)),0,1,3);
            var b = new OpeningPlaneCandidate(new WallDragPlane("b",2,new(0,.2),new(-1,0)),-3,0,2.5);
            var ray = new PointerRay3(new(.5,1.2,3),new(0,0,-1));
            Assert.That(OpeningPointerSolver.Pick(ray,new[] { a,b }).RoomId, Is.EqualTo("b"));
            Assert.That(OpeningPointerSolver.Pick(ray,new[] { a,b },"a",0).RoomId, Is.EqualTo("a"));
            Assert.That(OpeningPointerSolver.Pick(new PointerRay3(new(1.5,1.2,3),new(0,0,-1)),new[] { a }), Is.Null);
            Assert.That(OpeningPointerSolver.Pick(new PointerRay3(new(.5,3.2,3),new(0,0,-1)),new[] { a }), Is.Null);
        }

        static OccupancyMesh Cuboid(double minX,double maxX,double minZ,double maxZ,double bottom,double top)
        {
            var points = new[] { new GeometryPoint3(minX,bottom,minZ),new GeometryPoint3(maxX,bottom,minZ),
                new GeometryPoint3(maxX,top,minZ),new GeometryPoint3(minX,top,minZ),new GeometryPoint3(minX,bottom,maxZ),
                new GeometryPoint3(maxX,bottom,maxZ),new GeometryPoint3(maxX,top,maxZ),new GeometryPoint3(minX,top,maxZ) };
            // Outward winding, independent of the extractor and its raster.
            var quads = new[] { new[] { 0,3,2,1 },new[] { 4,5,6,7 },new[] { 0,4,7,3 },
                new[] { 1,2,6,5 },new[] { 0,1,5,4 },new[] { 3,7,6,2 } };
            return new OccupancyMesh(points,quads.SelectMany(q => new[] { q[0],q[1],q[2],q[0],q[2],q[3] }));
        }
    }
}

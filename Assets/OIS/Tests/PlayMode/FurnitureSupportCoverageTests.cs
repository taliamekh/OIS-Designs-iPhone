using System;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSupportCoverageTests
    {
        const string TableRevision = "ois.design.racetrack-cantilever-coffee@0.7.0#ff5687ed7be6a12c8acd72ec4ebbb5cc311f00a9443b115b16d1b02ee81d3a02";
        const string TeaRevision = "ois.decor.tea-for-two@1.0.0#5ba2ae1b4866ef9325dc814e3f351216eae2a18fcdcd75c103ce12a0fccc3929";
        static OccupancyRegion Face(double x0, double x1, double z0, double z1, double top = .5) => new(x0, x1, z0, z1, 0, top);
        static OccupancyGeometry Geometry(string name, params OccupancyRegion[] regions) => new(name, "", regions);
        static OccupiedPose Item(double width, double depth, PlanPoint center, double yaw = 0, double elevation = .5) =>
            new(Geometry("coverage-contact", Face(-width / 2, width / 2, -depth / 2, depth / 2, .1)), center, elevation, yaw);
        static OccupancyGeometry Actual(string revision)
        {
            var asset = FurnitureAsset.Find(revision);
            Assert.That(asset, Is.Not.Null, "Install the shipped catalogue including archived exact revisions before this PlayMode fixture.");
            if (!FurnitureOccupancyGeometry.TryGet(revision, asset.Entry.Sha256, out var geometry))
            {
                var resource = Resources.Load<TextAsset>("OisFurnitureOccupancy");
                Assert.That(resource, Is.Not.Null);
                try { FurnitureOccupancyCache.InstallProfiles(resource.bytes); }
                finally { Resources.UnloadAsset(resource); }
                Assert.That(FurnitureOccupancyGeometry.TryGet(revision, asset.Entry.Sha256, out geometry), Is.True, revision);
            }
            Assert.That(geometry.PayloadSha256, Is.EqualTo(asset.Entry.Sha256)); return geometry;
        }

        [Test]
        public void ExactPreservedArchivedTeaPoseIsCoveredBeyondTheInscribedProxyWithoutChangingSavedIdentity()
        {
            var tableGeometry = Actual(TableRevision); var teaGeometry = Actual(TeaRevision);
            var table = new FurnitureItem("f9fb29224dca4d37a28dc32f3e256cf9", TableRevision,
                new(-1.103697419166565, .40977707505226135), 0);
            var tea = new FurnitureItem("a22f76af72ac43c6be72ea2890da9e53", TeaRevision,
                new(-1.3866649866104126, .4492659568786621), 0,
                support: new FurnitureSupport(table.Id, 0, .4000000059604645));
            Assert.That(table.Size, Is.Null); Assert.That(tea.Size, Is.Null);
            Assert.That(table.Width, Is.EqualTo(1.0499999523162842)); Assert.That(table.Depth, Is.EqualTo(.550000011920929));
            Assert.That(tea.Width, Is.EqualTo(.3700000047683716)); Assert.That(tea.Depth, Is.EqualTo(.24799999594688416));
            Assert.That(FurnitureSupportProxy.TryGet(table.Revision, out var proxies), Is.True);
            var original = proxies[0];
            Assert.That(tea.Center.X - table.Center.X + tea.MinX, Is.LessThan(original.MinX),
                "The preserved tray extends beyond the generated inscribed rectangle, although its contact is physically supported.");
            Assert.That(FurnitureSupportCoverage.Contains(table, original.Height, tea, new PlanPoint(2.7, -1.9)), Is.True);
            Assert.That(FurnitureSupportCoverage.TryBounds(table, original.Height, out var bounds), Is.True);
            Assert.That(bounds.MinX, Is.LessThan(original.MinX)); Assert.That(bounds.Height, Is.EqualTo(original.Height));
            Assert.That(tea.Support.SurfaceIndex, Is.Zero); Assert.That(tea.Support.Elevation, Is.EqualTo(.4000000059604645));
            Assert.That(tea.Revision, Is.EqualTo(TeaRevision)); Assert.That(table.Revision, Is.EqualTo(TableRevision));
            Assert.That(FurnitureSupportProxy.TryGet(table.Revision, out var after), Is.True);
            Assert.That(after[0], Is.SameAs(original), "Coverage queries cannot rewrite accepted support metadata or saved index/height.");
            Assert.That(FurnitureOccupancyGeometry.Resolve(table), Is.SameAs(tableGeometry));
            Assert.That(FurnitureOccupancyGeometry.Resolve(tea), Is.SameAs(teaGeometry));
            Assert.That(FurnitureOccupancyGeometry.Intersects(FurnitureOccupancyGeometry.Pose(table, default), FurnitureOccupancyGeometry.Pose(tea, default)), Is.False);
        }

        [Test]
        public void ActualRacetrackRoundedCornerRejectsContactEvenInsideTheEnlargedBroadBounds()
        {
            var geometry = Actual(TableRevision); var table = new OccupiedPose(geometry, new(1.4, -.8), 0, 0);
            var child = Item(.02, .02, table.WorldPoint(.49, .24), elevation: .4000000059604645);
            Assert.That(FurnitureSupportCoverage.TryBounds(geometry, .4000000059604645, out var broad), Is.True);
            Assert.That(.48 >= broad.MinX && .50 <= broad.MaxX && .23 >= broad.MinZ && .25 <= broad.MaxZ, Is.True,
                "This unsupported corner is intentionally inside the union's bounding rectangle.");
            Assert.That(FurnitureSupportCoverage.Contains(table, .4000000059604645, child), Is.False);
        }

        [Test]
        public void AdjacentTopFacesJointlyCoverAChildThatFitsInNeitherOriginalRectangle()
        {
            var source = Geometry("coverage-adjacent", Face(-1, 0, -1, 1), Face(0, 1, -1, 1));
            var child = Item(.6, .4, default);
            Assert.That(FurnitureSupportCoverage.Contains(new OccupiedPose(source, default, 0, 0), .5, child), Is.True);
            Assert.That(child.Geometry.Bounds.MinX, Is.LessThan(0)); Assert.That(child.Geometry.Bounds.MaxX, Is.GreaterThan(0));
        }

        [Test]
        public void EmptyConcaveReturnRejectsAContactPolygonCrossingItsMissingQuadrant()
        {
            var source = Geometry("coverage-concave", Face(-1, 0, -1, 1), Face(0, 1, 0, 1));
            var parent = new OccupiedPose(source, default, 0, 0);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, Item(.6, .4, new(-.1, .4))), Is.True);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, Item(.4, .4, new(-.1, .1))), Is.False,
                "The missing lower-right return cannot be filled by a broad rectangle or union bounds.");
        }

        static OccupancyGeometry Ring() => Geometry("coverage-ring", Face(-1, 1, -1, -.2), Face(-1, 1, .2, 1),
            Face(-1, -.2, -.2, .2), Face(.2, 1, -.2, .2));
        [Test]
        public void SupportedCornersDoNotHideAnUncoveredHoleInsideTheContactPolygon()
        {
            var source = Ring(); var parent = new OccupiedPose(source, default, 0, 0);
            var child = Item(1.6, 1.6, default);
            foreach (var corner in child.Footprint(child.Geometry.Bounds))
                Assert.That(source.Regions.Any(region => corner.X >= region.MinX && corner.X <= region.MaxX && corner.Z >= region.MinZ && corner.Z <= region.MaxZ), Is.True);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, child), Is.False,
                "All four corners being supported is insufficient when an interior part of the actual contact is over a hole.");
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, Item(.7, .7, default, 37)), Is.False);
        }

        [Test]
        public void SeparateFeetMayBridgeARealHoleWithoutTreatingTheRaisedBodyAsBottomContact()
        {
            var parent = new OccupiedPose(Ring(), default, 0, 0);
            var feet = new[] { new PlanPoint(-.65, -.65), new(.65, -.65), new(.65, .65), new(-.65, .65) }
                .Select(point => new OccupancyRegion(point.X - .05, point.X + .05, point.Z - .05, point.Z + .05, 0, .2));
            var geometry = new OccupancyGeometry("coverage-four-feet", "", feet.Append(new OccupancyRegion(-.7, .7, -.7, .7, .2, .3)));
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, new OccupiedPose(geometry, default, .5, 0)), Is.True,
                "Only actual bottom contacts need a supporting surface; the empty volume beneath a raised body is allowed.");
        }

        [Test]
        public void ParentLocalCoverageHandlesYawTranslationAndNonuniformScaleWithoutChangingGeometry()
        {
            var source = Geometry("coverage-transformed", Face(-1, 0, -1, 1), Face(0, 1, -1, 1));
            var parent = new OccupiedPose(source, new(3.7, -2.1), .7, 37, 1.7, .8, .6);
            var contact = Geometry("coverage-turned-contact", Face(-.2, .2, -.06, .06, .1));
            var child = new OccupiedPose(contact, parent.WorldPoint(0, .2), 1.1, 83, 1.2, 1, 1.1);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, child), Is.True);
            var overhang = new OccupiedPose(contact, parent.WorldPoint(.95, .95), 1.1, 83, 1.2, 1, 1.1);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, overhang), Is.False);
            Assert.That(parent.Geometry, Is.SameAs(source)); Assert.That(child.Geometry, Is.SameAs(contact));
        }

        [TestCase(.49)]
        [TestCase(.505)]
        public void NearbyHeightCannotBorrowAnUnrelatedTopFace(double height)
        {
            var source = new OccupancyGeometry("coverage-plane-height", "", new[] { Face(-1, 1, -1, 1) }, .01, .005);
            Assert.That(FurnitureSupportCoverage.Contains(new OccupiedPose(source, default, 0, 0), height, Item(.2, .2, default)), Is.False);
            Assert.That(FurnitureSupportCoverage.TryBounds(source, height, out _), Is.False);
        }

        [Test]
        public void ASolidAboveAnInternalCapDoesNotTurnThatHiddenCapIntoAPlane()
        {
            var source = Geometry("coverage-hidden-cap", Face(-1, 1, -1, 1), new OccupancyRegion(-.2, .2, -.2, .2, .5, 1));
            var parent = new OccupiedPose(source, default, 0, 0);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, Item(.1, .1, default)), Is.False);
            Assert.That(FurnitureSupportCoverage.Contains(parent, .5, Item(.1, .1, new(.6, .6))), Is.True);
        }
    }
}

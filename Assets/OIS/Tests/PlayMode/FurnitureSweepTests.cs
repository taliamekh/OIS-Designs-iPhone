using NUnit.Framework;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class FurnitureSweepTests
    {
        static OccupancyGeometry Box(string id,double width,double depth,double height) =>
            new(id,"",new[] {new OccupancyRegion(-width/2,width/2,-depth/2,depth/2,0,height)});

        [Test]
        public void LargeDownwardStepStopsAtThinTabletopEvenWhenItsEndpointIsClear()
        {
            var clock=new OccupiedPose(Box("sweep-clock",.3,.05,.3),default,1.8,0);
            var top=new OccupiedPose(Box("thin-tabletop",2,.7,.01),default,1.2,0);
            var delta=new GeometryPoint3(0,-1.2,0);
            double contact=FurnitureSweep.Limit(clock,delta,top);
            Assert.That(contact,Is.EqualTo((1.8-1.21)/1.2).Within(1e-6));
            Assert.That(FurnitureOccupancyGeometry.Intersects(new OccupiedPose(clock.Geometry,default,.6,0),top),Is.False);
            Assert.That(FurnitureOccupancyGeometry.Intersects(new OccupiedPose(clock.Geometry,default,1.8-1.2*(contact-.0001),0),top),Is.False);
            Assert.That(FurnitureOccupancyGeometry.Intersects(new OccupiedPose(clock.Geometry,default,1.8-1.2*(contact+.0001),0),top),Is.True);
        }

        [Test]
        public void ContactAllowsReversalAndTangentialMotionButPreventsEnteringTheSolid()
        {
            var clock=new OccupiedPose(Box("contact-clock",.3,.05,.3),default,1.21,0);
            var top=new OccupiedPose(Box("contact-top",2,.7,.01),default,1.2,0);
            Assert.That(FurnitureSweep.Limit(clock,new(0,.5,0),top),Is.EqualTo(1));
            Assert.That(FurnitureSweep.Limit(clock,new(.4,0,0),top),Is.EqualTo(1));
            Assert.That(FurnitureSweep.Limit(clock,new(0,-.5,0),top),Is.LessThanOrEqualTo(PlanGeometry.Epsilon/.5+1e-10));
        }

        [Test]
        public void ConcaveCachedRegionsLeaveTheRecessFreeAndStopAtTheActualReturn()
        {
            var profile=new OccupancyGeometry("swept-concave","",new[] {
                new OccupancyRegion(-1,-.5,-1,1,0,2),new OccupancyRegion(-.5,1,.5,1,0,2) });
            var obstacle=new OccupiedPose(profile,default,0,0);
            var item=new OccupiedPose(Box("recess-object",.2,.2,.2),new(.2,-.5),.5,0);
            Assert.That(FurnitureSweep.Limit(item,new(.5,0,0),obstacle),Is.EqualTo(1));
            Assert.That(FurnitureSweep.Limit(item,new(0,0,1.5),obstacle),Is.EqualTo(.6).Within(1e-6));
        }

        [Test]
        public void RotatedScaledBoxesAndEquivalentPrismAgreeAtFirstPhysicalContact()
        {
            var item=new OccupiedPose(Box("sweep-scaled",.4,.4,.4),new(-2,0),.2,25,1.1,.8,.5);
            var obstacle=new OccupiedPose(Box("sweep-obstacle",1,.8,1),default,0,0);
            var delta=new GeometryPoint3(4,0,0);
            double a=FurnitureSweep.Limit(item,delta,obstacle);
            double b=FurnitureSweep.Limit(item,delta,new[] {new PlanPoint(-.5,-.4),new(.5,-.4),new(.5,.4),new(-.5,.4)},0,1);
            Assert.That(a,Is.GreaterThan(0)); Assert.That(a,Is.LessThan(1));
            Assert.That(b,Is.EqualTo(a).Within(1e-6));
            var before=new OccupiedPose(item.Geometry,item.Center+delta.Plan*(a-.0001),item.Elevation,item.Yaw,item.ScaleX,item.ScaleY,item.ScaleZ);
            var after=new OccupiedPose(item.Geometry,item.Center+delta.Plan*(a+.0001),item.Elevation,item.Yaw,item.ScaleX,item.ScaleY,item.ScaleZ);
            Assert.That(FurnitureOccupancyGeometry.Intersects(before,obstacle),Is.False);
            Assert.That(FurnitureOccupancyGeometry.Intersects(after,obstacle),Is.True);
        }
    }
}

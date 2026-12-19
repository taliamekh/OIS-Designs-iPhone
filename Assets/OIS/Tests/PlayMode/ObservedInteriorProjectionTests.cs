using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Ois.Recognition;
using Ois.RecognitionFloor;
using Ois.Rooms;

namespace Ois.RoomPreview.Tests
{
    public sealed class ObservedInteriorProjectionTests
    {
        const string Engine = "synthetic-observed-interior-evidence";
        const int Width = 1000, Height = 800;
        static readonly PlanCoordinate[] LeftRoom = { new(0, 0), new(4, 0), new(4, 6), new(0, 6) };
        static readonly PlanCoordinate[] RightRoom = { new(4, 0), new(8, 0), new(8, 6), new(4, 6) };

        [TestCase(false)]
        [TestCase(true)]
        public void ThickExteriorFitsObservedClearFacesWithoutMovingThinSharedAxis(bool boundaryAtOutsideFace)
        {
            var result = Result(0, new[] { LeftRoom, RightRoom }, new[]
            { new ProposedOpening(ProposedOpeningKind.Door, new PlanCoordinate(4, 2), new PlanCoordinate(4, 3)) });
            var evidence = Evidence(result.Frame, .30, boundaryAtOutsideFace);
            var projection = ObservedInteriorProjection.Create(result, evidence, .06);
            Assert.That(projection.HasCorrections, Is.True);
            Assert.That(projection.Facades.All(facade => facade.AcceptedSamples >= 6 && facade.SupportFraction >= .5), Is.True);
            double innerFace = boundaryAtOutsideFace ? .30 : .15;
            foreach (var facade in projection.Facades)
            {
                Assert.That(facade.CorrectionMetres, Is.EqualTo(innerFace - .06).Within(.012));
                Assert.That(facade.ObservedBandWidthMetres.Value, Is.EqualTo(.30).Within(.02));
                Assert.That(facade.MedianAbsoluteDeviationMetres.Value, Is.LessThan(.01));
            }
            var shared = projection.Map(new PlanCoordinate(4, 3));
            Assert.That(shared.X, Is.EqualTo(4));
            Assert.That(shared.Y, Is.EqualTo(3));
            var built = RecognitionFloorBuilder.Build(result, 2.6, new[] { OpeningDecision.Doorway }, point =>
            {
                var fitted = projection.Map(point);
                return new PlanPoint(fitted.X, -fitted.Y);
            });
            Assert.That(built.Error, Is.Null);
            Assert.That(built.Floor.Validate(), Is.Null);
            Assert.That(built.Floor.Rooms.Count, Is.EqualTo(2));
            foreach (var room in built.Floor.Rooms)
            {
                Assert.That(room.Interior.Width, Is.EqualTo(4 - innerFace - .06).Within(.015),
                    "The exterior inside face comes from wall evidence; the shared face remains six centimetres from its axis.");
                Assert.That(room.Interior.Depth, Is.EqualTo(6 - 2 * innerFace).Within(.025));
            }
            var wall = built.Floor.Walls().Single(item => item.Shared);
            Assert.That(wall.A.X, Is.EqualTo(4).Within(1e-10));
            Assert.That(wall.B.X, Is.EqualTo(4).Within(1e-10));
            Assert.That(built.Floor.Openings.Single().Width, Is.EqualTo(1).Within(1e-10));
            Assert.That((projection.Map(result.Openings[0].End) - projection.Map(result.Openings[0].Start)).Length,
                Is.EqualTo(1).Within(1e-10));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TypedOpeningBandsDoNotInflateTheObservedFacadeInset(bool useProposalOpening)
        {
            var openings = useProposalOpening ? new[]
            { new ProposedOpening(ProposedOpeningKind.Window, new PlanCoordinate(0, .7), new PlanCoordinate(0, 5.3)) } :
                Array.Empty<ProposedOpening>();
            var result = Result(0, new[] { LeftRoom, RightRoom }, openings);
            // Most of the facade deliberately contains a misleading, much deeper
            // wall blob. Either typed source channels or a reviewed proposal must
            // exclude those aperture samples rather than letting them set the inset.
            var evidence = Evidence(result.Frame, .30, false, openingNoise: true, typedChannel: !useProposalOpening);
            var projection = ObservedInteriorProjection.Create(result, evidence);
            var left = projection.Facades.Single(facade => facade.Side == ObservedFacadeSide.MinX);
            Assert.That(left.OpeningSamplesSkipped, Is.GreaterThan(25));
            Assert.That(left.AcceptedSamples, Is.GreaterThanOrEqualTo(6));
            Assert.That(left.CorrectionMetres, Is.EqualTo(.09).Within(.012));
            var withoutType = ObservedInteriorProjection.Create(Result(0, new[] { LeftRoom, RightRoom }),
                Evidence(result.Frame, .30, false, openingNoise: true));
            Assert.That(withoutType.Facades[0].CorrectionMetres, Is.GreaterThan(.20),
                "The synthetic opening blob would bias an estimator that ignored aperture evidence.");
        }

        [Test]
        public void ThinMissingHeuristicAndInsufficientEvidenceKeepIdentity()
        {
            var result = Result(0, new[] { LeftRoom, RightRoom });
            var thin = ObservedInteriorProjection.Create(result, Evidence(result.Frame, .12, false));
            Assert.That(thin.HasCorrections, Is.False);
            Assert.That(thin.Facades.All(facade => facade.Mode == "thin-wall-or-tiny-correction"), Is.True);
            var missing = ObservedInteriorProjection.Create(result, null);
            var heuristic = ObservedInteriorProjection.Create(Result(0, new[] { LeftRoom, RightRoom },
                engine: PlanRecognitionResult.HeuristicEngine), Evidence(result.Frame, .30, false));
            var sparse = ObservedInteriorProjection.Create(result, Evidence(result.Frame, .30, false, sparse: true));
            var belowThreshold = ObservedInteriorProjection.Create(result, Evidence(result.Frame, .30, false, probability: 127));
            foreach (var projection in new[] { thin, missing, heuristic, sparse, belowThreshold,
                ObservedInteriorProjection.Create(null, null) })
            {
                Assert.That(projection.HasCorrections, Is.False);
                var point = projection.Map(new PlanCoordinate(0, 6));
                Assert.That(point.X, Is.Zero);
                Assert.That(point.Y, Is.EqualTo(6));
            }
            Assert.That(sparse.Facades.All(facade => facade.AcceptedSamples < 6), Is.True);
        }

        [Test]
        public void RotatedSourceFrameSamplesTheSameMetricFacesAndLeavesInteriorCoordinatesFixed()
        {
            var unrotated = Result(0, new[] { LeftRoom, RightRoom });
            var rotated = Result(.2, new[] { LeftRoom, RightRoom });
            var first = ObservedInteriorProjection.Create(unrotated, Evidence(unrotated.Frame, .30, false));
            var second = ObservedInteriorProjection.Create(rotated, Evidence(rotated.Frame, .30, false));
            Assert.That(second.HasCorrections, Is.True);
            for (int i = 0; i < 4; i++)
                Assert.That(second.Facades[i].CorrectionMetres, Is.EqualTo(first.Facades[i].CorrectionMetres).Within(.008));
            var exterior = second.Map(new PlanCoordinate(0, 3));
            Assert.That(exterior.X, Is.EqualTo(.09).Within(.012));
            Assert.That(exterior.Y, Is.EqualTo(3));
            var interior = second.Map(new PlanCoordinate(4, 3));
            Assert.That(interior.X, Is.EqualTo(4));
            Assert.That(interior.Y, Is.EqualTo(3));
            Assert.That((rotated.Frame.MetresToSource(new PlanCoordinate(0, 3)) -
                unrotated.Frame.MetresToSource(new PlanCoordinate(0, 3))).Length, Is.GreaterThan(1));
        }

        [Test]
        public void IrregularExteriorStepsRemainAnExplicitUnchangedApproximation()
        {
            PlanCoordinate[] outline = { new(0, 0), new(8, 0), new(8, 3), new(5, 3), new(5, 6), new(0, 6) };
            var result = Result(0, new[] { outline });
            var projection = ObservedInteriorProjection.Create(result, Evidence(result.Frame, .30, false));
            Assert.That(projection.HasCorrections, Is.True);
            var step = projection.Map(new PlanCoordinate(5, 3));
            Assert.That(step.X, Is.EqualTo(5));
            Assert.That(step.Y, Is.EqualTo(3));
            Assert.That(projection.Scope, Does.Contain("outer envelope").And.Contain("exterior steps"));
        }

        static PlanRecognitionResult Result(double angleDegrees, PlanCoordinate[][] polygons,
            ProposedOpening[] openings = null, string engine = Engine)
        {
            // Production keeps these immutable constructors internal. Build the pure
            // input contract directly so projection tests never depend on whichever
            // line-recognition candidate happens to win a synthetic raster.
            var frame = Construct<RecognitionFrame>(new PlanCoordinate(80, 80), 100d, angleDegrees * Math.PI / 180);
            var rooms = polygons.Select(polygon => Construct<ProposedRoom>((object)polygon)).ToArray();
            return Construct<PlanRecognitionResult>(frame, ScaleCheck.Verified, null,
                Array.Empty<ProposedWall>(), rooms, openings ?? Array.Empty<ProposedOpening>(),
                Array.Empty<RecognitionIssue>(), Array.Empty<ProposedWall>(), engine, "synthetic-observed-interior");
        }

        static T Construct<T>(params object[] arguments) => (T)typeof(T)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single().Invoke(arguments);

        static PlanStructuralEvidence Evidence(RecognitionFrame frame, double thickness, bool outsideFace,
            bool openingNoise = false, bool typedChannel = false, bool sparse = false, byte probability = 255)
        {
            var wall = new byte[Width * Height];
            var door = new byte[wall.Length];
            var window = new byte[wall.Length];
            double radians = frame.SourceAngleDegrees * Math.PI / 180, cos = Math.Cos(radians), sin = Math.Sin(radians);
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double px = (x - frame.SourceOrigin.X) / frame.PixelsPerMetre;
                double py = (y - frame.SourceOrigin.Y) / frame.PixelsPerMetre;
                double mx = cos * px + sin * py, my = -sin * px + cos * py;
                bool left = outsideFace ? mx >= 0 && mx <= thickness : Math.Abs(mx) <= thickness / 2;
                bool right = outsideFace ? mx >= 8 - thickness && mx <= 8 : Math.Abs(mx - 8) <= thickness / 2;
                bool top = outsideFace ? my >= 0 && my <= thickness : Math.Abs(my) <= thickness / 2;
                bool bottom = outsideFace ? my >= 6 - thickness && my <= 6 : Math.Abs(my - 6) <= thickness / 2;
                bool vertical = (left || right) && my >= -.15 && my <= 6.15;
                bool horizontal = (top || bottom) && mx >= -.15 && mx <= 8.15;
                bool shared = Math.Abs(mx - 4) <= .06 && my >= 0 && my <= 6;
                int index = y * Width + x;
                if (vertical || horizontal || shared) wall[index] = probability;
                if (sparse) wall[index] = top && mx > .2 && mx < .6 ? probability : (byte)0;
                if (openingNoise && my > .7 && my < 5.3)
                {
                    if (mx >= -.15 && mx <= .31) wall[index] = probability;
                    if (typedChannel && Math.Abs(mx) <= .35) window[index] = 255;
                }
            }
            return new PlanStructuralEvidence(Width, Height, wall, door, window, Engine);
        }
    }
}

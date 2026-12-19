using System;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.Rooms.Tests
{
    public sealed class PlanStructuralEvidenceTests
    {
        [Test]
        public void EvidenceOwnsItsBuffersAndRejectsTheWrongSourceShape()
        {
            var wall = new byte[16 * 20];
            var door = new byte[wall.Length];
            var window = new byte[wall.Length];
            wall[4] = 210;
            var evidence = new PlanStructuralEvidence(16, 20, wall, door, window);
            wall[4] = 0;
            Assert.That(evidence.WallProbability.Span[4], Is.EqualTo(210));
            Assert.That(evidence.Engine, Is.EqualTo(PlanStructuralEvidence.DefaultEngine));
            Assert.Throws<ArgumentException>(() => new PlanStructuralEvidence(16, 20, new byte[4], door, window));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlanStructuralEvidence(2049, 20, wall, door, window));
        }

        [Test]
        public void WallAndApertureMasksCloseActualWallsAndKeepMeasuredCuts()
        {
            const int width = 640, height = 480;
            var wall = new byte[width * height];
            var door = new byte[wall.Length];
            var window = new byte[wall.Length];
            Fill(wall, 54, 60, 66, 400, 255);
            Fill(wall, 534, 60, 546, 400, 255);
            Fill(wall, 60, 54, 540, 66, 255);
            Fill(wall, 60, 394, 540, 406, 255);
            Fill(wall, 294, 60, 306, 400, 255);
            Fill(wall, 294, 170, 306, 235, 0);
            Fill(door, 294, 170, 306, 235, 255);
            Fill(wall, 390, 54, 465, 66, 0);
            Fill(window, 390, 54, 465, 66, 255);
            var raster = wall.Select(value => (byte)(255 - value)).ToArray();
            var source = new RecognitionMask(raster, width, height, 80, CancellationToken.None);
            var origin = new PlanCoordinate(60, 60);
            var evidence = new PlanStructuralEvidence(width, height, wall, door, window);
            Assert.That(LearnedWallCandidate.TryExtract(evidence, source, CancellationToken.None,
                out var mask, out var horizontal, out var vertical), Is.True);
            Assert.That(mask.AngleRadians, Is.EqualTo(source.AngleRadians));
            var graph = new RoomGraph(mask, origin, CancellationToken.None);
            graph.Reconstruct(horizontal, vertical);
            LearnedWallCandidate.ProjectOpenings(graph, evidence, source.Frame(origin), CancellationToken.None);
            Assert.That(graph.Rooms.Count, Is.EqualTo(2), string.Join(", ", graph.Issues));
            Assert.That(graph.Openings.Count, Is.EqualTo(2));
            var doorway = graph.Openings.Single(item => item.Kind == ProposedOpeningKind.Door);
            var glazing = graph.Openings.Single(item => item.Kind == ProposedOpeningKind.Window);
            Assert.That((doorway.End - doorway.Start).Length, Is.EqualTo(66.0 / 80).Within(.05));
            Assert.That((glazing.End - glazing.Start).Length, Is.EqualTo(76.0 / 80).Within(.05));

            void Fill(byte[] map, int left, int top, int right, int bottom, byte probability)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) map[y * width + x] = probability;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DetectorCanRecoverMissingWallsButKeepsClearGlazing(bool visible)
        {
            const int width = 360, height = 320;
            var source = Enumerable.Repeat((byte)255, width * height).ToArray();
            var walls = new byte[source.Length];
            var empty = new byte[source.Length];
            // The detector fills a window with solid wall and shifts the outline slightly.
            for (int y = 50; y <= 270; y++)
            for (int x = 50; x <= 310; x++)
            {
                if (x >= 60 && x <= 300 && y >= 60 && y <= 260) continue;
                walls[(y + 4) * width + x + 4] = 255;
                if (!visible && y > 260) continue;
                if (y < 60 && x >= 120 && x < 190)
                {
                    if (y == 50 || y == 59) source[y * width + x] = 150;
                }
                else source[y * width + x] = 0;
            }
            var origin = new PlanCoordinate(55, 55);
            var calibration = new PlanCalibration(new MeasuredSpan(origin, new PlanCoordinate(305, 55), 5), origin,
                new MeasuredSpan(origin, new PlanCoordinate(55, 265), 4.2));
            var evidence = new PlanStructuralEvidence(width, height, walls, empty, empty);
            PlanRecognitionResult learned = null;
            var result = PlanRecognizer.Propose(source, width, height, calibration, structure: evidence,
                candidateGeometry: (name, candidate) => { if (name == "learned-structural") learned = candidate; });
            Assert.That(learned, Is.Not.Null);
            Assert.That(learned.Rooms.Count, Is.EqualTo(1));
            Assert.That(learned.Openings, Is.Empty);
            Assert.That(result.Rooms.Count, Is.EqualTo(1));
            Assert.That(result.Engine, Is.EqualTo(visible ? PlanRecognitionResult.HeuristicEngine : evidence.Engine));
            if (visible) Assert.That(result.Openings.Single().Kind, Is.EqualTo(ProposedOpeningKind.Window));
        }

        [Test]
        public void EmptyLearnedEvidenceLeavesHeuristicGeometryAndProvenanceAvailable()
        {
            const int width = 360, height = 320;
            var source = Enumerable.Repeat((byte)250, width * height).ToArray();
            for (int y = 50; y <= 270; y++)
            for (int x = 50; x <= 310; x++)
                if (x < 60 || x > 300 || y < 60 || y > 260) source[y * width + x] = 20;
            var origin = new PlanCoordinate(55, 55);
            var calibration = new PlanCalibration(
                new MeasuredSpan(origin, new PlanCoordinate(305, 55), 5), origin,
                new MeasuredSpan(origin, new PlanCoordinate(55, 265), 4.2));
            var baseline = PlanRecognizer.Propose(source, width, height, calibration);
            var empty = new byte[source.Length];
            var result = PlanRecognizer.Propose(source, width, height, calibration,
                structure: new PlanStructuralEvidence(width, height, empty, empty, empty));
            Assert.That(result.Rooms.Count, Is.EqualTo(baseline.Rooms.Count));
            Assert.That(result.Walls.Count, Is.EqualTo(baseline.Walls.Count));
            Assert.That(result.Engine, Is.EqualTo(PlanRecognitionResult.HeuristicEngine));
            Assert.That(result.Interpretation, Is.EqualTo(baseline.Interpretation));
        }
    }
}

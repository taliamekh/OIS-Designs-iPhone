using System;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Ois.Recognition;

namespace Ois.Rooms.Tests
{
    public sealed class StructuralJunctionTests
    {
        [Test]
        public void OrientedSourceJunctionsRecoverWallsAndOnlyWallHostedOpeningEndpoints()
        {
            const int size = 400, gridSize = 40;
            var wall = new byte[size * size];
            var door = new byte[wall.Length];
            var window = new byte[wall.Length];
            Fill(wall, 49, 55, 61, 345, 255);
            Fill(wall, 339, 55, 351, 345, 255);
            Fill(wall, 55, 49, 345, 61, 255);
            Fill(wall, 55, 339, 345, 351, 255);
            Fill(wall, 145, 49, 244, 61, 0);
            Fill(door, 145, 49, 244, 61, 255);
            // An interior icon and endpoint pair must not create a wall/cut.
            Fill(door, 145, 199, 244, 211, 255);
            var values = new byte[17 * gridSize * gridSize];
            Peak(6, 5, 5);   // top-left: right/down
            Peak(7, 34, 5);  // top-right: down/left
            Peak(4, 34, 34); // bottom-right: up/left
            Peak(5, 5, 34);  // bottom-left: up/right
            Peak(13, 14, 5); Peak(14, 24, 5);
            Peak(13, 14, 20); Peak(14, 24, 20);
            var heatmaps = new PlanStructuralHeatmaps(gridSize, gridSize, size, size, values);
            var evidence = new PlanStructuralEvidence(size, size, wall, door, window, heatmaps: heatmaps);
            var raster = wall.Select(value => (byte)(255 - value)).ToArray();
            var source = new RecognitionMask(raster, size, size, 80, CancellationToken.None);
            Assert.That(StructuralJunctionCandidate.TryExtract(evidence, source, CancellationToken.None,
                out var candidate), Is.True);
            var origin = new PlanCoordinate(55, 55);
            var graph = new RoomGraph(source, origin, CancellationToken.None);
            graph.Reconstruct(candidate.Horizontal, candidate.Vertical);
            StructuralJunctionCandidate.ProjectOpenings(graph, evidence, candidate, source.Frame(origin), CancellationToken.None);
            Assert.That(graph.Rooms.Count, Is.EqualTo(1), string.Join(", ", graph.Issues));
            Assert.That(graph.Walls.Count, Is.EqualTo(4));
            Assert.That(graph.Openings.Count, Is.EqualTo(1));
            Assert.That(graph.Openings[0].Kind, Is.EqualTo(ProposedOpeningKind.Door));
            Assert.That((graph.Openings[0].End - graph.Openings[0].Start).Length, Is.EqualTo(1.25).Within(.03));
            Assert.That(heatmaps.SourcePoint(5, 5).X, Is.EqualTo(54.5));
            values[6 * gridSize * gridSize + 5 * gridSize + 5] = 0;
            Assert.That(heatmaps.Values.Span[6 * gridSize * gridSize + 5 * gridSize + 5], Is.EqualTo(255));

            void Peak(int channel, int x, int y) => values[channel * gridSize * gridSize + y * gridSize + x] = 255;
            void Fill(byte[] map, int left, int top, int right, int bottom, byte value)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) map[y * size + x] = value;
            }
        }

        [Test]
        public void OpeningEndpointsAreUsedOnceAndUnequalRawExtentsBecomeOneCut()
        {
            const int size = 400, gridSize = 80;
            var wall = new byte[size * size]; var window = new byte[wall.Length];
            var door = new byte[wall.Length]; var values = new byte[17 * gridSize * gridSize];
            Fill(wall, 46, 52, 58, 347, 255); Fill(wall, 341, 52, 353, 347, 255);
            Fill(wall, 52, 46, 347, 58, 255); Fill(wall, 52, 341, 347, 353, 255);
            Fill(window, 100, 46, 220, 58, 255);
            Fill(window, 260, 46, 320, 58, 255);
            Fill(window, 100, 341, 220, 353, 255);
            Peak(6, 10, 10); Peak(7, 69, 10); Peak(4, 69, 69); Peak(5, 10, 69);
            Peak(13, 20, 10); Peak(14, 44, 10);
            // This weaker alternative shares the first endpoint. Its shorter
            // span differs by .75m, beyond the former centre/length dedup rule.
            Peak(14, 32, 10, 180);
            Peak(13, 52, 10); Peak(14, 64, 10);
            Peak(13, 20, 69); Peak(14, 44, 69);
            var heatmaps = new PlanStructuralHeatmaps(gridSize, gridSize, size, size, values);
            var evidence = new PlanStructuralEvidence(size, size, wall, door, window, heatmaps: heatmaps);
            var mask = new RecognitionMask(wall.Select(value => (byte)(255 - value)).ToArray(),
                size, size, 80, CancellationToken.None);
            Assert.That(StructuralJunctionCandidate.TryExtract(evidence, mask, CancellationToken.None,
                out var candidate), Is.True);
            var origin = new PlanCoordinate(52, 52);
            var graph = new RoomGraph(mask, origin, CancellationToken.None);
            graph.Reconstruct(candidate.Horizontal, candidate.Vertical);
            int rooms = graph.Rooms.Count, walls = graph.Walls.Count;
            StructuralJunctionCandidate.ProjectOpenings(graph, evidence, candidate, mask.Frame(origin), CancellationToken.None);
            Assert.That(graph.Rooms.Count, Is.EqualTo(rooms));
            Assert.That(graph.Walls.Count, Is.EqualTo(walls));
            Assert.That(graph.Openings.Count, Is.EqualTo(3));
            Assert.That(graph.Openings.All(opening => opening.Kind == ProposedOpeningKind.Window), Is.True);
            Assert.That(graph.Openings.Select(opening => (opening.End - opening.Start).Length).OrderBy(length => length),
                Is.EqualTo(new[] { .75, 1.5, 1.5 }).Within(.03));

            void Peak(int channel, int x, int y, byte confidence = 255) =>
                values[channel * gridSize * gridSize + y * gridSize + x] = confidence;
            void Fill(byte[] map, int left, int top, int right, int bottom, byte value)
            {
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++) map[y * size + x] = value;
            }
        }

        [Test]
        public void ApertureOverlapUsesTheHostAxisAndPreservesDistinctCuts()
        {
            ProposedOpening Cut(double left, double right, double y = 0) =>
                new ProposedOpening(ProposedOpeningKind.Window, new PlanCoordinate(left, y), new PlanCoordinate(right, y));
            Assert.That(StructuralJunctionCandidate.SameHostAperture(Cut(0, 2), Cut(.1, .9)), Is.True);
            Assert.That(StructuralJunctionCandidate.SameHostAperture(Cut(0, 1), Cut(1.15, 2.15)), Is.False);
            Assert.That(StructuralJunctionCandidate.SameHostAperture(Cut(0, 1), Cut(0, 1, .12)), Is.False);
            Assert.That(StructuralJunctionCandidate.SameHostAperture(Cut(0, 1),
                new ProposedOpening(ProposedOpeningKind.Door, new PlanCoordinate(.5, -.4), new PlanCoordinate(.5, .4))), Is.False);
        }

        [Test]
        public void AbsentJunctionsNeverInventAHouseEnvelope()
        {
            var pixels = Enumerable.Repeat((byte)250, 64 * 64).ToArray();
            for (int x = 10; x <= 54; x++) { pixels[10 * 64 + x] = 20; pixels[54 * 64 + x] = 20; }
            for (int y = 10; y <= 54; y++) { pixels[y * 64 + 10] = 20; pixels[y * 64 + 54] = 20; }
            var mask = new RecognitionMask(pixels, 64, 64, 20, CancellationToken.None);
            var empty = new byte[pixels.Length];
            var heatmaps = new PlanStructuralHeatmaps(16, 16, 64, 64, new byte[17 * 16 * 16]);
            var evidence = new PlanStructuralEvidence(64, 64, empty, empty, empty, heatmaps: heatmaps);
            Assert.That(StructuralJunctionCandidate.TryExtract(evidence, mask, CancellationToken.None, out _), Is.False);
            Assert.Throws<ArgumentException>(() => new PlanStructuralHeatmaps(16, 16, 64, 64, new byte[16]));
            Assert.Throws<ArgumentException>(() => new PlanStructuralEvidence(16, 16, new byte[256],
                new byte[256], new byte[256], heatmaps: heatmaps));
        }
    }
}

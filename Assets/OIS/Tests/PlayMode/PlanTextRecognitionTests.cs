using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Recognition;
using UnityEngine.TestTools;

namespace Ois.RoomPreview.Tests
{
    public sealed class PlanTextRecognitionTests
    {
        [Test]
        public void MultilineNamesAreAssociatedOnlyWithTheirContainingRoom()
        {
            var page = new PlanTextPage(800, 400, new[]
            {
                Line("KITCHEN", 70, 70, 80, 16),
                Line("BEDROOM", 330, 60, 90, 16), Line("1", 370, 83, 10, 16),
                Line("LIVING /", 570, 60, 90, 16), Line("DINING", 580, 82, 70, 16),
                Line("4500", 10, 210, 55, 14), Line("GROUND FLOOR PLAN", 280, 310, 180, 20),
                Line("KITCHEN AREA 12 m2", 30, 240, 150, 16)
            });
            var labels = PlanRoomLabels.Match(page, new IReadOnlyList<PlanCoordinate>[]
            { Room(20, 20, 220, 180), Room(270, 20, 220, 180), Room(520, 20, 230, 180) });
            Assert.That(labels.Select(label => label.Name), Is.EqualTo(new[] { "Kitchen", "Bedroom 1", "Living/Dining" }));
            Assert.That(labels.All(label => label.RequiresReview && label.EvidenceText.Length > 0), Is.True);
        }

        [Test]
        public void RotatedMultilineLabelsUseSourcePixels()
        {
            var page = new PlanTextPage(500, 500, new[]
            {
                Line("BEDROOM", 100, 100, 16, 90, 90), Line("2", 77, 139, 16, 10, 90),
                Line("W.C.", 300, 100, 16, 45, -90), Line("W.I.R.", 300, 300, 16, 55, -90)
            });
            var labels = PlanRoomLabels.Match(page, new IReadOnlyList<PlanCoordinate>[]
            { Room(40, 40, 140, 190), Room(250, 50, 100, 150), Room(250, 250, 100, 150) });
            Assert.That(labels.Select(label => label.Name), Is.EqualTo(new[] { "Bedroom 2", "WC", "WIR" }));
            Assert.That(labels[0].Bounds.Centre.X, Is.InRange(75, 115));
        }

        [Test]
        public void WordSpansSeparateNamesFromDimensionsAndOtherRoomsOnOneLine()
        {
            var words = new[]
            {
                Word("Kitchen", 40, 80, 64), Word("3.43", 110, 80, 35), Word("x", 150, 80, 10), Word("2.94m", 165, 80, 45),
                Word("Bedroom", 290, 80, 80), Word("1", 377, 80, 10),
                Word("Living", 540, 80, 50), Word("/", 595, 80, 8), Word("Dining", 610, 80, 55)
            };
            var page = new PlanTextPage(800, 300, new[] { new PlanTextLine(string.Join(" ", words.Select(word => word.Text)), words) });
            var labels = PlanRoomLabels.Match(page, new IReadOnlyList<PlanCoordinate>[]
            { Room(20, 20, 220, 180), Room(270, 20, 220, 180), Room(520, 20, 230, 180) });
            Assert.That(labels.Select(label => label.Name), Is.EqualTo(new[] { "Kitchen", "Bedroom 1", "Living/Dining" }));
            Assert.That(labels[0].Bounds.Right, Is.EqualTo(104), "Dimension words must not enlarge the label bounds.");
            Assert.That(labels[0].EvidenceText, Is.EqualTo("Kitchen"));
        }

        [Test]
        public void AmbiguousAndConflictingNamesDoNotRenameRooms()
        {
            var page = new PlanTextPage(500, 400, new[]
            { Line("KITCHEN", 80, 80, 90, 16), Line("BEDROOM 1", 90, 130, 100, 16), Line("WC", 295, 100, 20, 16) });
            var labels = PlanRoomLabels.Match(page, new IReadOnlyList<PlanCoordinate>[]
            { Room(30, 30, 220, 220), Room(270, 30, 130, 200), Room(280, 40, 130, 200) });
            Assert.That(labels, Is.Empty);
            Assert.That(PlanRoomLabels.Match(new PlanTextPage(300, 300, new[] { Line("KITCHEN", 80, 80, 60, 16) }),
                new IReadOnlyList<PlanCoordinate>[] { Room(0, 0, 100, 200) }), Is.Empty,
                "A label crossing a wall must not use a nearest-room fallback.");
        }

        [Test]
        public void PrintedStAbbreviationKeepsItsLiteralMeaningOpenForReview()
        {
            var labels = PlanRoomLabels.Match(new PlanTextPage(200, 200,
                new[] { Line("ST", 60, 60, 25, 16) }),
                new IReadOnlyList<PlanCoordinate>[] { Room(20, 20, 150, 150) });
            Assert.That(labels.Single().Name, Is.EqualTo("ST"));
            Assert.That(labels.Single().SourceText, Is.EqualTo("ST"));
            Assert.That(labels.Single().RequiresReview, Is.True);
        }

        [Test]
        public void OpenInteriorKeepsActualLivingAndSleepingCaptionsBesideJoineryText()
        {
            var page = new PlanTextPage(600, 400, new[]
            {
                Line("MASTER BEDROOM", 50, 60, 160, 20), Line("KITCHEN", 50, 260, 100, 20),
                Line("LIVING", 300, 260, 90, 20), Line("pantry", 55, 330, 60, 16)
            });
            var polygons = new IReadOnlyList<PlanCoordinate>[] { Room(20, 20, 550, 360) };
            var label = PlanRoomLabels.Match(page, polygons).Single();
            Assert.That(label.Name, Is.EqualTo("Kitchen/Living/Master Bedroom"));
            Assert.That(label.SourceText, Does.Contain("pantry"));
            Assert.That(label.RequiresReview, Is.True);
            foreach (string conflict in new[] { "BEDROOM 1", "BATHROOM", "ENSUITE" })
            {
                var conflicting = new PlanTextPage(600, 400, new[]
                { Line(conflict, 50, 60, 160, 20), Line("KITCHEN", 50, 260, 100, 20), Line("LIVING", 300, 260, 90, 20) });
                Assert.That(PlanRoomLabels.Match(conflicting, polygons), Is.Empty);
            }
        }

        [TestCase("12.5 m2")]
        [TestCase("KITCHEN AREA")]
        [TestCase("GROUND FLOOR PLAN")]
        [TestCase("BEDROOM 1 4500 x 3200")]
        [TestCase("4500")]
        [TestCase("BEDROOM 0")]
        public void DimensionsAreasAndTitlesAreNotRoomLabels(string text)
        {
            Assert.That(PlanRoomLabels.TryName(text, out _), Is.False);
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [UnityTest]
        public IEnumerator WindowsOcrReadsFreshBoundedPixelsInProcess()
        {
            // A new blank raster exercises the production WinRT ABI, language engine,
            // SoftwareBitmap, all four passes and lifetime cleanup without a fixture.
            // Real-plan acceptance tests separately check actual recognized room text.
            var raster = Enumerable.Repeat((byte)255, 320 * 240).ToArray();
            Task<PlanTextPage> operation = Task.Run(() => WindowsPlanOcr.Recognize(raster, 320, 240, CancellationToken.None));
            while (!operation.IsCompleted) yield return null;
            if (operation.IsFaulted) throw operation.Exception.InnerException;
            Assert.That(operation.Result.Width, Is.EqualTo(320));
            Assert.That(operation.Result.Height, Is.EqualTo(240));
            Assert.That(operation.Result.Lines, Is.Empty);
        }

        [Test]
        public void WindowsOcrHonoursCancellationBeforeNativeCalls()
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => WindowsPlanOcr.Recognize(new byte[20 * 20], 20, 20, cancelled.Token));
            Assert.Throws<ArgumentException>(() => WindowsPlanOcr.Recognize(new byte[1], 2049, 1, CancellationToken.None));
        }
#endif

        static PlanTextLine Line(string text, double left, double top, double width, double height, double angle = 0) =>
            new(text, new[] { new PlanTextWord(text, new PlanTextBounds(left, top, width, height)) }, angle);

        static PlanTextWord Word(string text, double left, double top, double width) =>
            new(text, new PlanTextBounds(left, top, width, 16));

        static IReadOnlyList<PlanCoordinate> Room(double x, double y, double width, double height) =>
            new[] { new PlanCoordinate(x, y), new PlanCoordinate(x + width, y),
                new PlanCoordinate(x + width, y + height), new PlanCoordinate(x, y + height) };
    }
}

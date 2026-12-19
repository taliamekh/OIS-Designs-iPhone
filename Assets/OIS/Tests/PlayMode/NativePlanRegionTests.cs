#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Recognition;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class NativePlanRegionTests
    {
        [UnityTest]
        public IEnumerator VectorRegionMatchesDisplayedPage() => CompareRegion("01-vector-cottage.pdf");

        [UnityTest]
        public IEnumerator OffsetCropRotatedRegionMatchesDisplayedPage() => CompareRegion("04-offset-crop-rotated.pdf");

        [TestCase("MEDIA ROOM", "Media")]
        [TestCase("FAMILY ROOM", "Family")]
        [TestCase("L'DRY", "Laundry")]
        [TestCase("PWD", "Powder Room")]
        [TestCase("LINEN", "Linen")]
        [TestCase("BROOM", "Broom")]
        [TestCase("HER WIR", "Her WIR")]
        [TestCase("HIS WIR", "His WIR")]
        [TestCase("Butler's Pantry", "Butler's Pantry")]
        public void CommonAliasesRetainTheirSourceMeaning(string evidence, string expected)
        {
            Assert.That(PlanRoomLabels.TryName(evidence, out string name), Is.True);
            Assert.That(name, Is.EqualTo(expected));
        }

        [Test]
        public void OpenPlanCombinesOnlyCompatibleRecognizedUses()
        {
            var lines = new[] { Label("KITCHEN", 50), Label("LIVING", 140), Label("DINING", 230) };
            var polygons = new IReadOnlyList<PlanCoordinate>[]
            { new[] { new PlanCoordinate(0, 0), new PlanCoordinate(400, 0), new PlanCoordinate(400, 200), new PlanCoordinate(0, 200) } };
            var labels = PlanRoomLabels.Match(new PlanTextPage(400, 200, lines), polygons);
            Assert.That(labels.Count, Is.EqualTo(1));
            Assert.That(labels[0].Name, Is.EqualTo("Kitchen/Living/Dining"));
            Assert.That(labels[0].EvidenceText, Is.EqualTo("KITCHEN LIVING DINING"));
            Assert.That(labels[0].RequiresReview, Is.True);
            var incompatible = new PlanTextPage(400, 200, lines.Concat(new[] { Label("BEDROOM 1", 310) }));
            Assert.That(PlanRoomLabels.Match(incompatible, polygons), Is.Empty,
                "A merged bedroom and kitchen must not be presented as a valid open-plan room.");
        }

        static PlanTextLine Label(string text, double left) =>
            new(text, new[] { new PlanTextWord(text, new PlanTextBounds(left, 80, 60, 16)) });

        static IEnumerator CompareRegion(string filename)
        {
            string fixtureDirectory = Environment.GetEnvironmentVariable("OIS_PLAN_FIXTURES");
            if (string.IsNullOrEmpty(fixtureDirectory) && Application.isEditor)
                fixtureDirectory = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Tools", "FloorPlanFixtures", "fixtures");
            if (string.IsNullOrEmpty(fixtureDirectory))
                Assert.Ignore("Set OIS_PLAN_FIXTURES to the authored native PDF fixtures when running outside the Editor.");
            string source = Path.Combine(fixtureDirectory, filename);
            Assert.That(File.Exists(source), Is.True, "The authored native PDF fixture must be available: " + source);
            string directory = Path.Combine(Path.GetTempPath(), "ois-native-region-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string fullPath = Path.Combine(directory, "full.png");
            string regionPath = Path.Combine(directory, "region.png");
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                Task render = Task.Run(() =>
                {
                    using var apartment = WindowsPlanNative.Enter();
                    WindowsPlanNative.RenderPdf(source, 0, 2048, fullPath, cancellation.Token);
                    WindowsPlanNative.RenderPdfRegion(source, 0, 2048, .2, .25, .8, .85, regionPath, cancellation.Token);
                }, cancellation.Token);
                while (!render.IsCompleted) yield return null;
                render.GetAwaiter().GetResult();

                var full = ReadPixels(fullPath);
                var region = ReadPixels(regionPath);
                Assert.That(Math.Max(full.Width, full.Height), Is.InRange(2044, 2048));
                Assert.That(Math.Max(region.Width, region.Height), Is.InRange(2044, 2048));
                Assert.That(region.Width, Is.LessThanOrEqualTo(2048));
                Assert.That(region.Height, Is.LessThanOrEqualTo(2048));
                Assert.That(region.Width / (double)region.Height,
                    Is.EqualTo(full.Width / (double)full.Height).Within(.006),
                    "The equal normalized spans preserve the displayed page aspect ratio.");

                // Compare physical content, not PNG bytes: the direct native crop has
                // more detail than the corresponding part of the bounded full preview.
                // Mean ink in small cells retains authored walls/ticks while tolerating
                // antialiasing, font hinting and one-pixel DPI destination rounding.
                double[] expected = InkCells(full, .2, .25, .8, .85);
                double[] actual = InkCells(region, 0, 0, 1, 1);
                double expectedMean = expected.Average(), actualMean = actual.Average();
                double correlation = Correlation(expected, actual);
                double difference = expected.Zip(actual, (a, b) => Math.Abs(a - b)).Average();
                TestContext.WriteLine($"{filename}: full={full.Width}x{full.Height}, region={region.Width}x{region.Height}, " +
                    $"ink={expectedMean:F5}/{actualMean:F5}, correlation={correlation:F5}, mean error={difference:F5}");
                Assert.That(expectedMean, Is.GreaterThan(.002), "The reference region must contain real authored linework.");
                Assert.That(actualMean / expectedMean, Is.InRange(.8, 1.25), "The region must retain the same amount of physical linework.");
                Assert.That(correlation, Is.GreaterThan(.88),
                    "Native SourceRect must select the upright displayed page region, including PDF CropBox and Rotation.");
                Assert.That(difference, Is.LessThan(.04), "Native region content must agree spatially with the full-page crop.");
            }
            finally
            {
                if (File.Exists(fullPath)) File.Delete(fullPath);
                if (File.Exists(regionPath)) File.Delete(regionPath);
                if (Directory.Exists(directory)) Directory.Delete(directory);
            }
        }

        static Pixels ReadPixels(string path)
        {
            var (bytes, width, height) = PlanRaster.ReadPng(path, 2048);
            Texture2D texture = PlanRaster.Read(bytes, width, height, readable: true);
            try { return new Pixels(texture.GetPixels32(), width, height); }
            finally { Object.Destroy(texture); }
        }

        static double[] InkCells(Pixels image, double left, double top, double right, double bottom)
        {
            const int grid = 64;
            var cells = new double[grid * grid];
            for (int row = 0; row < grid; row++)
            {
                int y0 = Math.Max(0, (int)Math.Floor((top + (bottom - top) * row / grid) * image.Height));
                int y1 = Math.Min(image.Height, (int)Math.Floor((top + (bottom - top) * (row + 1) / grid) * image.Height));
                for (int column = 0; column < grid; column++)
                {
                    int x0 = Math.Max(0, (int)Math.Floor((left + (right - left) * column / grid) * image.Width));
                    int x1 = Math.Min(image.Width, (int)Math.Floor((left + (right - left) * (column + 1) / grid) * image.Width));
                    long ink = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            // Unity arrays are bottom-up; all PDF rectangles are top-down.
                            Color32 color = image.Values[(image.Height - 1 - y) * image.Width + x];
                            int luminance = (77 * color.r + 150 * color.g + 29 * color.b + 128) >> 8;
                            ink += ((255 - luminance) * color.a + 127) / 255;
                        }
                    cells[row * grid + column] = ink / (255.0 * Math.Max(1, (x1 - x0) * (y1 - y0)));
                }
            }
            return cells;
        }

        static double Correlation(double[] a, double[] b)
        {
            double meanA = a.Average(), meanB = b.Average();
            double aa = 0, bb = 0, ab = 0;
            for (int i = 0; i < a.Length; i++)
            {
                double x = a[i] - meanA, y = b[i] - meanB;
                aa += x * x; bb += y * y; ab += x * y;
            }
            return aa > 0 && bb > 0 ? ab / Math.Sqrt(aa * bb) : 0;
        }

        readonly struct Pixels
        {
            public Color32[] Values { get; }
            public int Width { get; }
            public int Height { get; }
            public Pixels(Color32[] values, int width, int height) { Values = values; Width = width; Height = height; }
        }
    }
}
#endif

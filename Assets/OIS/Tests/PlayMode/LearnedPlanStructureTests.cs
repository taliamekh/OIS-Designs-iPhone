using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Recognition;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class LearnedPlanStructureTests
    {
        const int Side = 512;
        const int Plane = Side * Side;

        [Test]
        public void DownsamplingMatchesIndependentPillowRgbaReference()
        {
            const int width = 641, height = 333;
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[(height - 1 - y) * width + x] = new Color32((byte)((x * 17 + y * 31) % 256),
                        (byte)((x * 7 + y * 19 + 43) % 256), (byte)((x * 29 + y * 3 + 113) % 256), (byte)((x * 11 + y * 13) % 256));
            var actual = LearnedPlanStructure.Prepare(pixels, width, height, CancellationToken.None);
            using var hash = SHA256.Create();
            string digest = BitConverter.ToString(hash.ComputeHash(actual.Rgb)).Replace("-", "").ToLowerInvariant();
            // Independent PIL alpha_composite(white), RGB BILINEAR resize 512x266,
            // then centred white 512x512 canvas; this hashes every byte, not samples.
            Assert.That(digest, Is.EqualTo("50383e3245a412e5bce5b4be2413b2c9625774c1d87e4f5a10005b34fcde3c9c"));
        }

        [TestCase(1024, 129, 512, 64, 0, 224)]
        [TestCase(1024, 131, 512, 66, 0, 223)]
        [TestCase(2000, 777, 512, 199, 0, 156)]
        [TestCase(777, 2000, 199, 512, 156, 0)]
        public void PaddingUsesPythonEvenRoundingAndFloorCentre(int width, int height, int innerWidth, int innerHeight, int left, int top)
        {
            var frame = new LearnedPlanStructure.Frame(width, height);
            Assert.That(frame.InnerWidth, Is.EqualTo(innerWidth));
            Assert.That(frame.InnerHeight, Is.EqualTo(innerHeight));
            Assert.That(frame.Left, Is.EqualTo(left));
            Assert.That(frame.Top, Is.EqualTo(top));
        }

        [TestCase(0, 20, 30)]
        [TestCase(1, 30, 491)]
        [TestCase(2, 491, 481)]
        [TestCase(3, 481, 20)]
        public void InputTurnsAndInverseOutputLocationsMatchTorch(int turns, int rotatedX, int rotatedY)
        {
            var input = new float[3 * Plane];
            input[30 * Side + 20] = .625f;
            input[Plane + 30 * Side + 20] = -.25f;
            var rotated = LearnedPlanStructure.RotateInput(input, turns);
            Assert.That(rotated[rotatedY * Side + rotatedX], Is.EqualTo(.625f));
            Assert.That(rotated[Plane + rotatedY * Side + rotatedX], Is.EqualTo(-.25f));
            Assert.That(LearnedPlanStructure.RotatedIndex(20, 30, turns, Side), Is.EqualTo(rotatedY * Side + rotatedX));
        }

        [Test]
        public void RestoredProbabilitiesUseOnlyTheUnpaddedTopDownSourceFrame()
        {
            var frame = new LearnedPlanStructure.Frame(16, 32);
            var map = Enumerable.Repeat(1f, Plane).ToArray();
            for (int y = 0; y < Side; y++)
                for (int x = frame.Left; x < frame.Left + frame.InnerWidth; x++) map[y * Side + x] = 0;
            Assert.That(LearnedPlanStructure.Restore(map, frame, CancellationToken.None), Is.All.EqualTo(0),
                "White-padding predictions must never bleed into source pixels.");
            for (int y = 0; y < Side; y++)
                for (int x = frame.Left; x < frame.Left + frame.InnerWidth; x++) map[y * Side + x] = y / 511f;
            var restored = LearnedPlanStructure.Restore(map, frame, CancellationToken.None);
            Assert.That(restored.Length, Is.EqualTo(16 * 32));
            Assert.That(restored[0], Is.EqualTo(4));
            Assert.That(restored[16 * 31], Is.EqualTo(251), "The last source row must remain at the bottom.");
        }

        [Test]
        public void StructuralChannelsRemainIndependentProbabilitiesAfterRotationAveraging()
        {
            var sum = new float[3 * Plane];
            for (int turn = 0; turn < 4; turn++)
            {
                var raw = new float[20 * Plane];
                for (int i = 0; i < Plane; i++)
                {
                    raw[17 * Plane + i] = .8f;
                    raw[18 * Plane + i] = .6f;
                    raw[19 * Plane + i] = .2f;
                }
                raw[19 * Plane + LearnedPlanStructure.RotatedIndex(71, 137, turn, Side)] = 1;
                LearnedPlanStructure.Accumulate(raw, sum, turn, Side, CancellationToken.None);
            }
            var evidence = LearnedPlanStructure.Evidence(sum, 4, new LearnedPlanStructure.Frame(Side, Side), CancellationToken.None);
            Assert.That(evidence.WallProbability.ToArray(), Is.All.EqualTo(204));
            Assert.That(evidence.DoorProbability.ToArray(), Is.All.EqualTo(153));
            Assert.That(evidence.WindowProbability.Span[137 * Side + 71], Is.EqualTo(255));
            Assert.That(evidence.WindowProbability.Span[137 * Side + 72], Is.EqualTo(51));
            Assert.That(evidence.Engine, Is.EqualTo("ois-plan-detector-v1"));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(-.01f)]
        [TestCase(1.01f)]
        public void InvalidProbabilitiesInAnyChannelOrPaddingAreRejected(float invalid)
        {
            var raw = new float[20 * Plane];
            raw[12 * Plane] = invalid;
            Assert.Throws<IOException>(() => LearnedPlanStructure.Accumulate(raw, new float[3 * Plane], 0, Side, CancellationToken.None));
            var sum = new float[3 * Plane];
            sum[2 * Plane] = invalid;
            Assert.Throws<IOException>(() => LearnedPlanStructure.Evidence(sum, 1,
                new LearnedPlanStructure.Frame(16, 16), CancellationToken.None));
        }

        [Test]
        public void CancellationAndProductionBoundsAreCheckedBeforeGpuScheduling()
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => LearnedPlanStructure.RecognizeAsync(new Color32[256], 16, 16, cancelled.Token).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => LearnedPlanStructure.RecognizeAsync(new Color32[16 * 2101], 16, 2101, CancellationToken.None).GetAwaiter().GetResult());
        }

        [Test]
        public void IndependentSyntheticPlanDecodesDirectProbabilitiesAndKeepsEmptyEvidenceFallback()
        {
            var raw = new float[20 * Plane];
            // Independent asymmetric enclosure with a horizontal door gap.
            for (int y = 73; y <= 411; y++)
            for (int x = 61; x <= 449; x++)
            {
                bool boundary = x <= 69 || x >= 441 || y <= 81 || y >= 403;
                bool door = y <= 81 && x >= 187 && x <= 249;
                if (boundary) raw[(door ? 18 : 17) * Plane + y * Side + x] = 1;
            }
            Peak(6, 65, 77); Peak(7, 445, 77);
            Peak(4, 445, 407); Peak(5, 65, 407);
            Peak(13, 187, 77); Peak(14, 249, 77);
            var frame = new LearnedPlanStructure.Frame(Side, Side);
            var sum = new float[3 * Plane];
            LearnedPlanStructure.Accumulate(raw, sum, 0, Side, CancellationToken.None);
            var evidence = LearnedPlanStructure.Evidence(sum, 1, frame, CancellationToken.None,
                LearnedPlanStructure.ExtractHeatmaps(raw, frame, CancellationToken.None));
            var raster = evidence.WallProbability.ToArray().Select(v => (byte)(255 - v)).ToArray();
            var origin = new PlanCoordinate(65, 77);
            var calibration = new PlanCalibration(new MeasuredSpan(origin, new PlanCoordinate(445, 77), 4.75), origin,
                new MeasuredSpan(origin, new PlanCoordinate(65, 407), 4.125));
            var direct = PlanRecognizer.Propose(raster, Side, Side, calibration, structure: evidence);
            Assert.That(direct.Rooms.Count, Is.EqualTo(1));
            Assert.That(direct.Walls.Count, Is.EqualTo(4));
            Assert.That(direct.Openings.Count, Is.EqualTo(1));
            var baseline = PlanRecognizer.Propose(raster, Side, Side, calibration);
            var empty = new byte[Plane];
            var fallback = PlanRecognizer.Propose(raster, Side, Side, calibration,
                structure: new PlanStructuralEvidence(Side, Side, empty, empty, empty));
            Assert.That(fallback.Rooms.Count, Is.EqualTo(baseline.Rooms.Count));
            Assert.That(fallback.Walls.Count, Is.EqualTo(baseline.Walls.Count));
            Assert.That(fallback.Engine, Is.EqualTo(PlanRecognitionResult.HeuristicEngine));

            void Peak(int channel, int x, int y) => raw[channel * Plane + y * Side + x] = 1;
        }

        [Test]
        public void Optional1024ModeKeepsSourceBoundsAndRejectsRotationEnsembling()
        {
            var frame = new LearnedPlanStructure.Frame(1186, 2101, 1024);
            Assert.That(frame.ModelSide, Is.EqualTo(1024));
            Assert.That(frame.InnerWidth, Is.EqualTo(578));
            Assert.That(frame.InnerHeight, Is.EqualTo(1024));
            Assert.That(frame.Left, Is.EqualTo(223));
            Assert.That(frame.Top, Is.EqualTo(0));
            var pixels = new Color32[16 * 16];
            Assert.Throws<ArgumentException>(() => LearnedPlanStructure.RecognizeAsync(pixels, 16, 16,
                CancellationToken.None, fourRotations: true, modelSide: 1024).GetAwaiter().GetResult());
            Assert.Throws<ArgumentOutOfRangeException>(() => LearnedPlanStructure.RecognizeAsync(pixels, 16, 16,
                CancellationToken.None, modelSide: 768).GetAwaiter().GetResult());
        }

        [Test]
        public void OrientedHeatmapsRetainRawSigmoidChannelsAndExcludePadding()
        {
            var frame = new LearnedPlanStructure.Frame(32, 16);
            var raw = new float[PlanStructuralHeatmaps.ChannelCount * Plane];
            int gridPlane = frame.InnerWidth * frame.InnerHeight;
            // Values in padded rows must never enter the unpadded evidence grid.
            raw[(frame.Top - 1) * Side] = 1;
            raw[frame.Top * Side + frame.Left] = .2f;
            raw[13 * Plane + frame.Top * Side + frame.Left] = .6f;
            raw[16 * Plane + (frame.Top + frame.InnerHeight - 1) * Side + frame.Left + frame.InnerWidth - 1] = 1;
            var grid = LearnedPlanStructure.ExtractHeatmaps(raw, frame, CancellationToken.None);
            Assert.That(grid.GridWidth, Is.EqualTo(512));
            Assert.That(grid.GridHeight, Is.EqualTo(256));
            Assert.That(grid.SourceWidth, Is.EqualTo(32));
            Assert.That(grid.SourceHeight, Is.EqualTo(16));
            Assert.That(grid.Values.Length, Is.EqualTo(17 * gridPlane));
            Assert.That(grid.Values.Span[0], Is.EqualTo(51), "An already-sigmoid .2 response must stay .2.");
            Assert.That(grid.Values.Span[13 * gridPlane], Is.EqualTo(153));
            Assert.That(grid.Values.Span[17 * gridPlane - 1], Is.EqualTo(255));
            Assert.That(grid.Values.Span[1], Is.EqualTo(0));
            var point = grid.SourcePoint(0, 0);
            Assert.That(point.X, Is.EqualTo(.5 * 32 / 512 - .5).Within(1e-10));
            Assert.That(point.Y, Is.EqualTo(.5 * 16 / 256 - .5).Within(1e-10));
        }

        [Test]
        public void UnrotatedJunctionGridRemainsIndependentOfAveragedProbabilities()
        {
            var frame = new LearnedPlanStructure.Frame(16, 16);
            var raw = new float[17 * Plane];
            raw[13 * Plane + 20 * Side + 30] = .8f;
            var grid = LearnedPlanStructure.ExtractHeatmaps(raw, frame, CancellationToken.None);
            var evidence = LearnedPlanStructure.Evidence(new float[3 * Plane], 4, frame, CancellationToken.None, grid);
            Assert.That(evidence.Heatmaps, Is.SameAs(grid));
            Assert.That(evidence.Heatmaps.Values.Span[13 * Plane + 20 * Side + 30], Is.EqualTo(204));
            Assert.That(evidence.Heatmaps.Values.Span[14 * Plane + 20 * Side + 30], Is.EqualTo(0),
                "Structural rotation averaging must not permute or average the preserved turn-zero responses.");
        }

        [Test]
        public void Optional1024HeatmapChannelStrideAndSourcePixelCentresStayExact()
        {
            const int side = 1024, plane = side * side;
            var frame = new LearnedPlanStructure.Frame(16, 2048, side);
            var raw = new float[17 * plane];
            raw[16 * plane + 1023 * side + frame.Left + 7] = .4f;
            var grid = LearnedPlanStructure.ExtractHeatmaps(raw, frame, CancellationToken.None);
            Assert.That(grid.GridWidth, Is.EqualTo(8));
            Assert.That(grid.GridHeight, Is.EqualTo(1024));
            Assert.That(grid.Values.Span[17 * 8 * 1024 - 1], Is.EqualTo(102));
            Assert.That(grid.Values.Span[0], Is.EqualTo(0));
            var last = grid.SourcePoint(7, 1023);
            Assert.That(last.X, Is.EqualTo(14.5));
            Assert.That(last.Y, Is.EqualTo(2046.5));
        }

        [Test]
        public void OriginalReferencePreprocessingMatchesExportedCpuInput() =>
            CompareReferencePreprocessing(Side, "OIS_MODEL_REFERENCE");

        [Test]
        public void Optional1024PreprocessingMatchesExportedCpuInput() =>
            CompareReferencePreprocessing(1024, "OIS_MODEL_REFERENCE_1024");

        static void CompareReferencePreprocessing(int modelSide, string environment)
        {
            string directory = ReferenceDirectory(environment);
            string metadata = Path.Combine(directory, "metadata.json");
            Assert.That(File.Exists(metadata), Is.True);
            string sourcePath = (string)JObject.Parse(File.ReadAllText(metadata))["sourcePath"];
            Assert.That(File.Exists(sourcePath), Is.True, "Reference metadata must identify the verified original source.");
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(texture.LoadImage(File.ReadAllBytes(sourcePath)), Is.True);
                var prepared = LearnedPlanStructure.PrepareReference(texture.GetPixels32(), texture.width, texture.height, CancellationToken.None, modelSide);
                float[] actual = LearnedPlanStructure.Normalize(prepared.Rgb, modelSide);
                float[] expected = ReadFloats(Path.Combine(directory, "rgb.f32"), 3 * modelSide * modelSide);
                double maximum = 0, sum = 0;
                int differing = 0;
                for (int i = 0; i < actual.Length; i++)
                {
                    double error = Math.Abs(actual[i] - expected[i]);
                    maximum = Math.Max(maximum, error); sum += error;
                    if (error > 1e-7) differing++;
                }
                TestContext.WriteLine($"Original preprocessing: model={modelSide}, size={texture.width}x{texture.height}, " +
                    $"inner={prepared.Frame.InnerWidth}x{prepared.Frame.InnerHeight}, left/top={prepared.Frame.Left}/{prepared.Frame.Top}, " +
                    $"max={maximum:R}, mean={sum / actual.Length:R}, mismatches>{1e-7:R}={differing}");
                Assert.That(maximum, Is.LessThanOrEqualTo(1e-7));
            }
            finally { Object.Destroy(texture); }
        }

        [UnityTest]
        public IEnumerator GpuOutputMatchesIndependentCpuProbabilities() =>
            CompareGpuOutput(ReferenceDirectory(), Side);

        [UnityTest]
        public IEnumerator Optional1024GpuOutputMatchesCpuAndCached512ShapeRemainsValid()
        {
            string detail = ReferenceDirectory("OIS_MODEL_REFERENCE_1024");
            string standard = ReferenceDirectory();
            yield return CompareGpuOutput(standard, Side);
            yield return CompareGpuOutput(detail, 1024);
            yield return CompareGpuOutput(standard, Side);
        }

        static IEnumerator CompareGpuOutput(string directory, int modelSide)
        {
            int plane = modelSide * modelSide;
            float[] input = ReadFloats(Path.Combine(directory, "rgb.f32"), 3 * plane);
            float[] expected = ReadFloats(Path.Combine(directory, "predictions.f32"), 20 * plane);
            Task<float[]> pending = LearnedPlanStructure.PredictForValidationAsync(input, CancellationToken.None, modelSide);
            while (!pending.IsCompleted) yield return null;
            float[] actual = pending.GetAwaiter().GetResult();
            Assert.That(actual.Length, Is.EqualTo(expected.Length));
            for (int channel = 0; channel < 20; channel++)
            {
                double maximum = 0, sum = 0;
                int invalid = 0, disagreements = 0;
                for (int pixel = 0; pixel < plane; pixel++)
                {
                    int i = channel * plane + pixel;
                    if (float.IsNaN(expected[i]) || float.IsInfinity(expected[i]) || expected[i] < 0 || expected[i] > 1 ||
                        float.IsNaN(actual[i]) || float.IsInfinity(actual[i]) || actual[i] < 0 || actual[i] > 1) invalid++;
                    double error = Math.Abs(actual[i] - expected[i]);
                    maximum = Math.Max(maximum, error);
                    sum += error;
                    if (Math.Abs(expected[i] - .5f) > .002f &&
                        (actual[i] >= .5f) != (expected[i] >= .5f)) disagreements++;
                }
                TestContext.WriteLine($"side={modelSide}, channel={channel}, GPU={SystemInfo.graphicsDeviceName}, max={maximum:R}, mean={sum / plane:R}");
                Assert.That(invalid, Is.Zero);
                Assert.That(maximum, Is.LessThanOrEqualTo(.002));
                Assert.That(sum / plane, Is.LessThanOrEqualTo(.0002));
                Assert.That(disagreements, Is.Zero);
            }
            input = null; expected = null; actual = null; pending = null;
        }

        static string ReferenceDirectory(string environment = "OIS_MODEL_REFERENCE")
        {
            string directory = Environment.GetEnvironmentVariable(environment);
            if (string.IsNullOrEmpty(directory)) Assert.Ignore($"Set {environment} to the verified offline model-reference binary directory for parity checks.");
            Assert.That(Directory.Exists(directory), Is.True, directory);
            var metadata = JObject.Parse(File.ReadAllText(Path.Combine(directory, "metadata.json")));
            Assert.That((string)metadata["engine"], Is.EqualTo("ois-plan-detector-v1"));
            using var hash = SHA256.Create();
            string modelPath = Path.Combine(Application.dataPath, "Resources", "OisPlanDetector.onnx");
            string digest = BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(modelPath))).Replace("-", "").ToLowerInvariant();
            Assert.That((string)metadata["modelSha256"], Is.EqualTo(digest), "Regenerate the CPU reference for this model.");
            return directory;
        }

        static float[] ReadFloats(string path, int count)
        {
            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.EqualTo(count * sizeof(float)), path);
            var values = new float[count];
            if (BitConverter.IsLittleEndian)
            {
                Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
                return values;
            }
            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
            for (int i = 0; i < count; i++) values[i] = reader.ReadSingle();
            return values;
        }
    }
}

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Ois.Recognition;
using Unity.InferenceEngine;
using UnityEngine;

namespace Ois.RoomPreview
{
    // Local structural evidence from the original OIS detector. Channels 0..16
    // retain the oriented junction contract, followed by wall, door and window.
    internal static class LearnedPlanStructure
    {
        internal const int Side = 512;
        internal const int OutputChannels = 20;
        internal const string ResourceName = "OisPlanDetector";
        const int Precision = 22;
        static readonly SemaphoreSlim Gate = new(1, 1);
        static Model model;
        static bool firstPassComplete;

        internal static async Task<PlanStructuralEvidence> RecognizeAsync(Color32[] bottomUp, int width, int height,
            CancellationToken cancellation, bool fourRotations = false, int modelSide = Side,
            Action<string> progress = null)
        {
            Validate(bottomUp, width, height);
            ValidateSide(modelSide);
            if (Application.isMobilePlatform && (modelSide != Side || fourRotations))
                throw new IOException("Mobile plan recognition uses the bounded 512-pixel single-pass model.");
            if (modelSide == 1024 && fourRotations) throw new ArgumentException("The optional 1024 model mode supports one pass.");
            cancellation.ThrowIfCancellationRequested();
            await Gate.WaitAsync(cancellation);
            Worker worker = null;
            try
            {
                var prepared = await Task.Run(() => Prepare(bottomUp, width, height, cancellation, modelSide), cancellation);
                // Resources, tensors, scheduling, GPU readback and disposal all run
                // on Unity's main thread, even if this API was called from a worker.
                await Awaitable.MainThreadAsync();
                cancellation.ThrowIfCancellationRequested();
                progress?.Invoke("Loading wall detector...");
                if (!firstPassComplete) await Awaitable.NextFrameAsync();
                cancellation.ThrowIfCancellationRequested();
                worker = new Worker(LoadModel(modelSide), BackendType.GPUCompute);
                int plane = modelSide * modelSide;
                var sum = new float[3 * plane];
                int count = fourRotations ? 4 : 1;
                float[] normalized = Normalize(prepared.Rgb, modelSide);
                PlanStructuralHeatmaps heatmaps = null;
                for (int turn = 0; turn < count; turn++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Tensor<float> cpu = null;
                    try
                    {
                        cpu = await ReadPassAsync(worker, RotateInput(normalized, turn, modelSide), modelSide, cancellation,
                            progress);
                        progress?.Invoke("Checking wall evidence...");
                        // Oriented sigmoid channels cannot be averaged by spatial
                        // inverse rotation alone. Preserve only the unrotated pass.
                        if (turn == 0) heatmaps = ExtractHeatmaps(cpu, prepared.Frame, cancellation);
                        Accumulate(cpu, sum, turn, modelSide, cancellation);
                    }
                    finally
                    {
                        await Awaitable.MainThreadAsync();
                        cpu?.Dispose();
                    }
                }
                // GPU ownership is settled before the pure CPU work is dispatched.
                // Await keeps the worker alive until CPU work returns; disposal is
                // explicitly returned to the main thread in the enclosing finally.
                return await Task.Run(() => Evidence(sum, count, prepared.Frame, cancellation, heatmaps), cancellation);
            }
            finally
            {
                try
                {
                    await Awaitable.MainThreadAsync();
                    worker?.Dispose();
                }
                finally { Gate.Release(); }
            }
        }

        // Numeric validation uses the same scheduling/readback implementation as
        // production. Only the explicit 512/1024 square inputs are supported.
        internal static async Task<float[]> PredictForValidationAsync(float[] normalized, CancellationToken cancellation,
            int modelSide = Side)
        {
            ValidateSide(modelSide);
            if (normalized == null || normalized.Length != 3 * modelSide * modelSide) throw new ArgumentException("Invalid fixed model input.");
            cancellation.ThrowIfCancellationRequested();
            await Gate.WaitAsync(cancellation);
            Worker worker = null;
            Tensor<float> cpu = null;
            try
            {
                await Awaitable.MainThreadAsync();
                cancellation.ThrowIfCancellationRequested();
                worker = new Worker(LoadModel(modelSide), BackendType.GPUCompute);
                cpu = await ReadPassAsync(worker, normalized, modelSide, cancellation);
                return cpu.DownloadToArray();
            }
            finally
            {
                try
                {
                    await Awaitable.MainThreadAsync();
                    cpu?.Dispose();
                    worker?.Dispose();
                }
                finally { Gate.Release(); }
            }
        }

        static Model LoadModel(int modelSide)
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback)
                throw new IOException("This device cannot run the offline plan structure model.");
            if (model == null)
            {
                var asset = Resources.Load<ModelAsset>(ResourceName);
                if (asset == null) throw new IOException("The offline plan structure model is unavailable.");
                model = ModelLoader.Load(asset);
            }
            // The fully convolutional detector also supports the explicit 1024
            // override. Gate keeps shape changes isolated from in-flight workers.
            if (model.inputs.Count != 1 || model.inputs[0].name != "image")
                throw new IOException("The offline plan detector requires one image input.");
            var input = model.inputs[0];
            input.shape = new DynamicTensorShape(1, 3, modelSide, modelSide);
            model.inputs[0] = input;
            return model;
        }

        static async Task<Tensor<float>> ReadPassAsync(Worker worker, float[] normalized, int modelSide,
            CancellationToken cancellation, Action<string> progress = null)
        {
            cancellation.ThrowIfCancellationRequested();
            Tensor<float> input = null, cpu = null, output = null;
            bool completed = false, transferred = false;
            try
            {
                input = new Tensor<float>(new TensorShape(1, 3, modelSide, modelSide), normalized);
                // First-use kernel compilation can take many frames. Give the UI time to
                // repaint and accept cancellation between layers. Scheduled GPU work must
                // still drain before disposal, even after a cancellation request.
                // Keep the single command buffer on subsequent passes.
                if (!firstPassComplete)
                {
                    var schedule = worker.ScheduleIterable(input);
                    var slice = System.Diagnostics.Stopwatch.StartNew();
                    int layer = 0;
                    while (schedule.MoveNext())
                    {
                        layer++;
                        if (slice.ElapsedMilliseconds < 12) continue;
                        progress?.Invoke($"Preparing wall detector... Layer {layer}");
                        await Awaitable.NextFrameAsync();
                        slice.Restart();
                    }
                }
                else worker.Schedule(input);
                progress?.Invoke("Reading detected walls...");
                output = worker.PeekOutput("predictions") as Tensor<float>;
                if (output == null || output.shape.rank != 4 || output.shape[0] != 1 || output.shape[1] != OutputChannels ||
                    output.shape[2] != modelSide || output.shape[3] != modelSide)
                    throw new IOException("The offline plan structure model returned an invalid tensor.");
                // Once scheduled, do not cancel readback or race GPU disposal.
                cpu = await output.ReadbackAndCloneAsync();
                await Awaitable.MainThreadAsync();
                completed = true;
                firstPassComplete = true;
                cancellation.ThrowIfCancellationRequested();
                ValidateResponses(cpu.AsReadOnlySpan(), cancellation);
                transferred = true;
                return cpu;
            }
            finally
            {
                await Awaitable.MainThreadAsync();
                if (output != null && !completed) output.CompleteAllPendingOperations();
                if (!transferred) cpu?.Dispose();
                input?.Dispose();
            }
        }

        static void Accumulate(Tensor<float> cpu, float[] sum, int turn, int modelSide, CancellationToken cancellation) =>
            Accumulate(cpu.AsReadOnlySpan(), sum, turn, modelSide, cancellation);

        internal static void Accumulate(ReadOnlySpan<float> values, float[] sum, int turn, int modelSide, CancellationToken cancellation)
        {
            int plane = modelSide * modelSide;
            if (values.Length != OutputChannels * plane || sum == null || sum.Length != 3 * plane || turn < 0 || turn > 3)
                throw new ArgumentException("Invalid detector probability tensor.");
            // Check every channel, including padding and unused rotated junctions.
            ValidateResponses(values, cancellation);
            for (int channel = 0; channel < 3; channel++)
                for (int y = 0; y < modelSide; y++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    for (int x = 0; x < modelSide; x++)
                    {
                        float value = values[(channel + 17) * plane + RotatedIndex(x, y, turn, modelSide)];
                        sum[channel * plane + y * modelSide + x] += value;
                    }
                }
        }

        static PlanStructuralHeatmaps ExtractHeatmaps(Tensor<float> cpu, Frame frame, CancellationToken cancellation) =>
            ExtractHeatmaps(cpu.AsReadOnlySpan(), frame, cancellation);

        // All twenty exported responses are already sigmoid probabilities.
        // Keep the thirteen oriented wall-junction and four opening-endpoint
        // grids; discard padding and preserve channel order without another
        // sigmoid/softmax or premature peak selection.
        internal static PlanStructuralHeatmaps ExtractHeatmaps(ReadOnlySpan<float> values, Frame frame,
            CancellationToken cancellation)
        {
            int side = frame.ModelSide, plane = side * side;
            if (values.Length < PlanStructuralHeatmaps.ChannelCount * plane)
                throw new ArgumentException("Invalid oriented model responses.");
            int gridPlane = frame.InnerWidth * frame.InnerHeight;
            var grid = new byte[PlanStructuralHeatmaps.ChannelCount * gridPlane];
            for (int channel = 0; channel < PlanStructuralHeatmaps.ChannelCount; channel++)
                for (int y = 0; y < frame.InnerHeight; y++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int source = channel * plane + (frame.Top + y) * side + frame.Left;
                    int target = channel * gridPlane + y * frame.InnerWidth;
                    for (int x = 0; x < frame.InnerWidth; x++)
                    {
                        float value = values[source + x];
                        if (float.IsNaN(value) || float.IsInfinity(value) || value < 0 || value > 1)
                            throw new IOException("The offline plan structure model returned invalid sigmoid responses.");
                        grid[target + x] = (byte)Math.Floor(value * 255.0 + .5);
                    }
                }
            return new PlanStructuralHeatmaps(frame.InnerWidth, frame.InnerHeight, frame.Width, frame.Height, grid);
        }

        internal static PlanStructuralEvidence Evidence(float[] probabilitySum, int passes, Frame frame,
            CancellationToken cancellation, PlanStructuralHeatmaps heatmaps = null)
        {
            int side = frame.ModelSide, plane = side * side;
            if (probabilitySum == null || probabilitySum.Length != 3 * plane || (passes != 1 && passes != 4) ||
                (side == 1024 && passes != 1))
                throw new ArgumentException("Invalid structural model output.");
            var wall = new float[plane];
            var door = new float[plane];
            var window = new float[plane];
            for (int y = 0; y < side; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < side; x++)
                {
                    int pixel = y * side + x;
                    wall[pixel] = ValidateProbability(probabilitySum[pixel] / passes);
                    door[pixel] = ValidateProbability(probabilitySum[plane + pixel] / passes);
                    window[pixel] = ValidateProbability(probabilitySum[2 * plane + pixel] / passes);
                }
            }
            return new PlanStructuralEvidence(frame.Width, frame.Height,
                Restore(wall, frame, cancellation), Restore(door, frame, cancellation), Restore(window, frame, cancellation),
                PlanStructuralEvidence.DefaultEngine, heatmaps);
        }

        static float ValidateProbability(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0 || value > 1)
                throw new IOException("The offline plan detector returned invalid probabilities.");
            return value;
        }

        static void ValidateResponses(ReadOnlySpan<float> values, CancellationToken cancellation)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if ((i & 65535) == 0) cancellation.ThrowIfCancellationRequested();
                ValidateProbability(values[i]);
            }
        }

        // Bilinear restoration samples only the unpadded valid region. Tensor rows
        // and output arrays are top-down, exactly the source geometry/OCR frame.
        internal static byte[] Restore(float[] probability, Frame frame, CancellationToken cancellation)
        {
            int side = frame.ModelSide;
            if (probability == null || probability.Length != side * side) throw new ArgumentException("Invalid probability map.");
            var restored = new byte[frame.Width * frame.Height];
            for (int y = 0; y < frame.Height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                double sy = Math.Max(0, Math.Min(frame.InnerHeight - 1, (y + .5) * frame.InnerHeight / frame.Height - .5));
                int y0 = (int)sy, y1 = Math.Min(frame.InnerHeight - 1, y0 + 1);
                double fy = sy - y0;
                for (int x = 0; x < frame.Width; x++)
                {
                    double sx = Math.Max(0, Math.Min(frame.InnerWidth - 1, (x + .5) * frame.InnerWidth / frame.Width - .5));
                    int x0 = (int)sx, x1 = Math.Min(frame.InnerWidth - 1, x0 + 1);
                    double fx = sx - x0;
                    int a = (frame.Top + y0) * side + frame.Left;
                    int b = (frame.Top + y1) * side + frame.Left;
                    double value = (probability[a + x0] * (1 - fx) + probability[a + x1] * fx) * (1 - fy) +
                        (probability[b + x0] * (1 - fx) + probability[b + x1] * fx) * fy;
                    restored[y * frame.Width + x] = (byte)Math.Max(0, Math.Min(255, Math.Floor(value * 255 + .5)));
                }
            }
            return restored;
        }

        internal static Prepared Prepare(Color32[] bottomUp, int width, int height, CancellationToken cancellation,
            int modelSide = Side)
        {
            Validate(bottomUp, width, height);
            ValidateSide(modelSide);
            return PrepareCore(bottomUp, width, height, modelSide, cancellation);
        }

        // Reference parity can exercise larger original sources without relaxing
        // RecognizeAsync's production raster cap.
        internal static Prepared PrepareReference(Color32[] bottomUp, int width, int height, CancellationToken cancellation,
            int modelSide = Side)
        {
            if (width < 16 || height < 16 || width > 4096 || height > 4096 ||
                bottomUp == null || bottomUp.Length != (long)width * height) throw new ArgumentException("Invalid parity source.");
            ValidateSide(modelSide);
            return PrepareCore(bottomUp, width, height, modelSide, cancellation);
        }

        static Prepared PrepareCore(Color32[] bottomUp, int width, int height, int modelSide, CancellationToken cancellation)
        {
            var frame = new Frame(width, height, modelSide);
            // Pillow's RGB resize is separable with 22-bit normalized triangle
            // coefficients and an 8-bit rounded intermediate after each pass.
            // Downsampling widens support by source/destination scale, preventing
            // the aliasing of a naive four-neighbour interpolation.
            // Reference: python-pillow/Pillow src/libImaging/Resample.c.
            var horizontal = Coefficients(width, frame.InnerWidth);
            var vertical = Coefficients(height, frame.InnerHeight);
            var intermediate = new byte[frame.InnerWidth * height * 3];
            for (int y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                int sourceRow = (height - 1 - y) * width;
                for (int x = 0; x < frame.InnerWidth; x++)
                {
                    var filter = horizontal[x];
                    int r = 1 << (Precision - 1), g = r, b = r;
                    for (int i = 0; i < filter.Weights.Length; i++)
                    {
                        Color32 color = bottomUp[sourceRow + filter.Start + i];
                        int weight = filter.Weights[i];
                        r += Composite(color.r, color.a) * weight;
                        g += Composite(color.g, color.a) * weight;
                        b += Composite(color.b, color.a) * weight;
                    }
                    int target = (y * frame.InnerWidth + x) * 3;
                    intermediate[target] = Clip(r >> Precision);
                    intermediate[target + 1] = Clip(g >> Precision);
                    intermediate[target + 2] = Clip(b >> Precision);
                }
            }
            var canvas = new byte[modelSide * modelSide * 3];
            for (int i = 0; i < canvas.Length; i++) canvas[i] = 255;
            for (int y = 0; y < frame.InnerHeight; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                var filter = vertical[y];
                for (int x = 0; x < frame.InnerWidth; x++)
                {
                    int r = 1 << (Precision - 1), g = r, b = r;
                    for (int i = 0; i < filter.Weights.Length; i++)
                    {
                        int source = ((filter.Start + i) * frame.InnerWidth + x) * 3;
                        int weight = filter.Weights[i];
                        r += intermediate[source] * weight;
                        g += intermediate[source + 1] * weight;
                        b += intermediate[source + 2] * weight;
                    }
                    int target = ((frame.Top + y) * modelSide + frame.Left + x) * 3;
                    canvas[target] = Clip(r >> Precision);
                    canvas[target + 1] = Clip(g >> Precision);
                    canvas[target + 2] = Clip(b >> Precision);
                }
            }
            return new Prepared(frame, canvas);
        }

        internal static float[] Normalize(byte[] rgb, int modelSide = Side)
        {
            ValidateSide(modelSide);
            int plane = modelSide * modelSide;
            if (rgb == null || rgb.Length != plane * 3) throw new ArgumentException("Invalid model RGB canvas.");
            var values = new float[plane * 3];
            for (int pixel = 0; pixel < plane; pixel++)
                for (int channel = 0; channel < 3; channel++)
                    values[channel * plane + pixel] = 2f * (rgb[pixel * 3 + channel] / 255f) - 1f;
            return values;
        }

        internal static float[] RotateInput(float[] input, int turns, int modelSide = Side)
        {
            ValidateSide(modelSide);
            int plane = modelSide * modelSide;
            if (input == null || input.Length != 3 * plane || turns < 0 || turns > 3) throw new ArgumentException("Invalid model input rotation.");
            if (turns == 0) return input;
            var rotated = new float[input.Length];
            for (int channel = 0; channel < 3; channel++)
                for (int y = 0; y < modelSide; y++)
                    for (int x = 0; x < modelSide; x++)
                        rotated[channel * plane + RotatedIndex(x, y, turns, modelSide)] = input[channel * plane + y * modelSide + x];
            return rotated;
        }

        internal static int RotatedIndex(int x, int y, int turns, int side)
        {
            // torch.rot90(input, k, (2,3)): counter-clockwise, before inference.
            int rx = turns == 0 ? x : turns == 1 ? y : turns == 2 ? side - 1 - x : side - 1 - y;
            int ry = turns == 0 ? y : turns == 1 ? side - 1 - x : turns == 2 ? side - 1 - y : x;
            return ry * side + rx;
        }

        static Filter[] Coefficients(int source, int target)
        {
            double scale = source / (double)target;
            double support = Math.Max(1, scale);
            double inverseSupport = 1 / support;
            var result = new Filter[target];
            for (int pixel = 0; pixel < target; pixel++)
            {
                double centre = (pixel + .5) * scale;
                int first = Math.Max(0, (int)(centre - support + .5));
                int end = Math.Min(source, (int)(centre + support + .5));
                var weights = new double[end - first];
                double sum = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    weights[i] = Math.Max(0, 1 - Math.Abs((first + i - centre + .5) * inverseSupport));
                    sum += weights[i];
                }
                var fixedWeights = new int[weights.Length];
                for (int i = 0; i < weights.Length; i++)
                    fixedWeights[i] = (int)Math.Floor(weights[i] / sum * (1 << Precision) + .5);
                result[pixel] = new Filter(first, fixedWeights);
            }
            return result;
        }

        static int Composite(byte value, byte alpha) => 255 - ((255 - value) * alpha + 127) / 255;
        static byte Clip(int value) => (byte)Math.Max(0, Math.Min(255, value));

        static void Validate(Color32[] pixels, int width, int height)
        {
            if (width < 16 || height < 16 || width > PlanImportLimits.MaxSide || height > PlanImportLimits.MaxSide ||
                pixels == null || pixels.Length != (long)width * height)
                throw new ArgumentException("The structure model requires the bounded rectified source pixels.");
        }

        static void ValidateSide(int modelSide)
        {
            if (modelSide != Side && modelSide != 1024)
                throw new ArgumentOutOfRangeException(nameof(modelSide), "Select the 512 model or the explicit optional 1024 mode.");
        }

        internal readonly struct Frame
        {
            internal int Width { get; }
            internal int Height { get; }
            internal int Left { get; }
            internal int Top { get; }
            internal int InnerWidth { get; }
            internal int InnerHeight { get; }
            internal int ModelSide { get; }
            internal Frame(int width, int height, int modelSide = Side)
            {
                ValidateSide(modelSide);
                if (width < 16 || height < 16 || width > 4096 || height > 4096)
                    throw new ArgumentOutOfRangeException(nameof(width));
                Width = width; Height = height;
                ModelSide = modelSide;
                double scale = Math.Min(modelSide / (double)width, modelSide / (double)height);
                InnerWidth = Math.Max(1, (int)Math.Round(width * scale, MidpointRounding.ToEven));
                InnerHeight = Math.Max(1, (int)Math.Round(height * scale, MidpointRounding.ToEven));
                Left = (modelSide - InnerWidth) / 2;
                Top = (modelSide - InnerHeight) / 2;
            }
        }

        internal readonly struct Prepared
        {
            internal Frame Frame { get; }
            internal byte[] Rgb { get; }
            internal Prepared(Frame frame, byte[] rgb) { Frame = frame; Rgb = rgb; }
        }

        readonly struct Filter
        {
            internal int Start { get; }
            internal int[] Weights { get; }
            internal Filter(int start, int[] weights) { Start = start; Weights = weights; }
        }
    }
}

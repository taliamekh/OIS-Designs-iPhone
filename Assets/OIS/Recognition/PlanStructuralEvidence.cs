using System;

namespace Ois.Recognition
{
    // Confidence maps are in the exact top-down source raster supplied to
    // PlanRecognizer: no padding, independent scale, crop or room polygons.
    public sealed class PlanStructuralEvidence
    {
        public const string DefaultEngine = "ois-plan-detector-v1";
        public int Width { get; }
        public int Height { get; }
        public string Engine { get; }
        public ReadOnlyMemory<byte> WallProbability { get; }
        public ReadOnlyMemory<byte> DoorProbability { get; }
        public ReadOnlyMemory<byte> WindowProbability { get; }
        public PlanStructuralHeatmaps Heatmaps { get; }

        public PlanStructuralEvidence(int width, int height, byte[] wallProbability,
            byte[] doorProbability, byte[] windowProbability, string engine = null, PlanStructuralHeatmaps heatmaps = null)
        {
            if (width < 16 || height < 16 || width > PlanRecognizer.MaximumSide || height > PlanRecognizer.MaximumSide)
                throw new ArgumentOutOfRangeException(nameof(width), "Structural evidence must fit the normalized source page.");
            int length = width * height;
            if (wallProbability == null || wallProbability.Length != length ||
                doorProbability == null || doorProbability.Length != length ||
                windowProbability == null || windowProbability.Length != length)
                throw new ArgumentException("Each structural confidence map needs one byte per source pixel.");
            if (heatmaps != null && (heatmaps.SourceWidth != width || heatmaps.SourceHeight != height))
                throw new ArgumentException("Junction grids must map to the same source confidence frame.", nameof(heatmaps));
            Width = width;
            Height = height;
            Engine = string.IsNullOrWhiteSpace(engine) ? DefaultEngine : engine;
            WallProbability = (byte[])wallProbability.Clone();
            DoorProbability = (byte[])doorProbability.Clone();
            WindowProbability = (byte[])windowProbability.Clone();
            Heatmaps = heatmaps;
        }
    }
}

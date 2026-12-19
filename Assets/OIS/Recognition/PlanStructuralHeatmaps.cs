using System;

namespace Ois.Recognition
{
    // Unpadded oriented-junction and opening-endpoint responses from the FIRST
    // unrotated model pass. Channel-major; no semantic room classes.
    public sealed class PlanStructuralHeatmaps
    {
        public const int ChannelCount = 17;
        public int GridWidth { get; }
        public int GridHeight { get; }
        public int SourceWidth { get; }
        public int SourceHeight { get; }
        public ReadOnlyMemory<byte> Values { get; }

        public PlanStructuralHeatmaps(int gridWidth, int gridHeight, int sourceWidth, int sourceHeight,
            byte[] channelMajor17)
        {
            if (gridWidth < 1 || gridHeight < 1 || gridWidth > 1024 || gridHeight > 1024)
                throw new ArgumentOutOfRangeException(nameof(gridWidth), "Use a bounded unpadded junction grid.");
            if (sourceWidth < 16 || sourceHeight < 16 || sourceWidth > PlanRecognizer.MaximumSide ||
                sourceHeight > PlanRecognizer.MaximumSide)
                throw new ArgumentOutOfRangeException(nameof(sourceWidth), "Junctions must map to the normalized source.");
            if (channelMajor17 == null || channelMajor17.Length != ChannelCount * gridWidth * gridHeight)
                throw new ArgumentException("Use seventeen channel-major junction confidence grids.", nameof(channelMajor17));
            GridWidth = gridWidth;
            GridHeight = gridHeight;
            SourceWidth = sourceWidth;
            SourceHeight = sourceHeight;
            Values = (byte[])channelMajor17.Clone();
        }

        public PlanCoordinate SourcePoint(int x, int y)
        {
            if (x < 0 || y < 0 || x >= GridWidth || y >= GridHeight) throw new ArgumentOutOfRangeException(nameof(x));
            return new PlanCoordinate((x + .5) * SourceWidth / GridWidth - .5,
                (y + .5) * SourceHeight / GridHeight - .5);
        }
    }
}

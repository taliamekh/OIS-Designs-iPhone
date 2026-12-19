using System;
using System.IO;
using System.Collections.Generic;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public enum PlanFileKind { Pdf, Png, Jpeg }

    [Flags]
    public enum PlanReviewFlags
    {
        None = 0,
        UnlabeledPage = 1,
        ExplicitNonFloorPage = 2,
        UnverifiedScale = 4,
        FailedScaleCheck = 8,
        Rectified = 16,
        UserAssignedLevel = 32,
        InferredLevelOrder = 64,
        AmbiguousLevelOrder = 128,
        DuplicatePage = 256,
        RecognizedGeometry = 512,
        UserSetAlignment = 1024
    }

    /// <summary>Coordinates are image-edge pixels, with the origin at the upper left.</summary>
    [Serializable]
    public struct PlanPixel
    {
        public double X, Y;

        public PlanPixel(double x, double y) { X = x; Y = y; }
        public double Distance(PlanPixel other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
        internal bool In(double width, double height) => X >= 0 && Y >= 0 && X <= width && Y <= height;
    }

    [Serializable]
    public struct PlanPixelTransform
    {
        public double MetresPerPixel;
        public PlanPixel Origin;

        public PlanPoint ToLevel(PlanPixel pixel) =>
            new((pixel.X - Origin.X) * MetresPerPixel, (Origin.Y - pixel.Y) * MetresPerPixel);
        public PlanPixel ToPixel(PlanPoint point) =>
            new(Origin.X + point.X / MetresPerPixel, Origin.Y - point.Z / MetresPerPixel);
    }

    /// <summary>Independent snapshot supplied to local proposal generators during review.</summary>
    public sealed class PlanProposalInput
    {
        public string DocumentId { get; }
        public string PageId { get; }
        public string DocumentDisplayName { get; }
        public int PageIndex { get; }
        public string PageLabel { get; }
        public PlanFileKind Kind { get; }
        public string PdfSourcePath { get; }
        public string RectifiedPngPath { get; }
        public int Width { get; }
        public int Height { get; }
        public PlanPixelTransform PixelToLevel { get; }
        public string ProposedLevelName { get; }
        public int ProposedLevelOrder { get; }
        public string AssignedLevelName { get; }
        public int AssignedLevelOrder { get; }
        public PlanReviewFlags ReviewFlags { get; }
        public int UprightSourceWidth { get; }
        public int UprightSourceHeight { get; }
        public int ClockwiseQuarterTurns { get; }
        public double PaperAspect { get; }
        public IReadOnlyList<PlanPixel> SourceCorners { get; }

        internal PlanProposalInput(PlanImportPage page, int assignedOrder)
        {
            DocumentId = page.DocumentId;
            PageId = page.Id;
            DocumentDisplayName = page.DisplayName;
            PageIndex = page.PageIndex;
            PageLabel = page.PageLabel;
            Kind = page.Kind;
            PdfSourcePath = Kind == PlanFileKind.Pdf ? page.SourcePath : null;
            RectifiedPngPath = page.RasterPath;
            Width = page.Width;
            Height = page.Height;
            PixelToLevel = page.Transform;
            ProposedLevelName = page.ProposedName;
            ProposedLevelOrder = page.ProposedOrder;
            AssignedLevelName = page.Name;
            AssignedLevelOrder = assignedOrder;
            ReviewFlags = page.Flags;
            UprightSourceWidth = page.SourceWidth;
            UprightSourceHeight = page.SourceHeight;
            ClockwiseQuarterTurns = page.Turns;
            PaperAspect = page.Aspect;
            SourceCorners = Array.AsReadOnly(page.Quad == null ? Array.Empty<PlanPixel>() : (PlanPixel[])page.Quad.Clone());
        }
    }

    [Serializable]
    internal sealed class PlanPickedFile
    {
        public string Path;
        public string DisplayName;
    }

    [Serializable]
    internal sealed class PlanPickResult
    {
        public bool Canceled;
        public PlanPickedFile[] Files;
        public string[] Errors;
    }

    [Serializable]
    internal sealed class PlanDocumentInfo
    {
        public int PageCount;
        public string[] PageLabels;
    }

    internal static class PlanImportLimits
    {
        internal const int MaxBytes = 25 * 1024 * 1024, MaxFiles = 20, MaxPages = 40, MaxFloors = MeasuredLevel.MaxLevels,
            MaxSourcePixels = 24_000_000, MaxSide = 2048, ThumbSide = 256,
            MaxRasterBytes = MaxSide * MaxSide * 4 + 128 * 1024;

        internal static PlanFileKind ReadKind(string path)
        {
            using var file = File.OpenRead(path);
            var header = new byte[8];
            if (file.Read(header, 0, header.Length) != header.Length) throw new IOException("The file header is incomplete.");
            if (header[0] == '%' && header[1] == 'P' && header[2] == 'D' && header[3] == 'F' && header[4] == '-') return PlanFileKind.Pdf;
            if (header[0] == 255 && header[1] == 216 && header[2] == 255) return PlanFileKind.Jpeg;
            if (header[0] == 137 && header[1] == 80 && header[2] == 78 && header[3] == 71 &&
                header[4] == 13 && header[5] == 10 && header[6] == 26 && header[7] == 10) return PlanFileKind.Png;
            throw new IOException("Choose a PDF, PNG or JPEG.");
        }
    }
}

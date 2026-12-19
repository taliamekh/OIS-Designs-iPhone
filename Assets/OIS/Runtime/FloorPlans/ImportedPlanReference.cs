using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Ois.RoomPreview
{
    [Serializable]
    internal sealed class ImportedPlanReference
    {
        public string DocumentId, DocumentDisplayName, PageLabel, ImageDigest;
        public int PageIndex, Width, Height, UprightSourceWidth, UprightSourceHeight, ClockwiseQuarterTurns;
        public string ProposedLevelName, AssignedLevelName;
        public int ProposedLevelOrder, AssignedLevelOrder;
        public PlanFileKind Kind;
        public PlanReviewFlags Flags;
        public PlanPixelTransform PixelToLevel;
        public PlanSpan Primary, Check;
        public PlanPixel[] SourceCorners;
        public double PaperAspect;
        public string RecognitionSource;
        public double RecognitionDeskewDegrees;
        public string RoomLabelEngine;
        public string RoomLabelIssue;
        public string LayoutEngine, LayoutInterpretation;
        public string InteriorProjectionMode;
        // MinX, MaxX, MinY, MaxY in recognition's deskewed metric frame.
        public double[] ExteriorInsetMetres;
        public int AutomaticRoomNameCount;

        internal static void Save(string folder, PlanImportPage page, int order)
        {
            var (bytes, width, height) = PlanRaster.ReadPng(page.RasterPath, PlanImportLimits.MaxSide);
            if (width != page.Width || height != page.Height) throw new InvalidDataException("The plan preview changed.");
            var entry = new ImportedPlanReference
            {
                DocumentId = page.DocumentId, DocumentDisplayName = page.DisplayName, Kind = page.Kind,
                PageIndex = page.PageIndex, PageLabel = page.PageLabel, Width = width, Height = height,
                ProposedLevelName = page.ProposedName, ProposedLevelOrder = page.ProposedOrder,
                AssignedLevelName = page.Name.Trim(), AssignedLevelOrder = order, Flags = page.Flags,
                PixelToLevel = page.Transform, Primary = page.Primary, Check = page.Check,
                UprightSourceWidth = page.SourceWidth, UprightSourceHeight = page.SourceHeight,
                ClockwiseQuarterTurns = page.Turns, SourceCorners = page.Quad, PaperAspect = page.Aspect,
                RecognitionSource = page.RecognitionSource, RecognitionDeskewDegrees = page.RecognitionAngle,
                RoomLabelEngine = page.RoomLabelEngine, AutomaticRoomNameCount = page.AutomaticRoomNameCount,
                RoomLabelIssue = page.RoomLabelIssue,
                LayoutEngine = page.LayoutEngine, LayoutInterpretation = page.LayoutInterpretation,
                InteriorProjectionMode = page.InteriorProjectionMode, ExteriorInsetMetres = page.ExteriorInsetMetres,
                ImageDigest = Digest(bytes)
            };
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, page.Id + ".png"), bytes);
            File.WriteAllText(Path.Combine(folder, page.Id + ".json"), JsonUtility.ToJson(entry));
        }

        internal static (ImportedPlanReference reference, Texture2D image) Open(string folder, string id)
        {
            if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("The plan reference identity is invalid.");
            string meta = Path.Combine(folder, id + ".json");
            if (new FileInfo(meta).Length > 16 * 1024) throw new InvalidDataException("The plan reference is invalid.");
            var reference = JsonUtility.FromJson<ImportedPlanReference>(File.ReadAllText(meta));
            string path = Path.Combine(folder, id + ".png");
            var (bytes, width, height) = PlanRaster.ReadPng(path, PlanImportLimits.MaxSide);
            if (reference == null || !(reference.PixelToLevel.MetresPerPixel > 0) ||
                !reference.PixelToLevel.Origin.In(width, height) || reference.Width != width || reference.Height != height ||
                !(reference.PixelToLevel.MetresPerPixel * Math.Max(width, height) <= 10_000) || Digest(bytes) != reference.ImageDigest)
                throw new InvalidDataException("The saved plan reference does not match its metadata.");
            return (reference, PlanRaster.Read(bytes, width, height, readable: false));
        }

        static string Digest(byte[] bytes)
        {
            using var digest = SHA256.Create();
            return BitConverter.ToString(digest.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}

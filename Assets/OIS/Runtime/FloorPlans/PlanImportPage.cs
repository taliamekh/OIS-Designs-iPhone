using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    internal sealed class PlanImportPage
    {
        internal string DocumentId { get; }
        internal string DisplayName { get; }
        internal string SourcePath { get; }
        internal int PageIndex { get; }
        internal string PageLabel { get; }
        internal PlanFileKind Kind { get; }
        internal string ThumbnailPath { get; }
        internal string BaseRasterPath { get; }
        internal string RasterPath { get; }
        internal string ProposedName { get; set; }
        internal int ProposedOrder { get; set; }
        internal string Name { get; set; }
        internal PlanReviewFlags Flags { get; set; } = PlanReviewFlags.UnverifiedScale;
        internal bool Selected { get; set; }
        internal string PreviewError { get; set; }
        internal string AssignmentNote { get; set; }
        internal Ois.Recognition.PlanTextPage RasterText { get; set; }
        internal PlanDimensions Dimensions { get; set; }
        internal PlanRecognitionReview Recognition { get; set; }
        internal List<PlanOpening> Openings { get; } = new();
        internal string RecognitionSource { get; private set; }
        internal double RecognitionAngle { get; private set; }
        internal int AutomaticRoomNameCount { get; private set; }
        internal string RoomLabelEngine { get; private set; }
        internal string RoomLabelIssue { get; private set; }
        internal string LayoutEngine { get; private set; }
        internal string LayoutInterpretation { get; private set; }
        internal string InteriorProjectionMode { get; private set; }
        internal double[] ExteriorInsetMetres { get; private set; }
        internal bool CanRecognize => Verified && Rooms.Count == 0 && Draft.Count == 0;
        internal int Turns { get; private set; }
        internal PlanPixel[] Quad { get; private set; }
        internal double Aspect { get; private set; }
        internal PlanPixelTransform Transform { get; private set; }
        internal int Width { get; private set; }
        internal int Height { get; private set; }
        internal int SourceWidth { get; private set; }
        internal int SourceHeight { get; private set; }
        internal PlanSpan Primary { get; private set; }
        internal PlanSpan Check { get; private set; }
        internal bool Verified => Transform.MetresPerPixel > 0 &&
            (Flags & (PlanReviewFlags.UnverifiedScale | PlanReviewFlags.FailedScaleCheck)) == 0;
        internal List<PlanRoom> Rooms { get; } = new();
        internal List<PlanPoint> Draft { get; } = new();
        internal string Id { get; } = Guid.NewGuid().ToString("N");
        internal string PageName => string.IsNullOrEmpty(PageLabel) ? $"Page {PageIndex + 1}" : $"Page {PageIndex + 1} · {PageLabel}";

        internal PlanImportPage(string documentId, PlanPickedFile file, string path, PlanFileKind kind, int index,
            string label, string workspace)
        {
            DocumentId = documentId;
            DisplayName = file.DisplayName;
            SourcePath = path;
            Kind = kind;
            PageIndex = index;
            PageLabel = label;
            ThumbnailPath = Path.Combine(workspace, Id + ".thumb.png");
            BaseRasterPath = Path.Combine(workspace, Id + ".page.png");
            RasterPath = Path.Combine(workspace, Id + ".corrected.png");
        }

        internal void ApplyRaster(PlanRectification correction, int sourceWidth, int sourceHeight,
            int outputWidth = 0, int outputHeight = 0)
        {
            RasterText = null;
            Dimensions = null;
            Turns = correction.Turns;
            Aspect = correction.Aspect;
            Quad = correction.Corners == null ? null : (PlanPixel[])correction.Corners.Clone();
            SourceWidth = sourceWidth;
            SourceHeight = sourceHeight;
            Width = outputWidth > 0 ? outputWidth : correction.Width;
            Height = outputHeight > 0 ? outputHeight : correction.Height;
            Flags &= ~PlanReviewFlags.Rectified;
            if (Turns != 0 || Quad != null) Flags |= PlanReviewFlags.Rectified;
            ClearScale();
        }

        void ClearScale()
        {
            Transform = default;
            Primary = Check = default;
            Flags = (Flags | PlanReviewFlags.UnverifiedScale) &
                ~(PlanReviewFlags.FailedScaleCheck | PlanReviewFlags.UserSetAlignment | PlanReviewFlags.RecognizedGeometry);
            Recognition = null;
            RecognitionSource = null;
            RecognitionAngle = 0;
            AutomaticRoomNameCount = 0;
            RoomLabelEngine = null;
            RoomLabelIssue = null;
            LayoutEngine = LayoutInterpretation = null;
            InteriorProjectionMode = null;
            ExteriorInsetMetres = null;
            Rooms.Clear();
            Openings.Clear();
            Draft.Clear();
        }

        internal string Calibrate(PlanSpan span)
        {
            if (!span.IsValid(Width, Height) || span.Metres / span.Length * Math.Max(Width, Height) > 10_000) return "Mark two distinct points and enter the measured span.";
            if (Rooms.Count != 0 || Draft.Count != 0) return "Remove the traced rooms before changing the scale.";
            ClearScale();
            Primary = span;
            Transform = new PlanPixelTransform { MetresPerPixel = span.Metres / span.Length };
            return null;
        }

        internal string Verify(PlanSpan span)
        {
            if (Transform.MetresPerPixel <= 0) return "Set the first known span before checking the scale.";
            if (!span.IsValid(Width, Height) || !span.IsIndependent(Primary))
                return "Mark a second independent span, preferably along the other axis.";
            Check = span;
            Recognition = null;
            Flags &= ~(PlanReviewFlags.UnverifiedScale | PlanReviewFlags.FailedScaleCheck);
            if (Math.Abs(CheckError) > Math.Max(.05, span.Metres * .02))
            {
                Flags |= PlanReviewFlags.FailedScaleCheck;
                return "The scale check is outside tolerance. Recheck the marks or straighten the page.";
            }
            return null;
        }

        internal double CheckError => Check.Length * Transform.MetresPerPixel - Check.Metres;

        internal void SetOrigin(PlanPixel pixel)
        {
            if (!pixel.In(Width, Height) || Transform.MetresPerPixel <= 0) return;
            var previous = Transform;
            Transform = new PlanPixelTransform { MetresPerPixel = previous.MetresPerPixel, Origin = pixel };
            Flags |= PlanReviewFlags.UserSetAlignment;
            Recognition?.SetOrigin(Transform);
            var offset = Transform.ToLevel(previous.Origin);
            for (int i = 0; i < Rooms.Count; i++) Rooms[i] = Rooms[i].Translate(offset);
            for (int i = 0; i < Draft.Count; i++) Draft[i] += offset;
        }

        internal string AddCorner(PlanPixel pixel, double snapRadius)
        {
            if (!Verified || !pixel.In(Width, Height)) return "Verify the level scale before tracing.";
            if (Draft.Count >= PlanGeometry.MaxCorners) return "Finish the outline or remove a corner.";
            var point = Transform.ToLevel(pixel);
            var loops = Rooms.Select(room => room.Reference()).ToArray();
            var snap = loops.SelectMany(loop => loop).OrderBy(other => (other - point).Length).FirstOrDefault();
            if (loops.Length > 0 && (snap - point).Length < snapRadius) point = snap;
            else
            {
                double best = snapRadius;
                var nearest = point;
                foreach (var loop in loops)
                for (int i = 0; i < loop.Length; i++)
                {
                    var a = loop[i];
                    var edge = loop[(i + 1) % loop.Length] - a;
                    var projected = a + edge * Math.Clamp(PlanPoint.Dot(point - a, edge) / PlanPoint.Dot(edge, edge), 0, 1);
                    double distance = (point - projected).Length;
                    if (distance >= best) continue;
                    (nearest, best) = (projected, distance);
                }
                point = nearest;
            }
            if (Draft.Count > 0 && (Draft[^1] - point).Length < .15) return "Leave at least 15 cm between corners.";
            if (!point.IsValid) return "This point is outside the supported plan size.";
            Draft.Add(point);
            return null;
        }

        internal string AddRoom(string name, double height)
        {
            if (!Verified) return "Verify the level scale before tracing.";
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) name = $"Room {Rooms.Count + 1}";
            if (!PlanRoom.TryDraw(Guid.NewGuid().ToString("N"), name, Draft, height, out var result, out var error))
                return error;
            if (new FloorPlan(Rooms.Append(result).ToArray(), Openings).Validate() is string failed) return failed;
            Rooms.Add(result);
            Draft.Clear();
            return null;
        }

        internal string AcceptRecognition()
        {
            if (!CanRecognize) return "Verify the scale and finish or remove traced geometry before using a suggestion.";
            var review = Recognition;
            if (review == null) return "Recognize rooms before accepting a floor.";
            var build = review.Build;
            if (build.Floor == null) return build.Error;
            Rooms.AddRange(build.Floor.Rooms);
            Openings.AddRange(build.Floor.Openings);
            Flags |= PlanReviewFlags.RecognizedGeometry;
            RecognitionSource = review.Source;
            RecognitionAngle = review.Result.Frame.SourceAngleDegrees;
            AutomaticRoomNameCount = review.Labels.Count;
            RoomLabelEngine = review.Text?.Engine;
            RoomLabelIssue = review.TextIssue;
            LayoutEngine = review.Result.Engine;
            LayoutInterpretation = review.Result.Interpretation;
            InteriorProjectionMode = review.InteriorProjection.Mode;
            ExteriorInsetMetres = review.InteriorProjection.Facades.Select(face => face.CorrectionMetres).ToArray();
            Recognition = null;
            return null;
        }

        internal int RemoveRoom(PlanRoom room)
        {
            if (!Rooms.Remove(room)) return 0;
            return Openings.RemoveAll(opening => opening.RoomId == room.Id || opening.OtherRoomId == room.Id);
        }

        internal FloorPlan EditableFloor() => new(Rooms, Openings);

        internal string Validate()
        {
            if (string.IsNullOrWhiteSpace(Name) || Name.Length > 32 || Name.Any(char.IsControl))
                return "Enter level names with 1 to 32 characters.";
            if (!Verified) return $"{Name} needs a passing scale check.";
            if (Draft.Count != 0) return $"{Name} has an unfinished room outline.";
            if (Rooms.Count == 0) return $"Use a suggested floor or trace at least one room on {Name}.";
            return EditableFloor().Validate();
        }
    }

    [Serializable]
    internal struct PlanSpan
    {
        public PlanPixel A, B;
        public double Metres;
        internal double Length => A.Distance(B);

        internal bool IsValid(int width, int height) =>
            A.In(width, height) && B.In(width, height) && Length >= 8 && Metres >= .1 && Metres <= 500;

        internal bool IsIndependent(PlanSpan first)
        {
            double ux = (first.B.X - first.A.X) / first.Length, uy = (first.B.Y - first.A.Y) / first.Length;
            double Along(PlanPixel p) => (p.X - first.A.X) * ux + (p.Y - first.A.Y) * uy;
            double Off(PlanPixel p) => Math.Abs((p.X - first.A.X) * uy - (p.Y - first.A.Y) * ux);
            const double margin = 5;
            if (Off(A) > margin || Off(B) > margin) return true;
            var a = Along(A);
            var b = Along(B);
            return Math.Max(a, b) <= margin || Math.Min(a, b) >= first.Length - margin;
        }
    }
}

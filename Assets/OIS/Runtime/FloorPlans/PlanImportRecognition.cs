using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ois.Recognition;
using Ois.RecognitionFloor;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    internal sealed partial class PlanImportSession
    {
        internal async Task ReadDimensionsAsync(PlanImportPage page)
        {
            if (page.RasterText != null || page.Transform.MetresPerPixel > 0) return;
            var cancellation = Token;
            Progress = "Reading dimensions on this device...";
            try
            {
                var texture = PlanRaster.Read(page.RasterPath, PlanImportLimits.MaxSide, readable: true);
                Color32[] pixels;
                try { pixels = texture.GetPixels32(); }
                finally { UnityEngine.Object.Destroy(texture); }
                int width = page.Width, height = page.Height;
                var gray = await Task.Run(() => ToLuminance(pixels, width, height, cancellation), cancellation);
                var text = await PlanTextRecognition.RecognizeAsync(gray, width, height, cancellation);
                var dimensions = await PlanDimensions.ReadAsync(gray, text, cancellation);
                cancellation.ThrowIfCancellationRequested();
                page.RasterText = text;
                page.Dimensions = dimensions;
            }
            catch (Exception error) when (IsPlanError(error) || error is InvalidOperationException)
            {
                // OCR is optional. Keep the manual scale controls available and retry labels during recognition.
            }
            finally { Progress = ""; }
        }

        internal async Task RecognizeAsync(PlanImportPage page)
        {
            if (page == null || !Assigned.Contains(page)) throw new InvalidDataException("Select this page before recognizing it.");
            await PrepareAsync(page);
            if (!page.CanRecognize) throw new InvalidDataException("Verify two independent spans and remove any traced geometry first.");
            var snapshot = ProposalInputs().Single(input => input.PageId == page.Id);
            var primary = page.Primary;
            var check = page.Check;
            var cancellation = Token;
            page.Recognition = null;
            Progress = "Finding rooms, walls and openings…";
            try
            {
                var (bytes, width, height) = PlanRaster.ReadPng(snapshot.RectifiedPngPath, PlanImportLimits.MaxSide);
                if (width != snapshot.Width || height != snapshot.Height)
                    throw new InvalidDataException("The calibrated page size changed. Open the preview again.");
                var texture = PlanRaster.Read(bytes, width, height, readable: true);
                Color32[] pixels;
                try { pixels = texture.GetPixels32(); }
                finally { UnityEngine.Object.Destroy(texture); }

                var transform = snapshot.PixelToLevel;
                var calibration = new PlanCalibration(Span(primary), Coordinate(transform.Origin), Span(check));
                PlanStructuralEvidence structure = null;
                string structureIssue = null;
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-oisDisableLearnedStructure") < 0)
                {
                    Progress = "Finding structural walls…";
                    try
                    {
                        var arguments = Environment.GetCommandLineArgs();
                        int sideIndex = Array.IndexOf(arguments, "-oisLearnedSize");
                        int side = 512;
                        if (sideIndex >= 0 && (sideIndex + 1 >= arguments.Length ||
                            !int.TryParse(arguments[sideIndex + 1], out side) || side is not (512 or 1024)))
                            throw new InvalidDataException("Use the reviewed 512 or 1024 plan model size.");
                        structure = await LearnedPlanStructure.RecognizeAsync(pixels, width, height, cancellation,
                            fourRotations: Array.IndexOf(arguments, "-oisLearnedRotations4") >= 0, modelSide: side,
                            progress: message => Progress = message);
                    }
                    catch (Exception error) when (IsPlanError(error) || error is InvalidOperationException)
                    { structureIssue = error.Message; }
                }
                cancellation.ThrowIfCancellationRequested();
                var luminance = await Task.Run(() => ToLuminance(pixels, width, height, cancellation), cancellation);
                PlanTextPage text = null;
                string textIssue = null;
                Progress = "Reading room labels on this device…";
                try { text = page.RasterText ?? await PlanTextRecognition.RecognizeAsync(luminance, width, height, cancellation); }
                catch (Exception error) when (IsPlanError(error) || error is InvalidOperationException) { textIssue = error.Message; }
                cancellation.ThrowIfCancellationRequested();
                Progress = "Finding rooms, walls and openings…";
                var detected = await Task.Run(() =>
                {
                    var diagnostics = new System.Collections.Generic.List<string>();
                    var candidates = new System.Collections.Generic.Dictionary<string, PlanRecognitionResult>();
                    var geometry = PlanRecognizer.Propose(luminance, width, height, calibration, cancellation,
                        text: text, diagnostics: message => { if (diagnostics.Count < 16) diagnostics.Add(message); },
                        candidateGeometry: (name, result) => { if (candidates.Count < 6) candidates[name] = result; },
                        structure: structure);
                    return (geometry, text, textIssue, diagnostics, candidates);
                }, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (page.CanRecognize && page.Selected && page.Transform.Equals(transform) &&
                    page.Primary.Equals(primary) && page.Check.Equals(check))
                    page.Recognition = new PlanRecognitionReview(detected.geometry, transform, snapshot.Kind,
                        detected.text, detected.textIssue, detected.diagnostics, detected.candidates, structureIssue,
                        structure, Array.IndexOf(Environment.GetCommandLineArgs(), "-oisReplayReport") >= 0);
            }
            finally { Progress = ""; }
        }

        static MeasuredSpan Span(PlanSpan span) => new(Coordinate(span.A), Coordinate(span.B), span.Metres);
        static PlanCoordinate Coordinate(PlanPixel pixel) => new(pixel.X, pixel.Y);

        static byte[] ToLuminance(Color32[] pixels, int width, int height, CancellationToken cancellation)
        {
            var gray = new byte[pixels.Length];
            for (int row = 0; row < height; row++)
            {
                cancellation.ThrowIfCancellationRequested();
                int source = (height - 1 - row) * width;
                int target = row * width;
                for (int column = 0; column < width; column++)
                {
                    var color = pixels[source + column];
                    int value = (77 * color.r + 150 * color.g + 29 * color.b + 128) >> 8;
                    gray[target + column] = (byte)(255 - ((255 - value) * color.a + 127) / 255);
                }
            }
            return gray;
        }
    }

    internal sealed class PlanRecognitionReview
    {
        PlanPixelTransform transform;
        readonly OpeningDecision[] choices;
        readonly string[] roomNames;
        internal PlanRecognitionResult Result { get; }
        internal PlanTextPage Text { get; }
        internal System.Collections.Generic.IReadOnlyList<PlanRoomLabel> Labels { get; }
        internal string TextIssue { get; }
        internal System.Collections.Generic.IReadOnlyList<string> Diagnostics { get; }
        internal System.Collections.Generic.IReadOnlyDictionary<string, PlanRecognitionResult> Candidates { get; }
        internal string StructureIssue { get; }
        internal PlanStructuralEvidence StructureDiagnostics { get; }
        internal ObservedInteriorProjection InteriorProjection { get; }
        internal string RoomName(int index) => roomNames[index];
        internal RecognitionFloorBuildResult Build { get; private set; }
        internal string Source { get; }
        internal double Ceiling { get; private set; } = RecognitionFloorBuilder.DefaultCeilingHeightMetres;

        internal PlanRecognitionReview(PlanRecognitionResult result, PlanPixelTransform transform, PlanFileKind kind,
            PlanTextPage text = null, string textIssue = null,
            System.Collections.Generic.IReadOnlyList<string> diagnostics = null,
            System.Collections.Generic.IReadOnlyDictionary<string, PlanRecognitionResult> candidates = null,
            string structureIssue = null, PlanStructuralEvidence structuralEvidence = null,
            bool retainStructureDiagnostics = false)
        {
            Result = result;
            Text = text;
            TextIssue = textIssue;
            Diagnostics = diagnostics ?? Array.Empty<string>();
            Candidates = candidates ?? new System.Collections.Generic.Dictionary<string, PlanRecognitionResult>();
            StructureIssue = structureIssue;
            StructureDiagnostics = retainStructureDiagnostics ? structuralEvidence : null;
            InteriorProjection = ObservedInteriorProjection.Create(result, structuralEvidence);
            this.transform = transform;
            Source = kind == PlanFileKind.Pdf ? "pdf-page-raster-v1" : "image-raster-v1";
            choices = result.Openings.Select(opening => result.Engine == PlanRecognitionResult.HeuristicEngine
                ? RecognitionFloorBuilder.Recommend(opening) : OpeningDecision.Pending).ToArray();
            Labels = text == null ? Array.Empty<PlanRoomLabel>() : PlanRoomLabels.Match(text, result);
            roomNames = Enumerable.Range(1, result.Rooms.Count).Select(index => "Room " + index).ToArray();
            foreach (var label in Labels) roomNames[label.RoomIndex] = label.Name;
            Rebuild();
        }

        internal bool SetRoomName(int index, string name)
        {
            name = name?.Trim();
            if (index < 0 || index >= roomNames.Length || string.IsNullOrEmpty(name) || name.Length > 32 ||
                name.Any(char.IsControl)) return false;
            roomNames[index] = name;
            Rebuild();
            return true;
        }

        internal OpeningDecision Choice(int index) => choices[index];

        internal void SetOpening(int index, OpeningDecision decision)
        {
            choices[index] = decision;
            Rebuild();
        }

        internal void OmitPending()
        {
            for (int i = 0; i < choices.Length; i++)
                if (choices[i] == OpeningDecision.Pending) choices[i] = OpeningDecision.Omit;
            Rebuild();
        }

        internal bool SetCeiling(double height)
        {
            if (!(height >= RoomState.MinimumHeight && height <= RoomState.MaximumHeight)) return false;
            Ceiling = height;
            Rebuild();
            return true;
        }

        internal PlanPixel ToPixel(PlanCoordinate point)
            => RawPixel(InteriorProjection.Map(point));

        internal PlanPixel RawPixel(PlanCoordinate point)
        {
            var pixel = Result.Frame.MetresToSource(point);
            return new PlanPixel(pixel.X, pixel.Y);
        }

        internal void SetOrigin(PlanPixelTransform next)
        {
            transform = next;
            Rebuild();
        }

        // Preserve the exact Phase 12 reference map. Deskew is internal to recognition.
        // Transform results back onto the rectified page before building shared geometry.
        void Rebuild() => Build = RecognitionFloorBuilder.Build(Result, Ceiling, choices,
            point => transform.ToLevel(ToPixel(point)), roomNames);
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ois.Rooms;
using Ois.Recognition;
using UnityEngine;
using UnityEngine.TestTools;

namespace Ois.RoomPreview.Tests
{
    public sealed class PlanImportPipelineTests
    {
        const int RasterWidth = 240, RasterHeight = 160;
        string root;
        byte[] raster;
        PlanImportSession session;
        Task opening;

        [Test]
        public void DimensionHintsNeedExplicitUnitsCrossedEndpointsAndIndependentAgreement()
        {
            var gray = Enumerable.Repeat((byte)255, RasterWidth * RasterHeight).ToArray();
            for (int x = 40; x <= 200; x++) gray[30 * RasterWidth + x] = 0;
            for (int y = 40; y <= 140; y++) gray[y * RasterWidth + 25] = 0;
            PlanTextLine Label(string value, int x, int y) =>
                new(value, new[] { new PlanTextWord(value, new PlanTextBounds(x, y, 18, 8)) });
            PlanDimensions Find(string width, string height) => PlanDimensions.Find(gray,
                new PlanTextPage(RasterWidth, RasterHeight, new[] { Label(width, 111, 14), Label(height, 2, 86) }), default);

            Assert.That(Find("8 m", "5 m"), Is.Null);
            for (int i = -5; i <= 5; i++)
            {
                gray[(30 + i) * RasterWidth + 40] = gray[(30 + i) * RasterWidth + 200] = 0;
                gray[40 * RasterWidth + 25 + i] = gray[140 * RasterWidth + 25 + i] = 0;
            }
            Assert.That(Find("8", "5"), Is.Null);
            Assert.That(Find("8 m", "6 m"), Is.Null);
            Assert.That(Find("8 m", "5 m2"), Is.Null);
            var hint = Find("8000 mm", "5 m");
            Assert.That(hint, Is.Not.Null);
            Assert.That(hint.Horizontal.Metres, Is.EqualTo(8));
            Assert.That(hint.Vertical.Metres, Is.EqualTo(5));

            PlanDimensions CompetingReading(string alternate) => PlanDimensions.Find(gray,
                new PlanTextPage(RasterWidth, RasterHeight, new[]
                {
                    Label("8 m", 111, 14), Label("5 m", 2, 86), Label(alternate, 2, 86)
                }), default);
            Assert.That(CompetingReading("5.01 m"), Is.Null, "Two plausible readings are ambiguous.");
            Assert.That(CompetingReading("500 m"), Is.Not.Null, "Discard readings outside recognition resolution.");

            var page = new PlanImportPage("doc", new PlanPickedFile(), "test", PlanFileKind.Pdf, 0, "", root);
            page.ApplyRaster(new PlanRectification(RasterWidth, RasterHeight, 0), RasterWidth, RasterHeight);
            page.Dimensions = hint;
            Assert.That(page.Verified, Is.False);
            Assert.That(page.Transform.MetresPerPixel, Is.Zero);
            page.ApplyRaster(new PlanRectification(RasterWidth, RasterHeight, 1), RasterWidth, RasterHeight);
            Assert.That(page.Dimensions, Is.Null);
        }

        [SetUp]
        public void CreateWorkspace()
        {
            root = Path.Combine(Application.temporaryCachePath, "ois-import-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            raster = ExampleRaster();
        }

        static byte[] ExampleRaster(int shift = 0)
        {
            var texture = new Texture2D(RasterWidth, RasterHeight, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[RasterWidth * RasterHeight];
                Array.Fill(pixels, new Color32(255, 255, 255, 255));
                for (int y = 3 * RasterHeight / 4; y < RasterHeight; y++)
                for (int x = shift; x < shift + RasterWidth / 4; x++)
                    pixels[y * RasterWidth + x] = new Color32(0, 0, 0, 255);
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                return texture.EncodeToPNG();
            }
            finally { UnityEngine.Object.Destroy(texture); }
        }

        [UnityTearDown]
        public IEnumerator RemoveWorkspace()
        {
            try
            {
                if (session != null) yield return Complete(session.CloseAsync(opening));
            }
            finally
            {
                session = null;
                opening = null;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [UnityTest]
        public IEnumerator CleanPngStagesSourceAndPreparesBoundedPreview()
        {
            var file = Input("entry.png", raster);
            var provider = new ScriptedProvider(raster, file);
            var previewSizes = new List<int>();
            provider.Render = (_, _, _, maxSide, path) =>
            {
                previewSizes.Add(maxSide);
                File.WriteAllBytes(path, raster);
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors, Is.Empty);
            var page = session.Assigned.Single();
            Assert.That(page, Is.SameAs(session.Pages.Single()));
            Assert.That(page.Kind, Is.EqualTo(PlanFileKind.Png));
            Assert.That(Path.GetDirectoryName(page.SourcePath), Is.EqualTo(provider.Workspace));
            Assert.That(page.SourcePath, Is.Not.EqualTo(file.Path));
            Assert.That(File.ReadAllBytes(page.SourcePath), Is.EqualTo(raster));
            Assert.That(File.Exists(page.ThumbnailPath), Is.True);
            Assert.That(File.Exists(page.RasterPath), Is.False);

            yield return Complete(session.PrepareAsync(page));

            Assert.That(previewSizes, Is.EqualTo(new[] { PlanImportLimits.ThumbSide, PlanImportLimits.MaxSide }));
            Assert.That((page.Width, page.Height), Is.EqualTo((RasterWidth, RasterHeight)));
            Assert.That(File.ReadAllBytes(page.RasterPath), Is.EqualTo(raster));
            Assert.That(File.ReadAllBytes(file.Path), Is.EqualTo(raster));
            Assert.That(session.Validate(), Does.Contain("passing scale check"));
        }

        [UnityTest]
        public IEnumerator MultipagePdfUsesEmbeddedLabelsAndSkipsCoverAndNotes()
        {
            var pdf = Input("plan-pack.pdf", PlanPdf("Cover", "Upper", "Notes 01", "Ground"));
            var pageRasters = new[] { raster, ExampleRaster(24), ExampleRaster(48), ExampleRaster(72) };
            var provider = new ScriptedProvider(raster, pdf)
            {
                Inspect = (_, _, _) => Task.FromResult(new PlanDocumentInfo { PageCount = 4 }),
                Render = (_, _, index, _, path) => File.WriteAllBytes(path, pageRasters[index])
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors, Is.Empty);
            Assert.That(session.Pages.Select(page => page.PageLabel), Is.EqualTo(new[] { "Cover", "Upper", "Notes 01", "Ground" }));
            Assert.That(session.Pages.Select(page => page.DocumentId).Distinct().Count(), Is.EqualTo(1));
            Assert.That(session.Pages.Select(page => page.SourcePath).Distinct().Count(), Is.EqualTo(1));
            Assert.That(session.Pages.Where(page => page.Flags.HasFlag(PlanReviewFlags.ExplicitNonFloorPage))
                .Select(page => page.PageIndex), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(session.Assigned.Select(page => page.PageIndex), Is.EqualTo(new[] { 3, 1 }));
            Assert.That(session.Assigned.Select(page => page.Name), Is.EqualTo(new[] { "Ground floor", "Upper floor" }));
            Assert.That(session.Pages[0].Selected, Is.False);
            Assert.That(session.Toggle(session.Pages[0]), Is.Null);
            Assert.That(session.Pages[0].Selected, Is.True, "A user can explicitly override the cover classification.");
            Assert.That(session.Toggle(session.Pages[0]), Is.Null);
            Assert.That(session.Pages[0].Selected, Is.False);
            session.Move(0, 1);
            Assert.That(session.Assigned.Select(page => page.PageIndex), Is.EqualTo(new[] { 1, 3 }));
            Assert.That(session.Assigned.All(page => page.Flags.HasFlag(PlanReviewFlags.UserAssignedLevel)), Is.True);
        }

        [UnityTest]
        public IEnumerator TwentyFivePageBrochureKeepsLatePlansReviewableAndEnforcesTwelveFloorSelection()
        {
            var saved = SnapshotExistingSave();
            var labels = Enumerable.Range(0, 25).Select(i => i == 7 ? "Ground" : i == 23 ? "Upper" : "Notes " + (i + 1)).ToArray();
            byte[] sourceBytes = PlanPdf(labels[0], labels.Skip(1).ToArray());
            var pdf = Input("residential-brochure.pdf", sourceBytes);
            var previews = Enumerable.Range(0, 25).Select(i => ExampleRaster(i * 7)).ToArray();
            var provider = new ScriptedProvider(raster, pdf)
            {
                Inspect = (_, _, _) => Task.FromResult(new PlanDocumentInfo { PageCount = 25 }),
                Render = (_, _, page, _, path) => File.WriteAllBytes(path, previews[page])
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors, Is.Empty);
            Assert.That(session.Pages.Count, Is.EqualTo(25));
            Assert.That(session.Assigned.Select(page => page.PageIndex), Is.EqualTo(new[] { 7, 23 }));
            Assert.That(session.Pages[24].Flags.HasFlag(PlanReviewFlags.ExplicitNonFloorPage), Is.True);
            var upper = session.Pages[23];
            yield return Complete(session.PrepareAsync(upper));
            Assert.That(File.ReadAllBytes(upper.RasterPath), Is.EqualTo(previews[23]), "A plan near the back of a brochure must remain accessible.");
            Assert.That(File.ReadAllBytes(upper.SourcePath), Is.EqualTo(sourceBytes));

            // A user may deliberately assign another readable brochure page, but
            // neither ordinary selection nor splitting can exceed the house limit.
            foreach (var page in session.Pages.Where(page => !page.Selected).Take(10).ToArray())
                Assert.That(session.Toggle(page), Is.Null);
            Assert.That(session.Assigned.Count, Is.EqualTo(12));
            var thirteenth = session.Pages.First(page => !page.Selected);
            Assert.That(session.Toggle(thirteenth), Does.Contain("Remove a selected page"));
            Assert.That(thirteenth.Selected, Is.False);
            Assert.Throws<InvalidDataException>(() => session.AddPageLevel(upper));
            Assert.That(session.Assigned.Count, Is.EqualTo(12));
            Assert.That(File.ReadAllBytes(pdf.Path), Is.EqualTo(sourceBytes));
            Assert.That(File.ReadAllBytes(saved.path), Is.EqualTo(saved.bytes));
        }

        [UnityTest]
        public IEnumerator FortyPageBatchIsAcceptedWithoutSelectingMoreThanTwelveFloors()
        {
            var saved = SnapshotExistingSave();
            var labels = Enumerable.Range(1, 40).Select(i => "Level " + i).ToArray();
            byte[] sourceBytes = PlanPdf(labels[0], labels.Skip(1).ToArray());
            var pdf = Input("maximum-page-pack.pdf", sourceBytes);
            var previews = Enumerable.Range(0, 40).Select(i => ExampleRaster(i * 4)).ToArray();
            yield return Complete(Begin(new ScriptedProvider(raster, pdf)
            {
                Inspect = (_, _, _) => Task.FromResult(new PlanDocumentInfo { PageCount = 40 }),
                Render = (_, _, page, _, path) => File.WriteAllBytes(path, previews[page])
            }));

            Assert.That(session.Errors, Is.Empty);
            Assert.That(session.Pages.Count, Is.EqualTo(40));
            Assert.That(session.Assigned.Count, Is.EqualTo(12));
            Assert.That(session.Pages.Count(page => page.Selected), Is.EqualTo(12));
            Assert.That(session.Pages.All(page => File.Exists(page.ThumbnailPath)), Is.True);
            Assert.That(session.Pages[39].PreviewError, Is.Null);
            Assert.That(File.ReadAllBytes(pdf.Path), Is.EqualTo(sourceBytes));
            Assert.That(File.ReadAllBytes(saved.path), Is.EqualTo(saved.bytes));
        }

        [UnityTest]
        public IEnumerator FortyOnePageDocumentIsRejectedBeforeRenderingAndPreservesSourceAndSave()
        {
            var saved = SnapshotExistingSave();
            var labels = Enumerable.Range(1, 41).Select(i => "Level " + i).ToArray();
            byte[] sourceBytes = PlanPdf(labels[0], labels.Skip(1).ToArray());
            var pdf = Input("over-page-pack.pdf", sourceBytes);
            int renders = 0;
            var provider = new ScriptedProvider(raster, pdf)
            {
                Inspect = (_, _, _) => Task.FromResult(new PlanDocumentInfo { PageCount = 41 }),
                Render = (_, _, _, _, _) => renders++
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors.Single(), Does.Contain("up to 40 pages"));
            Assert.That(session.Pages, Is.Empty);
            Assert.That(session.Assigned, Is.Empty);
            Assert.That(renders, Is.Zero, "Reject the oversized document before rendering any page.");
            Assert.That(Directory.GetFiles(provider.Workspace, "*.source"), Is.Empty);
            Assert.That(File.ReadAllBytes(pdf.Path), Is.EqualTo(sourceBytes));
            Assert.That(File.ReadAllBytes(saved.path), Is.EqualTo(saved.bytes));
            yield return Complete(session.CloseAsync(opening));
            session = null;
            Assert.That(Directory.Exists(provider.Workspace), Is.False);
            Assert.That(File.ReadAllBytes(pdf.Path), Is.EqualTo(sourceBytes));
            Assert.That(File.ReadAllBytes(saved.path), Is.EqualTo(saved.bytes));
        }

        [UnityTest]
        public IEnumerator TwentyFirstFileIsExcludedWhileFirstTwentyAndExistingSaveArePreserved()
        {
            var saved = SnapshotExistingSave();
            var sources = Enumerable.Range(0, 21).Select(i => (name: $"plan-{i:00}.png", bytes: ExampleRaster(i * 7))).ToArray();
            var files = sources.Select(source => Input(source.name, source.bytes)).ToArray();
            int inspected = 0;
            var provider = new ScriptedProvider(raster, files)
            {
                Inspect = (_, _, _) =>
                {
                    inspected++;
                    return Task.FromResult(new PlanDocumentInfo { PageCount = 1 });
                },
                Render = (source, _, _, _, path) => File.Copy(source, path)
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors.Single(), Does.Contain("first 20 files"));
            Assert.That(inspected, Is.EqualTo(20), "The overflow file must never be inspected or rendered.");
            Assert.That(session.Pages.Count, Is.EqualTo(20));
            Assert.That(session.Pages.Select(page => page.DisplayName), Is.EqualTo(files.Take(20).Select(file => file.DisplayName)));
            Assert.That(session.Pages.All(page => File.Exists(page.SourcePath) && File.Exists(page.ThumbnailPath)), Is.True);
            Assert.That(session.Pages.Any(page => page.DisplayName == files[20].DisplayName), Is.False);
            Assert.That(Directory.GetFiles(provider.Workspace, "*.source").Length, Is.EqualTo(20));
            for (int i = 0; i < files.Length; i++) Assert.That(File.ReadAllBytes(files[i].Path), Is.EqualTo(sources[i].bytes));
            Assert.That(File.ReadAllBytes(saved.path), Is.EqualTo(saved.bytes));
        }

        [UnityTest]
        public IEnumerator SeparatePdfsMapGroundBeforeUpperAcrossDocuments()
        {
            var upper = Input("a-upper.pdf", PlanPdf(null));
            var ground = Input("z-ground.pdf", PlanPdf("Ground"));
            var groundRaster = ExampleRaster(24);
            var provider = new ScriptedProvider(raster, upper, ground, ground)
            {
                Render = (source, _, _, _, path) => File.WriteAllBytes(path,
                    File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(ground.Path)) ? groundRaster : raster)
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors, Is.Empty);
            Assert.That(session.Pages.Select(page => page.DisplayName), Is.EqualTo(new[] { upper.DisplayName, ground.DisplayName }));
            Assert.That(session.Assigned.Select(page => page.DisplayName), Is.EqualTo(new[] { ground.DisplayName, upper.DisplayName }));
            Assert.That(session.Assigned.Select(page => page.PageIndex), Is.EqualTo(new[] { 0, 0 }));
            Assert.That(session.Assigned.Select(page => page.DocumentId).Distinct().Count(), Is.EqualTo(2));
            Assert.That(session.Assigned.Select(page => page.SourcePath).Distinct().Count(), Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator MixedSourcesRetainKindsAndProposalOrderAfterReassignment()
        {
            var upper = Input("a-upper.png", raster);
            var ground = Input("z-ground.pdf", PlanPdf(null));
            var groundRaster = ExampleRaster(24);
            yield return Complete(Begin(new ScriptedProvider(raster, upper, ground)
            {
                Render = (_, kind, _, _, path) => File.WriteAllBytes(path, kind == PlanFileKind.Pdf ? groundRaster : raster)
            }));

            var lowerPage = session.Assigned[0];
            var upperPage = session.Assigned[1];
            Assert.That(lowerPage.DisplayName, Is.EqualTo(ground.DisplayName));
            Assert.That(upperPage.DisplayName, Is.EqualTo(upper.DisplayName));
            yield return Complete(session.PrepareAsync(lowerPage));
            yield return Complete(session.PrepareAsync(upperPage));
            session.Move(0, 1);
            var proposal = session.ProposalInputs();

            Assert.That(proposal.Select(page => page.Kind), Is.EqualTo(new[] { PlanFileKind.Png, PlanFileKind.Pdf }));
            Assert.That(proposal.Select(page => page.AssignedLevelName), Is.EqualTo(new[] { "Upper floor", "Ground floor" }));
            Assert.That(proposal.Select(page => page.AssignedLevelOrder), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(proposal.Select(page => page.ProposedLevelOrder), Is.EqualTo(new[] { 1, 0 }));
            Assert.That(proposal[0].PdfSourcePath, Is.Null);
            Assert.That(proposal[1].PdfSourcePath, Is.EqualTo(lowerPage.SourcePath));
            Assert.That(proposal.All(page => File.Exists(page.RectifiedPngPath)), Is.True);
        }

        [UnityTest]
        public IEnumerator CanceledPickerLeavesNoImportWorkspace()
        {
            var provider = new ScriptedProvider(raster)
            {
                Pick = (workspace, _) =>
                {
                    File.WriteAllBytes(Path.Combine(workspace, "partial.source"), new byte[] { 0 });
                    return Task.FromResult(new PlanPickResult { Canceled = true });
                }
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Canceled, Is.True);
            Assert.That(session.Pages, Is.Empty);
            Assert.That(session.Assigned, Is.Empty);
            Assert.That(session.Errors, Is.Empty);
            yield return Complete(session.CloseAsync(opening));
            session = null;
            Assert.That(Directory.Exists(provider.Workspace), Is.False);
        }

        [UnityTest]
        public IEnumerator CloseCancelsInspectionAndRemovesStagedCopy()
        {
            var file = Input("entry.png", raster);
            var inspecting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var provider = new ScriptedProvider(raster, file)
            {
                Inspect = async (path, _, cancellation) =>
                {
                    var pending = new TaskCompletionSource<PlanDocumentInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var registration = cancellation.Register(() => pending.TrySetCanceled());
                    inspecting.SetResult(path);
                    return await pending.Task;
                }
            };
            Task operation = Begin(provider);
            yield return new WaitUntil(() => inspecting.Task.IsCompleted || operation.IsCompleted);
            Assert.That(inspecting.Task.IsCompleted, Is.True, "The source should reach inspection.");
            Assert.That(File.Exists(inspecting.Task.Result), Is.True);
            Assert.That(session.Pages, Is.Empty);

            yield return Complete(session.CloseAsync(operation));
            session = null;
            Assert.That(operation.IsCanceled, Is.True);
            Assert.That(Directory.Exists(provider.Workspace), Is.False);
            Assert.That(File.ReadAllBytes(file.Path), Is.EqualTo(raster));
        }

        [UnityTest]
        public IEnumerator InvalidSourceAndFailedThumbnailLeaveOtherPagesAssignable()
        {
            var invalid = Input("a-unsupported.txt", Encoding.ASCII.GetBytes("plain text"));
            var document = Input("b-plan.pdf", PlanPdf("Ground", "Upper"));
            var provider = new ScriptedProvider(raster, invalid, document)
            {
                Inspect = (_, _, _) => Task.FromResult(new PlanDocumentInfo { PageCount = 2 }),
                Render = (_, _, index, _, path) =>
                {
                    if (index == 0) File.WriteAllBytes(path, new byte[] { 0 });
                    else File.WriteAllBytes(path, raster);
                }
            };
            yield return Complete(Begin(provider));

            Assert.That(session.Errors.Single(), Does.Contain(invalid.DisplayName));
            Assert.That(session.Pages.Count, Is.EqualTo(2));
            Assert.That(session.Pages[0].PreviewError, Is.Not.Null.And.Not.Empty);
            Assert.That(session.Toggle(session.Pages[0]), Is.EqualTo(session.Pages[0].PreviewError));
            Assert.That(session.Assigned.Single(), Is.SameAs(session.Pages[1]));
            Assert.That(Directory.GetFiles(provider.Workspace, "*.source").Length, Is.EqualTo(1));
            yield return Complete(session.PrepareAsync(session.Assigned.Single()));
            yield return Complete(session.CloseAsync(opening));
            session = null;
            Assert.That(Directory.Exists(provider.Workspace), Is.False);
            Assert.That(File.Exists(invalid.Path) && File.Exists(document.Path), Is.True);
        }

        [UnityTest]
        public IEnumerator PartialFullPreviewCanBeRetried()
        {
            int fullAttempts = 0;
            var provider = new ScriptedProvider(raster, Input("entry.png", raster))
            {
                Render = (_, _, _, maxSide, path) =>
                {
                    if (maxSide == PlanImportLimits.MaxSide && ++fullAttempts == 1)
                    {
                        File.WriteAllBytes(path, new byte[] { 0 });
                        throw new IOException("Preview interrupted.");
                    }
                    File.WriteAllBytes(path, raster);
                }
            };
            yield return Complete(Begin(provider));
            var page = session.Assigned.Single();
            var interrupted = session.PrepareAsync(page);
            yield return new WaitUntil(() => interrupted.IsCompleted);
            Assert.That(interrupted.Exception?.GetBaseException(), Is.TypeOf<IOException>());
            Assert.That(page.Width, Is.Zero);
            Assert.That(File.Exists(page.RasterPath), Is.False);

            yield return Complete(session.PrepareAsync(page));
            Assert.That(fullAttempts, Is.EqualTo(2));
            Assert.That((page.Width, page.Height), Is.EqualTo((RasterWidth, RasterHeight)));
            Assert.That(File.ReadAllBytes(page.RasterPath), Is.EqualTo(raster));
        }

        [UnityTest]
        public IEnumerator ScaleCheckNeedsAnIndependentSpanAndUsesBothToleranceRules()
        {
            yield return Complete(Begin(new ScriptedProvider(raster, Input("entry.png", raster))));
            var page = session.Assigned.Single();
            yield return Complete(session.PrepareAsync(page));

            var primary = Span(30, 30, 110, 30, 4);
            Assert.That(page.Verify(Span(30, 30, 30, 50, 1)), Does.Contain("first known span"));
            Assert.That(page.Calibrate(Span(30, 30, 34, 30, 4)), Is.Not.Null);
            Assert.That(page.Calibrate(primary), Is.Null);
            Assert.That(page.Transform.MetresPerPixel, Is.EqualTo(.05).Within(1e-9));
            Assert.That(page.Verify(Span(110, 30, 30, 30, 4)), Does.Contain("independent"));
            Assert.That(page.Verified, Is.False);
            Assert.That(page.Verify(Span(30, 30, 30, 50, 1.04)), Is.Null, "The 50 mm allowance applies to a short span.");
            Assert.That(page.Verify(Span(30, 30, 30, 50, 1.051)), Does.Contain("outside tolerance"));
            Assert.That(page.Verified, Is.False);
            Assert.That(page.Flags.HasFlag(PlanReviewFlags.FailedScaleCheck), Is.True);
            Assert.That(page.Verify(Span(30, 30, 30, 110, 4.07)), Is.Null, "The 2% allowance applies to a longer span.");
            Assert.That(page.Verified, Is.True);
            Assert.That(page.Flags.HasFlag(PlanReviewFlags.FailedScaleCheck), Is.False);
            Assert.That(page.CheckError, Is.EqualTo(-.07).Within(1e-9));
        }

        [UnityTest]
        public IEnumerator CorrectionKeepsVerifiedScaleOnFailureAndResetsItOnSuccess()
        {
            yield return Complete(Begin(new ScriptedProvider(raster, Input("photo.png", raster))));
            var page = session.Assigned.Single();
            yield return Complete(session.PrepareAsync(page));

            Assert.That(page.Calibrate(Span(30, 30, 110, 30, 4)), Is.Null);
            Assert.That(page.Verify(Span(30, 30, 30, 90, 3)), Is.Null);
            var corners = new[] { new PlanPixel(.18, .15), new PlanPixel(.86, .10), new PlanPixel(.92, .87), new PlanPixel(.11, .83) };
            var invalid = new[] { corners[0], corners[2], corners[1], corners[3] };
            Task rejected = session.CorrectAsync(page, 0, invalid, 1.5);
            yield return new WaitUntil(() => rejected.IsCompleted);

            Assert.That(rejected.Exception?.GetBaseException(), Is.TypeOf<IOException>());
            Assert.That(page.Verified, Is.True);
            Assert.That(File.ReadAllBytes(page.RasterPath), Is.EqualTo(raster));
            Assert.That(File.Exists(page.RasterPath + ".tmp"), Is.False);

            yield return Complete(session.CorrectAsync(page, 1, null, 0));
            Assert.That((page.Width, page.Height), Is.EqualTo((RasterHeight, RasterWidth)));
            var rotated = PlanRaster.Read(page.RasterPath, PlanImportLimits.MaxSide, readable: true);
            try
            {
                Assert.That(rotated.GetPixel(7 * rotated.width / 8, 7 * rotated.height / 8).r, Is.LessThan(.1));
                Assert.That(rotated.GetPixel(rotated.width / 8, 7 * rotated.height / 8).r, Is.GreaterThan(.9));
            }
            finally { UnityEngine.Object.Destroy(rotated); }
            Assert.That(page.Verified, Is.False);
            Assert.That(page.Flags.HasFlag(PlanReviewFlags.Rectified), Is.True);

            yield return Complete(session.CorrectAsync(page, 0, corners, 1.5));
            Assert.That(page.Width / (double)page.Height, Is.EqualTo(1.5).Within(.02));
            var calibration = Span(.2 * page.Width, .2 * page.Height, .8 * page.Width, .2 * page.Height, 4.5);
            var check = Span(.2 * page.Width, .2 * page.Height, .2 * page.Width, .8 * page.Height, 3);
            Assert.That(page.Calibrate(calibration), Is.Null);
            Assert.That(page.Verify(check), Is.Null);
            Assert.That(page.Verified, Is.True);
            var input = session.ProposalInputs().Single();
            Assert.That(input.UprightSourceWidth, Is.EqualTo(RasterWidth));
            Assert.That(input.UprightSourceHeight, Is.EqualTo(RasterHeight));
            Assert.That(input.SourceCorners, Is.EqualTo(corners));
            Assert.That(input.PaperAspect, Is.EqualTo(1.5));
        }

        Task Begin(ScriptedProvider provider)
        {
            session = new PlanImportSession(root, provider);
            return opening = session.OpenAsync();
        }

        static IEnumerator Complete(Task operation)
        {
            yield return new WaitUntil(() => operation.IsCompleted);
            operation.GetAwaiter().GetResult();
        }

        PlanPickedFile Input(string name, byte[] data)
        {
            string path = Path.Combine(root, name);
            File.WriteAllBytes(path, data);
            return new PlanPickedFile { Path = path, DisplayName = name };
        }

        (string path, byte[] bytes) SnapshotExistingSave()
        {
            string home = Path.Combine(root, "existing-project");
            var store = new RoomSaveStore(home);
            var state = new RoomState(4, 3, 2.6).WithDoor(.4).WithBench(-.45, .55, 15).WithFinish(FloorFinish.Walnut);
            store.Save(new RoomHistory(state), 0);
            string path = Path.Combine(home, "room.json");
            return (path, File.ReadAllBytes(path));
        }

        static PlanSpan Span(double x1, double y1, double x2, double y2, double metres) =>
            new() { A = new PlanPixel(x1, y1), B = new PlanPixel(x2, y2), Metres = metres };

        // Blank pages are sufficient to exercise real embedded labels with a scripted renderer.
        static byte[] PlanPdf(string firstLabel, params string[] otherLabels)
        {
            var labels = new[] { firstLabel }.Concat(otherLabels).ToArray();
            var numbers = labels.Select((label, i) => label == null ? "" : $"{i} << /P ({label}) >>");
            string pageLabels = firstLabel == null ? "" : " /PageLabels << /Nums [ " + string.Join(" ", numbers) + " ] >>";
            var kids = Enumerable.Range(3, labels.Length).Select(index => $"{index} 0 R");
            var objects = new[] { $"<< /Type /Catalog /Pages 2 0 R{pageLabels} >>",
                $"<< /Type /Pages /Count {labels.Length} /Kids [ {string.Join(" ", kids)} ] >>" }
                .Concat(Enumerable.Repeat("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 160] /Resources << >> >>", labels.Length))
                .ToArray();
            using var pdf = new MemoryStream();
            void Write(string value)
            {
                byte[] bytes = Encoding.ASCII.GetBytes(value);
                pdf.Write(bytes, 0, bytes.Length);
            }
            Write("%PDF-1.4\n");
            var offsets = new List<long>();
            for (int index = 0; index < objects.Length; index++)
            {
                offsets.Add(pdf.Position);
                Write($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
            }
            long xref = pdf.Position;
            Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
            foreach (long offset in offsets) Write(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            return pdf.ToArray();
        }

        sealed class ScriptedProvider : IPlanImportProvider
        {
            internal string Workspace { get; private set; }
            internal Func<string, CancellationToken, Task<PlanPickResult>> Pick { get; set; }
            internal Func<string, PlanFileKind, CancellationToken, Task<PlanDocumentInfo>> Inspect { get; set; } =
                (_, _, _) => Task.FromResult(new PlanDocumentInfo { PageCount = 1 });
            internal Action<string, PlanFileKind, int, int, string> Render { get; set; }

            internal ScriptedProvider(byte[] png, params PlanPickedFile[] files)
            {
                Pick = (_, _) => Task.FromResult(new PlanPickResult { Files = files });
                Render = (_, _, _, _, path) => File.WriteAllBytes(path, png);
            }

            public Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
            {
                Workspace = stagingDirectory;
                cancellation.ThrowIfCancellationRequested();
                return Pick(stagingDirectory, cancellation);
            }

            public Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                return Inspect(localPath, kind, cancellation);
            }

            public Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide, string outputPng,
                CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                Render(localPath, kind, pageIndex, maxSide, outputPng);
                return Task.CompletedTask;
            }
        }
    }
}

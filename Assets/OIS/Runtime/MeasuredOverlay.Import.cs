using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        enum ImportStep { Page, Scale, Suggest, Trace }
        enum ImportMark { None, Corners, Primary, Check, Origin, Room }

        PlanImportSession planImport;
        PlanImportPage importPage;
        readonly Dictionary<PlanImportPage, Texture2D> importThumbnails = new();
        readonly List<PlanPixel> importMarks = new();
        Task importOperation;
        bool importBusy;
        Texture2D importRaster;
        PlanImportPreview importPreview;
        TMP_Text importFeedback, importProgress;
        ImportStep importStep;
        ImportMark importMark;
        float importZoom = 1, importListScroll = 1;
        Vector2 importPan;
        string importMessage = "", roomTraceName = "";
        double roomTraceHeight = 2.6;
        MeasurementUnit importUnit;
        TMP_InputField importLength;
        readonly SpanDraft firstLength = new(), secondLength = new();

        sealed class SpanDraft
        {
            internal double Metres;
            internal readonly List<PlanPixel> Marks = new();

            internal void Restore(PlanSpan span)
            {
                Metres = span.Metres;
                Marks.Clear();
                if (Metres > 0) { Marks.Add(span.A); Marks.Add(span.B); }
            }
        }

        SpanDraft CurrentLength => importMark == ImportMark.Primary ? firstLength : secondLength;

        void RestoreLengths(PlanImportPage item)
        {
            firstLength.Restore(item.Primary);
            secondLength.Restore(item.Check);
        }

        internal IPlanImportProvider PlanImportProvider { private get; set; }

        internal IPlanImportProvider PhotoImportProvider { private get; set; }

        internal void StartPlanImport(IPlanImportProvider provider)
        {
            if (planImport != null || project.IsOpen != (levelPlacement != null) || project.Draft != null) return;
            try { planImport = new PlanImportSession(Application.temporaryCachePath, provider); }
            catch (Exception problem) when (PlanImportSession.IsPlanError(problem))
            {
                project.Report("Could not prepare private storage for the floor-plan review.");
                return;
            }
            CloseCreationProjectTitleKeyboard();
            importedProjectTitleDraft = ChosenCreationProjectTitle;
            importUnit = unit;
            importListScroll = 1;
            importMessage = "";
            RunImport(async session =>
            {
                await session.OpenAsync();
                if (session != planImport) return;
                if (session.Canceled) EndPlanImport();
                else if (levelPlacement != null && session.Assigned.Count > 0)
                    session.Assigned[0].Name = levelPlacement.Name;
            });
        }

        async void RunImport(Func<PlanImportSession, Task> action, bool redrawWhileWorking = true)
        {
            if (planImport == null || importBusy) return;
            var session = planImport;
            importBusy = true;
            if (redrawWhileWorking) RedrawImport();
            try
            {
                importOperation = action(session);
                await importOperation;
            }
            catch (OperationCanceledException) { }
            catch (Exception problem) when (PlanImportSession.IsPlanError(problem))
            {
                if (session == planImport) importMessage = PlanImportSession.ErrorText(problem, "Could not open the selected floor plan.");
            }
            finally
            {
                if (session == planImport)
                {
                    importBusy = false;
                    importOperation = null;
                    RedrawImport();
                }
            }
        }

        void EndPlanImport(bool showProjects = true)
        {
            var session = planImport;
            if (session == null) return;
            planImport = null;
            importPage = null;
            importBusy = false;
            importMarks.Clear();
            ReleaseImportRaster();
            foreach (var texture in importThumbnails.Values) if (texture) Destroy(texture);
            importThumbnails.Clear();
            _ = session.CloseAsync(importOperation);
            importOperation = null;
            if (showProjects) Show(levelPlacement == null ? Page.Projects : Page.LevelDetails);
        }

        void ReleaseImportRaster()
        {
            firstLength.Restore(default);
            secondLength.Restore(default);
            if (importRaster) Destroy(importRaster);
            importRaster = null;
            importPreview = null;
        }

        void RedrawImport(float? position = null)
        {
            if (importPreview) (importZoom, importPan) = importPreview.Viewport;
            importPreview = null;
            Show(Page.PlanImport);
            if (position.HasValue && scroll)
            {
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition = position.Value;
            }
        }

        void DrawPlanImport()
        {
            importLength = null;
            importFeedback = null;
            if (importBusy)
            {
                var progress = FullPage("Upload floor plan", 160, () => EndPlanImport());
                importProgress = Label(progress, "", 10, 52, 15, Ink, inset: 16);
                importProgress.richText = false;
                RefreshPlanImportProgress();
                ActionAt(progress, "Cancel import", 76, () => EndPlanImport(), inset: 16);
                return;
            }
            importProgress = null;
            if (importPage == null) DrawPlanPages();
            else DrawPlanReview();
        }

        void RefreshPlanImportProgress()
        {
            if (importBusy && importProgress && planImport != null)
                importProgress.text = planImport.Progress.Length == 0 ? "Preparing page preview…" : planImport.Progress;
        }

        void DrawPlanPages()
        {
            float listTop = 127 + 127 * planImport.Assigned.Count + 47 * planImport.Errors.Count;
            var body = FullPage("Upload floor plan", listTop + 119 * planImport.Pages.Count + 18, () => EndPlanImport());
            Label(body, $"{planImport.Assigned.Count} of {PlanImportLimits.MaxFloors} levels selected", 9, 31, 15, Ink, true, 16);
            var pending = planImport.Assigned.FirstOrDefault(item => item.Validate() != null);
            bool batch = planImport.Assigned.Count > 1 && planImport.Assigned.Any(item => item.CanRecognize && item.Recognition == null);
            if (batch)
                ActionAt(body, "Suggest levels", 47, RecognizeCalibratedLevels, 0, .48f, inset: 16);
            else if (pending != null)
                ActionAt(body, pending.Verified ? "Review floor" : "Auto-detect rooms", 47,
                    () => ReviewPlanPage(pending), 0, .48f, primary: true, inset: 16);
            string action = levelPlacement == null ? "Create house" : planImport.Assigned.Count > 1 ? "Add levels" : "Add level";
            ActionAt(body, action, 47, FinishPlanImport, pending == null && !batch ? 0 : .48f, 1, primary: pending == null, inset: 16);
            importFeedback = Label(body, importMessage,
                93, 34, 12, Muted, inset: 16);
            importFeedback.richText = false;
            float y = 127;
            for (int i = 0; i < planImport.Assigned.Count; i++)
            {
                int index = i;
                var item = planImport.Assigned[i];
                string detail = $"Level {i + 1} · " + (item.Validate() == null ? "Ready" :
                    item.Recognition != null ? "Review suggestion" : item.Verified ? "Suggest or trace rooms" : "Check scale");
                Label(body, detail, y, 21, 12, Muted, inset: 16);
                var edit = Input(Top(body, "Assigned level name " + (i + 1), y + 24, 44, 16, 0, .56f), item.Name);
                edit.characterLimit = 32;
                edit.onValueChanged.AddListener(value => { item.Name = value; item.Flags |= PlanReviewFlags.UserAssignedLevel; });
                ActionAt(body, "Review", y + 24, () => ReviewPlanPage(item), .56f, 1, inset: 16, id: "Review level " + (i + 1));
                ActionAt(body, "Move earlier", y + 74, () => ReorderPlanPage(index, -1), 0, .5f, inset: 16, id: "Move level " + (i + 1) + " earlier").interactable = i > 0;
                ActionAt(body, "Move later", y + 74, () => ReorderPlanPage(index, 1), .5f, 1, inset: 16, id: "Move level " + (i + 1) + " later").interactable = i < planImport.Assigned.Count - 1;
                y += 127;
            }
            foreach (var error in planImport.Errors)
            {
                var label = Label(body, error, y, 46, 12, Muted, inset: 16);
                label.richText = false;
                label.overflowMode = TextOverflowModes.Ellipsis;
                y += 47;
            }
            foreach (var item in planImport.Pages)
            {
                var row = Top(body, item.PageName, y, 110, 16);
                Border(row, Surface, false);
                var art = Left(row, "Page thumbnail", 7, 7, 74, 94);
                Fill(art, Paper);
                if (!importThumbnails.TryGetValue(item, out var image) && item.PreviewError == null)
                {
                    try { image = PlanRaster.Read(item.ThumbnailPath, PlanImportLimits.ThumbSide, readable: false); }
                    catch (Exception problem) when (PlanImportSession.IsPlanError(problem)) { item.PreviewError = "Preview could not be opened."; }
                    importThumbnails[item] = image;
                }
                if (image)
                {
                    var previewArt = RoomOverlay.Child("Thumbnail", art).gameObject.AddComponent<RawImage>();
                    previewArt.texture = image;
                    previewArt.raycastTarget = false;
                    var fit = previewArt.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio = image.width / (float)image.height;
                }
                var copy = Span(row, "Source document and page", 89, 8);
                var file = Label(copy, item.DisplayName, 4, 23, 13, Ink, true);
                file.richText = false;
                file.overflowMode = TextOverflowModes.Ellipsis;
                string sourceLabel = item.Kind == PlanFileKind.Pdf ? item.PageName : item.ProposedName;
                var caption = Label(copy, sourceLabel, 26, 18, 12, Muted);
                caption.richText = false;
                caption.overflowMode = TextOverflowModes.Ellipsis;
                if (!string.IsNullOrEmpty(item.AssignmentNote))
                {
                    var note = Label(copy, item.AssignmentNote, 43, 16, 11, Muted);
                    note.richText = false;
                    note.overflowMode = TextOverflowModes.Ellipsis;
                }
                if (item.PreviewError == null)
                    ActionAt(copy, item.Selected ? "Remove level" : "Select page", 61, () =>
                    {
                        importMessage = planImport.Toggle(item) ?? "";
                        RedrawImport(scroll.verticalNormalizedPosition);
                    });
                else Label(copy, item.PreviewError, 56, 44, 11, Muted).overflowMode = TextOverflowModes.Ellipsis;
                y += 119;
            }
        }

        void ReorderPlanPage(int index, int direction)
        {
            planImport.Move(index, direction);
            RedrawImport(scroll.verticalNormalizedPosition);
        }

        void ReviewPlanPage(PlanImportPage item, bool align = false)
        {
            importListScroll = scroll.verticalNormalizedPosition;
            importMessage = "";
            RunImport(async session =>
            {
                await session.PrepareAsync(item);
                if (!align) await session.ReadDimensionsAsync(item);
                if (session != planImport) return;
                ReleaseImportRaster();
                importRaster = PlanRaster.Read(item.RasterPath, PlanImportLimits.MaxSide, readable: false);
                importPage = item;
                RestoreLengths(item);
                importStep = item.Verified ? item.Rooms.Count > 0 || item.Draft.Count > 0
                    ? ImportStep.Trace : ImportStep.Suggest : align ? ImportStep.Page : ImportStep.Scale;
                importMark = InitialMark(item, importStep);
                importOpeningFocus = -1;
                importZoom = 1;
                importPan = Vector2.zero;
                roomTraceName = "";
                roomTraceHeight = 2.6;
            });
        }

        void ReturnToPlanPages()
        {
            ReleaseImportRaster();
            importPage = null;
            importMarks.Clear();
            importMessage = "";
            RedrawImport(importListScroll);
        }

        void DrawPlanReview()
        {
            var item = importPage;
            if (importMark is ImportMark.Primary or ImportMark.Check)
            {
                importMarks.Clear();
                importMarks.AddRange(CurrentLength.Marks);
            }
            float height = importStep switch
            {
                ImportStep.Trace => 669 + item.Rooms.Count * 52,
                ImportStep.Suggest => SuggestionHeight(item),
                ImportStep.Page => 701,
                ImportStep.Scale => 718,
                _ => 634
            };
            var body = FullPage(item.Name, height, ReturnToPlanPages, "Review floor plan");
            ActionAt(body, "Align page", 8, () => SetImportStep(ImportStep.Page), 0, .25f, inset: 16,
                primary: importStep == ImportStep.Page);
            ActionAt(body, "Scale", 8, () => SetImportStep(ImportStep.Scale), .25f, .5f, inset: 16,
                primary: importStep == ImportStep.Scale);
            ActionAt(body, "Suggest", 8, () => SetImportStep(ImportStep.Suggest), .5f, .75f, inset: 16,
                primary: importStep == ImportStep.Suggest).interactable = item.Verified;
            ActionAt(body, "Trace", 8, () => SetImportStep(ImportStep.Trace), .75f, 1, inset: 16,
                primary: importStep == ImportStep.Trace).interactable = item.Verified;
            var frame = Top(body, "Floor plan preview", 60, 286, 16);
            frame.gameObject.AddComponent<RectMask2D>();
            Fill(frame, Warm, true);
            var ink = Place(frame, "Plan marks", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            importPreview = ink.gameObject.AddComponent<PlanImportPreview>();
            importPreview.Configure(importRaster, item, importStep == ImportStep.Page, scroll, Accent, MarkImportPlan);
            importPreview.Restore(importZoom, importPan);
            importPreview.Marks(importMarks, importMark == ImportMark.Corners);
            if (importStep == ImportStep.Scale && importMark == ImportMark.None && item.Transform.MetresPerPixel == 0)
                importPreview.Dimensions = item.Dimensions;
            if (importStep == ImportStep.Suggest) importPreview.Suggestion(item.Recognition, importOpeningFocus);
            ActionAt(body, "Fit", 353, () => ZoomImport(1), 0, .33f, inset: 16);
            ActionAt(body, "2×", 353, () => ZoomImport(2), .33f, .66f, inset: 16);
            ActionAt(body, "4×", 353, () => ZoomImport(4), .66f, 1, inset: 16);

            importFeedback = Label(body, "", 401, 48, 12, Ink, inset: 16);
            importFeedback.richText = false;
            UpdateImportFeedback();
            switch (importStep)
            {
                case ImportStep.Page: AlignPlanControls(body, item); break;
                case ImportStep.Scale: ScalePlanControls(body, item); break;
                case ImportStep.Suggest: SuggestPlanControls(body, item); break;
                case ImportStep.Trace: TracePlanControls(body, item); break;
            }
        }

        void AlignPlanControls(RectTransform body, PlanImportPage item)
        {
            ActionAt(body, "Another level on this page", 637, () =>
            {
                try
                {
                    var level = planImport.AddPageLevel(item);
                    ReviewPlanPage(level, align: true);
                }
                catch (Exception error) when (PlanImportSession.IsPlanError(error)) { ImportStatus(error.Message); }
            }, inset: 16).interactable = planImport.Assigned.Count < PlanImportLimits.MaxFloors;
            bool canChange = item.Rooms.Count == 0 && item.Draft.Count == 0;
            ActionAt(body, "Rotate left", 454, () => CorrectImportPage(item.Turns + 3, null, 0), 0, .5f, inset: 16)
                .interactable = canChange && item.Quad == null;
            ActionAt(body, "Rotate right", 454, () => CorrectImportPage(item.Turns + 1, null, 0), .5f, 1, inset: 16)
                .interactable = canChange && item.Quad == null;
            ActionAt(body, "Mark corners", 505, () => SetImportMark(ImportMark.Corners), 0, .5f, inset: 16)
                .interactable = canChange && item.Quad == null;
            ActionAt(body, "Reset page", 505, () => CorrectImportPage(0, null, 0), .5f, 1, inset: 16)
                .interactable = canChange && (item.Quad != null || item.Turns != 0);
            if (importMark != ImportMark.Corners)
            {
                ActionAt(body, "Set scale", 567, () => SetImportStep(ImportStep.Scale), primary: true, inset: 16);
                return;
            }
            var ratio = Input(Top(body, "Paper width divided by height", 553, 44, 16, 0, .56f), "", "Width ÷ height");
            ratio.keyboardType = TouchScreenKeyboardType.NumbersAndPunctuation;
            ActionAt(body, "Apply crop", 553, () =>
            {
                if (importMarks.Count != 4) { ImportStatus("Mark all four corners before applying the crop."); return; }
                double aspect = 0;
                if (!string.IsNullOrWhiteSpace(ratio.text) &&
                    (!double.TryParse(ratio.text, NumberStyles.Float, CultureInfo.InvariantCulture, out aspect) ||
                     !(aspect >= .05 && aspect <= 20)))
                {
                    ImportStatus("Enter a width divided by height between 0.05 and 20 (for example, 1.5).");
                    return;
                }
                var quad = importMarks.Select(p => new PlanPixel(p.X / item.Width, p.Y / item.Height)).ToArray();
                CorrectImportPage(item.Turns, quad, aspect);
            }, .56f, 1, primary: true, inset: 16);
        }

        void ScalePlanControls(RectTransform body, PlanImportPage item)
        {
            if ((item.Flags & PlanReviewFlags.FailedScaleCheck) != 0)
                ActionAt(body, "Correct drawing proportions", 658, () => RunImport(async session =>
                {
                    string error = await session.CorrectProportionsAsync(item);
                    if (session != planImport) return;
                    ReleaseImportRaster();
                    RestoreLengths(item);
                    importRaster = PlanRaster.Read(item.RasterPath, PlanImportLimits.MaxSide, readable: false);
                    importMessage = error ?? "";
                    importMarks.Clear();
                    importMark = InitialMark(item, ImportStep.Scale);
                    if (error == null && item.CanRecognize)
                    {
                        importStep = ImportStep.Suggest;
                        importOpeningFocus = -1;
                        await session.RecognizeAsync(item);
                    }
                }), inset: 16);
            if (importMark == ImportMark.None && item.Transform.MetresPerPixel == 0 && item.Dimensions is PlanDimensions dimensions)
            {
                ActionAt(body, "Confirm & detect rooms", 454, () =>
                {
                    string error = item.Calibrate(dimensions.Horizontal) ?? item.Verify(dimensions.Vertical);
                    RestoreLengths(item);
                    if (error != null)
                    {
                        importMark = InitialMark(item, ImportStep.Scale);
                        importMessage = error;
                        RedrawImport(scroll.verticalNormalizedPosition);
                        return;
                    }
                    RecognizeImportPage();
                }, primary: true, inset: 16);
                ActionAt(body, "Set scale manually", 505, () => SetImportMark(ImportMark.Primary), inset: 16, id: "Known span");
                return;
            }
            ActionAt(body, "First length", 454, () => SetImportMark(ImportMark.Primary), 0, .5f,
                primary: importMark == ImportMark.Primary, inset: 16, id: "Known span")
                .interactable = item.Rooms.Count == 0 && item.Draft.Count == 0;
            ActionAt(body, "Second length", 454, () => SetImportMark(ImportMark.Check), .5f, 1,
                primary: importMark == ImportMark.Check, inset: 16, id: "Check span")
                .interactable = item.Transform.MetresPerPixel > 0;
            if (importMark is ImportMark.Primary or ImportMark.Check)
            {
                bool second = importMark == ImportMark.Check;
                var draft = CurrentLength;
                bool metric = importUnit == MeasurementUnit.Metres;
                ActionAt(body, "Metres", 505, () => ChooseUnit(MeasurementUnit.Metres), 0, .5f,
                    primary: metric, inset: 16, id: "Import metres");
                ActionAt(body, "Feet & inches", 505, () => ChooseUnit(MeasurementUnit.FeetAndInches), .5f, 1,
                    primary: !metric, inset: 16, id: "Import feet");
                void ChooseUnit(MeasurementUnit next)
                {
                    if (importUnit == next) return;
                    importUnit = next;
                    RedrawImport(scroll.verticalNormalizedPosition);
                }

                // Keep the exact value across unit switches and failed verification.
                string Display(double metres) => Measurement.Format(metres, importUnit, 4);
                var length = importLength = Input(Top(body, "Measurement", 556, 44, 16, 0, .56f),
                    draft.Metres > 0 ? Display(draft.Metres) : "", metric ? "Enter length [m]" : "Enter ft / in");
                NumericKeypadBinding.Bind(length, () =>
                {
                    if (importMarks.Count != 2) { RequestEndpoints(); return; }
                    scroll.StopMovement();
                    var state = new NumericEntryState(draft.Metres, .1, 500, true, importUnit, decimalPlaces: 4);
                    string title = (second ? "Second length" : "First length") + (metric ? " [m]" : " [ft/in]");
                    OpenNumericKeypad(length, title, state, value =>
                    {
                        draft.Metres = value;
                        ImportStatus("");
                        return Display(value);
                    });
                });
                void RequestEndpoints()
                {
                    length.DeactivateInputField();
                    UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
                    ImportStatus("Tap two endpoints on the plan first.");
                    scroll.StopMovement();
                    scroll.verticalNormalizedPosition = 1;
                }
                void Submit(bool trace)
                {
                    if (importMarks.Count != 2) { RequestEndpoints(); return; }
                    if (!Measurement.Read(length.text, draft.Metres, importUnit, out double metres, 4)
                        || metres < .1 || metres > 500)
                    {
                        ImportStatus("Enter the printed length.");
                        return;
                    }
                    draft.Metres = metres;
                    var span = new PlanSpan { A = importMarks[0], B = importMarks[1], Metres = metres };
                    string error = importMark == ImportMark.Primary ? item.Calibrate(span) : item.Verify(span);
                    if (error == null)
                    {
                        importMessage = "";
                        importMark = item.Verified ? ImportMark.None : ImportMark.Check;
                        importMarks.Clear();
                        if (trace) SetImportStep(ImportStep.Trace);
                        else if (item.CanRecognize) RecognizeImportPage();
                        else RedrawImport(importMark == ImportMark.Check && secondLength.Marks.Count < 2
                            ? 1 : scroll.verticalNormalizedPosition);
                    }
                    else
                    {
                        ImportStatus(error);
                        if ((item.Flags & PlanReviewFlags.FailedScaleCheck) != 0)
                            RedrawImport(scroll.verticalNormalizedPosition);
                    }
                }
                ActionAt(body, second && item.Rooms.Count == 0 && item.Draft.Count == 0 ? "Detect rooms" : "Set length",
                    556, () => Submit(false), .56f, 1, primary: true, inset: 16, id: "Set length");
                if (second)
                    ActionAt(body, "Set length & trace manually", 607, () => Submit(true), inset: 16, id: "Set and trace");
                return;
            }
            ActionAt(body, "Recognize rooms", 562, RecognizeImportPage, 0, .54f, primary: true, inset: 16)
                .interactable = item.CanRecognize;
            ActionAt(body, "Trace rooms", 562, () => SetImportStep(ImportStep.Trace), .54f, 1, inset: 16)
                .interactable = item.Verified;
        }

        void TracePlanControls(RectTransform body, PlanImportPage item)
        {
            ActionAt(body, "Undo corner", 452, () =>
            {
                if (item.Draft.Count > 0) item.Draft.RemoveAt(item.Draft.Count - 1);
                ImportStatus("");
            }, 0, .5f, inset: 16);
            ActionAt(body, "Set alignment point", 452,
                () =>
                {
                    importMark = importMark == ImportMark.Origin ? ImportMark.Room : ImportMark.Origin;
                    ImportStatus("");
                }, .5f, 1, inset: 16);
            var name = Input(Top(body, "Room name", 520, 44, 16, 0, .57f), roomTraceName, "Room name");
            name.onValueChanged.AddListener(value => roomTraceName = value);
            var heightLabel = Top(body, "Ceiling measurement label", 497, 22, 10, .57f, 1);
            Label(heightLabel, unit == MeasurementUnit.Metres ? "Ceiling height [m]" : "Ceiling height [ft/in]", 0, 22, 11, Muted);
            var height = Input(Top(body, "Ceiling height", 520, 44, 10, .57f, 1),
                Measurement.Format(roomTraceHeight, unit), "Ceiling height");
            BindMeasurementKeypad(height, "Ceiling height", roomTraceHeight, RoomState.MinimumHeight, RoomState.MaximumHeight);
            height.onEndEdit.AddListener(value =>
            {
                if (Measurement.Read(value, roomTraceHeight, unit, out double next)) roomTraceHeight = next;
            });
            ActionAt(body, "Finish room", 572, () =>
            {
                if (!Measurement.Read(height.text, roomTraceHeight, unit, out double metres))
                {
                    ImportStatus("Enter a valid ceiling height.");
                    return;
                }
                var error = item.AddRoom(roomTraceName, metres);
                if (error != null) { ImportStatus(error); return; }
                roomTraceName = "";
                RedrawImport(scroll.verticalNormalizedPosition);
            }, 0, .52f, primary: true, inset: 16);
            ActionAt(body, "Review levels", 572, ReturnToPlanPages, .52f, 1, inset: 16);
            float y = 625;
            foreach (var room in item.Rooms)
            {
                var title = Label(Span(body, "Traced room", 16, 16), room.Name, y, 45, 13, Ink, true);
                title.richText = false;
                title.overflowMode = TextOverflowModes.Ellipsis;
                title.rectTransform.offsetMax -= new Vector2(102, 0);
                ActionAt(body, "Remove", y, () =>
                {
                    int removed = item.RemoveRoom(room);
                    if (removed > 0) importMessage = $"Removed this room and {removed} attached opening(s).";
                    RedrawImport(scroll.verticalNormalizedPosition);
                }, .68f, 1, inset: 16);
                y += 52;
            }
        }

        void MarkImportPlan(PlanPixel pixel, double pixelsPerUi)
        {
            var item = importPage;
            switch (importMark)
            {
                case ImportMark.None: return;
                case ImportMark.Origin:
                    item.SetOrigin(pixel);
                    importMark = importStep == ImportStep.Trace ? ImportMark.Room : ImportMark.None;
                    ImportStatus("");
                    break;
                case ImportMark.Room:
                    ImportStatus(item.AddCorner(pixel, Math.Min(.20, pixelsPerUi * item.Transform.MetresPerPixel * 7)) ?? "");
                    break;
                default:
                    int limit = importMark == ImportMark.Corners ? 4 : 2;
                    if (importMarks.Count >= limit) importMarks.Clear();
                    importMarks.Add(pixel);
                    if (importLength)
                    {
                        CurrentLength.Marks.Clear();
                        CurrentLength.Marks.AddRange(importMarks);
                        if (importMarks.Count == 2)
                            PhoneLayout.Reveal(scroll, (RectTransform)importLength.transform);
                    }
                    ImportStatus("");
                    break;
            }
        }

        static ImportMark InitialMark(PlanImportPage item, ImportStep step)
        {
            if (step == ImportStep.Trace) return ImportMark.Room;
            if (step != ImportStep.Scale || item.Verified) return ImportMark.None;
            if (item.Transform.MetresPerPixel > 0) return ImportMark.Check;
            return item.Dimensions == null ? ImportMark.Primary : ImportMark.None;
        }

        void SetImportStep(ImportStep step)
        {
            bool fromAlignment = importStep == ImportStep.Page;
            importStep = step;
            importMark = InitialMark(importPage, step);
            importMarks.Clear();
            importMessage = "";
            if (fromAlignment && step == ImportStep.Scale && importPage.RasterText == null && !importPage.Verified)
            {
                var page = importPage;
                RunImport(async session =>
                {
                    await session.ReadDimensionsAsync(page);
                    if (session == planImport) importMark = InitialMark(page, step);
                });
                return;
            }
            RedrawImport(scroll.verticalNormalizedPosition);
        }

        void SetImportMark(ImportMark mark)
        {
            importMark = mark;
            importMarks.Clear();
            importMessage = "";
            RedrawImport(scroll.verticalNormalizedPosition);
        }

        void ZoomImport(float amount)
        {
            importPreview.Zoom(amount);
        }

        void CorrectImportPage(int turns, PlanPixel[] corners, double aspect)
        {
            importMessage = "";
            RunImport(async session =>
            {
                var current = importPage;
                await session.CorrectAsync(current, turns, corners, aspect);
                if (session != planImport) return;
                ReleaseImportRaster();
                importRaster = PlanRaster.Read(current.RasterPath, PlanImportLimits.MaxSide, readable: false);
                importMark = ImportMark.None;
                importMarks.Clear();
                importZoom = 1;
                importPan = Vector2.zero;
            });
        }

        void ImportStatus(string message)
        {
            importMessage = message;
            UpdateImportFeedback();
        }

        void UpdateImportFeedback()
        {
            if (!importFeedback) return;
            string hint = importMark switch
            {
                ImportMark.Corners => importMarks.Count == 4 ? "Width ÷ height (optional)"
                    : new[] { "Upper left corner", "Upper right corner", "Lower right corner", "Lower left corner" }[importMarks.Count],
                ImportMark.Primary or ImportMark.Check when importMarks.Count == 2 =>
                    CurrentLength.Metres == 0 ? "Choose units and tap the length field."
                    : importMark == ImportMark.Primary ? "Set the first length or tap the plan to mark it again."
                    : "Check the second length or tap the plan to mark it again.",
                ImportMark.Primary => $"Tap both ends of a long dimension ({importMarks.Count}/2).",
                ImportMark.Check => $"Tap both ends of a perpendicular dimension ({importMarks.Count}/2).",
                ImportMark.Origin => "Shared alignment point",
                ImportMark.Room => $"{importPage.Draft.Count} corners",
                _ => importStep == ImportStep.Page ? "Rotate or crop if needed, then set scale."
                    : importStep == ImportStep.Scale && importPage.Transform.MetresPerPixel == 0 && importPage.Dimensions != null
                        ? "Check the highlighted dimensions. " + importPage.Dimensions.Caption
                    : importStep == ImportStep.Suggest ? SuggestionHint(importPage)
                    : importPage.Verified ? $"Scale verified · difference {Measure(Math.Abs(importPage.CheckError))}"
                    : ""
            };
            importFeedback.text = string.IsNullOrEmpty(importMessage) ? hint : importMessage;
            if (importPreview) importPreview.Marks(importMarks, importMark == ImportMark.Corners);
        }

        void FinishPlanImport()
        {
            if (planImport.Validate() is string error) { ImportStatus(error); return; }
            bool added = levelPlacement != null
                ? project.AddImportedLevels(levelPlacement, planImport.Assigned)
                : project.CreateImportedHouse(planImport.Assigned, importedProjectTitleDraft ?? ChosenCreationProjectTitle);
            if (!added) { ImportStatus(project.Status); return; }
            EndPlanImport(showProjects: false);
            preview.SetView(RoomView.Plan);
            Show(Page.Editor);
        }
    }
}

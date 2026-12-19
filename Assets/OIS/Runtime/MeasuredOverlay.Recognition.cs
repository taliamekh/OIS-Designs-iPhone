using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Recognition;
using Ois.RecognitionFloor;
using Ois.Rooms;
using TMPro;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        int importOpeningFocus = -1;

        internal bool RecognizingPlan => importBusy;
        internal PlanRecognitionReview CurrentPlanReview => importPage?.Recognition;
        internal string PlanReviewStatus => $"step={importStep}, busy={importBusy}, stage={planImport?.Progress}, " +
            $"verified={importPage?.Verified}, message={importFeedback?.text ?? importMessage}";

        void RecognizeCalibratedLevels()
        {
            importMessage = "";
            RunImport(async session =>
            {
                var failures = new List<string>();
                foreach (var level in session.Assigned.Where(item => item.CanRecognize && item.Recognition == null).ToArray())
                {
                    try { await session.RecognizeAsync(level); }
                    catch (Exception error) when (PlanImportSession.IsPlanError(error)) { failures.Add(level.Name); }
                }
                if (session != planImport) return;
                importMessage = failures.Count == 0 ? "Review each suggestion before creating the house." :
                    "Could not prepare: " + string.Join(", ", failures) + ". Review those levels individually.";
            });
        }

        void RecognizeImportPage()
        {
            var item = importPage;
            if (item == null || !item.CanRecognize) return;
            importStep = ImportStep.Suggest;
            importMark = ImportMark.None;
            importMarks.Clear();
            importOpeningFocus = -1;
            importMessage = "";
            RunImport(session => session.RecognizeAsync(item));
        }

        static float SuggestionHeight(PlanImportPage item) => 752 + (item.Recognition?.Result.Rooms.Count ?? 0) * 56 +
            (item.Recognition?.Result.Openings.Count ?? 0) * 108;

        string SuggestionHint(PlanImportPage item)
        {
            if (item.Recognition is not PlanRecognitionReview review)
                return item.Rooms.Count > 0 ? "This level already has editable rooms." :
                    "Select Recognize rooms to find walls and openings.";
            var result = review.Result;
            if (result.Rooms.Count == 0)
            {
                if (result.Issues.Contains(RecognitionIssue.ScaleRequired))
                    return "Too few pixels per metre for automatic recognition. Crop and calibrate again, or trace manually.";
                return result.Issues.Contains(RecognitionIssue.ExcessLinework) || result.Issues.Contains(RecognitionIssue.RoomLimit)
                    ? "This page exceeds the automatic layout limits. Crop the plan or trace its rooms."
                    : "No reliable closed rooms were found. Check the crop and straighten the page, or trace its rooms.";
            }
            var summary = $"{result.Rooms.Count} rooms · {result.Walls.Count} walls · {result.Openings.Count} openings";
            if (result.Issues.Contains(RecognitionIssue.DisconnectedRooms)) return summary + " · Separate outlines. Check the plan.";
            if (result.Issues.Contains(RecognitionIssue.UnusedLinework)) return summary + " · Some lines need manual review.";
            if (result.Issues.Contains(RecognitionIssue.UnverifiedOpening)) return summary + " · Check the marked gaps.";
            return summary;
        }

        void SuggestPlanControls(RectTransform body, PlanImportPage item)
        {
            ActionAt(body, "Set alignment point", 452, () =>
                SetImportMark(importMark == ImportMark.Origin ? ImportMark.None : ImportMark.Origin), 0, .57f, inset: 16);
            ActionAt(body, "Trace manually", 452, () => SetImportStep(ImportStep.Trace), .57f, 1, inset: 16,
                id: "Trace rooms manually");
            if (planImport.Assigned.Count > 1)
            {
                string align = (item.Flags & PlanReviewFlags.UserSetAlignment) != 0
                    ? "Alignment point set on this level." : "No shared alignment point set for this level.";
                Label(body, align, 502, 22, 12, Muted, inset: 16);
            }
            var review = item.Recognition;
            if (review == null)
            {
                ActionAt(body, "Recognize rooms", 535, RecognizeImportPage, primary: true, inset: 16)
                    .interactable = item.CanRecognize;
                return;
            }
            if (review.Result.Rooms.Count == 0) return;

            var height = Input(Top(body, "Suggested ceiling height", 539, 44, 16, 0, .43f),
                Measurement.Format(review.Ceiling, unit), unit == MeasurementUnit.Metres ? "Height (m)" : "Height (ft/in)");
            BindMeasurementKeypad(height, "Ceiling height", review.Ceiling, RoomState.MinimumHeight, RoomState.MaximumHeight);
            Label(body, "Ceiling height", 522, 18, 11, Muted, inset: 16);
            ActionAt(body, "Use suggested floor", 539, () =>
            {
                if (!Measurement.Read(height.text, review.Ceiling, unit, out var metres) || !review.SetCeiling(metres))
                {
                    ImportStatus("Enter a ceiling height from " + Measure(RoomState.MinimumHeight) + " to " +
                        Measure(RoomState.MaximumHeight) + ".");
                    return;
                }
                if (item.AcceptRecognition() is string error) { ImportStatus(error); return; }
                importListScroll = 1;
                ReturnToPlanPages();
            }, .43f, 1, primary: true, inset: 16);
            if (review.Result.Openings.Count > 0)
                Label(body, $"Initial heights are {Measure(RecognitionFloorBuilder.DefaultDoorwayHeightMetres)} for doorways and " +
                    $"{Measure(RecognitionFloorBuilder.DefaultWindowHeightMetres)} for windows, with a " +
                    $"{Measure(RecognitionFloorBuilder.DefaultWindowSillMetres)} sill.", 590, 45, 12, Muted, inset: 16);
            int pending = review.Build.Openings.Count(o => o.Status == OpeningReviewStatus.Pending);
            if (pending > 0)
                ActionAt(body, $"Omit undecided openings ({pending})", 635, () =>
                {
                    review.OmitPending();
                    importMessage = "";
                    RedrawImport(scroll.verticalNormalizedPosition);
                }, inset: 16, id: "Omit undecided openings");
            else if (review.Build.Error is string issue)
                Label(body, issue, 635, 40, 12, Ink, inset: 16);

            string names = review.TextIssue ?? $"{review.Labels.Count} of {review.Result.Rooms.Count} room labels read. Check each name against the plan.";
            Label(body, names, 679, 45, 12, Muted, inset: 16).richText = false;
            float roomTop = 732;
            for (int i = 0; i < review.Result.Rooms.Count; i++)
            {
                int index = i;
                Label(body, (i + 1).ToString(), roomTop + 8, 30, 12, Muted, inset: 16);
                var name = Input(Top(body, "Suggested room " + (i + 1) + " name", roomTop, 44, 42),
                    review.RoomName(i), "Room name");
                name.characterLimit = 32;
                name.onEndEdit.AddListener(value =>
                {
                    if (!review.SetRoomName(index, value))
                        ImportStatus("Enter a room name with 1 to 32 characters.");
                    name.SetTextWithoutNotify(review.RoomName(index));
                });
                roomTop += 56;
            }
            for (int i = 0; i < review.Result.Openings.Count; i++)
            {
                int index = i;
                var opening = review.Result.Openings[i];
                string kind = opening.Kind switch
                {
                    ProposedOpeningKind.Door => "Door cue",
                    ProposedOpeningKind.Window => "Window cue",
                    _ => "Unclear gap"
                };
                float y = roomTop + i * 108;
                ActionAt(body, $"{i + 1} · {kind} · {Measure((opening.End - opening.Start).Length)}", y,
                    () =>
                    {
                        importOpeningFocus = index;
                        importPreview.Suggestion(review, index);
                        if (scroll) scroll.verticalNormalizedPosition = 1;
                    }, inset: 16, id: $"Inspect opening {i + 1}");
                Choice("Doorway", OpeningDecision.Doorway, 0, .35f);
                Choice("Window", OpeningDecision.Window, .35f, .69f);
                Choice("Omit", OpeningDecision.Omit, .69f, 1);
                if (i < review.Build.Openings.Count && review.Build.Openings[i].Message is string problem)
                {
                    // Status stays beside its opening even when the preview is scrolled away.
                    var detail = Label(body, problem, y + 89, 18, 11, Muted, inset: 16);
                    detail.overflowMode = TextOverflowModes.Ellipsis;
                }

                void Choice(string text, OpeningDecision choice, float start, float end) =>
                    ActionAt(body, text, y + 44, () =>
                    {
                        review.SetOpening(index, choice);
                        importOpeningFocus = index;
                        importMessage = "";
                        RedrawImport(scroll.verticalNormalizedPosition);
                    }, start, end, primary: review.Choice(index) == choice, inset: 16, id: $"Opening {index + 1} {text}");
            }
        }
    }
}

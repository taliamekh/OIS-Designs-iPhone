using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Recognition;
using Ois.Rooms;

namespace Ois.RecognitionFloor
{
    public enum OpeningDecision { Pending, Omit, Doorway, Window }
    public enum OpeningReviewStatus { Pending, Omitted, Ready, Unsupported }

    public readonly struct OpeningReviewResult
    {
        public int Index { get; }
        public OpeningDecision Decision { get; }
        public OpeningReviewStatus Status { get; }
        public string Message { get; }

        internal OpeningReviewResult(int index, OpeningDecision decision, OpeningReviewStatus status, string message = null)
        {
            Index = index;
            Decision = decision;
            Status = status;
            Message = message;
        }
    }

    public sealed class RecognitionFloorBuildResult
    {
        public FloorPlan Floor { get; }
        public string Error { get; }
        // Entries match the proposal order. An invalid room layout is reported before reviewing openings.
        public IReadOnlyList<OpeningReviewResult> Openings { get; }

        internal RecognitionFloorBuildResult(FloorPlan floor, string error, OpeningReviewResult[] openings = null)
        {
            Floor = floor;
            Error = error;
            Openings = Array.AsReadOnly(openings ?? Array.Empty<OpeningReviewResult>());
        }
    }

    public static class RecognitionFloorBuilder
    {
        // A page supplies horizontal dimensions only. Review shows these editable assumptions in metres.
        public const double DefaultCeilingHeightMetres = 2.50;
        public const double DefaultDoorwayHeightMetres = RoomState.DoorHeight;
        public const double DefaultWindowHeightMetres = 1.20;
        public const double DefaultWindowSillMetres = .90;
        const double SupportTolerance = 10 * PlanGeometry.Epsilon;

        // The normalized page is X-right and Y-down; top of page is +Z in the floor editor.
        public static PlanPoint ToPlanPoint(PlanCoordinate point) => new(point.X, -point.Y);

        // Suggestions require a review decision. A door cue supplies no reliable handing or leaf motion.
        public static OpeningDecision Recommend(ProposedOpening opening) => opening.Kind switch
        {
            ProposedOpeningKind.Door => OpeningDecision.Doorway,
            ProposedOpeningKind.Window => OpeningDecision.Window,
            _ => OpeningDecision.Pending
        };

        // A floor is returned only when its geometry and every explicitly included opening can be saved together.
        public static RecognitionFloorBuildResult Build(PlanRecognitionResult proposal, double ceilingHeightMetres,
            IReadOnlyList<OpeningDecision> decisions, Func<PlanCoordinate, PlanPoint> project = null,
            IReadOnlyList<string> roomNames = null)
        {
            if (proposal == null) return Failure("Recognize a plan before creating an editable floor.");
            if (proposal.Scale is not (ScaleCheck.Verified or ScaleCheck.Unverified))
                return Failure(proposal.Scale == ScaleCheck.Mismatch
                    ? "The two measurements disagree. Correct the scale before creating the floor."
                    : "Set the plan scale before creating the floor.");
            if (proposal.Rooms.Count > FloorPlan.MaxRooms || proposal.Issues.Contains(RecognitionIssue.RoomLimit))
                return Failure($"An editable floor supports at most {FloorPlan.MaxRooms} rooms.");
            if (!proposal.HasEditableProposal) return Failure("There are no editable room outlines on this page.");
            if (!(ceilingHeightMetres >= RoomState.MinimumHeight && ceilingHeightMetres <= RoomState.MaximumHeight))
                return Failure("Ceiling height must be between 2.2 and 5 m.");

            project ??= ToPlanPoint;
            var rooms = new PlanRoom[proposal.Rooms.Count];
            for (int i = 0; i < rooms.Length; i++)
            {
                string name = roomNames != null && i < roomNames.Count && !string.IsNullOrWhiteSpace(roomNames[i])
                    ? roomNames[i].Trim() : $"Room {i + 1}";
                var boundary = proposal.Rooms[i]?.Boundary;
                if (boundary == null) return Failure($"{name}: The room outline is missing.");
                if (!PlanRoom.TryDraw($"recognized-room-{i + 1}", name, boundary.Select(project).ToArray(),
                    ceilingHeightMetres, out rooms[i], out string roomError)) return Failure($"{name}: {roomError}");
            }
            var layout = new FloorPlan(rooms);
            if (layout.Validate() is string layoutError) return Failure(layoutError);

            if (decisions == null || decisions.Count != proposal.Openings.Count)
                return Failure("Review each opening before creating the floor.");
            var results = new OpeningReviewResult[decisions.Count];
            var walls = layout.Walls();
            var cuts = new List<(int index, WallOpening cut)>();
            for (int i = 0; i < results.Length; i++)
            {
                var choice = decisions[i];
                if (choice == OpeningDecision.Omit)
                    results[i] = new(i, choice, OpeningReviewStatus.Omitted);
                else if (choice is not (OpeningDecision.Doorway or OpeningDecision.Window))
                    results[i] = new(i, choice, OpeningReviewStatus.Pending, "Choose doorway, window, or omit.");
                else if (MakeCut(walls, proposal.Openings[i], choice, i, project, out var cut) is string reason)
                    results[i] = new(i, choice, OpeningReviewStatus.Unsupported, reason);
                else
                {
                    results[i] = new(i, choice, OpeningReviewStatus.Ready);
                    cuts.Add((i, cut));
                }
            }

            // Flag every involved opening, regardless of proposal order, so the reviewer can choose which to keep.
            foreach (var onWall in cuts.GroupBy(item => item.cut.Wall))
            {
                var ordered = onWall.OrderBy(item => item.cut.Start).ToArray();
                for (int i = 0; i < ordered.Length; i++)
                for (int j = i + 1; j < ordered.Length; j++)
                {
                    if (ordered[j].cut.Start >= ordered[i].cut.End + WallOpening.EndClearance - PlanGeometry.Epsilon)
                        break;
                    FlagConflict(ordered[i].index, ordered[j].index, results);
                    FlagConflict(ordered[j].index, ordered[i].index, results);
                }
            }

            if (results.Any(item => item.Status == OpeningReviewStatus.Unsupported))
                return Failure("Some included openings cannot fit the editable floor. Review the flagged openings.", results);
            if (results.Any(item => item.Status == OpeningReviewStatus.Pending))
                return Failure("Choose doorway, window, or omit for each undecided opening.", results);
            if (cuts.Count > FloorPlan.MaxOpenings)
                return Failure($"An editable floor supports at most {FloorPlan.MaxOpenings} openings. Omit some openings.", results);

            var floor = new FloorPlan(rooms, cuts.Select(item => item.cut.Opening).ToArray());
            if (floor.Validate() is string floorError) return Failure(floorError, results);
            return new RecognitionFloorBuildResult(floor, null, results);
        }

        static RecognitionFloorBuildResult Failure(string message, OpeningReviewResult[] openings = null) =>
            new(null, message, openings);

        static void FlagConflict(int index, int other, OpeningReviewResult[] results)
        {
            if (results[index].Status == OpeningReviewStatus.Unsupported) return;
            results[index] = new(index, results[index].Decision, OpeningReviewStatus.Unsupported,
                $"Leave at least 10 cm between this opening and opening {other + 1}.");
        }

        static string MakeCut(IReadOnlyList<PlanWall> walls, ProposedOpening opening, OpeningDecision decision,
            int index, Func<PlanCoordinate, PlanPoint> project, out WallOpening cut)
        {
            cut = null;
            var a = project(opening.Start);
            var b = project(opening.End);
            if (!a.IsValid || !b.IsValid) return "The opening span has invalid coordinates.";
            double measuredWidth = (b - a).Length;
            if (measuredWidth < .30 || measuredWidth > RoomState.MaximumSpan)
                return $"The opening width must be between 30 cm and {RoomState.MaximumSpan} m.";

            PlanWall wall = null;
            double start = 0, end = 0;
            bool intersectsWall = false;
            foreach (var candidate in walls)
            {
                var axis = candidate.Axis;
                if (Math.Abs(PlanPoint.Cross(axis, a - candidate.A)) > SupportTolerance ||
                    Math.Abs(PlanPoint.Cross(axis, b - candidate.A)) > SupportTolerance) continue;
                double alongA = PlanGeometry.Along(a, candidate.A, axis);
                double alongB = PlanGeometry.Along(b, candidate.A, axis);
                double low = Math.Min(alongA, alongB), high = Math.Max(alongA, alongB);
                if (high > SupportTolerance && low < candidate.Length - SupportTolerance) intersectsWall = true;
                if (low < -SupportTolerance || high > candidate.Length + SupportTolerance) continue;
                if (wall != null) return "The opening matches more than one editable wall.";
                wall = candidate;
                (start, end) = (low, high);
            }
            if (wall == null) return intersectsWall
                ? "The opening crosses a wall corner or join. It needs one continuous wall segment."
                : "The opening does not lie on an editable room wall.";

            // The proposal is measured along the centreline; the saved offset starts at the inside corner.
            var face = wall.Faces[0];
            var (insideLow, insideHigh) = WallOpening.Span(wall, face);
            double offset = face.Forward ? start - insideLow : insideHigh - end;
            bool window = decision == OpeningDecision.Window;
            var editable = PlanOpening.OnWall($"recognized-opening-{index + 1}", wall, face,
                window ? OpeningKind.Window : OpeningKind.Doorway, offset, end - start,
                window ? DefaultWindowHeightMetres : DefaultDoorwayHeightMetres, window ? DefaultWindowSillMetres : 0);
            var placed = new WallOpening(editable, wall, face);
            if (placed.CheckFit() is string fitError) return fitError;
            if (editable.CheckData() is string dataError) return dataError;
            cut = placed;
            return null;
        }
    }
}

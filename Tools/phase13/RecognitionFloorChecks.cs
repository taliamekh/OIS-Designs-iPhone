using System;
using System.Linq;
using Ois.Recognition;
using Ois.RecognitionFloor;
using Ois.Rooms;

// Included with the production C# sources in the no-engine Phase 13 test runner.
public static class RecognitionFloorChecks
{
    const double Ceiling = RecognitionFloorBuilder.DefaultCeilingHeightMetres;

    public static void Run()
    {
        PreserveWallGeometry();
        RequireExplicitReview();
        FlagUnsupportedOpenings();
        RejectInvalidLevels();
    }

    static void PreserveWallGeometry()
    {
        // The shared reference runs for only part of Room 1's original edge.
        var proposal = Proposal(new[] { Rectangle(0, 0, 4, 5), Rectangle(4, 1.4, 7, 5) },
            Opening(ProposedOpeningKind.Door, 4, 3.6, 4, 2.7), Opening(ProposedOpeningKind.Window, 1, 0, 2.3, 0));
        var review = RecognitionFloorBuilder.Build(proposal, Ceiling, proposal.Openings.Select(RecognitionFloorBuilder.Recommend).ToArray());
        Require(review.Error == null && review.Floor?.Validate() == null && review.Floor != null,
            "A door and window on valid walls should become one valid editable floor.");
        var floor = review.Floor;
        Require(floor.Rooms.All(room => room.Shape == RoomShape.Drawn && room.Interior.Height == Ceiling),
            "Room centrelines should become editable drawn rooms with the reviewed ceiling.");
        Near(floor.Rooms[0].Center.Z, -2.5, "The top of the page points toward positive Z.");
        Near(floor.Rooms[0].Interior.Width, 3.88, "The baseline should inset the recognized wall centreline.");
        var portal = floor.Walls().Single(wall => wall.Shared).Cuts.Single();
        Require(portal.Wall.Faces.Count == 2 && portal.Opening.OtherRoomId != null && portal.Opening.Kind == OpeningKind.Doorway,
            "A door cue should produce one generic doorway connected to both rooms.");
        Near(portal.Opening.Width, .90, "The recognized doorway width should be preserved.");
        var ends = new[] { -portal.Point(portal.Start).Z, -portal.Point(portal.End).Z }.OrderBy(x => x).ToArray();
        Near(ends[0], 2.7, "The inside-edge offset must preserve the measured doorway start.");
        Near(ends[1], 3.6, "The inside-edge offset must preserve the measured doorway end.");
        var window = floor.Openings.Single(item => item.Kind == OpeningKind.Window);
        Near(window.Width, 1.3, "A window uses the measured horizontal span.");
        Near(window.Height, RecognitionFloorBuilder.DefaultWindowHeightMetres, "Window height is the review assumption.");
        Near(window.Sill, RecognitionFloorBuilder.DefaultWindowSillMetres, "Window sill is the review assumption.");
    }

    static void RequireExplicitReview()
    {
        var opening = Opening(ProposedOpeningKind.Unclassified, 1, 0, 2, 0);
        var proposal = Proposal(new[] { Rectangle(0, 0, 4, 4) }, opening);
        Require(RecognitionFloorBuilder.Recommend(opening) == OpeningDecision.Pending,
            "An unclassified gap must not be included without a review choice.");
        var review = RecognitionFloorBuilder.Build(proposal, Ceiling, new[] { OpeningDecision.Pending });
        Require(review.Floor == null && review.Openings.Single().Status == OpeningReviewStatus.Pending,
            "An undecided gap must block creation with a visible reason.");
        review = RecognitionFloorBuilder.Build(proposal, Ceiling, new[] { OpeningDecision.Window });
        Require(review.Floor?.Openings.Single().Kind == OpeningKind.Window,
            "The reviewer can assign a kind to an unclassified gap.");
        review = RecognitionFloorBuilder.Build(proposal, Ceiling, new[] { OpeningDecision.Omit });
        Require(review.Floor?.Openings.Count == 0 && review.Openings.Single().Status == OpeningReviewStatus.Omitted,
            "A reviewer can explicitly omit a gap and create a floor.");
    }

    static void FlagUnsupportedOpenings()
    {
        var rooms = new[] { Rectangle(0, 0, 4, 4), Rectangle(4, 0, 8, 4) };
        var proposal = Proposal(rooms,
            Opening(ProposedOpeningKind.Door, .03, 0, .95, 0),
            Opening(ProposedOpeningKind.Window, 3.6, 0, 4.6, 0),
            Opening(ProposedOpeningKind.Window, 5, .02, 6, .02),
            Opening(ProposedOpeningKind.Window, 6, 0, 6.2, 0),
            Opening(ProposedOpeningKind.Window, 1.1, 0, 2.1, 0),
            Opening(ProposedOpeningKind.Door, 2.15, 0, 3.15, 0));
        var decisions = proposal.Openings.Select(RecognitionFloorBuilder.Recommend).ToArray();
        var review = RecognitionFloorBuilder.Build(proposal, Ceiling, decisions);
        Require(review.Floor == null && review.Openings.All(item => item.Status == OpeningReviewStatus.Unsupported),
            "Each rejected opening should be flagged; a floor must not silently discard included openings.");
        Require(review.Openings[0].Message.Contains("10 cm"), "A corner gap should report the required clearance.");
        Require(review.Openings[1].Message.Contains("continuous"), "A gap crossing a join should explain wall continuity.");
        Require(review.Openings[2].Message.Contains("does not lie"), "An off-wall gap should be distinguished from a join.");
        Require(review.Openings[3].Message.Contains("width"), "A narrow gap should report its invalid width.");
        Require(review.Openings[4].Message.Contains("opening 6") && review.Openings[5].Message.Contains("opening 5"),
            "Both conflicting openings should report the conflict.");
        for (int i = 0; i < 5; i++) decisions[i] = OpeningDecision.Omit;
        Require(RecognitionFloorBuilder.Build(proposal, Ceiling, decisions).Floor?.Openings.Count == 1,
            "Omitting conflicts should let the remaining reviewed opening through.");
    }

    static void RejectInvalidLevels()
    {
        var rooms = new[] { Rectangle(0, 0, 4, 4), Rectangle(3, 2, 7, 5) };
        var review = RecognitionFloorBuilder.Build(Proposal(rooms), Ceiling, Array.Empty<OpeningDecision>());
        Require(review.Floor == null && review.Error.Contains("overlaps"),
            "Overlapping rooms must not yield a partial level.");
        rooms = new[] { Rectangle(0, 0, 4, 4), Rectangle(4, 0, 5.2, 4) };
        review = RecognitionFloorBuilder.Build(Proposal(rooms), Ceiling, Array.Empty<OpeningDecision>());
        Require(review.Floor == null && review.Error.Contains("Room 2"), "An invalid room must be identified before creating a floor.");
        var oneRoom = new[] { Rectangle(0, 0, 4, 4) };
        review = RecognitionFloorBuilder.Build(ProposalWithScale(ScaleCheck.Mismatch, oneRoom), Ceiling, Array.Empty<OpeningDecision>());
        Require(review.Floor == null && review.Error.Contains("disagree"), "A known scale mismatch must block creation.");
        review = RecognitionFloorBuilder.Build(ProposalWithScale(ScaleCheck.Unverified, oneRoom), 2.7, Array.Empty<OpeningDecision>());
        Require(review.Floor?.Rooms.Single().Interior.Height == 2.7,
            "An unverified scale can be reviewed and the user can set the ceiling height.");
    }

    static ProposedRoom Rectangle(double left, double top, double right, double bottom) =>
        new(new PlanCoordinate[] { new(left, top), new(right, top), new(right, bottom), new(left, bottom) });

    static ProposedOpening Opening(ProposedOpeningKind kind, double x1, double y1, double x2, double y2) =>
        new(kind, new PlanCoordinate(x1, y1), new PlanCoordinate(x2, y2));

    static PlanRecognitionResult Proposal(ProposedRoom[] rooms, params ProposedOpening[] openings) =>
        ProposalWithScale(ScaleCheck.Verified, rooms, openings);

    static PlanRecognitionResult ProposalWithScale(ScaleCheck scale, ProposedRoom[] rooms, params ProposedOpening[] openings) =>
        new(default, scale, null, Array.Empty<ProposedWall>(), rooms, openings, Array.Empty<RecognitionIssue>());

    static void Near(double actual, double expected, string message) =>
        Require(Math.Abs(actual - expected) < 1e-8, $"{message} Expected {expected}, got {actual}.");

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

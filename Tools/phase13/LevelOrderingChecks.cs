using System;
using System.Linq;
using Ois.Recognition;

internal static class LevelOrderingChecks
{
    public static void Run()
    {
        OrdersDistinctLevelsByLabels();
        InfersOrderWithinOneDocument();
        IdentifiesNonPlanAndWeakPages();
        IdentifiesDuplicatePages();
        LeavesConflictingOrderUnresolved();
    }

    static void OrdersDistinctLevelsByLabels()
    {
        var result = LevelOrdering.Propose(new[]
        {
            Page("upper", "upper-file", name: "Example_second-floor.png"),
            Page("main", "main-file", title: "Ground Floor Plan"),
            Page("basement", "basement-file", label: "B2"),
            Page("first", "first-file", title: "1st Floor Plan"),
        });
        ExpectOrder(result, LevelOrderBasis.LevelLabels, "basement", "main", "first", "upper");
        Require(result.OrderedPages.Select(page => page.LevelNumber).SequenceEqual(new int?[] { -2, 0, 1, 2 }),
            "Basement, ground and ordinal clues have the expected level numbers.");
        Require(result.OrderedPages.Select(page => page.LabelSource).SequenceEqual(new[]
        {
            LevelLabelSource.PdfLabel, LevelLabelSource.Title, LevelLabelSource.Title, LevelLabelSource.Basename
        }), "Each level's source is retained.");
        Require(!result.RequiresReview && result.Pages[0].Page.PageId == "upper",
            "Clear sheets preserve source order in the page inventory.");

        var relative = LevelOrdering.Propose(new[]
        {
            Page("upper", "relative-upper", name: "Upper Level.jpg"),
            Page("main", "relative-main", name: "Main Floor.jpg"),
        });
        ExpectOrder(relative, LevelOrderBasis.LevelLabels, "main", "upper");
        Require(relative.OrderedPages[1].LevelNumber == null &&
            relative.OrderedPages[1].LevelLabel == "Upper Level", "Relative labels do not invent a level number.");

        var labelledBasement = LevelOrdering.Propose(new[] { Page("b2", "basement-file", title: "LEVEL B2 - BASEMENT") });
        ExpectOrder(labelledBasement, LevelOrderBasis.SinglePage, "b2");
        Require(labelledBasement.OrderedPages[0].LevelNumber == -2,
            "An explicit basement level refines a generic basement description.");
    }

    static void InfersOrderWithinOneDocument()
    {
        var result = LevelOrdering.Propose(new[]
        {
            Page("last", "stack", 4, "Ground Floor.pdf", "1"),
            Page("first", "stack", 2, "Ground Floor.pdf", "7"),
            Page("middle", "stack", 3, "Ground Floor.pdf", "2"),
        });
        ExpectOrder(result, LevelOrderBasis.DocumentPageOrder, "first", "middle", "last");
        Require(result.Pages.All(page => page.LabelSource == LevelLabelSource.None) && !result.RequiresReview,
            "Generic PDF page labels and the basename of a multi-level PDF do not masquerade as floor labels.");

        var anchored = LevelOrdering.Propose(new[]
        {
            Page("top", "stack", 2, label: "Level 3"),
            Page("unknown", "stack", 3),
            Page("lower", "stack", 4, label: "Level -1")
        });
        ExpectOrder(anchored, LevelOrderBasis.DocumentPageOrder, "lower", "unknown", "top");
    }

    static void IdentifiesNonPlanAndWeakPages()
    {
        var result = LevelOrdering.Propose(new[]
        {
            Page("cover", "stack", 1, "Ground Floor.pdf", title: "Cover Sheet"),
            Page("legend", "stack", 2, "Ground Floor.pdf", "Legend"),
            Page("schedule", "stack", 3, "Ground Floor.pdf", title: "Level 2 Door and Window Schedule"),
            Page("plan", "stack", 4, "Ground Floor.pdf"),
            Page("blank", "stack", 5, "Ground Floor.pdf", geometry: PageGeometry.NoEvidence),
        });
        ExpectOrder(result, LevelOrderBasis.SinglePage, "plan");
        Require(!result.RequiresReview && result.OrderedPages[0].LevelNumber == 0,
            "A uniquely usable sheet can use the PDF basename after known nonplans and blanks are excluded.");
        Require(result.Pages.Take(3).All(page => page.Status == LevelPageStatus.NonPlan) &&
            result.Pages.Take(3).Select(page => page.SheetPurpose).SequenceEqual(new[]
            {
                LevelSheetPurpose.Cover, LevelSheetPurpose.Legend, LevelSheetPurpose.Schedule
            }), "Cover, legend and schedule have distinct nonplan reasons despite geometric evidence.");
        Require(result.Pages[4].Status == LevelPageStatus.NoGeometry, "Blank pages have no geometric evidence.");

        var weak = LevelOrdering.Propose(new[]
        {
            Page("weak", "weak-file", name: "First Floor.png", geometry: PageGeometry.Ambiguous),
            Page("mixed", "mixed-file", title: "Level 2 Plan and Door Schedule"),
            Page("failed", "failed-file", name: "Ground Floor.png", geometry: PageGeometry.NoEvidence)
        });
        ExpectOrder(weak, LevelOrderBasis.None);
        Require(weak.RequiresReview && weak.Pages.All(page => page.Status == LevelPageStatus.NeedsReview) &&
            HasIssue(weak.Pages[0], LevelPageIssue.AmbiguousGeometry) &&
            HasIssue(weak.Pages[1], LevelPageIssue.MixedSheetPurpose) &&
            HasIssue(weak.Pages[2], LevelPageIssue.InsufficientGeometry), "Weak or mixed plan pages remain available for review.");
    }

    static void IdentifiesDuplicatePages()
    {
        var result = LevelOrdering.Propose(new[]
        {
            Page("duplicate", "stack", 2, key: "identical"),
            Page("separate-copy", "abc", key: "identical"),
            Page("original", "stack", 1, key: "identical"),
            Page("upper", "stack", 3, key: "different"),
        });
        ExpectOrder(result, LevelOrderBasis.DocumentPageOrder, "original", "upper");
        Require(result.Pages.Take(2).All(page => page.Status == LevelPageStatus.Duplicate &&
            page.DuplicateOfPageId == "original" && page.SuggestedOrder == null) && !result.RequiresReview,
            "Identical sheets keep one representative from the document with sequence evidence.");

        var conflicting = LevelOrdering.Propose(new[]
        {
            Page("a", "document-a", title: "Level 1 Floor Plan", key: "identical"),
            Page("b", "document-b", title: "Level 2 Floor Plan", key: "identical"),
        });
        ExpectOrder(conflicting, LevelOrderBasis.None);
        Require(conflicting.RequiresReview && conflicting.Pages.All(page => HasIssue(page, LevelPageIssue.ConflictingDuplicateContent)),
            "Different level labels on identical content remain visible for review.");
    }

    static void LeavesConflictingOrderUnresolved()
    {
        RequireUnresolved(new[] { Page("house-a", "a"), Page("house-b", "b") }, LevelPageIssue.UncertainOrder);
        RequireUnresolved(new[]
        {
            Page("house-a", "a", name: "Ground Floor.jpg"), Page("house-b", "b")
        }, LevelPageIssue.UncertainOrder);
        RequireUnresolved(new[]
        {
            Page("house-a", "a", name: "Ground Floor.jpg"), Page("house-b", "b", title: "Main Floor Plan")
        }, LevelPageIssue.RepeatedLevel);
        RequireUnresolved(new[]
        {
            Page("house-a", "a", name: "Second Floor.jpg", title: "Main Floor Plan")
        }, LevelPageIssue.ConflictingLabels);
        RequireUnresolved(new[] { Page("multi", "a", title: "Ground and First Floor Plans") },
            LevelPageIssue.ConflictingLabels);
        RequireUnresolved(new[] { Page("multi", "a", title: "Floor 1.5") }, LevelPageIssue.ConflictingLabels);
        RequireUnresolved(new[]
        {
            Page("upper", "a", title: "Upper Floor Plan"), Page("numbered", "b", title: "Level 2 Floor Plan")
        }, LevelPageIssue.UncertainOrder);
        RequireUnresolved(new[]
        {
            Page("middle", "stack", 1, label: "Level 2"), Page("lower", "stack", 2, label: "Level 1"),
            Page("unknown", "stack", 3), Page("top", "stack", 4, label: "Level 3")
        }, LevelPageIssue.UncertainOrder);
    }

    static LevelPage Page(string id, string document, int number = 1, string name = "fixture.pdf",
        string label = null, string title = null, string key = null, PageGeometry geometry = PageGeometry.UsablePlan) =>
        new(id, document, name, number, geometry, label, title, key);

    static void RequireUnresolved(LevelPage[] pages, LevelPageIssue issue)
    {
        var result = LevelOrdering.Propose(pages);
        ExpectOrder(result, LevelOrderBasis.None);
        Require(result.RequiresReview && result.Pages.All(page => page.Status == LevelPageStatus.NeedsReview) &&
            result.Pages.Any(page => HasIssue(page, issue)), $"Expected unresolved order with {issue}.");
    }

    static void ExpectOrder(LevelOrderingResult result, LevelOrderBasis basis, params string[] ids)
    {
        Require(result.OrderBasis == basis && result.OrderedPages.Select(page => page.Page.PageId).SequenceEqual(ids) &&
            result.OrderedPages.Select(page => page.SuggestedOrder).SequenceEqual(ids.Select((_, index) => (int?)(index + 1))),
            $"Expected {basis} order for {string.Join(", ", ids)}.");
    }

    static bool HasIssue(LevelPageDecision page, LevelPageIssue issue) => (page.Issues & issue) == issue;

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Level ordering check failed. " + message);
    }
}

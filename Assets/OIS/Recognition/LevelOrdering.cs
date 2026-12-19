using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ois.Recognition
{
    public enum PageGeometry { NoEvidence, UsablePlan, Ambiguous, Uninspected }
    public enum LevelPageStatus { Suggested, NeedsReview, Duplicate, NonPlan, NoGeometry }
    public enum LevelLabelSource { None, Title, PdfLabel, Basename }
    public enum LevelOrderBasis { None, SinglePage, LevelLabels, DocumentPageOrder }

    [Flags]
    public enum LevelSheetPurpose { None = 0, Plan = 1, Cover = 2, Legend = 4, Schedule = 8, Index = 16, Notes = 32, Other = 64 }

    [Flags]
    public enum LevelPageIssue
    {
        None = 0,
        AmbiguousGeometry = 1,
        InsufficientGeometry = 2,
        ConflictingLabels = 4,
        MixedSheetPurpose = 8,
        ConflictingDuplicateContent = 16,
        RepeatedLevel = 32,
        UncertainOrder = 64
    }

    public sealed class LevelPage
    {
        public string PageId { get; }
        public string DocumentId { get; }
        public string Basename { get; }
        public int PageNumber { get; }
        public PageGeometry Geometry { get; }
        public string PdfLabel { get; }
        public string Title { get; }
        // The caller supplies a key only for content known to be identical.
        public string ContentKey { get; }

        public LevelPage(string pageId, string documentId, string basename, int pageNumber, PageGeometry geometry,
            string pdfLabel = null, string title = null, string contentKey = null)
        {
            if (string.IsNullOrWhiteSpace(pageId)) throw new ArgumentException("A page ID is required.", nameof(pageId));
            if (string.IsNullOrWhiteSpace(documentId))
                throw new ArgumentException("A document ID is required.", nameof(documentId));
            if (pageNumber < 1) throw new ArgumentOutOfRangeException(nameof(pageNumber));
            if (!Enum.IsDefined(typeof(PageGeometry), geometry)) throw new ArgumentOutOfRangeException(nameof(geometry));
            PageId = pageId;
            DocumentId = documentId;
            Basename = basename;
            PageNumber = pageNumber;
            Geometry = geometry;
            PdfLabel = pdfLabel;
            Title = title;
            ContentKey = string.IsNullOrWhiteSpace(contentKey) ? null : contentKey;
        }
    }

    public sealed class LevelPageDecision
    {
        public LevelPage Page { get; }
        public LevelPageStatus Status { get; internal set; }
        public LevelPageIssue Issues { get; internal set; }
        public LevelSheetPurpose SheetPurpose { get; internal set; }
        public string LevelLabel { get; internal set; }
        public int? LevelNumber { get; internal set; }
        public LevelLabelSource LabelSource { get; internal set; }
        public string DuplicateOfPageId { get; internal set; }
        // One-based position in the suggestion. It is independent of the printed level number.
        public int? SuggestedOrder { get; internal set; }
        internal int? RelativeLevel { get; set; }
        internal int? SortKey => LevelNumber ?? RelativeLevel;

        internal LevelPageDecision(LevelPage page) => Page = page;
    }

    public sealed class LevelOrderingResult
    {
        public IReadOnlyList<LevelPageDecision> Pages { get; }
        public IReadOnlyList<LevelPageDecision> OrderedPages { get; }
        public bool RequiresReview { get; }
        public LevelOrderBasis OrderBasis { get; }

        internal LevelOrderingResult(LevelPageDecision[] pages, LevelPageDecision[] orderedPages, LevelOrderBasis orderBasis)
        {
            Pages = Array.AsReadOnly(pages);
            OrderedPages = Array.AsReadOnly(orderedPages);
            RequiresReview = pages.Any(page => page.Status == LevelPageStatus.NeedsReview);
            OrderBasis = orderBasis;
        }
    }

    public static class LevelOrdering
    {
        const RegexOptions LabelOptions = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        const string Ordinal = @"first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth";
        const string Numeric = @"[+-]?[0-9]{1,3}";
        const string ShortName = @"ground|main|gf|(?<relative>lower|upper)|(?<ordinal>" + Ordinal +
            @")|b(?<basement>[0-9]{1,3})|(?:fl|l)(?<number>" + Numeric + @")";
        const int UpperLevel = 1000;
        const int LowerLevel = -UpperLevel;
        static readonly string[] Ordinals = Ordinal.Split('|');
        static readonly Regex LevelNames = new(
            @"\b(?:floor|level|storey|story)(?:\s+|:\s*|(?=[+-]?[0-9]|b[0-9]))(?:(?<number>" + Numeric +
            @")(?:st|nd|rd|th)?|b(?<basement>[0-9]{1,3}))\b|" +
            @"\b(?:(?<ordinal>" + Ordinal + @")|(?<number>" + Numeric + @")(?:st|nd|rd|th))" +
            @"[\s-]+(?:floor|level)\b|" +
            @"\b(?:ground|main)[\s-]+(?:floor|level|plan)\b|" +
            @"\b(?<relative>lower|upper)[\s-]+(?:floor|level|plan)\b|" +
            @"\b(?<below>basement|bas|cellar)(?:(?:\s+|:\s*|(?=[+-]?[0-9]|b[0-9]))b?(?<basement>" +
            Numeric + @"))?\b", LabelOptions);
        static readonly Regex ShortLevel = new(@"(?:\A|(?<=[\s-]))(?:" + ShortName + @")$", LabelOptions);
        static readonly Regex MultipleLevels = new(
            @"\b(?:floors?|levels?|basements?)[\s:-]+[+-]?[0-9]+(?:st|nd|rd|th)?" +
            @"\s*(?:[&,./+–-]|\band\b|\bor\b|\bto\b)\s*[+-]?[0-9]" +
            @"|\b(?:ground|main|basement|lower|upper|" + Ordinal + @"|[0-9]+(?:st|nd|rd|th))" +
            @"\s*(?:[&/]|\band\b|\bor\b|\bto\b)\s*(?:ground|main|basement|lower|upper|" + Ordinal + @"|[0-9]+(?:st|nd|rd|th))" +
            @"[\s-]+(?:floors?|levels?)\b", LabelOptions);
        static readonly Regex OtherSheet = new(
            @"\b(?:(?<cover>cover|title[\s-]+sheet)|(?<legend>legend)|(?<schedule>schedules?)|" +
            @"(?<index>index)|(?<notes>notes)|(?<other>site[\s-]+plan|elevations?|sections?|details?))\b", LabelOptions);
        static readonly Regex PlanTitle = new(
            @"\b(?:floor|level|basement|ground|main|lower|upper)(?:[\s:-]+b?" + Numeric +
            @"(?:st|nd|rd|th)?)?[\s-]+plans?\b", LabelOptions);
        static readonly Regex FileExtension = new(@"\.(?:pdf|png|jpe?g|webp|heic|tiff?)$", LabelOptions);
        static readonly char[] PathSeparators = { '/', '\\' };

        // Page sequence is a fallback within one document. Neither ordering basis establishes
        // the physical spacing, origin, or alignment of levels.
        public static LevelOrderingResult Propose(IReadOnlyList<LevelPage> pages)
        {
            if (pages == null) throw new ArgumentNullException(nameof(pages));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var evidence = new PageEvidence[pages.Count];
            for (var i = 0; i < pages.Count; i++)
            {
                var page = pages[i];
                if (page == null || !ids.Add(page.PageId))
                    throw new ArgumentException("Pages must have unique IDs.", nameof(pages));
                evidence[i] = new PageEvidence(page);
            }

            foreach (var document in evidence.GroupBy(item => item.Decision.Page.DocumentId, StringComparer.Ordinal))
            {
                var sheets = document.ToArray();
                var candidates = document.Where(item => !item.IsOtherSheet &&
                    item.Decision.Page.Geometry != PageGeometry.NoEvidence).ToArray();
                var oneSheet = OneContent(sheets);
                if (oneSheet) candidates = sheets;
                if (!OneContent(candidates)) continue;
                foreach (var item in candidates) item.ReadBasename(oneSheet);
            }

            foreach (var item in evidence) item.SetStatus();
            var decisions = evidence.Select(item => item.Decision).ToArray();
            MarkDuplicates(decisions);
            var ordered = Order(decisions.Where(page => page.Status == LevelPageStatus.Suggested).ToArray(), out var basis);
            for (var i = 0; i < ordered.Length; i++) ordered[i].SuggestedOrder = i + 1;
            return new LevelOrderingResult(decisions, ordered, basis);
        }

        static bool OneContent(PageEvidence[] items)
        {
            if (items.Length <= 1) return items.Length == 1;
            var contentKey = items[0].Decision.Page.ContentKey;
            return contentKey != null && items.All(item => item.Decision.Page.ContentKey == contentKey);
        }

        static void MarkDuplicates(LevelPageDecision[] decisions)
        {
            var documentOrder = decisions.Select(page => page.Page.DocumentId).Distinct(StringComparer.Ordinal)
                .Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
            var documentSizes = decisions.Where(page => page.Status == LevelPageStatus.Suggested)
                .GroupBy(page => page.Page.DocumentId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(page =>
                    (page.Page.ContentKey, UnkeyedPage: page.Page.ContentKey == null ? page.Page.PageId : null))
                    .Distinct().Count(), StringComparer.Ordinal);
            foreach (var group in decisions.Where(page => page.Page.ContentKey != null)
                         .GroupBy(page => page.Page.ContentKey, StringComparer.Ordinal))
            {
                var copies = group.OrderBy(page => page.Status)
                    .ThenByDescending(page => page.SortKey.HasValue)
                    // When the metadata agrees, keep the document that provides more sequence evidence.
                    .ThenByDescending(page => documentSizes.TryGetValue(page.Page.DocumentId, out var size) ? size : 0)
                    .ThenBy(page => documentOrder[page.Page.DocumentId])
                    .ThenBy(page => page.Page.PageNumber)
                    .ThenBy(page => page.Page.PageId, StringComparer.Ordinal).ToArray();
                if (copies.Length < 2) continue;
                var representative = copies[0];
                var plans = copies.Where(page => page.Status != LevelPageStatus.NonPlan).ToArray();
                var keys = plans.Where(page => page.SortKey.HasValue).Select(page => page.SortKey.Value).Distinct().ToArray();
                var inconsistent = keys.Length > 2 || (keys.Length == 2 && !Compatible(keys[0], keys[1])) ||
                    plans.Any(page => (page.Issues & (LevelPageIssue.ConflictingLabels | LevelPageIssue.MixedSheetPurpose)) != 0) ||
                    (plans.Length < copies.Length && plans.Any(page => page.Status == LevelPageStatus.Suggested));
                if (inconsistent) Flag(representative, LevelPageIssue.ConflictingDuplicateContent);
                foreach (var copy in copies.Skip(1))
                {
                    copy.Status = LevelPageStatus.Duplicate;
                    copy.DuplicateOfPageId = representative.Page.PageId;
                    if (inconsistent) copy.Issues |= LevelPageIssue.ConflictingDuplicateContent;
                }
            }
        }

        static LevelPageDecision[] Order(LevelPageDecision[] plans, out LevelOrderBasis basis)
        {
            basis = LevelOrderBasis.None;
            if (plans.Length == 0) return Array.Empty<LevelPageDecision>();
            if (plans.Length == 1)
            {
                basis = LevelOrderBasis.SinglePage;
                return plans;
            }

            var labelled = plans.Where(page => page.SortKey.HasValue).ToArray();
            foreach (var collision in labelled.GroupBy(page => page.SortKey).Where(group => group.Count() > 1))
                foreach (var page in collision) Flag(page, LevelPageIssue.RepeatedLevel);
            if (plans.Any(page => page.Status == LevelPageStatus.NeedsReview))
                return Unresolved(plans);
            if (labelled.GroupBy(page => Math.Sign(page.SortKey.Value)).Any(group =>
                group.Count() > 1 && group.Any(page => page.RelativeLevel.HasValue)))
                return Unresolved(plans);
            if (labelled.Length == plans.Length)
            {
                basis = LevelOrderBasis.LevelLabels;
                return plans.OrderBy(page => page.SortKey).ToArray();
            }

            if (plans.Any(page => page.Page.DocumentId != plans[0].Page.DocumentId) ||
                plans.Select(page => page.Page.PageNumber).Distinct().Count() != plans.Length)
                return Unresolved(plans);

            var sequenced = plans.OrderBy(page => page.Page.PageNumber).ToArray();
            var byLabel = sequenced.Where(page => page.SortKey.HasValue).Select(page => page.SortKey.Value).ToArray();
            if (!byLabel.SequenceEqual(byLabel.OrderBy(number => number)))
            {
                if (!byLabel.SequenceEqual(byLabel.OrderByDescending(number => number))) return Unresolved(plans);
                Array.Reverse(sequenced);
            }
            basis = LevelOrderBasis.DocumentPageOrder;
            return sequenced;
        }

        static LevelPageDecision[] Unresolved(IEnumerable<LevelPageDecision> plans)
        {
            foreach (var page in plans) Flag(page, LevelPageIssue.UncertainOrder);
            return Array.Empty<LevelPageDecision>();
        }

        static void Flag(LevelPageDecision page, LevelPageIssue issue)
        {
            page.Issues |= issue;
            page.Status = LevelPageStatus.NeedsReview;
        }

        static bool Compatible(int first, int second) => first == second ||
            ((Math.Abs(first) == UpperLevel || Math.Abs(second) == UpperLevel) && Math.Sign(first) == Math.Sign(second));

        sealed class PageEvidence
        {
            readonly LevelPage page;

            public LevelPageDecision Decision { get; }
            bool HasPlanTitle => (Decision.SheetPurpose & LevelSheetPurpose.Plan) != 0;
            bool HasOtherTitle => (Decision.SheetPurpose & ~LevelSheetPurpose.Plan) != 0;
            public bool IsOtherSheet => HasOtherTitle && !HasPlanTitle;

            public PageEvidence(LevelPage page)
            {
                this.page = page;
                Decision = new LevelPageDecision(page);
                Read(page.Title, LevelLabelSource.Title);
                Read(page.PdfLabel, LevelLabelSource.PdfLabel);
            }

            public void ReadBasename(bool oneSheet)
            {
                if (string.IsNullOrWhiteSpace(page.Basename)) return;
                var name = page.Basename.Substring(page.Basename.LastIndexOfAny(PathSeparators) + 1);
                Read(FileExtension.Replace(name, ""), LevelLabelSource.Basename, oneSheet);
            }

            public void SetStatus()
            {
                if (IsOtherSheet)
                {
                    Decision.Status = LevelPageStatus.NonPlan;
                    return;
                }
                if (HasOtherTitle) Flag(Decision, LevelPageIssue.MixedSheetPurpose);
                if (page.Geometry == PageGeometry.Ambiguous) Flag(Decision, LevelPageIssue.AmbiguousGeometry);
                if (page.Geometry == PageGeometry.NoEvidence && (HasPlanTitle || Decision.SortKey.HasValue))
                    Flag(Decision, LevelPageIssue.InsufficientGeometry);
                if (Decision.Issues != LevelPageIssue.None) Decision.Status = LevelPageStatus.NeedsReview;
                else if (page.Geometry == PageGeometry.NoEvidence) Decision.Status = LevelPageStatus.NoGeometry;
            }

            void Read(string text, LevelLabelSource source, bool readPurpose = true)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                text = text.Trim().Replace('_', ' ').Replace('\u2212', '-');
                if (readPurpose)
                {
                    if (PlanTitle.IsMatch(text)) Decision.SheetPurpose |= LevelSheetPurpose.Plan;
                    foreach (Match sheet in OtherSheet.Matches(text))
                    {
                        if (sheet.Groups["cover"].Success) Decision.SheetPurpose |= LevelSheetPurpose.Cover;
                        else if (sheet.Groups["legend"].Success) Decision.SheetPurpose |= LevelSheetPurpose.Legend;
                        else if (sheet.Groups["schedule"].Success) Decision.SheetPurpose |= LevelSheetPurpose.Schedule;
                        else if (sheet.Groups["index"].Success) Decision.SheetPurpose |= LevelSheetPurpose.Index;
                        else if (sheet.Groups["notes"].Success) Decision.SheetPurpose |= LevelSheetPurpose.Notes;
                        else if (sheet.Groups["other"].Success) Decision.SheetPurpose |= LevelSheetPurpose.Other;
                    }
                }
                if (MultipleLevels.IsMatch(text)) Flag(Decision, LevelPageIssue.ConflictingLabels);
                var labels = LevelNames.Matches(text).Cast<Match>().ToList();
                var shortLevel = ShortLevel.Match(text);
                if (shortLevel.Success) labels.Add(shortLevel);
                // A descriptive caption can accompany a printed level number, e.g. LEVEL 01 - GROUND.
                var numbered = labels.Where(IsNumbered).ToArray();
                foreach (Match match in numbered.Length > 0 ? numbered.AsEnumerable() : labels)
                    AddLabel(match, source);
            }

            static bool IsNumbered(Match match) =>
                match.Groups["number"].Success || match.Groups["basement"].Success || match.Groups["ordinal"].Success;

            void AddLabel(Match match, LevelLabelSource source)
            {
                var number = match.Groups["number"];
                var basement = match.Groups["basement"];
                var ordinal = match.Groups["ordinal"];
                var relative = match.Groups["relative"];
                var relativeLabel = relative.Success || (!basement.Success && match.Groups["below"].Success);
                var level = 0;
                if (relativeLabel)
                    level = relative.Value.Equals("upper", StringComparison.OrdinalIgnoreCase) ? UpperLevel : LowerLevel;
                else if (number.Success) level = int.Parse(number.Value, CultureInfo.InvariantCulture);
                else if (ordinal.Success) level = Array.IndexOf(Ordinals, ordinal.Value.ToLowerInvariant()) + 1;
                else if (basement.Success)
                {
                    level = -Math.Abs(int.Parse(basement.Value, CultureInfo.InvariantCulture));
                    if (level == 0)
                    {
                        Flag(Decision, LevelPageIssue.UncertainOrder);
                        return;
                    }
                }

                if (Decision.SortKey.HasValue)
                {
                    if (!Compatible(Decision.SortKey.Value, level))
                    {
                        Flag(Decision, LevelPageIssue.ConflictingLabels);
                        return;
                    }
                    if (Decision.LevelNumber.HasValue || relativeLabel) return;
                }
                Decision.LevelLabel = match.Value;
                Decision.LevelNumber = relativeLabel ? null : level;
                Decision.RelativeLevel = relativeLabel ? level : null;
                Decision.LabelSource = source;
            }
        }
    }
}

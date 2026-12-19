using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ois.Recognition
{
    // All bounds remain in the supplied raster's top-left pixel frame. In particular,
    // changing calibration, plan origin or recognition deskew never changes these.
    public readonly struct PlanTextBounds
    {
        public double Left { get; }
        public double Top { get; }
        public double Width { get; }
        public double Height { get; }
        public double Right => Left + Width;
        public double Bottom => Top + Height;
        public PlanCoordinate Centre => new(Left + Width / 2, Top + Height / 2);
        public PlanTextBounds(double left, double top, double width, double height)
        {
            if (!PlanCoordinate.IsFinite(left) || !PlanCoordinate.IsFinite(top) ||
                !PlanCoordinate.IsFinite(width) || !PlanCoordinate.IsFinite(height) || width < 0 || height < 0)
                throw new ArgumentOutOfRangeException(nameof(width), "Text bounds must be finite and nonnegative.");
            Left = left; Top = top; Width = width; Height = height;
        }
        public static PlanTextBounds Union(PlanTextBounds a, PlanTextBounds b) => new(
            Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right) - Math.Min(a.Left, b.Left),
            Math.Max(a.Bottom, b.Bottom) - Math.Min(a.Top, b.Top));
    }

    public sealed class PlanTextWord
    {
        public string Text { get; }
        public PlanTextBounds Bounds { get; }
        public PlanTextWord(string text, PlanTextBounds bounds) { Text = text ?? ""; Bounds = bounds; }
    }

    public sealed class PlanTextLine
    {
        public string Text { get; }
        public IReadOnlyList<PlanTextWord> Words { get; }
        public PlanTextBounds Bounds { get; }
        public double AngleDegrees { get; }
        // Text from any provider still needs review against the source drawing.
        public bool RequiresReview => true;
        public PlanTextLine(string text, IEnumerable<PlanTextWord> words, double angleDegrees = 0)
        {
            Text = text ?? "";
            Words = Array.AsReadOnly((words ?? Array.Empty<PlanTextWord>()).ToArray());
            AngleDegrees = PlanCoordinate.IsFinite(angleDegrees) ? angleDegrees : 0;
            Bounds = Words.Count == 0 ? default : Words.Skip(1).Aggregate(Words[0].Bounds,
                (bounds, word) => PlanTextBounds.Union(bounds, word.Bounds));
        }
    }

    public sealed class PlanTextPage
    {
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<PlanTextLine> Lines { get; }
        public string Engine { get; }
        public PlanTextPage(int width, int height, IEnumerable<PlanTextLine> lines,
            string engine = "windows-media-ocr-en-US-v1")
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width; Height = height;
            Engine = engine ?? throw new ArgumentNullException(nameof(engine));
            Lines = Array.AsReadOnly((lines ?? Array.Empty<PlanTextLine>()).ToArray());
        }
    }

    public sealed class PlanRoomLabel
    {
        public int RoomIndex { get; }
        public string Name { get; }
        public string SourceText { get; }
        public string EvidenceText => SourceText;
        public PlanTextBounds Bounds { get; }
        public bool RequiresReview => true;
        internal PlanRoomLabel(int roomIndex, string name, string sourceText, PlanTextBounds bounds)
        { RoomIndex = roomIndex; Name = name; SourceText = sourceText; Bounds = bounds; }
    }

    public static class PlanRoomLabels
    {
        // No nearest-room fallback: annotations outside a room, on shared boundaries,
        // or disagreeing within one room leave its generated name unchanged.
        public static IReadOnlyList<PlanRoomLabel> Match(PlanTextPage page, PlanRecognitionResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var polygons = result.Rooms.Select(room => (IReadOnlyList<PlanCoordinate>)
                room.Boundary.Select(result.Frame.MetresToSource).ToArray()).ToArray();
            return Match(page, polygons);
        }

        public static IReadOnlyList<PlanRoomLabel> Match(PlanTextPage page,
            IReadOnlyList<IReadOnlyList<PlanCoordinate>> sourcePixelRoomPolygons)
        {
            if (page == null) throw new ArgumentNullException(nameof(page));
            if (sourcePixelRoomPolygons == null) throw new ArgumentNullException(nameof(sourcePixelRoomPolygons));
            var candidates = ExtractCandidates(page);

            var accepted = new List<PlanRoomLabel>();
            foreach (var candidate in candidates)
            {
                int roomIndex = -1;
                for (int i = 0; i < sourcePixelRoomPolygons.Count; i++)
                {
                    if (!InsideLabel(candidate.Bounds, sourcePixelRoomPolygons[i])) continue;
                    if (roomIndex >= 0) { roomIndex = -2; break; }
                    roomIndex = i;
                }
                if (roomIndex < 0) continue;
                accepted.Add(new PlanRoomLabel(roomIndex, candidate.Name, candidate.Text, candidate.Bounds));
            }

            var result = new List<PlanRoomLabel>();
            foreach (var group in accepted.GroupBy(label => label.RoomIndex))
            {
                // A nearby bedroom number refines its unnumbered base label.
                var labels = group.ToArray();
                if (labels.Any(label => label.Name.StartsWith("Bedroom ", StringComparison.Ordinal)))
                    labels = labels.Where(label => label.Name != "Bedroom").ToArray();
                if (labels.Any(label => label.Name == "Master Bedroom"))
                    labels = labels.Where(label => label.Name != "Bedroom").ToArray();
                if (labels.Any(label => label.Name == "Living/Dining"))
                    labels = labels.Where(label => label.Name != "Living" && label.Name != "Dining").ToArray();
                if (labels.Any(label => label.Name == "Her WIR" || label.Name == "His WIR"))
                    labels = labels.Where(label => label.Name != "WIR").ToArray();
                if (labels.Any(label => label.Name == "Butler's Pantry"))
                    labels = labels.Where(label => label.Name != "Pantry").ToArray();
                if (labels.Any(label => label.Name == "Study Nook"))
                    labels = labels.Where(label => label.Name != "Study").ToArray();
                if (labels.Select(label => label.Name).Distinct(StringComparer.Ordinal).Count() == 1)
                    result.Add(labels.OrderByDescending(label => label.Bounds.Width * label.Bounds.Height).First());
                else if (TryOpenPlan(labels, out PlanRoomLabel combined)) result.Add(combined);
            }
            return Array.AsReadOnly(result.OrderBy(label => label.RoomIndex).ToArray());
        }

        // Share the exact recognition vocabulary, word windows and near-line
        // joins with Match. Geometry ranking must not invent a second parser or
        // count one identical line/word rectangle twice.
        public static IReadOnlyList<PlanTextBounds> CandidateBounds(PlanTextPage page)
        {
            if (page == null) throw new ArgumentNullException(nameof(page));
            return Array.AsReadOnly(ExtractCandidates(page).Select(candidate => candidate.Bounds)
                .GroupBy(bounds => (bounds.Left, bounds.Top, bounds.Width, bounds.Height))
                .Select(group => group.First()).ToArray());
        }

        static List<Candidate> ExtractCandidates(PlanTextPage page)
        {
            var candidates = new List<Candidate>();
            foreach (var line in page.Lines) AddLineCandidates(line, candidates);
            // The engine can split a room number or slash-separated room name
            // onto the next line. Join close, aligned exact vocabulary hits.
            var joinLines = page.Lines.Where(line => line.Words.Count > 0 && MayJoin(line.Text)).ToArray();
            for (int a = 0; a < joinLines.Length; a++)
            for (int b = a + 1; b < joinLines.Length; b++)
            {
                var first = joinLines[a];
                var second = joinLines[b];
                if (!Near(first, second)) continue;
                string text = first.Text + " " + second.Text;
                if (!TryName(text, out string name))
                {
                    text = second.Text + " " + first.Text;
                    if (!TryName(text, out name)) continue;
                }
                candidates.Add(new Candidate(name, text, PlanTextBounds.Union(first.Bounds, second.Bounds)));
            }
            return candidates.GroupBy(candidate => (candidate.Name, candidate.Bounds.Left, candidate.Bounds.Top,
                candidate.Bounds.Width, candidate.Bounds.Height)).Select(group => group.First()).ToList();
        }

        public static bool TryName(string text, out string name)
        {
            string value = Normalize(text);
            name = null;
            if (value == "KITCHEN") name = "Kitchen";
            else if (value == "BEDROOM" || value == "BED") name = "Bedroom";
            else if (value == "LIVING DINING" || value == "LIVING AND DINING" || value == "LOUNGE DINING") name = "Living/Dining";
            else if (value == "LIVING" || value == "LIVING ROOM") name = "Living";
            else if (value == "DINING" || value == "DINING ROOM") name = "Dining";
            else if (value == "WC" || value == "W C" || value == "TOILET") name = "WC";
            else if (value == "WIR" || value == "W I R" || value == "WI R" || value == "W IR" ||
                value == "WALK IN ROBE" || value == "WALK IN WARDROBE") name = "WIR";
            else if (value == "HER WIR" || value == "HER W I R") name = "Her WIR";
            else if (value == "HIS WIR" || value == "HIS W I R") name = "His WIR";
            else if (value == "BATH" || value == "BATHROOM") name = "Bathroom";
            else if (value == "ENSUITE" || value == "EN SUITE" || value == "ENS") name = "Ensuite";
            else if (value == "LAUNDRY" || value == "LDRY" || value == "L DRY") name = "Laundry";
            else if (value == "STUDY" || value == "OFFICE") name = value == "STUDY" ? "Study" : "Office";
            else if (value == "GARAGE") name = "Garage";
            else if (value == "ENTRY" || value == "FOYER") name = "Entry";
            else if (value == "HALL" || value == "HALLWAY") name = "Hall";
            else if (value == "LOUNGE" || value == "LOUNGE ROOM") name = "Lounge";
            else if (value == "FAMILY" || value == "FAMILY ROOM") name = "Family";
            else if (value == "MEDIA" || value == "MEDIA ROOM") name = "Media";
            else if (value == "STORE" || value == "STORAGE" || value == "STOR") name = "Store";
            else if (value == "ST") name = "ST"; // Preserve the printed abbreviation without guessing store/stairs.
            else if (value == "BALCONY" || value == "PORCH") name = value == "BALCONY" ? "Balcony" : "Porch";
            else if (value == "LANDING") name = "Landing";
            else if (value == "UTILITY" || value == "UTILITY ROOM") name = "Utility";
            else if (value == "PANTRY") name = "Pantry";
            else if (value == "BUTLERS PANTRY" || value == "BUTLER S PANTRY" || value == "BUTLER PANTRY") name = "Butler's Pantry";
            else if (value == "CLOAKROOM" || value == "CLOAK ROOM") name = "Cloakroom";
            else if (value == "SHOWER" || value == "SHOWER ROOM" || value == "SHWR") name = "Shower";
            else if (value == "CLOSET") name = "Closet";
            else if (value == "WIC" || value == "W I C" || value == "WALK IN CLOSET") name = "WIC";
            else if (value == "PWD" || value == "POWDER" || value == "POWDER ROOM") name = "Powder Room";
            else if (value == "LINEN") name = "Linen";
            else if (value == "BROOM") name = "Broom";
            else if (value == "ROBE" || value == "WARDROBE") name = "Robe";
            else if (value == "ALFRESCO") name = "Alfresco";
            else if (value == "STUDY NOOK") name = "Study Nook";
            else if (value == "MASTER BEDROOM" || value == "MASTER BED") name = "Master Bedroom";
            else if (value == "PRINCIPAL BEDROOM") name = "Principal Bedroom";
            else
            {
                string number = value.StartsWith("BEDROOM ", StringComparison.Ordinal) ? value.Substring(8) :
                    value.StartsWith("BED ", StringComparison.Ordinal) ? value.Substring(4) : "";
                if (number.Length <= 2 && number.Length > 0 && number.All(character => character >= '0' && character <= '9') &&
                    int.TryParse(number, out int ordinal) && ordinal > 0)
                    name = "Bedroom " + ordinal;
            }
            return name != null;
        }

        static bool TryOpenPlan(PlanRoomLabel[] labels, out PlanRoomLabel combined)
        {
            combined = null;
            // Source captions can name several uses of an open interior. A pantry
            // or wardrobe caption can also describe joinery within that space;
            // it must not erase two independently read living-zone names. Numbered
            // bedrooms and wet-room conflicts still leave the name unresolved.
            var names = new HashSet<string>(StringComparer.Ordinal);
            bool sleepingZone = false, ancillary = false;
            foreach (var label in labels)
                foreach (string component in label.Name.Split('/'))
                {
                    if (component is "Master Bedroom" or "Bedroom")
                    { sleepingZone = true; names.Add(component); continue; }
                    if (component is "Pantry" or "Linen" or "Robe" or "Broom" or "Closet" or "ST")
                    { ancillary = true; continue; }
                    if (component != "Kitchen" && component != "Living" && component != "Dining" &&
                        component != "Family" && component != "Lounge") return false;
                    names.Add(component);
                }
            int livingUses = names.Count(value => value is "Kitchen" or "Living" or "Dining" or "Family" or "Lounge");
            if (ancillary && livingUses < 2) return false;
            if (sleepingZone && (!names.Contains("Kitchen") ||
                !(names.Contains("Living") || names.Contains("Lounge")))) return false;
            string name = string.Join("/", new[] { "Kitchen", "Living", "Dining", "Family", "Lounge", "Master Bedroom", "Bedroom" }.Where(names.Contains));
            if (names.Count < 2 || name.Length > 32) return false;
            var evidence = labels.GroupBy(label => label.EvidenceText, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).OrderBy(label => label.Bounds.Top).ThenBy(label => label.Bounds.Left).ToArray();
            PlanTextBounds bounds = evidence.Skip(1).Aggregate(evidence[0].Bounds,
                (current, label) => PlanTextBounds.Union(current, label.Bounds));
            combined = new PlanRoomLabel(labels[0].RoomIndex, name,
                string.Join(" ", evidence.Select(label => label.EvidenceText)), bounds);
            return true;
        }

        static void AddLineCandidates(PlanTextLine line, List<Candidate> candidates)
        {
            if (line.Words.Count == 0) return;
            var spans = new List<TextSpan>();
            var maximumEnd = new int[line.Words.Count];
            // OCR sometimes places a dimension after a label or several separate room
            // labels on one row. Match complete contiguous words, never substrings of
            // a word, and retain only the name words' source-pixel bounds.
            for (int start = 0; start < line.Words.Count; start++)
            {
                string text = "";
                PlanTextBounds bounds = line.Words[start].Bounds;
                for (int count = 1; count <= 4 && start + count <= line.Words.Count; count++)
                {
                    var word = line.Words[start + count - 1];
                    text += (count == 1 ? "" : " ") + word.Text;
                    bounds = PlanTextBounds.Union(bounds, word.Bounds);
                    if (TryName(text, out string name))
                    {
                        spans.Add(new TextSpan(start, count, new Candidate(name, text, bounds)));
                        maximumEnd[start] = start + count;
                    }
                }
            }
            foreach (var span in spans)
            {
                bool contained = false;
                for (int otherStart = Math.Max(0, span.Start - 3); otherStart <= span.Start; otherStart++)
                    if (maximumEnd[otherStart] >= span.Start + span.Count &&
                        (otherStart < span.Start || maximumEnd[otherStart] > span.Start + span.Count))
                    { contained = true; break; }
                if (!contained) candidates.Add(span.Candidate);
            }
        }

        static string Normalize(string text)
        {
            var result = new StringBuilder();
            foreach (char character in (text ?? "").ToUpperInvariant())
            {
                if (character >= 'A' && character <= 'Z' || character >= '0' && character <= '9') result.Append(character);
                else if (character == '.' && result.Length > 0 && char.IsLetter(result[result.Length - 1])) { }
                else if (result.Length > 0 && result[result.Length - 1] != ' ') result.Append(' ');
            }
            return result.ToString().Trim();
        }

        static bool MayJoin(string text)
        {
            string value = Normalize(text);
            return value == "BED" || value == "BEDROOM" || value == "LIVING" || value == "DINING" ||
                value == "LOUNGE" || value == "W" || value == "C" || value == "WI" || value == "R" ||
                value == "W I" || value == "IR" || value == "I R" || value == "WALK IN" ||
                value == "ROBE" || value == "WARDROBE" || value == "HER" || value == "HIS" ||
                value == "WIR" || value == "PANTRY" || value == "BUTLERS" || value == "BUTLER S" ||
                value == "MEDIA" || value == "ROOM" || value == "FAMILY" || value == "STUDY" || value == "NOOK" ||
                value.Length <= 2 && value.Length > 0 && value.All(char.IsDigit);
        }

        static bool Near(PlanTextLine a, PlanTextLine b)
        {
            double angle = (a.AngleDegrees - b.AngleDegrees) % 180;
            if (Math.Abs(angle) > 15 && Math.Abs(angle) < 165) return false;
            double radians = a.AngleDegrees * Math.PI / 180;
            double cos = Math.Cos(radians), sin = Math.Sin(radians);
            var delta = b.Bounds.Centre - a.Bounds.Centre;
            double across = Math.Abs(-sin * delta.X + cos * delta.Y);
            double along = Math.Abs(cos * delta.X + sin * delta.Y);
            double aHeight = Math.Abs(sin) * a.Bounds.Width + Math.Abs(cos) * a.Bounds.Height;
            double bHeight = Math.Abs(sin) * b.Bounds.Width + Math.Abs(cos) * b.Bounds.Height;
            double height = Math.Max(aHeight, bHeight);
            double length = Math.Max(Math.Abs(cos) * a.Bounds.Width + Math.Abs(sin) * a.Bounds.Height,
                Math.Abs(cos) * b.Bounds.Width + Math.Abs(sin) * b.Bounds.Height);
            return across <= height * 2.2 && along <= Math.Max(height * 2, length * .55) &&
                (a.Bounds.Centre - b.Bounds.Centre).Length > 1;
        }

        static bool InsideLabel(PlanTextBounds bounds, IReadOnlyList<PlanCoordinate> polygon)
        {
            if (polygon == null || polygon.Count < 3 || bounds.Width <= 0 || bounds.Height <= 0) return false;
            var centre = bounds.Centre;
            // Inset sampling tolerates antialiasing while rejecting a label straddling walls.
            double dx = bounds.Width * .35, dy = bounds.Height * .35;
            return Inside(centre, polygon) && Inside(new PlanCoordinate(centre.X - dx, centre.Y - dy), polygon) &&
                Inside(new PlanCoordinate(centre.X + dx, centre.Y - dy), polygon) &&
                Inside(new PlanCoordinate(centre.X + dx, centre.Y + dy), polygon) &&
                Inside(new PlanCoordinate(centre.X - dx, centre.Y + dy), polygon);
        }

        static bool Inside(PlanCoordinate point, IReadOnlyList<PlanCoordinate> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[j]; var b = polygon[i];
                var direction = b - a;
                double lengthSquared = direction.X * direction.X + direction.Y * direction.Y;
                if (lengthSquared > 0)
                {
                    var offset = point - a;
                    double fraction = Math.Max(0, Math.Min(1, (offset.X * direction.X + offset.Y * direction.Y) / lengthSquared));
                    if ((point - (a + direction * fraction)).Length <= .5) return false;
                }
                if ((a.Y > point.Y) != (b.Y > point.Y) &&
                    point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            return inside;
        }

        readonly struct Candidate
        {
            public string Name { get; }
            public string Text { get; }
            public PlanTextBounds Bounds { get; }
            public Candidate(string name, string text, PlanTextBounds bounds) { Name = name; Text = text; Bounds = bounds; }
        }

        readonly struct TextSpan
        {
            public int Start { get; }
            public int Count { get; }
            public Candidate Candidate { get; }
            public TextSpan(int start, int count, Candidate candidate) { Start = start; Count = count; Candidate = candidate; }
        }
    }
}

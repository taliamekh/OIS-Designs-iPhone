using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Ois.Recognition;
using Ois.RecognitionFloor;
using static PlanAccuracyMatch;

internal static class FixtureRecognitionChecks
{
    sealed class Scores
    {
        public int Pages, Rooms, Verified, PredictedWalls, CorrectWallPredictions, ActualWalls, FoundWalls;
        public int PredictedOpenings, MatchedOpenings, ActualOpenings, Unclassified;
        public int PredictedDoors, MatchedDoors, ActualDoors;
        public int BuildableRooms, BuildableSuggestions;
        public readonly List<double> Times = new();
        public void Add(Scores item)
        {
            Pages += item.Pages;
            Rooms += item.Rooms;
            Verified += item.Verified;
            PredictedWalls += item.PredictedWalls;
            CorrectWallPredictions += item.CorrectWallPredictions;
            ActualWalls += item.ActualWalls;
            FoundWalls += item.FoundWalls;
            PredictedOpenings += item.PredictedOpenings;
            MatchedOpenings += item.MatchedOpenings;
            ActualOpenings += item.ActualOpenings;
            Unclassified += item.Unclassified;
            PredictedDoors += item.PredictedDoors;
            MatchedDoors += item.MatchedDoors;
            ActualDoors += item.ActualDoors;
            BuildableRooms += item.BuildableRooms;
            BuildableSuggestions += item.BuildableSuggestions;
            Times.AddRange(item.Times);
        }
    }

    public static void Run(string manifestPath)
    {
        var directory = Path.GetDirectoryName(manifestPath);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        var variants = new Dictionary<string, Scores>();
        var groups = new Dictionary<string, List<(LevelPage page, string role, int? level)>>();
        var documents = manifest.RootElement.GetProperty("documents");
        var tolerances = manifest.RootElement.GetProperty("tolerances");
        double Limit(string key) => tolerances.GetProperty(key).GetDouble();
        int sourceRejections = 0, reviewSheets = 0;
        foreach (var doc in documents.EnumerateArray())
        {
            string group = doc.GetProperty("group").GetString();
            var path = doc.GetProperty("path").GetString();
            string id = doc.GetProperty("id").GetString();
            if (!File.Exists(Path.Combine(directory, path))) throw new FileNotFoundException(path);
            if (group == "invalid")
            {
                sourceRejections++;
                continue; // File rejection belongs to the Phase 12 provider.
            }
            var collection = OptionalText(doc, "collectionId");
            foreach (var page in doc.GetProperty("pages").EnumerateArray())
            {
                int index = page.GetProperty("index").GetInt32();
                int width = page.GetProperty("width").GetInt32(), height = page.GetProperty("height").GetInt32();
                string role = page.GetProperty("role").GetString();
                var pixels = ReadPgm(Path.Combine(directory, page.GetProperty("normalizedImage").GetString()), width, height);
                PlanRecognitionResult raster = null;
                PlanRecognitionResult vector = null;
                if (role != "cover")
                {
                    var calibration = ReadCalibration(page);
                    var timer = Stopwatch.StartNew();
                    raster = PlanRecognizer.Propose(pixels, width, height, calibration);
                    double elapsed = timer.Elapsed.TotalMilliseconds;
                    if (Selected("OIS_RECOGNITION_EVIDENCE", id))
                    {
                        calibration.Assess(width, height, out double ppm, out _);
                        var mask = new RecognitionMask(pixels, width, height, ppm, CancellationToken.None);
                        var frame = mask.Frame(calibration.Origin);
                        Console.WriteLine($"Evidence for {id}/{index + 1}: {frame.SourceAngleDegrees:F2} degrees at {ppm:F1} px/m");
                        foreach (bool horizontal in new[] { true, false })
                        foreach (var line in WallEvidence.Extract(mask, horizontal, CancellationToken.None) ?? new())
                        {
                            PlanCoordinate At(double t) => horizontal ? mask.ToMetres(t, line.Centre, calibration.Origin) :
                                mask.ToMetres(line.Centre, t, calibration.Origin);
                            double Across(PlanCoordinate p) => horizontal ? p.Y : p.X;
                            double Along(PlanCoordinate p) => horizontal ? p.X : p.Y;
                            Console.WriteLine($"  {(horizontal ? "H" : "V")} {Across(At(0)):F2} ({line.Thickness/ppm:F2} m): " +
                                string.Join(", ", line.Ink.Select(span => $"{Along(At(span.Start)):F2}–{Along(At(span.End)):F2}")));
                        }
                    }
                    if (role == "floor")
                    {
                        var rasterGroup = group == "vector" ? "vector rendered raster" : group;
                        Score(rasterGroup, id, index, raster, elapsed, page);
                        string vectorPath = OptionalText(page, "vectorStrokes");
                        if (vectorPath != null)
                        {
                            using var ink = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, vectorPath)));
                            var strokes = ink.RootElement.GetProperty("strokes").EnumerateArray().Select(s => new VectorStroke(
                                Point(s.GetProperty("start")), Point(s.GetProperty("end")),
                                s.GetProperty("widthPixels").GetDouble(), s.GetProperty("gray").GetByte())).ToArray();
                            var fills = ink.RootElement.GetProperty("fills").EnumerateArray().Select(f => new VectorFill(
                                f.GetProperty("contour").EnumerateArray().Select(Point).ToArray(),
                                f.GetProperty("gray").GetByte())).ToArray();
                            timer.Restart();
                            vector = CalibratedVectorPage.Propose(width, height, calibration, strokes, fills);
                            Score("vector ink", id, index, vector, timer.Elapsed.TotalMilliseconds, page);
                        }
                    }
                    else if (role == "ambiguity")
                    {
                        if (raster.HasEditableProposal && raster.Issues.Count == 0)
                            throw new InvalidOperationException("An ambiguous fixture returned a proposal without a review flag.");
                        reviewSheets++;
                        Console.WriteLine($"{id}/{index + 1}: review ({string.Join(", ", raster.Issues)})");
                    }
                }
                if (collection == null) continue;
                if (!groups.TryGetValue(collection, out var pages))
                    groups.Add(collection, pages = new List<(LevelPage, string, int?)>());
                string key = Convert.ToHexString(SHA256.HashData(pixels));
                var result = vector ?? raster;
                var disposition = result == null ? PageGeometry.NoEvidence :
                    result.Rooms.Count > 0 ? PageGeometry.UsablePlan : PageGeometry.Ambiguous;
                int? number = page.TryGetProperty("floorLevel", out var level) ? level.GetInt32() : null;
                pages.Add((new LevelPage(id + "/" + index, id, Path.GetFileName(path), index + 1,
                    disposition, OptionalText(page, "label"), OptionalText(page, "title"), key), role, number));
            }
        }
        foreach (var group in groups)
        {
            var expected = group.Value.Where(item => item.role == "floor").OrderBy(item => item.level)
                .Select(item => item.page.PageId).ToArray();
            var order = LevelOrdering.Propose(group.Value.Select(item => item.page).ToArray());
            var actual = order.OrderedPages.Select(item => item.Page.PageId).ToArray();
            if (!order.RequiresReview && !expected.SequenceEqual(actual))
                throw new InvalidOperationException($"{group.Key}: geometry was omitted or ordered incorrectly without review.");
            foreach (var item in group.Value)
            {
                var decision = order.Pages.Single(candidate => candidate.Page.PageId == item.page.PageId);
                if (item.role == "cover" && decision.Status != LevelPageStatus.NonPlan)
                    throw new InvalidOperationException($"{group.Key}: a cover sheet was offered as a level.");
                if (item.role == "duplicate" && decision.Status != LevelPageStatus.Duplicate &&
                    !(decision.Status == LevelPageStatus.NeedsReview && decision.Issues.HasFlag(LevelPageIssue.RepeatedLevel)))
                    throw new InvalidOperationException($"{group.Key}: a repeated level must be flagged for review.");
            }
            Console.WriteLine($"{group.Key}: {(order.RequiresReview ? "mapping requires review" : "ordered automatically")} " +
                $"({order.OrderBasis}); {string.Join(" -> ", actual)}; " +
                string.Join("; ", order.Pages.Select(page => $"{page.Page.PageId} {page.Status} {page.Issues}")));
        }

        Console.WriteLine($"{documents.GetArrayLength()} sources, {reviewSheets} ambiguous, {sourceRejections} provider rejection fixtures reserved");
        var belowTarget = new List<string>();
        foreach (var entry in variants.OrderBy(item => item.Key))
        {
            var item = entry.Value;
            var ordered = item.Times.OrderBy(time => time).ToArray();
            Console.WriteLine($"{entry.Key}: rooms {item.Rooms}/{item.Pages}; scale {item.Verified}/{item.Pages}; " +
                $"wall P {Ratio(item.CorrectWallPredictions, item.PredictedWalls)} R {Ratio(item.FoundWalls, item.ActualWalls)}; " +
                $"opening P {Ratio(item.MatchedOpenings, item.PredictedOpenings)} R {Ratio(item.MatchedOpenings, item.ActualOpenings)}; " +
                $"mapped rooms only {item.BuildableRooms}/{item.Pages}, rooms with every suggested opening {item.BuildableSuggestions}/{item.Pages}; " +
                $"{item.Unclassified} unclassified; analysis p95 {ordered[(int)Math.Ceiling(ordered.Length * .95) - 1]:F1} ms");
            int windows = item.MatchedOpenings - item.MatchedDoors;
            Console.WriteLine($"  door P {Ratio(item.MatchedDoors, item.PredictedDoors)} R {Ratio(item.MatchedDoors, item.ActualDoors)}; " +
                $"window P {Ratio(windows, item.PredictedOpenings - item.PredictedDoors)} R {Ratio(windows, item.ActualOpenings - item.ActualDoors)}");
            if (!Meets(item.CorrectWallPredictions, item.PredictedWalls, 90) || !Meets(item.FoundWalls, item.ActualWalls, 80) ||
                !Meets(item.MatchedOpenings, item.PredictedOpenings, 85) || !Meets(item.MatchedOpenings, item.ActualOpenings, 75))
                belowTarget.Add(entry.Key);
        }
        if (belowTarget.Count > 0) throw new InvalidOperationException("Recognition gates failed: " + string.Join(", ", belowTarget));

        void Score(string variant, string id, int index, PlanRecognitionResult proposal, double elapsed, JsonElement page)
        {
            var expectedWalls = ReadSegments(page, "walls");
            var expectedOpenings = ReadSegments(page, "openings");
            var walls = proposal.Walls.Select(wall => new Segment(wall.Start, wall.End)).ToArray();
            var openings = proposal.Openings.Where(o => o.Kind != ProposedOpeningKind.Unclassified)
                .Select(o => new Segment(o.Start, o.End, o.Kind == ProposedOpeningKind.Door ? "door" : "window")).ToArray();
            var doors = openings.Where(o => o.Kind == "door").ToArray();
            var expectedDoors = expectedOpenings.Where(o => o.Kind == "door").ToArray();
            var roomBuild = RecognitionFloorBuilder.Build(proposal, RecognitionFloorBuilder.DefaultCeilingHeightMetres,
                proposal.Openings.Select(_ => OpeningDecision.Omit).ToArray());
            var recommendationBuild = RecognitionFloorBuilder.Build(proposal, RecognitionFloorBuilder.DefaultCeilingHeightMetres,
                proposal.Openings.Select(RecognitionFloorBuilder.Recommend).ToArray());
            var score = new Scores
            {
                Pages = 1,
                Rooms = proposal.Rooms.Count == page.GetProperty("expectedRooms").GetInt32() ? 1 : 0,
                Verified = proposal.Scale == ScaleCheck.Verified ? 1 : 0,
                ActualWalls = expectedWalls.Length,
                PredictedWalls = walls.Length,
                CorrectWallPredictions = walls.Count(wall => Covered(wall, expectedWalls, Limit)),
                FoundWalls = expectedWalls.Count(wall => Covered(wall, walls, Limit)),
                ActualOpenings = expectedOpenings.Length,
                PredictedOpenings = openings.Length,
                MatchedOpenings = MatchOpenings(openings, expectedOpenings, Limit),
                PredictedDoors = doors.Length,
                ActualDoors = expectedDoors.Length,
                MatchedDoors = MatchOpenings(doors, expectedDoors, Limit),
                Unclassified = proposal.Openings.Count - openings.Length,
                BuildableRooms = roomBuild.Floor != null ? 1 : 0,
                BuildableSuggestions = recommendationBuild.Floor != null ? 1 : 0
            };
            score.Times.Add(elapsed);
            if (!variants.TryGetValue(variant, out var aggregate)) variants.Add(variant, aggregate = new Scores());
            aggregate.Add(score);
            Console.WriteLine($"{variant}/{id}/{index + 1}: rooms {proposal.Rooms.Count}/{page.GetProperty("expectedRooms").GetInt32()}, " +
                $"walls {score.CorrectWallPredictions}/{walls.Length} predicted, {score.FoundWalls}/{expectedWalls.Length} found, " +
                $"openings {score.MatchedOpenings}/{openings.Length} predicted/{expectedOpenings.Length} expected, " +
                $"{score.Unclassified} unclassified, {elapsed:F1} ms; {string.Join(", ", proposal.Issues)}; " +
                (recommendationBuild.Error ?? "valid mapped floor"));
            if (Selected("OIS_RECOGNITION_DIAGNOSTICS", id))
            {
                foreach (var wall in walls)
                    Console.WriteLine($"  wall ({wall.Start.X:F2},{wall.Start.Y:F2}) to ({wall.End.X:F2},{wall.End.Y:F2})");
                foreach (var opening in proposal.Openings)
                    Console.WriteLine($"  {opening.Kind} ({opening.Start.X:F2},{opening.Start.Y:F2}) to ({opening.End.X:F2},{opening.End.Y:F2})");
                foreach (var opening in expectedOpenings)
                    Console.WriteLine($"  expected {opening.Kind} ({opening.Start.X:F2},{opening.Start.Y:F2}) to ({opening.End.X:F2},{opening.End.Y:F2})");
                foreach (var opening in recommendationBuild.Openings.Where(o => o.Status == OpeningReviewStatus.Unsupported))
                    Console.WriteLine($"  opening {opening.Index + 1}: {opening.Message}");
            }
        }
    }

    static string Ratio(int matched, int total) => total == 0 ? "—" : $"{matched}/{total} ({(double)matched / total:P1})";

    static bool Meets(int matched, int total, int percent) => total > 0 && matched * 100 >= total * percent;

    static bool Selected(string variable, string id) =>
        (Environment.GetEnvironmentVariable(variable) ?? "").Split(',').Contains(id);

    static string OptionalText(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? value.GetString() : null;
    static PlanCoordinate Point(JsonElement array) => new(array[0].GetDouble(), array[1].GetDouble());
    static Segment[] ReadSegments(JsonElement page, string key) => page.GetProperty(key).EnumerateArray()
        .Select(item => new Segment(Point(item.GetProperty("start")), Point(item.GetProperty("end")), OptionalText(item, "kind"))).ToArray();

    static PlanCalibration ReadCalibration(JsonElement page)
    {
        if (!page.TryGetProperty("calibration", out var calibration)) return default;
        return new PlanCalibration(Span(calibration.GetProperty("primary")), Point(page.GetProperty("metricOrigin")),
            calibration.TryGetProperty("check", out var check) ? Span(check) : null);
    }

    static MeasuredSpan Span(JsonElement span) => new(Point(span.GetProperty("start")), Point(span.GetProperty("end")),
        span.GetProperty("metres").GetDouble());

    static byte[] ReadPgm(string path, int width, int height)
    {
        var pgm = File.ReadAllBytes(path);
        int next = 0;
        string ReadLine()
        {
            int end = Array.IndexOf(pgm, (byte)'\n', next);
            if (end < 0) throw new InvalidDataException("Incomplete PGM header.");
            var line = System.Text.Encoding.ASCII.GetString(pgm, next, end - next).Trim();
            next = end + 1;
            return line;
        }
        if (ReadLine() != "P5" || ReadLine() != $"{width} {height}" || ReadLine() != "255" || pgm.Length - next != width * height)
            throw new InvalidDataException("Expected 8-bit normalized PGM from the fixture generator.");
        return pgm.AsSpan(next).ToArray();
    }
}

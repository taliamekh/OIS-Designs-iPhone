using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredGeometry
    {
        readonly Dictionary<(string kind, string tint, FinishSheen sheen), Material> coatings = new();

        Material Coating(string kind, string hex, FinishSheen sheen, Material fallback)
        {
            var key = (kind, hex, sheen);
            if (coatings.TryGetValue(key, out var material)) return material;
            var source = SurfaceLibrary.Load(kind);
            if (!source || !ColorUtility.TryParseHtmlString("#" + hex, out var colour)) return fallback;
            material = new Material(source) { color = colour, name = $"{kind} {hex} {sheen}" };
            material.SetFloat("_Smoothness", SurfaceLibrary.Smoothness(sheen));
            coatings.Add(key, material);
            return material;
        }

        void ReleaseSurfaceMaterials()
        {
            foreach (var material in coatings.Values) Destroy(material);
            coatings.Clear();
        }

        static Func<PlanPoint, Vector2> FloorUv(PlanRoom room, PlanPoint origin)
        {
            var settings = room.Surfaces ?? RoomSurfaces.Default;
            double radians = settings.Angle * Math.PI / 180;
            double cosine = Math.Cos(radians), sine = Math.Sin(radians);
            return point =>
            {
                var local = (point - origin) * (1 / settings.Repeat);
                return new Vector2((float)(cosine * local.X + sine * local.Z),
                    (float)((-sine * local.X + cosine * local.Z) * SurfaceLibrary.Aspect(room.Interior.Finish)));
            };
        }

        void DrawSurfaces(FloorPlan model, bool local)
        {
            if (local)
            {
                var room = model.Rooms[0];
                DrawFloor(room, room.Inside().Select(point => point - room.Center).ToArray(), default, "Floor surface", -.02);
            }
            var walls = model.Walls();
            foreach (var wallSegment in walls)
            foreach (var face in wallSegment.Faces)
            {
                if (wallSegment.Removed) continue;
                var room = face.Room;
                var target = WallGroup(wallSegment);
                var inside = room.Inside();
                var coatingCorners = PlanGeometry.Offset(inside, RevealCoatingOffset);
                var from = inside[face.Edge];
                var limit = inside[(face.Edge + 1) % inside.Length];
                var axis = (limit - from) * (1 / (limit - from).Length);
                var origin = local ? room.Center : default;
                double faceLength = (limit - from).Length;
                // At a re-entrant corner the centreline ends short of the inside
                // face. Use the actual mitre, retaining intermediate wall splits.
                var reference = room.Reference();
                double a = FaceOffset(wallSegment.A), b = FaceOffset(wallSegment.B);
                double low = Math.Clamp(Math.Min(a, b), 0, faceLength);
                double high = Math.Clamp(Math.Max(a, b), 0, faceLength);
                if (high - low < PlanGeometry.Epsilon) continue;
                int first = target.childCount;
                var coating = room.Surfaces?.Wall(face.Edge);
                if (coating != null)
                {
                    var material = Coating(SurfaceLibrary.Id(coating.Material), coating.Colour, coating.Sheen, wall);
                    double repeat = SurfaceLibrary.Repeat(coating.Material);
                    var spans = new List<(double a, double b, double bottom, double top)> { (low, high, 0, room.Interior.Height) };
                    foreach (var cut in wallSegment.Cuts)
                    {
                        double x = Offset(cut.Point(cut.Start)), y = Offset(cut.Point(cut.End));
                        double cutMin = Math.Min(x, y) + RevealCoatingOffset, cutMax = Math.Max(x, y) - RevealCoatingOffset;
                        var pieces = new List<(double, double, double, double)>();
                        foreach (var span in spans)
                        {
                            double left = Math.Max(span.a, cutMin), right = Math.Min(span.b, cutMax);
                            if (left >= right) { pieces.Add(span); continue; }
                            pieces.Add((span.a, left, span.bottom, span.top));
                            pieces.Add((right, span.b, span.bottom, span.top));
                            pieces.Add((left, right, span.bottom, Math.Min(cut.Bottom > PlanGeometry.Epsilon ? cut.Bottom + RevealCoatingOffset : 0, span.top)));
                            pieces.Add((left, right, Math.Max(cut.Top - RevealCoatingOffset, span.bottom), span.top));
                        }
                        spans = pieces.Where(span => span.Item2 - span.Item1 > PlanGeometry.Epsilon &&
                            span.Item4 - span.Item3 > PlanGeometry.Epsilon).ToList();
                    }
                    foreach (var span in spans)
                    {
                        // The coating sits toward the room on the measured inside
                        // face. A consistent offset also joins the reveal coating.
                        var inset = axis.Left * RevealCoatingOffset;
                        var p = (span.a <= PlanGeometry.Epsilon ? coatingCorners[face.Edge] : from + axis * span.a + inset) - origin;
                        var q = (span.b >= faceLength - PlanGeometry.Epsilon ? coatingCorners[(face.Edge + 1) % inside.Length] : from + axis * span.b + inset) - origin;
                        AddSurfaceMesh(target, $"{room.Name} wall face {face.Edge + 1}", material,
                            new[] { World(p, span.bottom), World(p, span.top), World(q, span.top), World(q, span.bottom) },
                            new[] { 0, 2, 1, 0, 3, 2 },
                            new[] { Uv(span.a, span.bottom), Uv(span.a, span.top), Uv(span.b, span.top), Uv(span.b, span.bottom) });
                    }

                    Vector2 Uv(double u, double v) => new((float)(u / repeat), (float)(v / repeat));
                }

                DrawOpeningReveals(target, wallSegment, face, origin,
                    coating == null ? wall : Coating(SurfaceLibrary.Id(coating.Material), coating.Colour, coating.Sheen, wall));

                TrackSurfaces(target, first, room.Id);
                if (room.Surfaces == null) continue;

                first = target.childCount;
                var trimSpec = room.Surfaces.Trim(face.Edge);
                foreach (var run in TrimRun.Along(room, face.Edge, trimSpec, walls))
                {
                    double start = Math.Max(run.Start, low), end = Math.Min(run.End, high);
                    if (end - start < PlanGeometry.Epsilon) continue;
                    var material = Coating("paint", trimSpec.Colour, trimSpec.Sheen, trim);
                    SweepTrim(target, material, room, walls, face.Edge, inside, run, start, end, trimSpec, origin);
                }
                TrackSurfaces(target, first, room.Id);

                double Offset(PlanPoint p) => PlanGeometry.Along(p, from, axis);
                double FaceOffset(PlanPoint p) => Offset(FacePoint(p, reference, inside, face.Edge, default));
            }
        }

        const double RevealCoatingOffset = .0008;

        void DrawOpeningReveals(Transform target, PlanWall segment, WallFace face, PlanPoint origin, Material material)
        {
            // Each shared-wall face owns exactly its half of the reveal and its
            // finish. The seam is the physical reference plane, not an air gap.
            double side = face.Forward ? 1 : -1;
            foreach (var cut in segment.Cuts)
            {
                double normal = side * (PlanGeometry.HalfWall + RevealCoatingOffset);
                double bottom = cut.Bottom, top = System.Math.Min(cut.Top, face.Room.Interior.Height);
                if (top <= bottom) continue;
                Reveal(cut.Start + RevealCoatingOffset, bottom, cut.Start + RevealCoatingOffset, top, "left reveal");
                Reveal(cut.End - RevealCoatingOffset, top, cut.End - RevealCoatingOffset, bottom, "right reveal");
                Reveal(cut.Start, top - RevealCoatingOffset, cut.End, top - RevealCoatingOffset, "head reveal");
                if (cut.Bottom > PlanGeometry.Epsilon)
                    Reveal(cut.End, bottom + RevealCoatingOffset, cut.Start, bottom + RevealCoatingOffset, "sill reveal");

                void Reveal(double a, double yA, double b, double yB, string label)
                {
                    // Leave the pocket mouth open where its moving panel passes.
                    bool pocketSide = cut.Pocket && (label == "left reveal" && cut.TowardA || label == "right reveal" && !cut.TowardA);
                    double inner = pocketSide ? side * WallOpening.PocketHalf : segment.Shared ? 0 : -normal;
                    var vertices = new[] { World(cut.Point(a, inner) - origin, yA), World(cut.Point(b, inner) - origin, yB),
                        World(cut.Point(b, normal) - origin, yB), World(cut.Point(a, normal) - origin, yA) };
                    var indices = side > 0 ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
                    float length = (float)System.Math.Sqrt((b - a) * (b - a) + (yB - yA) * (yB - yA));
                    AddSurfaceMesh(target, $"{face.Room.Name} {label}", material, vertices, indices,
                        new[] { Vector2.zero, new Vector2(length, 0), new Vector2(length, (float)System.Math.Abs(normal - inner)),
                            new Vector2(0, (float)System.Math.Abs(normal - inner)) });
                }
            }
        }

        void DrawDoorCasing(Transform target, WallOpening cut)
        {
            var section = OpeningCasing.Section(cut.Opening.Casing);
            if (section.Length == 0) return;
            // Exterior walls have an outside face too. A shared wall receives one
            // independently visible casing on each actual room face.
            foreach (int side in new[] { -1, 1 })
            {
                var vertices = new List<Vector3>();
                var indices = new List<int>();
                // A surface slider passes over the casing on its moving side.
                // Retain the chosen profile while reducing only its projection
                // enough to leave a real 1 mm gap under the authored door plane.
                double projectionScale = cut.Opening.Kind == OpeningKind.SurfaceSliding && side == cut.Side
                    ? System.Math.Min(1, System.Math.Max(0, cut.PanelWallClearance - RevealCoatingOffset - .001) / section.Max(point => point.Z)) : 1;
                foreach (var point in section)
                {
                    double normal = side * (PlanGeometry.HalfWall + RevealCoatingOffset + point.Z * projectionScale);
                    vertices.Add(World(cut.Point(cut.Start - point.X, normal), cut.Bottom));
                    vertices.Add(World(cut.Point(cut.Start - point.X, normal), cut.Top + point.X));
                    vertices.Add(World(cut.Point(cut.End + point.X, normal), cut.Top + point.X));
                    vertices.Add(World(cut.Point(cut.End + point.X, normal), cut.Bottom));
                }
                for (int ring = 0; ring < section.Length; ring++)
                {
                    int next = (ring + 1) % section.Length;
                    for (int path = 0; path < 3; path++)
                    {
                        int a = ring * 4 + path, b = next * 4 + path;
                        if (side > 0) indices.AddRange(new[] { a, b, b + 1, a, b + 1, a + 1 });
                        else indices.AddRange(new[] { a, b + 1, b, a, a + 1, b + 1 });
                    }
                }
                var caps = PlanGeometry.Triangulate(section);
                foreach (int index in (side > 0 ? caps.Reverse() : caps)) indices.Add(index * 4);
                foreach (int index in (side > 0 ? caps : caps.Reverse())) indices.Add(index * 4 + 3);
                AddSurfaceMesh(target, $"{cut.Opening.Casing} door casing {(side > 0 ? "front" : "back")}", trim,
                    vertices.ToArray(), indices.ToArray());
            }
        }

        void SweepTrim(Transform parent, Material material, PlanRoom room, IReadOnlyList<PlanWall> walls, int edge, PlanPoint[] inside,
            TrimRun run, double start, double end, TrimSpec spec, PlanPoint origin)
        {
            var section = spec.Section();
            int count = section.Count;
            var vertices = new Vector3[count * 2];
            var indices = new List<int>();
            bool cornerA = start <= PlanGeometry.Epsilon;
            bool cornerB = end >= run.Length - PlanGeometry.Epsilon;
            int previous = (edge + inside.Length - 1) % inside.Length, next = (edge + 1) % inside.Length;
            bool joinA = cornerA && ReachesCorner(previous, true), joinB = cornerB && ReachesCorner(next, false);
            for (int i = 0; i < count; i++)
            {
                double projection = section[i].X * spec.Projection;
                double height = section[i].Z * spec.Height;
                var offset = joinA || joinB ? PlanGeometry.Offset(inside, projection) : null;
                var a = joinA ? offset[edge] : run.A + run.Axis * start + run.Axis.Left * projection;
                var b = joinB ? offset[(edge + 1) % inside.Length] : run.A + run.Axis * end + run.Axis.Left * projection;
                vertices[i] = World(a - origin, height);
                vertices[i + count] = World(b - origin, height);
                int j = (i + 1) % count;
                indices.AddRange(new[] { i, j + count, j, i, i + count, j + count });
            }
            var cap = PlanGeometry.Triangulate(section);
            // Matching profiles meet on the same mitre. A missing neighbour ends square;
            // a different profile meets on that plane with a closed, visible step return.
            if (!joinA || !spec.SameSection(room.Surfaces.Trim(previous))) indices.AddRange(cap);
            if (!joinB || !spec.SameSection(room.Surfaces.Trim(next))) indices.AddRange(cap.Reverse().Select(index => index + count));
            AddSurfaceMesh(parent, $"{room.Name} {spec.Profile} trim {edge + 1}", material, vertices, indices.ToArray());

            bool ReachesCorner(int otherEdge, bool atEnd) =>
                TrimRun.Along(room, otherEdge, room.Surfaces.Trim(otherEdge), walls).Any(other =>
                    atEnd ? other.End >= other.Length - PlanGeometry.Epsilon : other.Start <= PlanGeometry.Epsilon);
        }

        void AddSurfaceMesh(Transform parent, string label, Material material, Vector3[] vertices, int[] indices, Vector2[] uv = null)
        {
            var mesh = new Mesh { name = label, vertices = vertices, triangles = indices };
            mesh.RecalculateNormals();
            if (uv != null)
            {
                mesh.uv = uv;
                mesh.RecalculateTangents();
            }
            meshes.Add(mesh);
            var part = new GameObject(label, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(parent, false);
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (uv != null) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredGeometry : MonoBehaviour
    {
        // Extend the opaque shell below the finished floor, past the recessed
        // wood substrate. Neither the inside outline nor measured height moves.
        const float WallBase = -.012f;
        [SerializeField] Transform floor, plan, near, far, bench;
        [SerializeField] Material[] oak, walnut;
        [SerializeField] Material wall, outline, trim, glass;
        RoomState rendered;
        FloorPlan renderedFloor;
        Transform ceilings;
        bool rectangular;
        internal Color DefaultCeilingColour => wall ? wall.color : Color.white;
        internal bool MeasuredShell { get; set; }
        readonly Dictionary<(double ax, double az, double bx, double bz), (PlanWall wall, Transform group)> wallGroups = new();
        readonly List<Mesh> meshes = new();
        readonly Dictionary<string, FurnitureVisuals.Instance> furniture = new();
        FurnitureVisuals visuals;
        FurnitureVisuals.Instance ghost;
        FurnitureAsset ghostAsset;

        public void Configure(Transform floorRoot, Transform planRoot, Transform nearRoot,
            Transform farRoot, Transform model, Material[] oakMaterials, Material[] walnutMaterials,
            Material wallMaterial, Material planMaterial, Material trimMaterial, Material glassMaterial = null)
        {
            floor = floorRoot;
            plan = planRoot;
            near = nearRoot;
            far = farRoot;
            bench = model;
            oak = oakMaterials;
            walnut = walnutMaterials;
            wall = wallMaterial;
            outline = planMaterial;
            trim = trimMaterial;
            glass = glassMaterial;
        }

        public void Hide()
        {
            if (roomLights.Count != 0)
                foreach (var entry in shellReceivers) entry.renderer.renderingLayerMask = 1u;
            ReleaseLightLayers();
            HideGhost();
            ClearFurniture();
            gameObject.SetActive(false);
            bench.gameObject.SetActive(false);
        }

        public void Show(FloorPlan model, PlanRoom selected)
        {
            gameObject.SetActive(true);
            if (!ceilings)
            {
                ceilings = new GameObject("Flat ceilings").transform;
                ceilings.SetParent(transform, false);
                ceilings.gameObject.SetActive(false);
            }
            var state = selected.Interior;
            UpdateVisibilityFocus(selected);
            bool single = !MeasuredShell && model.Rooms.Count == 1 && model.Openings.Count == 0 &&
                selected.WallGaps.Count == 0 && selected.Shape is RoomShape.Rectangle or RoomShape.Square;
            if (rectangular != single || (single
                ? rendered == null || rendered.Width != state.Width || rendered.Depth != state.Depth ||
                    rendered.Height != state.Height || rendered.DoorOffset != state.DoorOffset || rendered.Finish != state.Finish ||
                    renderedFloor?.Rooms[0].Id != selected.Id || renderedFloor?.Rooms[0].Surfaces != selected.Surfaces
                : renderedFloor != model))
            {
                wallGroups.Clear();
                shellReceivers.Clear();
                Clear(floor);
                Clear(plan);
                Clear(near);
                Clear(far);
                Clear(ceilings);
                ReleaseMeshes();
                ReleaseSurfaceMaterials();
                if (single) Build(state, model);
                else BuildFloor(model);
                foreach (var (segment, group) in wallGroups.Values)
                    foreach (var receiver in group.GetComponentsInChildren<Renderer>(true))
                        shellReceivers.Add((receiver, segment.Faces[0].Room.Id, segment.Shared ? segment.Faces[1].Room.Id : null));
                DrawSurfaces(model, single);
                if (single) TrackSurfaces(floor, 0, selected.Id);
                foreach (var room in model.Rooms)
                {
                    var footprint = single ? room.Inside().Select(point => point - room.Center).ToArray() : room.Inside();
                    var ceiling = room.Surfaces?.Ceiling;
                    var material = ceiling == null ? wall : Coating(SurfaceLibrary.Id(ceiling.Material), ceiling.Colour, ceiling.Sheen, wall);
                    double repeat = ceiling == null ? 2 : SurfaceLibrary.Repeat(ceiling.Material);
                    Prism(ceilings, room.Name + " ceiling", footprint, room.Interior.Height, room.Interior.Height + .06, material,
                        ceiling == null ? null : point => new Vector2((float)(point.X / repeat), (float)(point.Z / repeat)));
                    TrackSurfaces(ceilings, ceilings.childCount - 1, room.Id);
                }
            }
            else if (single && renderedFloor != model)
            {
                // A room move keeps the local fast-path meshes. Rebind their
                // semantic endpoints/face IDs before moving the visual roots.
                var edges = new Transform[4];
                foreach (var entry in wallGroups.Values) edges[entry.wall.Faces[0].Edge] = entry.group;
                wallGroups.Clear();
                foreach (var segment in model.Walls())
                    wallGroups.Add((segment.A.X, segment.A.Z, segment.B.X, segment.B.Z),
                        (segment, edges[segment.Faces[0].Edge]));
            }
            rectangular = single;
            rendered = state;
            renderedFloor = model;
            var offset = single ? World(selected.Center) : Vector3.zero;
            floor.localPosition = plan.localPosition = near.localPosition = far.localPosition = ceilings.localPosition = offset;
            ShowFurniture(model);
        }

        internal void ShowFurniture(FloorPlan model)
        {
            renderedFloor = model;
            bench.gameObject.SetActive(false);
            visuals ??= new FurnitureVisuals(bench, oak[0], walnut[0]);
            var ids = new HashSet<string>();
            foreach (var room in model.Rooms)
            foreach (var item in room.Furnishings)
            {
                ids.Add(item.Id);
                if (!furniture.TryGetValue(item.Id, out var instance) || instance.Asset != item.Asset)
                {
                    instance?.Dispose();
                    furniture[item.Id] = instance = visuals.Create(item.Asset, transform);
                }
                instance.Apply(item);
                PositionFurniture(instance.Root, room, item);
            }
            foreach (string id in furniture.Keys.Where(key => !ids.Contains(key)).ToArray())
            {
                furniture[id].Dispose();
                furniture.Remove(id);
            }
            Physics.SyncTransforms();
            RefreshPracticalLightBudget();
        }

        // Reuse the placed object while Size is open. The committed floor remains
        // authoritative; ShowFurniture restores its pose when the edit is cancelled.
        internal bool PreviewFurnitureSize(PlanRoom room, FurnitureItem candidate)
        {
            if (room == null || candidate?.Asset == null ||
                candidate.Size != null && !candidate.Size.IsValid() ||
                !furniture.TryGetValue(candidate.Id, out var instance) || instance.Asset != candidate.Asset)
                return false;
            instance.Apply(candidate);
            PositionFurniture(instance.Root, room, candidate);
            Physics.SyncTransforms();
            return true;
        }

        public void SetView(RoomView view)
        {
            plan.gameObject.SetActive(view == RoomView.Plan);
            if (ceilings) ceilings.gameObject.SetActive(view == RoomView.Walk);
        }

        internal void SetView(RoomView view, bool cutaway, Vector3 eye, string finishingRoom = null, int? finishingEdge = null)
        {
            SetView(view);
            bool spatial = wallGroups.Count != 0;
            SetActive(near, view != RoomView.Plan && (spatial || view == RoomView.Walk || !cutaway));
            SetActive(far, view != RoomView.Plan);
            var localEye = transform.InverseTransformPoint(eye);
            foreach (var (wall, group) in wallGroups.Values)
            {
                bool finishing = false;
                if (finishingRoom != null)
                    for (int i = 0; i < wall.Faces.Count; i++)
                        if (wall.Faces[i].Room.Id == finishingRoom && (!finishingEdge.HasValue || wall.Faces[i].Edge == finishingEdge.Value))
                            finishing = true;
                bool visible = finishing || !cutaway || view == RoomView.Walk ||
                    WallVisibilityPolicy.Visible(wall, localEye, visibilityFocus, group.gameObject.activeSelf);
                SetActive(group, visible);
            }

            static void SetActive(Transform root, bool on)
            {
                if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            }
        }

        Transform WallGroup(PlanWall segment, bool create = false)
        {
            var key = (segment.A.X, segment.A.Z, segment.B.X, segment.B.Z);
            if (wallGroups.TryGetValue(key, out var match)) return match.group;
            if (!create) return far;
            var group = Group(segment.Shared ? "Partition shell" : "Exterior shell", far);
            wallGroups.Add(key, (segment, group));
            return group;
        }

        // Semantic wall lookup for editing/evidence. Visibility never changes the
        // wall model, its opening identities, furniture, or Walk collision data.
        internal Transform WallVisual(PlanWall segment) => WallGroup(segment);

        internal MeasuredGeometry CreateLevelRenderer(string id)
        {
            var root = Group("House level " + id, transform.parent);
            var renderer = root.gameObject.AddComponent<MeasuredGeometry>();
            renderer.lightOwners = lightOwners;
            var model = Instantiate(bench.gameObject, root, false);
            model.SetActive(false);
            renderer.Configure(Group("Floors", root), Group("Plan linework", root), Group("Near walls", root),
                Group("Far walls", root), model.transform, oak, walnut, wall, outline, trim, glass);
            renderer.MeasuredShell = true;
            return renderer;
        }

        static Transform Group(string name, Transform parent)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            return root;
        }

        internal Transform FurnitureTransform(string id) =>
            id != null && furniture.TryGetValue(id, out var instance) ? instance.Root : null;

        internal bool GhostReady => ghost?.Ready == true;
        internal bool FurnitureReady(string id) => id != null && furniture.TryGetValue(id, out var instance) && instance.Ready;
        internal bool FurnitureFailed(string id) => id != null && furniture.TryGetValue(id, out var instance) && instance.Failed;
        internal bool SelectionBox(string id, bool pending, out Transform root, out Bounds bounds)
        {
            var instance = pending ? ghost : furniture.GetValueOrDefault(id);
            root = instance?.Root;
            bounds = instance?.LocalBounds ?? default;
            return root && root.gameObject.activeInHierarchy;
        }
        internal bool GhostFailed => ghost?.Failed == true;

        internal void ShowGhost(PlanRoom room, FurnitureItem item)
        {
            if (ghostAsset != item.Asset || ghost == null)
            {
                HideGhost();
                visuals ??= new FurnitureVisuals(bench, oak[0], walnut[0]);
                ghostAsset = item.Asset;
                ghost = visuals.Create(item.Asset, transform, isPreview: true);
                ghost.Root.name = "Furniture preview";
            }
            ghost.Apply(item);
            PositionFurniture(ghost.Root, room, item);
        }

        internal bool HitGhost(Ray ray)
        {
            if (ghost == null || !ghost.Root.gameObject.activeInHierarchy) return false;
            Physics.SyncTransforms();
            return ghost.Root.GetComponent<BoxCollider>().Raycast(ray, out _, 180);
        }

        internal void HideGhost()
        {
            ghost?.Dispose();
            ghost = null;
            ghostAsset = null;
        }

        void ClearFurniture()
        {
            foreach (var instance in furniture.Values) instance.Dispose();
            furniture.Clear();
        }

        internal static void PositionFurniture(Transform model, PlanRoom room, FurnitureItem item)
        {
            if (!model) return;
            model.gameObject.SetActive(true);
            model.SetLocalPositionAndRotation(World(room.Center + item.Center, item.Elevation),
                Quaternion.Euler(0, (float)item.Yaw, 0));
        }

        void OnDestroy()
        {
            ReleaseLightLayers();
            HideGhost();
            ClearFurniture();
            ReleaseMeshes();
            ReleaseSurfaceMaterials();
        }

        void ReleaseMeshes()
        {
            foreach (var mesh in meshes) Destroy(mesh);
            meshes.Clear();
            ReleaseBoardMaterials();
        }

        void BuildFloor(FloorPlan model)
        {
            foreach (var room in model.Rooms)
            {
                var inside = room.Inside();
                int first = floor.childCount;
                DrawFloor(room, inside, room.Center, room.Name + " floor");
                TrackSurfaces(floor, first, room.Id);
            }
            foreach (var segment in model.Walls())
            {
                if (segment.Removed) continue;
                var axis = segment.Axis;
                var cuts = segment.Cuts.OrderBy(cut => cut.Start).ToArray();
                var target = WallGroup(segment, create: true);
                double high = segment.Height;
                var first = segment.Faces[0];
                var inside = first.Room.Inside();
                var outside = segment.Shared ? segment.Faces[1].Room.Inside() :
                    PlanGeometry.Offset(first.Room.Reference(), -PlanGeometry.HalfWall);
                var other = segment.Shared ? segment.Faces[1] : first;
                var insideReference = first.Room.Reference();
                var outsideReference = other.Room.Reference();

                double previous = 0;
                foreach (var cut in cuts)
                {
                    Solid(previous, cut.Start);
                    bool window = cut.Opening.Kind == OpeningKind.Window;
                    bool styled = !string.IsNullOrEmpty(cut.Opening.VisualStyleId) &&
                        OpeningStyleVisuals.Supports(cut.Opening.Kind, cut.Opening.VisualStyleId);
                    var casingMaterial = window ? Coating("paint", "EAE9E2", FinishSheen.Satin, trim) : trim;
                    if (cut.Bottom > PlanGeometry.Epsilon)
                        Prism(target, "Below window", Band(cut.Start, cut.End), WallBase, cut.Bottom, wall);
                    Prism(target, window ? "Window header" : "Doorway header", Band(cut.Start, cut.End), cut.Top, high, wall);
                    double jamb = cut.Legacy ? .018 : .035;
                    if (window)
                    {
                        Jamb(cut.Start - jamb, cut.Start, false);
                        Jamb(cut.End, cut.End + jamb, false);
                    }
                    else DrawDoorCasing(target, cut);
                    if (!window)
                    {
                        // A doorway sill occupies the measured wall band, not the inside floor.
                        // Keep it with that wall so an exterior sill cannot look like an overhanging
                        // plank when the foreground wall is cut away. It remains visible in Walk.
                        Prism(target, "Doorway sill", Band(cut.Start, cut.End), -.12, 0, trim);
                    }

                    void Jamb(double from, double to, bool pocketLip)
                    {
                        string name = window ? "Window jamb" : "Doorway jamb";
                        if (pocketLip)
                        {
                            Prism(target, name, cut.Band(from, to, -.068, -WallOpening.PocketHalf), cut.Bottom, cut.Top, trim);
                            Prism(target, name, cut.Band(from, to, WallOpening.PocketHalf, .068), cut.Bottom, cut.Top, trim);
                        }
                        else Prism(target, name, cut.Band(from, to, -.068, .068), cut.Bottom, cut.Top, casingMaterial);
                    }
                    if (window)
                    {
                        if (cut.Bottom > PlanGeometry.Epsilon)
                            Prism(target, "Window sill", cut.Band(cut.Start, cut.End, -.073, .073),
                                System.Math.Max(0, cut.Bottom - .018), cut.Bottom, casingMaterial);
                        if (styled)
                        {
                            var pose = StyledOpeningRoot(target, cut, cut.Point(cut.Start), cut.Wall.Axis, cut.Bottom);
                            OpeningStyleVisuals.BuildWindow(pose, cut.Opening.VisualStyleId,
                                (float)cut.Opening.Width, (float)cut.Opening.Height, casingMaterial, glass ? glass : trim);
                        }
                        else
                        {
                            Prism(target, "Window glazing", cut.Band(cut.Start, cut.End, -.014, .014),
                                cut.Bottom, cut.Top, glass ? glass : trim);
                            Prism(target, "Window top rail", cut.Band(cut.Start, cut.End, -.032, .032),
                                cut.Top - .032, cut.Top, casingMaterial);
                            int panes = Mathf.CeilToInt((float)(cut.End - cut.Start) / .95f);
                            for (int pane = 1; pane < panes; pane++)
                            {
                                double joint = cut.Start + (cut.End - cut.Start) * pane / panes;
                                Prism(target, "Window mullion", cut.Band(joint - .016, joint + .016, -.032, .032),
                                    cut.Bottom, cut.Top, casingMaterial);
                            }
                        }
                        Prism(plan, "Plan window", cut.Band(cut.Start, cut.End, -.041, .041),
                            .002, .022, glass ? glass : trim);
                    }
                    if (!cut.Legacy && window)
                        Prism(target, "Opening head frame", cut.Band(cut.Start - jamb, cut.End + jamb, -.067, .067),
                            cut.Top, cut.Top + .024, casingMaterial);
                    if (!cut.Pocket)
                        foreach (var panel in cut.Panels())
                        {
                            if (styled) StyledDoorPanel(target, cut, panel);
                            else Prism(target, "Open door panel", (PlanPoint[])panel.Clone(), .012, cut.Top - .018, trim);
                            Prism(plan, "Plan door panel", panel, .002, .024, trim);
                        }
                    previous = cut.End;
                }
                Solid(previous, segment.Length);

                void Solid(double from, double to)
                {
                    if (to - from <= PlanGeometry.Epsilon) return;
                    Prism(plan, "Plan wall", Band(from, to), .001, .018, outline);
                    double start = from;
                    foreach (var pocket in cuts.Where(cut => cut.Pocket && cut.TravelStart >= from - PlanGeometry.Epsilon &&
                        cut.TravelEnd <= to + PlanGeometry.Epsilon).OrderBy(cut => cut.TravelStart))
                    {
                        FullWall(start, pocket.TravelStart);
                        var (a, b) = (pocket.TravelStart, pocket.TravelEnd);
                        Prism(target, "Pocket wall skin", pocket.Band(a, b, -PlanGeometry.HalfWall, -WallOpening.PocketHalf),
                            WallBase, pocket.Top, wall);
                        Prism(target, "Pocket wall skin", pocket.Band(a, b, WallOpening.PocketHalf, PlanGeometry.HalfWall),
                            WallBase, pocket.Top, wall);
                        if (!string.IsNullOrEmpty(pocket.Opening.VisualStyleId) &&
                            OpeningStyleVisuals.Supports(pocket.Opening.Kind, pocket.Opening.VisualStyleId))
                            StyledDoorPanel(target, pocket, pocket.Panels().Single());
                        else Prism(target, "Pocket door panel", pocket.Panels().Single(), .012, pocket.Top - .018, trim);
                        Prism(target, "Pocket header", Band(a, b), pocket.Top, high, wall);
                        start = b;
                    }
                    FullWall(start, to);
                }

                void FullWall(double from, double to)
                {
                    if (to - from > PlanGeometry.Epsilon)
                        Prism(target, segment.Shared ? "Shared wall" : "Exterior wall", Band(from, to), WallBase, high, wall);
                }

                PlanPoint[] Band(double start, double end)
                {
                    var low = segment.A + axis * start;
                    var top = segment.A + axis * end;
                    var normal = axis.Left * PlanGeometry.HalfWall;
                    return new[]
                    {
                        FacePoint(low, outsideReference, outside, other.Edge, normal * -1),
                        FacePoint(top, outsideReference, outside, other.Edge, normal * -1),
                        FacePoint(top, insideReference, inside, first.Edge, normal),
                        FacePoint(low, insideReference, inside, first.Edge, normal)
                    };
                }
            }
        }

        // The existing panel footprints already contain the full-open swing,
        // handedness and pocket/surface travel pose. Derive a local leaf frame
        // from that rectangle, rather than inventing another motion convention.
        void StyledDoorPanel(Transform target, WallOpening cut, PlanPoint[] panel)
        {
            var first = panel[1] - panel[0];
            var second = panel[3] - panel[0];
            bool alongFirst = first.Length >= second.Length;
            var length = alongFirst ? first : second;
            var cross = alongFirst ? second : first;
            var origin = panel[0] + cross * .5;
            var pose = StyledOpeningRoot(target, cut, origin, length * (1 / length.Length), .012);
            OpeningStyleVisuals.BuildDoorLeaf(pose, cut.Opening.VisualStyleId, (float)length.Length,
                (float)(cut.Top - .030), (float)cross.Length, trim, glass ? glass : trim);
        }

        static Transform StyledOpeningRoot(Transform target, WallOpening cut, PlanPoint origin, PlanPoint axis, double bottom)
        {
            var pose = Group("Opening style pose " + cut.Opening.Id, target);
            // +X follows the measured width, +Y is up, +Z is the axis' left
            // normal. The parent wall group carries cutaway/level transforms.
            pose.SetLocalPositionAndRotation(World(origin, bottom), Quaternion.LookRotation(World(axis.Left), Vector3.up));
            return pose;
        }

        static PlanPoint FacePoint(PlanPoint point, PlanPoint[] reference, PlanPoint[] side, int a, PlanPoint normal)
        {
            int b = (a + 1) % side.Length;
            if ((point - reference[a]).Length < PlanGeometry.Epsilon) return side[a];
            if ((point - reference[b]).Length < PlanGeometry.Epsilon) return side[b];
            return point + normal;
        }

        void Prism(Transform parent, string name, PlanPoint[] footprint, double bottom, double top, Material material,
            System.Func<PlanPoint, Vector2> topUv = null, double? sideTop = null)
        {
            if (PlanGeometry.Area(footprint) < 0) System.Array.Reverse(footprint);
            int count = footprint.Length;
            var vertices = footprint.Select(point => World(point, top))
                .Concat(footprint.Select(point => World(point, bottom))).ToList();
            var fill = PlanGeometry.Triangulate(footprint);
            var triangles = fill.Reverse().Concat(fill.Select(i => i + count)).ToList();
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                int start = vertices.Count;
                vertices.AddRange(new[] { World(footprint[i], sideTop ?? top), World(footprint[j], sideTop ?? top),
                    vertices[j + count], vertices[i + count] });
                triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            if (topUv != null)
            {
                var surface = footprint.Select(topUv).ToList();
                var uv = surface.Concat(surface).ToList();
                for (int i = 0; i < count; i++)
                {
                    float length = (float)(footprint[(i + 1) % count] - footprint[i]).Length;
                    float height = (float)((sideTop ?? top) - bottom);
                    uv.AddRange(new[] { new Vector2(0, height), new Vector2(length, height),
                        new Vector2(length, 0), Vector2.zero });
                }
                mesh.SetUVs(0, uv);
                mesh.RecalculateTangents();
            }
            meshes.Add(mesh);
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(parent, false);
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        internal static Vector3 World(PlanPoint point, double y = 0) => new((float)point.X, (float)y, (float)point.Z);

        void Build(RoomState state, FloorPlan model)
        {
            float w = (float)state.Width, d = (float)state.Depth, h = (float)state.Height;
            float x = w * .5f, z = d * .5f, t = (float)RoomState.WallThickness;
            var finish = state.Finish == FloorFinish.Walnut ? walnut : oak;
            Block(floor, "Clear inside slab", new(0, -.08f, 0), new(w, .12f, d), finish[0]);
            // Keep this path's floor vertices and room-centred origins unchanged.
            // Only its architectural parents become independent wall segments.
            var edges = new Transform[4];
            foreach (var segment in model.Walls()) edges[segment.Faces[0].Edge] = WallGroup(segment, create: true);
            float mid = (h + WallBase) / 2, span = h - WallBase;
            Block(edges[2], "North wall", new(0, mid, z + t / 2), new(w + 2 * t, span, t), wall);
            Block(edges[3], "West wall", new(-x - t / 2, mid, 0), new(t, span, d), wall);
            Block(edges[1], "East wall", new(x + t / 2, mid, 0), new(t, span, d), wall);
            Block(plan, "North outline", new(0, .009f, z + t / 2), new(w + 2 * t, .018f, t), outline);
            Block(plan, "West outline", new(-x - t / 2, .009f, 0), new(t, .018f, d), outline);
            Block(plan, "East outline", new(x + t / 2, .009f, 0), new(t, .018f, d), outline);
            if (state.DoorOffset is double offset)
            {
                float left = -x + (float)offset;
                float right = left + (float)RoomState.DoorWidth;
                float openingHeight = (float)RoomState.DoorHeight;
                SouthSegment(edges[0], -x - t, left, h, z, t);
                SouthSegment(edges[0], right, x + t, h, z, t);
                Block(edges[0], "Doorway header", new((left + right) / 2, (h + openingHeight) / 2, -z - t / 2),
                    new(right - left, h - openingHeight, t), wall);
                Block(edges[0], "West jamb", new(left - .018f, openingHeight / 2, -z - t / 2),
                    new(.036f, openingHeight, t + .012f), trim);
                Block(edges[0], "East jamb", new(right + .018f, openingHeight / 2, -z - t / 2),
                    new(.036f, openingHeight, t + .012f), trim);
            }
            else SouthSegment(edges[0], -x - t, x + t, h, z, t);
        }

        void SouthSegment(Transform target, float from, float to, float height, float z, float thickness)
        {
            float center = (from + to) / 2;
            Block(target, "South wall", new(center, (height + WallBase) / 2, -z - thickness / 2),
                new(to - from, height - WallBase, thickness), wall);
            Block(plan, "South outline", new(center, .009f, -z - thickness / 2), new(to - from, .018f, thickness), outline);
        }

        static void Clear(Transform parent)
        {
            for (int index = parent.childCount - 1; index >= 0; index--)
            {
                var child = parent.GetChild(index);
                child.gameObject.SetActive(false);
                child.SetParent(null);
                Destroy(child.gameObject);
            }
        }

        static void Block(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = size;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
            var collider = part.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
        }
    }
}

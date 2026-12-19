using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public readonly struct DraftEdge
    {
        [JsonProperty(Required = Required.Always)] public int A { get; }
        [JsonProperty(Required = Required.Always)] public int B { get; }
        [JsonConstructor]
        public DraftEdge(int a, int b) => (A, B) = (a, b);
    }

    // A draft wall is addressed by index. Saved walls are fixed for the lifetime
    // of the draft, so retain their exact span without serializing room faces.
    public readonly struct DraftAnchor
    {
        [JsonProperty(Required = Required.Always)] public int Node { get; }
        [JsonProperty(Required = Required.Always)] public int Wall { get; }
        public PlanPoint Start { get; }
        public PlanPoint End { get; }
        [JsonConstructor]
        public DraftAnchor(int node, int wall, PlanPoint start = default, PlanPoint end = default) =>
            (Node, Wall, Start, End) = (node, wall, start, end);

        public (PlanPoint a, PlanPoint b) Span(RoomDraft draft) =>
            Wall < 0 ? (Start, End) : draft.Span(Wall);
    }

    public sealed class RoomDraft
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; }
        [JsonProperty(Required = Required.Always)] public string Name { get; }
        [JsonProperty(Required = Required.Always)] public RoomShape Shape { get; }
        [JsonProperty(Required = Required.Always)] public IReadOnlyList<PlanPoint> Corners { get; }
        [JsonProperty] public PlanRoom Proposed { get; }
        [JsonProperty] public IReadOnlyList<DraftEdge> Edges { get; }
        [JsonProperty] public IReadOnlyList<DraftAnchor> Anchors { get; }
        [JsonIgnore] public bool ExplicitEdges { get; }

        public bool ShouldSerializeEdges() => ExplicitEdges;
        public bool ShouldSerializeAnchors() => Anchors.Count > 0;
        public (PlanPoint a, PlanPoint b) Span(int edge) => (Corners[Edges[edge].A], Corners[Edges[edge].B]);

        [JsonConstructor]
        public RoomDraft(string id, string name, RoomShape shape, IReadOnlyList<PlanPoint> corners, PlanRoom proposed,
            IReadOnlyList<DraftEdge> edges = null, IReadOnlyList<DraftAnchor> anchors = null)
        {
            Id = id;
            Name = name;
            Shape = shape;
            Corners = corners == null ? null : Array.AsReadOnly(corners.ToArray());
            Proposed = proposed;
            ExplicitEdges = edges != null;
            // Legacy drafts stored an open chain in insertion order.
            Edges = Array.AsReadOnly(edges?.ToArray() ?? Enumerable.Range(1, Math.Max(0, (corners?.Count ?? 0) - 1))
                .Select(i => new DraftEdge(i - 1, i)).ToArray());
            Anchors = Array.AsReadOnly(anchors?.ToArray() ?? Array.Empty<DraftAnchor>());
        }

        public RoomDraft WithCorners(IEnumerable<PlanPoint> corners) => new(Id, Name, Shape, corners.ToArray(), null);
        public RoomDraft WithRoom(PlanRoom room) => new(Id, Name, Shape, Corners, room, ExplicitEdges ? Edges : null, Anchors);

        public bool IsValid() => !string.IsNullOrWhiteSpace(Id) && Id.Length <= 40 &&
            !string.IsNullOrWhiteSpace(Name) && Name.Length <= 32 && Enum.IsDefined(typeof(RoomShape), Shape) &&
            Corners != null && Corners.Count <= PlanGeometry.MaxCorners && Corners.All(p => p.IsValid) &&
            (Shape == RoomShape.Drawn || Corners.Count == 0) &&
            (ExplicitEdges ? Shape == RoomShape.Drawn && WallDrawing.ValidConnections(this, out _) : Anchors.Count == 0) &&
            (Proposed == null || (Proposed.Id == Id && Proposed.Name == Name &&
                Proposed.Shape == Shape && Proposed.Validate() == null));
    }
}

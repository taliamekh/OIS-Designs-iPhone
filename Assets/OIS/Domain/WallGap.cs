using System;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    // Fractional spans on stable ordered room edges. The closed room polygon
    // remains the floor/containment footprint when an architectural wall is absent.
    public sealed class WallGap
    {
        [JsonProperty(Required = Required.Always)] public int Edge { get; }
        [JsonProperty(Required = Required.Always)] public double Start { get; }
        [JsonProperty(Required = Required.Always)] public double End { get; }
        [JsonConstructor]
        public WallGap(int edge, double start, double end) => (Edge, Start, End) = (edge, start, end);
        internal bool IsValid(int count) => Edge >= 0 && Edge < count && double.IsFinite(Start) &&
            double.IsFinite(End) && Start >= 0 && End <= 1 && End - Start > 1e-7;
    }
}

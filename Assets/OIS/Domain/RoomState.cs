using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Ois.Rooms
{
    public enum FloorFinish { WhiteOak, Walnut, Maple, Herringbone, Bamboo, Slate, Marble, Terrazzo, Concrete, Carpet,
        OakParquet, Ash, Cork, Travertine, Limestone, Sandstone, Granite, Basalt, Terracotta, Saltillo,
        CementTile, HexTile, PennyTile, BasketweaveTile, Mosaic, Rubber, Linoleum, Sisal, Jute, Tatami }

    public sealed class RoomState
    {
        public const string BenchRevision = "ois.bench@1";
        public const double DoorWidth = .90, DoorHeight = 2.10, WallThickness = .12;
        public const double BenchWidth = 1.00, BenchDepth = .46, BenchHeight = .521;
        public const double MinimumSpan = .5, MaximumSpan = 30;
        public const double MinimumHeight = 2.2, MaximumHeight = 5;

        [JsonProperty(Required = Required.Always)] public double Width { get; }
        [JsonProperty(Required = Required.Always)] public double Depth { get; }
        [JsonProperty(Required = Required.Always)] public double Height { get; }
        [JsonProperty] public double? DoorOffset { get; }
        [JsonProperty] public string ModelRevision { get; }
        [JsonProperty(Required = Required.Always)] public double BenchX { get; }
        [JsonProperty(Required = Required.Always)] public double BenchZ { get; }
        [JsonProperty(Required = Required.Always)] public double BenchYaw { get; }
        [JsonProperty(Required = Required.Always)] public FloorFinish Finish { get; }

        [JsonIgnore] public bool HasBench => ModelRevision != null;
        [JsonIgnore] public double? FarDoorOffset => Width - DoorOffset - DoorWidth;

        [JsonConstructor]
        public RoomState(double width, double depth, double height, double? doorOffset = null,
            string modelRevision = null, double benchX = 0, double benchZ = 0, double benchYaw = 0,
            FloorFinish finish = FloorFinish.WhiteOak)
        {
            Width = width;
            Depth = depth;
            Height = height;
            DoorOffset = doorOffset;
            ModelRevision = modelRevision;
            BenchX = benchX;
            BenchZ = benchZ;
            BenchYaw = benchYaw;
            Finish = finish;
        }

        // Clear spans are measured between the inside wall faces; the floor is centered at X/Z = 0.
        public RoomState Resize(double width, double depth, double height) =>
            new(width, depth, height, DoorOffset, ModelRevision, BenchX, BenchZ, BenchYaw, Finish);

        public RoomState WithDoor(double? offset) =>
            new(Width, Depth, Height, offset, ModelRevision, BenchX, BenchZ, BenchYaw, Finish);

        internal RoomState WithoutBench() => new(Width, Depth, Height, DoorOffset, finish: Finish);

        public RoomState WithFinish(FloorFinish finish) =>
            new(Width, Depth, Height, DoorOffset, ModelRevision, BenchX, BenchZ, BenchYaw, finish);

        public RoomState WithBench(double x, double z, double yaw)
        {
            yaw = ((yaw % 360) + 360) % 360;
            var (limitX, limitZ) = BenchLimits(yaw);
            return new(Width, Depth, Height, DoorOffset, BenchRevision,
                Math.Clamp(x, -Math.Max(0, limitX), Math.Max(0, limitX)),
                Math.Clamp(z, -Math.Max(0, limitZ), Math.Max(0, limitZ)), yaw, Finish);
        }

        public (double x, double z) BenchLimits(double yaw)
        {
            double angle = yaw * Math.PI / 180;
            double cosine = Math.Abs(Math.Cos(angle)), sine = Math.Abs(Math.Sin(angle));
            return (Width * .5 - (cosine * BenchWidth + sine * BenchDepth) * .5 - .02,
                Depth * .5 - (sine * BenchWidth + cosine * BenchDepth) * .5 - .02);
        }

        public bool SameAs(RoomState other) =>
            Width == other.Width && Depth == other.Depth && Height == other.Height &&
            DoorOffset == other.DoorOffset && ModelRevision == other.ModelRevision &&
            BenchX == other.BenchX && BenchZ == other.BenchZ && BenchYaw == other.BenchYaw && Finish == other.Finish;

        public string Validate()
        {
            if (!InRange(Width, MinimumSpan, MaximumSpan) || !InRange(Depth, MinimumSpan, MaximumSpan))
                return FormattableString.Invariant($"Width and depth must be between {MinimumSpan:0.##} and {MaximumSpan:0.##} m.");
            if (!InRange(Height, MinimumHeight, MaximumHeight))
                return "Ceiling height must be between 2.2 and 5 m.";
            if (DoorOffset is double offset && !InRange(offset, .10, Width - DoorWidth - .10 + 1e-9))
                return "Leave at least 10 cm on each side of the doorway.";
            if (!Enum.IsDefined(typeof(FloorFinish), Finish)) return "The floor finish could not be loaded.";
            if (HasBench)
            {
                if (ModelRevision != BenchRevision) return "The saved bench revision is unavailable.";
                if (!InRange(BenchYaw, 0, 360)) return "The saved bench rotation is invalid.";
                var (limitX, limitZ) = BenchLimits(BenchYaw);
                if (!InRange(BenchX, -limitX - 1e-6, limitX + 1e-6) ||
                    !InRange(BenchZ, -limitZ - 1e-6, limitZ + 1e-6))
                    return "The bench needs more space. Move it before shrinking the room.";
            }
            else if (BenchX != 0 || BenchZ != 0 || BenchYaw != 0)
                return "A saved furniture position is missing its model.";
            return null;
        }

        static bool InRange(double value, double min, double max) => value >= min && value <= max;
    }

    public sealed class RoomHistory : ProjectHistory<RoomState>
    {
        public RoomHistory(RoomState current, IEnumerable<RoomState> previous = null, IEnumerable<RoomState> next = null)
            : base(current, previous, next) { }

        protected override string Validate(RoomState state) => state.Validate();
        protected override bool Same(RoomState first, RoomState second) => first.SameAs(second);
    }

    public sealed class FloorHistory : ProjectHistory<FloorPlan>
    {
        public FloorHistory(FloorPlan current, IEnumerable<FloorPlan> previous = null, IEnumerable<FloorPlan> next = null)
            : base(current, previous, next) { }

        public static FloorHistory FromMeasured(RoomHistory history) => new(FloorPlan.FromMeasured(history.Current),
            history.UndoEntries.Select(FloorPlan.FromMeasured), history.RedoEntries.Select(FloorPlan.FromMeasured));

        protected override string Validate(FloorPlan state) => state.Validate();
        protected override bool Same(FloorPlan first, FloorPlan second) => ReferenceEquals(first, second);
    }

    public abstract class ProjectHistory<T> where T : class
    {
        public const int Limit = 24;
        readonly List<T> undo;
        readonly List<T> redo;

        public T Current { get; private set; }
        public IReadOnlyList<T> UndoEntries => undo;
        public IReadOnlyList<T> RedoEntries => redo;

        protected ProjectHistory(T current, IEnumerable<T> previous, IEnumerable<T> next)
        {
            Current = current ?? throw new ArgumentNullException(nameof(current));
            undo = previous?.ToList() ?? new();
            redo = next?.ToList() ?? new();
        }

        protected abstract string Validate(T state);
        protected abstract bool Same(T first, T second);

        public bool Apply(T next, out string error)
        {
            error = Validate(next);
            if (error != null || Same(Current, next)) return false;
            Push(undo, Current);
            redo.Clear();
            Current = next;
            return true;
        }

        public bool Undo() => Restore(undo, redo);
        public bool Redo() => Restore(redo, undo);

        bool Restore(List<T> source, List<T> destination)
        {
            if (source.Count == 0) return false;
            Push(destination, Current);
            Current = source[^1];
            source.RemoveAt(source.Count - 1);
            return true;
        }

        static void Push(List<T> history, T value)
        {
            if (history.Count >= Limit) history.RemoveAt(0);
            history.Add(value);
        }
    }
}

using System;
using System.Collections.Generic;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    // Presentation presets only. Core copies these defaults into its existing
    // placement draft; choosing a card never creates or mutates a saved opening.
    public sealed class OpeningPaletteChoice
    {
        public OpeningKind Kind { get; }
        public string StyleId { get; }
        public string Title { get; }
        public double DefaultWidth { get; }
        public double DefaultHeight { get; }
        public double DefaultSill { get; }
        public OpeningPaletteChoice(OpeningKind kind, string styleId, string title, double defaultWidth,
            double defaultHeight, double defaultSill = 0)
        {
            var opening = new PlanOpening("palette", "room", 0, null, 0, kind, 0,
                defaultWidth, defaultHeight, defaultSill, true, true, visualStyleId: styleId);
            if (opening.CheckData() != null) throw new ArgumentException(opening.CheckData());
            Kind = kind; StyleId = styleId; Title = title ?? "";
            DefaultWidth = defaultWidth; DefaultHeight = defaultHeight; DefaultSill = defaultSill;
        }
    }

    public static class OpeningPalettePresets
    {
        public static IReadOnlyList<OpeningPaletteChoice> AllWindows { get; } = Array.AsReadOnly(new[]
        {
            new OpeningPaletteChoice(OpeningKind.Window, OpeningStyleVisuals.FixedWindow, "Slim fixed", 1.20, 1.05, .90),
            new OpeningPaletteChoice(OpeningKind.Window, OpeningStyleVisuals.CasementWindow, "Casement", 1.20, 1.05, .90),
            new OpeningPaletteChoice(OpeningKind.Window, OpeningStyleVisuals.SlidingWindow, "Sliding", 1.50, 1.05, .90),
            new OpeningPaletteChoice(OpeningKind.Window, OpeningStyleVisuals.GridWindow, "Grid", 1.20, 1.20, .80)
        });
        public static IReadOnlyList<OpeningPaletteChoice> AllDoors { get; } = Array.AsReadOnly(new[]
        {
            new OpeningPaletteChoice(OpeningKind.SingleSwing, OpeningStyleVisuals.PlainDoor, "Flush", .90, 2.10),
            new OpeningPaletteChoice(OpeningKind.SingleSwing, OpeningStyleVisuals.PanelDoor, "Panelled", .90, 2.10),
            new OpeningPaletteChoice(OpeningKind.SingleSwing, OpeningStyleVisuals.GlazedDoor, "Glazed", .90, 2.10),
            new OpeningPaletteChoice(OpeningKind.DoubleSwing, OpeningStyleVisuals.PanelDoor, "Double", 1.60, 2.10),
            new OpeningPaletteChoice(OpeningKind.SurfaceSliding, OpeningStyleVisuals.PlainDoor, "Sliding", .90, 2.10),
            new OpeningPaletteChoice(OpeningKind.PocketSliding, OpeningStyleVisuals.PlainDoor, "Pocket", .90, 2.10),
            new OpeningPaletteChoice(OpeningKind.Doorway, null, "Doorway", .90, 2.10)
        });
        static readonly Dictionary<OpeningKind, IReadOnlyList<OpeningPaletteChoice>> ByKind = new();
        public static IReadOnlyList<OpeningPaletteChoice> ForKind(OpeningKind kind)
        {
            if (kind == OpeningKind.Window) return AllWindows;
            if (ByKind.TryGetValue(kind, out var cached)) return cached;
            var values = new List<OpeningPaletteChoice>();
            foreach (var style in OpeningStyleVisuals.StylesFor(kind))
                values.Add(new OpeningPaletteChoice(kind, style.Id, style.Name, kind == OpeningKind.DoubleSwing ? 1.60 : .90, 2.10));
            if (kind == OpeningKind.Doorway) values.Add(AllDoors[AllDoors.Count - 1]);
            cached = values.AsReadOnly(); ByKind.Add(kind, cached); return cached;
        }
    }
}

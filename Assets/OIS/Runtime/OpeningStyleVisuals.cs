using System;
using System.Collections.Generic;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview
{
    public sealed class OpeningVisualStyle
    {
        public string Id { get; }
        public string Name { get; }
        public bool Window { get; }
        internal OpeningVisualStyle(string id, string name, bool window) => (Id, Name, Window) = (id, name, window);
    }

    // Geometry only: the caller owns wall pose, motion, casing, history and cuts.
    // A posed opening/leaf root has x=0..width, y=0..height, +Z depth.
    public static class OpeningStyleVisuals
    {
        public const string FixedWindow = "window.fixed", CasementWindow = "window.casement", SlidingWindow = "window.sliding", GridWindow = "window.grid";
        public const string PlainDoor = "door.plain", PanelDoor = "door.panel", GlazedDoor = "door.glazed";
        static readonly IReadOnlyList<OpeningVisualStyle> Windows = Array.AsReadOnly(new[]
        {
            new OpeningVisualStyle(FixedWindow, "Slim fixed", true),
            new OpeningVisualStyle(CasementWindow, "Casement", true),
            new OpeningVisualStyle(SlidingWindow, "Sliding", true),
            new OpeningVisualStyle(GridWindow, "Grid", true)
        });
        static readonly IReadOnlyList<OpeningVisualStyle> Doors = Array.AsReadOnly(new[]
        {
            new OpeningVisualStyle(PlainDoor, "Plain", false),
            new OpeningVisualStyle(PanelDoor, "Panel", false),
            new OpeningVisualStyle(GlazedDoor, "Glazed", false)
        });
        static readonly IReadOnlyList<OpeningVisualStyle> NoStyles = Array.Empty<OpeningVisualStyle>();

        public static IReadOnlyList<OpeningVisualStyle> StylesFor(OpeningKind kind) => kind switch
        {
            OpeningKind.Window => Windows,
            OpeningKind.SingleSwing or OpeningKind.DoubleSwing or OpeningKind.SurfaceSliding or OpeningKind.PocketSliding => Doors,
            _ => NoStyles
        };

        public static bool Supports(OpeningKind kind, string styleId)
        {
            // Missing IDs deliberately keep the existing saved appearance.
            if (string.IsNullOrEmpty(styleId)) return Enum.IsDefined(typeof(OpeningKind), kind);
            foreach (var style in StylesFor(kind)) if (style.Id == styleId) return true;
            return false;
        }

        public static Transform BuildWindow(Transform posedRoot, string styleId, float width, float height,
            Material frame, Material glass)
        {
            if (string.IsNullOrEmpty(styleId)) return null;
            Require(posedRoot, styleId, width, height, .064f, true);
            var root = Child(posedRoot, "Opening style " + styleId);
            float rail = Mathf.Min(styleId == FixedWindow ? .020f : .032f, Mathf.Min(width, height) * .12f);
            Border(root, "Outer frame", 0, 0, width, height, 0, .064f, rail, frame);
            float x = rail, y = rail, w = width - rail * 2, h = height - rail * 2;
            if (styleId == FixedWindow)
                Box(root, "Fixed glazing", new(x+w/2, y+h/2, 0), new(w, h, .012f), glass ? glass : frame);
            else if (styleId == CasementWindow)
            {
                // Two independent closed sashes with perimeter seals and hinge
                // hardware; no false wall/window motion is introduced by styling.
                float gap = Mathf.Min(.008f, w * .04f), sash = Mathf.Min(.026f, w * .08f);
                float half = (w-gap)/2;
                for (int i = 0; i < 2; i++)
                {
                    float left = x+i*(half+gap);
                    var leaf = Child(root, i == 0 ? "Left casement sash" : "Right casement sash");
                    Border(leaf, "Sash", left, y, half, h, .006f, .042f, sash, frame);
                    Box(leaf, "Casement glazing", new(left+half/2, y+h/2, .006f),
                        new(half-sash*2, h-sash*2, .01f), glass ? glass : frame);
                    float hingeX = i == 0 ? left+sash/2 : left+half-sash/2;
                    foreach (float fraction in new[] { .22f, .78f })
                        Box(leaf, "Casement hinge", new(hingeX, y+h*fraction, .023f),
                            new(sash*.7f, Mathf.Min(.06f, h*.12f), .018f), frame);
                    float handleX = i == 0 ? left+half-sash/2 : left+sash/2;
                    Box(leaf, "Casement handle", new(handleX, y+h*.5f, .032f),
                        new(sash*.5f, Mathf.Min(.09f, h*.2f), .014f), frame);
                }
            }
            else if (styleId == GridWindow)
            {
                float mullion = Mathf.Min(.022f, Mathf.Min(w, h) * .06f);
                // Each cell is a real aperture between narrow, full-depth bars.
                // No opaque backing slab is hidden behind the glazing.
                const int columns = 3, rows = 2;
                float cellWidth = (w - mullion * (columns - 1)) / columns;
                float cellHeight = (h - mullion * (rows - 1)) / rows;
                for (int column = 0; column < columns; column++)
                for (int row = 0; row < rows; row++)
                    Box(root, "Grid glazing", new(x + column * (cellWidth + mullion) + cellWidth / 2,
                        y + row * (cellHeight + mullion) + cellHeight / 2, 0), new(cellWidth, cellHeight, .01f), glass ? glass : frame);
                for (int column = 1; column < columns; column++)
                    Box(root, "Grid vertical mullion", new(x + column * cellWidth + (column - .5f) * mullion, y + h / 2, 0),
                        new(mullion, h, .048f), frame);
                Box(root, "Grid horizontal mullion", new(x + w / 2, y + h / 2, 0), new(w, mullion, .048f), frame);
            }
            else
            {
                // Sashes overlap at the meeting stile and run on separate depth
                // tracks. This is a sliding assembly, not a fixed pane recolour.
                float overlap = Mathf.Min(.025f, w*.08f), sash = Mathf.Min(.025f, w*.08f);
                float half = (w+overlap)/2;
                for (int i = 0; i < 2; i++)
                {
                    float left = i == 0 ? x : x+w-half, depth = i == 0 ? -.018f : .018f;
                    var leaf = Child(root, i == 0 ? "Rear sliding sash" : "Front sliding sash");
                    Border(leaf, "Sliding sash", left, y, half, h, depth, .027f, sash, frame);
                    Box(leaf, "Sliding glazing", new(left+half/2, y+h/2, depth),
                        new(half-sash*2, h-sash*2, .008f), glass ? glass : frame);
                    Box(leaf, "Sliding pull", new(i == 0 ? left+half-sash/2 : left+sash/2, y+h*.5f, depth+.018f),
                        new(sash*.6f, Mathf.Min(.10f,h*.2f), .009f), frame);
                }
                foreach (float depth in new[] { -.018f, .018f })
                    Box(root, "Sliding bottom track", new(width/2, rail/2, depth), new(w, rail*.5f, .009f), frame);
            }
            return root;
        }

        public static Transform BuildDoorLeaf(Transform posedLeafRoot, string styleId, float width, float height,
            float thickness, Material surface, Material glass)
        {
            if (string.IsNullOrEmpty(styleId)) return null;
            Require(posedLeafRoot, styleId, width, height, thickness, false);
            var root = Child(posedLeafRoot, "Opening style " + styleId);
            // Reserve the existing validated thickness for the slab plus flush
            // hardware: no handle may extend a swing/pocket collision footprint.
            float bodyThickness = thickness * .65f;
            if (styleId == PlainDoor)
                Box(root, "Plain slab", new(width/2, height/2, 0), new(width, height, bodyThickness), surface);
            else
            {
                float rail = Mathf.Min(.095f, width*.18f), innerWidth = width-rail*2;
                Border(root, "Door stiles and rails", 0, 0, width, height, 0, bodyThickness, rail, surface);
                if (styleId == PanelDoor)
                {
                    float middle = height*.46f, cross = Mathf.Min(.10f, height*.08f);
                    Box(root, "Panel cross rail", new(width/2, middle, 0), new(innerWidth, cross, bodyThickness), surface);
                    // Recess on both faces creates real relief without overlays
                    // or a solid slab hidden behind the panel geometry.
                    Box(root, "Lower recessed panel", new(width/2, (rail+middle-cross/2)/2, 0),
                        new(innerWidth, middle-cross/2-rail, thickness*.46f), surface);
                    Box(root, "Upper recessed panel", new(width/2, (middle+cross/2+height-rail)/2, 0),
                        new(innerWidth, height-rail-middle-cross/2, thickness*.46f), surface);
                }
                else
                {
                    float low = Mathf.Max(rail, height*.27f), cross = Mathf.Min(.08f, height*.06f);
                    Box(root, "Glazed door lower panel", new(width/2, (rail+low)/2, 0),
                        new(innerWidth, low-rail, bodyThickness), surface);
                    Box(root, "Glazed door cross rail", new(width/2, low+cross/2, 0), new(innerWidth, cross, bodyThickness), surface);
                    Box(root, "Door glazing", new(width/2, (low+cross+height-rail)/2, 0),
                        new(innerWidth, height-rail-low-cross, Mathf.Min(.01f, thickness*.3f)), glass ? glass : surface);
                }
            }
            // Hardware is part of the same leaf geometry used by the room and
            // the palette. Both faces remain legible with reversed handing.
            float handleX = width - Mathf.Min(.045f, width * .12f);
            float handleY = Mathf.Min(1.02f, height * .52f);
            float roseDepth = Mathf.Min(.004f, thickness * .12f), leverDepth = Mathf.Min(.006f, thickness * .18f);
            foreach (float face in new[] { -1f, 1f })
            {
                Box(root, "Door handle rose", new(handleX, handleY, face * (thickness - roseDepth) / 2), new(.026f, .026f, roseDepth), surface);
                Box(root, "Door handle lever", new(handleX - .015f, handleY, face * (thickness - leverDepth) / 2),
                    new(Mathf.Min(.05f, width * .12f), .012f, leverDepth), surface);
            }
            return root;
        }

        // A three-quarter catalogue pose built from the same live style meshes.
        // This has no colliders, lights, motion state, wall cuts or saved identity.
        public static Transform BuildPreviewAssembly(Transform parent, OpeningKind kind, string styleId,
            float width, float height, Material frame, Material glass)
        {
            if (!parent) throw new ArgumentNullException(nameof(parent));
            if (!Supports(kind, styleId)) throw new ArgumentException("The style does not match the opening kind.", nameof(styleId));
            var root = Child(parent, "Opening preview assembly");
            if (kind == OpeningKind.Window)
            {
                BuildWindow(root, styleId ?? FixedWindow, width, height, frame, glass);
                return root;
            }
            // The three-piece frame leaves the actual door aperture open.
            Box(root, "Preview left jamb", new(-.018f, height / 2, 0), new(.036f, height, .12f), frame);
            Box(root, "Preview right jamb", new(width + .018f, height / 2, 0), new(.036f, height, .12f), frame);
            Box(root, "Preview head", new(width / 2, height + .018f, 0), new(width + .072f, .036f, .12f), frame);
            if (kind == OpeningKind.Doorway) return root;
            if (kind == OpeningKind.DoubleSwing)
            {
                var left = Child(root, "Left preview leaf");
                var right = Child(root, "Right preview leaf");
                left.localRotation = Quaternion.Euler(0, -13, 0);
                right.localPosition = new(width, 0, 0); right.localScale = new(-1, 1, 1);
                right.localRotation = Quaternion.Euler(0, 13, 0);
                BuildDoorLeaf(left, styleId ?? PlainDoor, width / 2, height - .03f, .035f, frame, glass);
                BuildDoorLeaf(right, styleId ?? PlainDoor, width / 2, height - .03f, .035f, frame, glass);
            }
            else
            {
                var leaf = Child(root, "Preview leaf pose");
                if (kind == OpeningKind.SingleSwing) leaf.localRotation = Quaternion.Euler(0, -18, 0);
                if (kind == OpeningKind.SurfaceSliding) leaf.localPosition = new(width * .43f, 0, .104f);
                if (kind == OpeningKind.PocketSliding)
                {
                    leaf.localPosition = new(-width * .55f, 0, 0);
                    Box(root, "Preview pocket wall", new(-width * .55f, height / 2, 0), new(width, height, .136f), frame);
                }
                BuildDoorLeaf(leaf, styleId ?? PlainDoor, width, height - .03f, .035f, frame, glass);
            }
            return root;
        }

        static void Require(Transform parent, string styleId, float width, float height, float thickness, bool window)
        {
            if (!parent) throw new ArgumentNullException(nameof(parent));
            if (!Finite(width) || !Finite(height) || !Finite(thickness) || width < .10f || height < .30f || thickness < .005f)
                throw new ArgumentOutOfRangeException(nameof(width), "Use positive finite opening dimensions in metres.");
            if (!Supports(window ? OpeningKind.Window : OpeningKind.SingleSwing, styleId))
                throw new ArgumentException("The visual style does not match the opening kind.", nameof(styleId));
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static Transform Child(Transform parent, string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            return root;
        }

        static void Border(Transform parent, string name, float x, float y, float width, float height,
            float z, float depth, float rail, Material material)
        {
            Box(parent, name+" left", new(x+rail/2, y+height/2, z), new(rail, height, depth), material);
            Box(parent, name+" right", new(x+width-rail/2, y+height/2, z), new(rail, height, depth), material);
            Box(parent, name+" bottom", new(x+width/2, y+rail/2, z), new(width-rail*2, rail, depth), material);
            Box(parent, name+" top", new(x+width/2, y+height-rail/2, z), new(width-rail*2, rail, depth), material);
        }

        static void Box(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            var collider = box.GetComponent<Collider>();
            collider.enabled = false;
            if (Application.isPlaying) Object.Destroy(collider); else Object.DestroyImmediate(collider);
            box.transform.SetParent(parent, false);
            box.transform.localPosition = position;
            box.transform.localScale = size;
            var renderer = box.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
        }
    }
}

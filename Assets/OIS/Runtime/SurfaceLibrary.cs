using UnityEngine;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    public static class SurfaceLibrary
    {
        public static string Id(FloorFinish value) => value switch
        {
            FloorFinish.WhiteOak => "white-oak",
            FloorFinish.Herringbone => "herringbone",
            FloorFinish.OakParquet => "oak-parquet",
            FloorFinish.CementTile => "cement-tile",
            FloorFinish.HexTile => "hex-tile",
            FloorFinish.PennyTile => "penny-tile",
            FloorFinish.BasketweaveTile => "basketweave-tile",
            _ => value.ToString().ToLowerInvariant()
        };

        // Existing IDs remain stable. New wall IDs have their own namespace so a
        // wall and floor of the same stone can retain independent material settings.
        public static string Id(WallMaterial value) => value switch
        {
            WallMaterial.SmoothPaint => "paint",
            WallMaterial.BoardAndBatten => "wall-board-and-batten",
            WallMaterial.WainscotPanels => "wall-wainscot-panels",
            WallMaterial.FlutedWood => "wall-fluted-wood",
            WallMaterial.StackedStone => "wall-stacked-stone",
            WallMaterial.AcousticFelt => "wall-acoustic-felt",
            _ => ((int)value >= 7 ? "wall-" : "") + value.ToString().ToLowerInvariant()
        };

        internal static string Name(FloorFinish value) => value switch
        {
            FloorFinish.WhiteOak => "White oak",
            FloorFinish.Herringbone => "Oak herringbone",
            FloorFinish.Slate => "Slate tile",
            FloorFinish.Marble => "Marble tile",
            FloorFinish.Carpet => "Wool carpet",
            FloorFinish.OakParquet => "Oak basket parquet",
            FloorFinish.CementTile => "Patterned cement tile",
            FloorFinish.HexTile => "Hexagonal ceramic",
            FloorFinish.PennyTile => "Penny round tile",
            FloorFinish.BasketweaveTile => "Basketweave stone",
            FloorFinish.Mosaic => "Stone mosaic",
            FloorFinish.Ash => "Ash plank",
            FloorFinish.Rubber => "Studded rubber",
            FloorFinish.Tatami => "Woven tatami",
            _ => value.ToString()
        };

        internal static string Name(WallMaterial value) => value switch
        {
            WallMaterial.SmoothPaint => "Smooth paint",
            WallMaterial.Slats => "Wood slats",
            WallMaterial.Tile => "Ceramic tile",
            WallMaterial.BoardAndBatten => "Board and batten",
            WallMaterial.WainscotPanels => "Raised wall panels",
            WallMaterial.FlutedWood => "Fluted wood",
            WallMaterial.StackedStone => "Stacked stone",
            WallMaterial.AcousticFelt => "Acoustic felt panels",
            WallMaterial.Mosaic => "Ceramic mosaic",
            WallMaterial.Grasscloth => "Woven grasscloth",
            WallMaterial.Zellige => "Handmade zellige",
            _ => value.ToString()
        };

        internal static float Repeat(WallMaterial value) => value switch
        {
            WallMaterial.Brick or WallMaterial.Slats or WallMaterial.Tile or WallMaterial.Beadboard or
                WallMaterial.FlutedWood or WallMaterial.Zellige or WallMaterial.Grasscloth => 1,
            WallMaterial.Mosaic => .6f,
            WallMaterial.AcousticFelt => 1.2f,
            _ => 2
        };

        internal static double Repeat(FloorFinish value) => value switch
        {
            FloorFinish.Slate => 2.29,
            FloorFinish.Concrete => 1.1,
            FloorFinish.Carpet => 1.7,
            FloorFinish.OakParquet => 1.2,
            FloorFinish.PennyTile or FloorFinish.Mosaic => .6,
            FloorFinish.HexTile => 1.2,
            FloorFinish.BasketweaveTile => 1.6,
            FloorFinish.Tatami => 1.8,
            _ => 2
        };

        internal static double Aspect(FloorFinish value) => value == FloorFinish.Concrete ? 2 : 1;

        internal static float Smoothness(FinishSheen value) => value switch
        {
            FinishSheen.Matte => .13f,
            FinishSheen.Eggshell => .29f,
            FinishSheen.Satin => .46f,
            FinishSheen.SemiGloss => .66f,
            _ => .88f
        };

        internal static Material Load(string id) => Resources.Load<Material>("OisSurfaces/" + id);
    }
}

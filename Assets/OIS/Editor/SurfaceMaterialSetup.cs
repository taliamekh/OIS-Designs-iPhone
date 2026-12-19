using System;
using System.IO;
using System.Linq;
using Ois.Rooms;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Ois.RoomPreview.Editor
{
    sealed class SurfaceTextureImports : AssetPostprocessor
    {
        internal const string Maps = "Assets/OIS/SurfaceMaps";
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Maps + "/", StringComparison.Ordinal)) return;
            var importer = (TextureImporter)assetImporter;
            bool normal = assetPath.EndsWith("-normal.png", StringComparison.Ordinal);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = assetPath.EndsWith("-colour.png", StringComparison.Ordinal);
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.anisoLevel = 4;
            importer.maxTextureSize = 1024;
            importer.isReadable = false;
            importer.alphaIsTransparency = false;
        }
    }

    static class SurfaceMaterialSetup
    {
        const string Library = "Assets/Resources/OisSurfaces";

        [MenuItem("OIS/Rebuild surface materials")]
        public static void Prepare()
        {
            Directory.CreateDirectory(Library);
            foreach (FloorFinish floor in Enum.GetValues(typeof(FloorFinish))) Write(SurfaceLibrary.Id(floor), true);
            foreach (WallMaterial wall in Enum.GetValues(typeof(WallMaterial))) Write(SurfaceLibrary.Id(wall), false);
            AssetDatabase.SaveAssets();
        }

        internal static void Verify()
        {
            var ids = ((FloorFinish[])Enum.GetValues(typeof(FloorFinish))).Select(value => SurfaceLibrary.Id(value))
                .Concat(((WallMaterial[])Enum.GetValues(typeof(WallMaterial))).Select(value => SurfaceLibrary.Id(value)));
            foreach (var id in ids)
            {
                var surface = AssetDatabase.LoadAssetAtPath<Material>($"{Library}/{id}.mat");
                if (!surface || id != "paint" && (!surface.mainTexture || !surface.GetTexture("_BumpMap") || !surface.GetTexture("_MetallicGlossMap")))
                    throw new BuildFailedException($"Surface material {id} is incomplete. Run OIS/Rebuild surface materials.");
            }
        }

        static void Write(string id, bool floor)
        {
            string mapId = id == "herringbone" ? "white-oak" : id;
            string path = $"{Library}/{id}.mat";
            var surface = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!surface)
            {
                surface = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(surface, path);
            }
            surface.SetColor("_BaseColor", Color.white);
            surface.SetFloat("_Metallic", 0);
            surface.SetFloat("_Smoothness", floor ? 1 : .29f);
            if (id != "paint")
            {
                surface.SetTexture("_BaseMap", Map("colour"));
                surface.SetTexture("_BumpMap", Map("normal"));
                surface.SetFloat("_BumpScale", floor ? .35f : .85f);
                surface.EnableKeyword("_NORMALMAP");
                surface.SetTexture("_MetallicGlossMap", Map("smoothness"));
                surface.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            EditorUtility.SetDirty(surface);

            Texture2D Map(string role) =>
                AssetDatabase.LoadAssetAtPath<Texture2D>($"{SurfaceTextureImports.Maps}/{mapId}-{role}.png") ??
                throw new BuildFailedException($"Missing {role} map for {id}.");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public static class FurnitureOccupancyCache
    {
        public static int InstallProfiles(string json) => FurnitureOccupancyProfiles.InstallProfiles(json);
        public static int InstallProfiles(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
            {
                using var input = new MemoryStream(bytes, false);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                return FurnitureOccupancyProfiles.InstallProfiles(gzip);
            }
            using var stream = new MemoryStream(bytes,false);
            return FurnitureOccupancyProfiles.InstallProfiles(stream);
        }
        public static bool TryGet(string revision, out OccupancyGeometry geometry) => FurnitureOccupancyGeometry.TryGet(revision, out geometry);
        public static void Register(OccupancyGeometry geometry) => FurnitureOccupancyGeometry.Register(geometry);
        public static void Clear() => FurnitureOccupancyGeometry.Clear();

        // Call only when an exact payload finishes loading, with its unposed authored model root.
        // Shipped profiles return immediately; neither meshes nor renderers are visited per gesture.
        public static OccupancyGeometry GetOrBuild(FurnitureAsset asset, Transform authoredModelRoot, double cellSize = .01)
        {
            if (asset == null || !authoredModelRoot) throw new ArgumentNullException(asset == null ? nameof(asset) : nameof(authoredModelRoot));
            if (FurnitureOccupancyGeometry.TryGet(asset.Revision, asset.Entry?.Sha256, out var cached))
            {
                cached.Prepare();
                return cached;
            }
            var meshes = new List<OccupancyMesh>();
            var toRoot = authoredModelRoot.worldToLocalMatrix;
            foreach (var filter in authoredModelRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (!mesh || mesh.vertexCount == 0) continue;
                var transform = toRoot * filter.transform.localToWorldMatrix;
                var source = mesh.vertices;
                var points = new GeometryPoint3[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    var point = transform.MultiplyPoint3x4(source[i]);
                    points[i] = new GeometryPoint3(point.x, point.y, point.z);
                }
                var triangles = new List<int>();
                for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                    if (mesh.GetTopology(submesh) == MeshTopology.Triangles) triangles.AddRange(mesh.GetTriangles(submesh));
                if (triangles.Count > 0) meshes.Add(new OccupancyMesh(points, triangles));
            }
            if (authoredModelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length != 0)
                throw new NotSupportedException("Animated furniture requires an authored static occupancy profile.");
            var result = OccupancyMeshBuilder.Build(asset.Revision, asset.Entry?.Sha256, meshes, cellSize);
            result.Prepare();
            FurnitureOccupancyGeometry.Register(result);
            FurnitureOccupancyGeometry.TryGet(asset.Revision, out result);
            return result;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredGeometry
    {
        readonly List<Material> boardMaterials = new();

        void DrawFloor(PlanRoom room, PlanPoint[] inside, PlanPoint origin, string label, double bottom = -.12)
        {
            var material = SurfaceLibrary.Load(SurfaceLibrary.Id(room.Interior.Finish));
            var fallback = room.Interior.Finish == FloorFinish.Walnut ? walnut[0] : oak[0];
            bool wood = material && FloorBoards.IsWood(room.Interior.Finish);
            // Recess the backing to avoid depth competition, but keep the
            // exposed cutaway edges flush with the finished board surface.
            Prism(floor, label, inside, bottom, wood ? -.004 : 0, material ? material : fallback,
                material ? FloorUv(room, origin) : null, sideTop: 0);
            if (!wood) return;
            var settings = room.Surfaces ?? RoomSurfaces.Default;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var groups = Enumerable.Range(0, 5).Select(_ => new List<int>()).ToArray();
            // UVs are evaluated from unclipped board coordinates: no stretching at room edges,
            // no grain reset at the room triangulation, and each herringbone leg follows its length.
            bool oakGrain = room.Interior.Finish is FloorFinish.WhiteOak or FloorFinish.Herringbone or FloorFinish.Ash;
            double sourceMetres = oakGrain ? .5 : 1;
            var local = inside.Select(p => p - origin).ToArray();
            // Grain and tint already distinguish boards. Continuous coverage
            // keeps the differently mapped backing out of the visible joints.
            foreach (var piece in FloorBoards.Clip(local, room.Interior.Finish, settings.Repeat, settings.Angle))
            {
                int start = vertices.Count;
                foreach (var point in piece.Polygon)
                {
                    vertices.Add(World(FloorBoards.FromPattern(point, settings.Angle) + origin));
                    var grain = piece.AlongGrain(point) * (1 / sourceMetres);
                    float u = (piece.Seed & 1023) / 1024f, v = ((piece.Seed >> 10) & 1023) / 1024f;
                    uvs.Add(oakGrain ? new Vector2((float)-grain.Z + u, (float)grain.X + v)
                        : new Vector2((float)grain.X + u, (float)grain.Z + v));
                }
                var indices = groups[piece.Seed % 5];
                for (int i = 1; i + 1 < piece.Polygon.Length; i++) indices.AddRange(new[] { start, start + i + 1, start + i });
            }
            var mesh = new Mesh { name = label + " boards", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = groups.Length;
            for (int i = 0; i < groups.Length; i++) mesh.SetTriangles(groups[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            meshes.Add(mesh);
            var materials = new Material[groups.Length];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = new Material(material) { name = material.name + " board " + i };
                materials[i].SetColor("_BaseColor", Color.white * (1 + (i - 2) * .018f));
                boardMaterials.Add(materials[i]);
            }
            var go = new GameObject(label + " boards", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(floor, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        void ReleaseBoardMaterials()
        {
            foreach (var material in boardMaterials) Destroy(material);
            boardMaterials.Clear();
        }
    }
}

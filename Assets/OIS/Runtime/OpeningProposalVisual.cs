using System;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview
{
    // Invalid previews never enter Floor/history. A narrow frame on the selected
    // room side remains visible even while the committed wall has no new hole.
    internal sealed class OpeningProposalVisual : IDisposable
    {
        readonly Transform root;
        readonly Material material;
        internal OpeningProposalVisual(Transform parent, PlanOpening opening, PlanWall wall, WallFace face)
        {
            if (!(double.IsFinite(opening.Offset + opening.Width + opening.Height + opening.Sill) &&
                opening.Width >= .30 && opening.Height >= .30 && opening.Width <= RoomState.MaximumSpan && opening.Height <= RoomState.MaximumHeight)) return;
            var shader = Resources.Load<Shader>("OisLampBulbGlow") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader) return;
            material = new Material(shader) { name = "Invalid opening preview (owned)" };
            material.SetColor(material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", new Color(.6157f, .2157f, .2235f));
            root = new GameObject("Invalid opening proposal " + opening.Id).transform;
            root.SetParent(parent, false);
            var cut = new WallOpening(opening, wall, face);
            root.SetLocalPositionAndRotation(MeasuredGeometry.World(cut.Point(cut.Start,
                (face.Forward ? 1 : -1) * (PlanGeometry.HalfWall + .004)), cut.Bottom),
                Quaternion.LookRotation(MeasuredGeometry.World(wall.Axis.Left), Vector3.up));
            float width = (float)opening.Width, height = (float)opening.Height;
            const float line = .022f;
            Box("Left invalid jamb", new(0, height/2, 0), new(line, height, line));
            Box("Right invalid jamb", new(width, height/2, 0), new(line, height, line));
            Box("Invalid opening head", new(width/2, height, 0), new(width, line, line));
            Box("Invalid opening bottom", new(width/2, 0, 0), new(width, line, line));

            void Box(string name, Vector3 at, Vector3 size)
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = name;
                box.transform.SetParent(root, false);
                box.transform.localPosition = at;
                box.transform.localScale = size;
                var collider = box.GetComponent<Collider>();
                collider.enabled = false;
                Object.Destroy(collider);
                var renderer = box.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        public void Dispose()
        {
            if (root) { root.gameObject.SetActive(false); Object.Destroy(root.gameObject); }
            if (material) Object.Destroy(material);
        }
    }
}

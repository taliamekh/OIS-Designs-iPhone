using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Ois.RoomPreview
{
    // Explicitly refreshed by the room camera after its pose is final. There is no
    // scene search, mesh traversal or automatic global render-pipeline hook.
    [DisallowMultipleComponent]
    public sealed class RoomLighting : MonoBehaviour
    {
        const float CasterMargin = 1f;
        const float PositionToleranceSquared = .01f * .01f;
        const float BoundsToleranceSquared = .005f * .005f;
        UniversalRenderPipelineAsset owned;
        RenderPipelineAsset previous;
        Camera lastCamera;
        Vector3 lastPosition;
        Bounds lastBounds;
        float lastFarClip;
        bool hasSample, relinquished;

        public void Refresh(Camera camera, Bounds visibleBounds)
        {
            if (!isActiveAndEnabled || !camera || relinquished || !Finite(camera.transform.position) ||
                !Finite(visibleBounds.center) || !Finite(visibleBounds.extents) ||
                visibleBounds.size.sqrMagnitude <= 0 || !Finite(camera.farClipPlane)) return;

            // A quality/pipeline owner may replace our selection. Never overwrite
            // its choice on the next camera frame or restore over it on teardown.
            if (owned && QualitySettings.renderPipeline != owned)
            {
                Release();
                relinquished = true;
                return;
            }
            if (!owned)
            {
                previous = QualitySettings.renderPipeline;
                var source = (previous ? previous : GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
                if (!source) return;
                owned = Instantiate(source);
                owned.name = source.name + " (room shadows)";
                owned.hideFlags = HideFlags.HideAndDontSave;
                QualitySettings.renderPipeline = owned;
            }

            Vector3 position = camera.transform.position;
            if (hasSample && lastCamera == camera && (position - lastPosition).sqrMagnitude < PositionToleranceSquared &&
                (visibleBounds.center - lastBounds.center).sqrMagnitude < BoundsToleranceSquared &&
                (visibleBounds.extents - lastBounds.extents).sqrMagnitude < BoundsToleranceSquared &&
                Mathf.Approximately(camera.farClipPlane, lastFarClip)) return;

            // Euclidean corner distance is deliberately conservative for portrait,
            // orthographic, rotated and elevated views. The guard covers off-screen
            // casters and keeps the far surface outside the final cascade's fade.
            float farthestSquared = 0;
            for (int corner = 0; corner < 8; corner++)
            {
                var point = visibleBounds.center + Vector3.Scale(visibleBounds.extents, new Vector3(
                    (corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                farthestSquared = Mathf.Max(farthestSquared, (point - position).sqrMagnitude);
            }
            float fade = Mathf.Clamp(owned.cascadeBorder, 0, .5f);
            float required = (Mathf.Sqrt(farthestSquared) + CasterMargin) / (1 - fade);
            // Half-metre steps avoid changing the shadow projection for tiny moves.
            float distance = Mathf.Min(camera.farClipPlane, Mathf.Ceil(required * 2) * .5f);
            if (!Mathf.Approximately(owned.shadowDistance, distance)) owned.shadowDistance = distance;
            (lastCamera, lastPosition, lastBounds, lastFarClip, hasSample) =
                (camera, position, visibleBounds, camera.farClipPlane, true);
        }

        void OnEnable() => relinquished = false;
        void OnDisable() => Release();
        void OnDestroy() => Release();

        void Release()
        {
            if (owned)
            {
                if (QualitySettings.renderPipeline == owned) QualitySettings.renderPipeline = previous;
                Destroy(owned);
            }
            owned = null;
            previous = null;
            lastCamera = null;
            hasSample = false;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }
}

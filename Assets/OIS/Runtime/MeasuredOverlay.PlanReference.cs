using System;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        RectTransform referenceClip;
        RawImage planReferenceImage;
        Texture2D planReferenceTexture;
        ImportedPlanReference planReference;
        string planReferenceKey;
        bool referenceHidden;

        void MakePlanReference()
        {
            if (!project.HasPlanReference || preview.View != RoomView.Plan) return;
            referenceClip = Place(layout, "Imported plan reference clip", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            referenceClip.SetAsFirstSibling();
            referenceClip.gameObject.AddComponent<RectMask2D>();
            var image = RoomOverlay.Child("Imported plan reference", referenceClip);
            planReferenceImage = image.gameObject.AddComponent<RawImage>();
            planReferenceImage.raycastTarget = false;
            planReferenceImage.color = new Color(1, 1, 1, .42f);
        }

        void UpdatePlanReference()
        {
            if (!project.HasPlanReference)
            {
                ReleasePlanReference();
                referenceHidden = false;
                return;
            }
            if (!planReferenceImage || !referenceClip || preview.View != RoomView.Plan) return;
            string source = project.ActiveLevel?.SourceTag;
            if (source != planReferenceKey)
            {
                ReleasePlanReference();
                planReferenceKey = source;
                if (source != null)
                {
                    try { (planReference, planReferenceTexture) = ImportedPlanReference.Open(project.ReferenceDirectory, source); }
                    catch (Exception error) when (PlanImportSession.IsPlanError(error)) { }
                }
            }
            planReferenceImage.enabled = planReference != null && !referenceHidden;
            if (!planReferenceImage.enabled) return;
            planReferenceImage.texture = planReferenceTexture;
            PlaceOnStage(referenceClip);
            var a = ProjectPlan(new PlanPixel(0, 0));
            var b = ProjectPlan(new PlanPixel(planReference.Width, planReference.Height));
            var rect = planReferenceImage.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.anchoredPosition = (a + b) / 2;
            rect.sizeDelta = new Vector2(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
            planReferenceImage.uvRect = new Rect(a.x <= b.x ? 0 : 1, b.y <= a.y ? 0 : 1, a.x <= b.x ? 1 : -1, b.y <= a.y ? 1 : -1);

            Vector2 ProjectPlan(PlanPixel pixel)
            {
                Vector3 position = project.LevelOffset + MeasuredGeometry.World(planReference.PixelToLevel.ToLevel(pixel));
                var screen = preview.Camera.WorldToScreenPoint(position);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(referenceClip, screen, null, out var local);
                return local;
            }
        }

        void ReleasePlanReference()
        {
            if (planReferenceTexture) Destroy(planReferenceTexture);
            planReferenceTexture = null;
            planReference = null;
            planReferenceKey = null;
        }
    }
}

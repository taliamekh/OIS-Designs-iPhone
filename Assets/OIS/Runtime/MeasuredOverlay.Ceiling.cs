using System;
using System.Linq;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        Rect? surfaceCameraStage;
        Rect surfaceCameraFrame;
        static bool SurfaceEditingPage(Page value) => value is Page.Surfaces or Page.Flooring or Page.WallSurface or Page.CeilingSurface;
        Rect SurfaceCameraStage
        {
            get
            {
                if (surfaceCameraStage.HasValue && surfaceCameraFrame == frame) return surfaceCameraStage.Value;
                surfaceCameraStage = null;
                return stage;
            }
        }

        void StartCeilingFinish()
        {
            if (project.Editable && project.Draft == null) Show(Page.CeilingSurface);
        }

        void CeilingFinishControls(RectTransform body)
        {
            EnsureSurfacePreview();
            if (surfacePreview == null) return;
            if (lower) lower.gameObject.SetActive(false);
            lower = null; scroll = null;
            var coating = Decorations.Ceiling ?? new WallCoating(WallMaterial.SmoothPaint,
                ColorUtility.ToHtmlStringRGB(project.DefaultCeilingColour), FinishSheen.Eggshell);
            var material = coating.Material;
            var sheen = coating.Sheen;
            var hex = coating.Colour;
            ColorUtility.TryParseHtmlString("#" + hex, out var colour);
            var choices = Enum.GetValues(typeof(WallMaterial)).Cast<WallMaterial>().Select(value =>
                new GlassMaterialChoice(value.ToString(), SurfaceLibrary.Name(value),
                    value is WallMaterial.SmoothPaint or WallMaterial.Limewash or WallMaterial.Plaster ? "Paint" : "Materials",
                    SurfaceLibrary.Load(SurfaceLibrary.Id(value))?.mainTexture)).ToArray();
            OpenMaterialColourSheet("Ceiling", colour, choices, material.ToString(), null,
                previewChoice: (next, id) =>
                {
                    hex = ColorUtility.ToHtmlStringRGB(next);
                    if (Enum.TryParse(id, out WallMaterial chosen)) material = chosen;
                    Preview();
                }, cancelPreview: () => CancelSurfaceEdit(), wallFinish: new WallFinishSheetControls
                {
                    BuildTargets = host =>
                    {
                        Label(host, "Ceiling", 0, 44, 15, Ink, true, 12);
                        ActionAt(host, "Apply", 49, () => Commit(false), 0, .333f, inset: 4, id: "Ceiling Apply");
                        ActionAt(host, "Done", 49, () => Commit(true), .333f, .666f, inset: 4, id: "Ceiling Done");
                        ActionAt(host, "Cancel", 49, Cancel, .666f, 1, inset: 4, id: "Ceiling Cancel");
                    },
                    SheenCaption = () => DisplayValue(sheen.ToString()),
                    NextSheen = () => { sheen = NextEnum(sheen); Preview(); }
                });

            void Preview() => PreviewSurface(Decorations.WithCeiling(new WallCoating(material, hex, sheen)));
            void Commit(bool close)
            {
                if (!ApplySurfaceEdit()) return;
                if (close) { CloseMaterialColourSheet(false); Show(Page.Editor); }
                else EnsureSurfacePreview();
            }
            void Cancel()
            {
                CancelSurfaceEdit(); CloseMaterialColourSheet(false); Show(Page.Editor);
            }
        }
    }
}

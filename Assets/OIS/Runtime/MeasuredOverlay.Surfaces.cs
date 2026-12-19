using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        int surfaceEdge;
        bool trimOnFace;
        WallMaterial wallMaterial;
        FinishSheen wallSheen, trimSheen;
        TrimProfile trimProfile;
        string wallHex, trimHex, trimHeight, trimProjection, referenceLength, referencePixels;
        string pendingPhotoPath, pendingPhotoHash;
        TrimPhoto savedPhoto;
        Texture2D trimPhoto;
        MeasuredPlanInk surfaceInk;

        MeasuredProject.SurfacePreview surfacePreview;
        readonly HashSet<SurfaceWallTarget> finishWallTargets = new();
        FinishTargetPanel finishTargetPanel;
        string finishFocusRoomId;
        bool wallFinishActive, finishDraftValid;
        internal bool FinishEditorOpen => wallFinishActive && page == Page.WallSurface && MaterialPickerOpen;
        RoomSurfaces Decorations => surfacePreview is { Closed:false } ? surfacePreview.Surfaces : project.ActiveRoom.Surfaces ?? RoomSurfaces.Default;
        FloorFinish PreviewFloorFinish => surfacePreview is { Closed:false } ? surfacePreview.Finish : project.State.Finish;
        void EnsureSurfacePreview() { if (isActiveAndEnabled && project && project.IsOpen && (surfacePreview == null || surfacePreview.Closed)) surfacePreview = project.BeginSurfacePreview(); }
        void PreviewSurface(RoomSurfaces surfaces, FloorFinish? finish = null)
        {
            if (!isActiveAndEnabled || !project || !project.IsOpen) return;
            EnsureSurfacePreview();
            project.PreviewSurfaces(surfacePreview, surfaces, finish ?? PreviewFloorFinish);
        }
        void CancelSurfaceEdit(bool restore = true)
        {
            project.CancelSurfacePreview(surfacePreview, restore); surfacePreview = null;
            wallFinishActive = finishDraftValid = false; finishTargetPanel = null;
            finishWallTargets.Clear(); finishFocusRoomId = null;
        }
        bool ApplySurfaceEdit()
        {
            var edit = surfacePreview; surfacePreview = null;
            return project.CommitSurfacePreview(edit);
        }
        void PreviewWall()
        {
            if (!isActiveAndEnabled || !project || !project.IsOpen || page != Page.WallSurface || !WallCoating.IsHex(wallHex, 6)) return;
            EnsureSurfacePreview();
            var coating = new WallCoating(wallMaterial, wallHex, wallSheen);
            finishDraftValid = project.PreviewSurfaceWalls(surfacePreview, finishWallTargets, coating);
            RefreshFinishTargets();
        }
        // Finish scope changes coatings, never the camera's cutaway policy.
        // Preserve the prior trim-specific inspection behavior independently.
        internal (string roomId, int? edge)? FinishingSurface
        {
            get
            {
                if (!project || !project.IsOpen || page is not (Page.WallSurface or Page.TrimSurface)) return null;
                if (page == Page.WallSurface) return null;
                return (project.ActiveRoom.Id, page == Page.TrimSurface && !trimOnFace ? null : (int?)surfaceEdge);
            }
        }
        internal static string PaintKey => PhoneLayout.DemoStorage ? "Ois.Demo.RecentPaint" : "Ois.RecentPaint";
        string UnitCaption => unit == MeasurementUnit.Metres ? " (m)" : " (ft/in)";

        void FlooringControls(RectTransform body)
        {
            EnsureSurfacePreview();
            ActionAt(body, SurfaceLibrary.Name(PreviewFloorFinish), 4, OpenFloorMaterialPicker, inset:12, id:"Choose floor material");
            var repeat = SurfaceField(body, "Repeat" + UnitCaption, "Floor repeat", 62, 0,
                Measurement.Format(Decorations.Repeat, unit));
            var angle = SurfaceField(body, "Direction (°)", "Floor angle", 62, .5f, Decorations.Angle.ToString("0.##", CultureInfo.InvariantCulture));
            BindMeasurementKeypad(repeat, "Floor repeat", Decorations.Repeat, .25, 8);
            BindNumberKeypad(angle, "Floor direction", Decorations.Angle, 0, 360, 2, " (°)");
            var feedback = Label(body, "", 208, 26, 12, Accent, inset: 12);
            repeat.onValueChanged.AddListener(_ => PreviewLayout());
            angle.onValueChanged.AddListener(_ => PreviewLayout());
            ActionAt(body, "Apply floor layout", 155, () =>
            {
                if (!Measurement.Read(repeat.text, Decorations.Repeat, unit, out double metres) ||
                    metres is < .25 or > 8 || !Measurement.Read(angle.text, Decorations.Angle, MeasurementUnit.Metres, out double degrees))
                {
                    feedback.text = "Repeat must be 0.25–8 m. Enter direction in degrees.";
                    return;
                }
                degrees %= 360;
                PreviewSurface(Decorations.WithFloor(metres, degrees));
                if (ApplySurfaceEdit()) Show(Page.Editor);
            }, primary: true, inset: 12);
            void PreviewLayout()
            {
                if (Measurement.Read(repeat.text, Decorations.Repeat, unit, out double metres) && metres is >= .25 and <= 8 &&
                    Measurement.Read(angle.text, Decorations.Angle, MeasurementUnit.Metres, out double degrees))
                    PreviewSurface(Decorations.WithFloor(metres, degrees % 360));
            }
        }

        void StartWallFinish()
        {
            if (!project.Editable) return;
            surfaceEdge = 0;
            ReadWallFinish();
            Show(Page.WallSurface);
        }

        void ReadWallFinish()
        {
            var coating = Decorations.Wall(surfaceEdge) ?? WallCoating.Default;
            (wallMaterial, wallHex, wallSheen) = (coating.Material, coating.Colour, coating.Sheen);
        }

        void WallFinishControls(RectTransform body)
        {
            EnsureSurfacePreview();
            if (surfacePreview == null) return;
            surfaceEdge = Mathf.Clamp(surfaceEdge, 0, project.ActiveRoom.Inside().Length - 1);
            ReadWallFinish();
            finishFocusRoomId = project.ActiveRoom.Id;
            finishWallTargets.Clear();
            var initial = new SurfaceWallTarget(finishFocusRoomId, surfaceEdge);
            if (AvailableFinishTargets().Contains(initial)) finishWallTargets.Add(initial);
            wallFinishActive = true;
            MakeSurfaceInk();
            // Shared chrome constructs the legacy lower container first. It has
            // no paint controls now, and must not leave live underlying targets.
            if (lower) lower.gameObject.SetActive(false);
            lower = null; scroll = null;
            PreviewWall();
            OpenWallMaterialPicker();
        }

        SurfaceWallTarget[] AvailableFinishTargets()
        {
            if (project.Floor == null) return Array.Empty<SurfaceWallTarget>();
            return (project.Walls ?? project.Floor.Walls()).Where(wall => !wall.Removed)
                .SelectMany(wall => wall.Faces.Select(face => new SurfaceWallTarget(face.Room.Id, face.Edge)))
                .Distinct().OrderBy(target => project.Floor.Rooms.ToList().FindIndex(room => room.Id == target.RoomId))
                .ThenBy(target => target.Edge).ToArray();
        }

        void RefreshFinishTargets()
        {
            if (!finishTargetPanel || project.Floor == null) return;
            var available = AvailableFinishTargets();
            var focus = project.Floor.Rooms.FirstOrDefault(room => room.Id == finishFocusRoomId) ?? project.ActiveRoom;
            var roomTargets = available.Where(target => target.RoomId == focus.Id).ToArray();
            var options = available.Select(target =>
            {
                var room = project.Floor.Rooms.First(value => value.Id == target.RoomId);
                return new FinishTargetOption(target.StableId, room.Name + " · Wall " + (target.Edge + 1) + " (room side)",
                    finishWallTargets.Contains(target));
            });
            finishTargetPanel.SetSnapshot(new FinishTargetSnapshot(focus.Name, options,
                roomTargets.Length > 0 && roomTargets.All(finishWallTargets.Contains),
                finishDraftValid && finishWallTargets.Count > 0 && WallCoating.IsHex(wallHex, 6)));
        }

        void ToggleFinishTarget(string stableId)
        {
            var available = AvailableFinishTargets();
            int index = Array.FindIndex(available, target => target.StableId == stableId);
            if (index < 0) return;
            var target = available[index];
            finishFocusRoomId = target.RoomId; surfaceEdge = target.Edge;
            if (!finishWallTargets.Add(target)) finishWallTargets.Remove(target);
            // The chosen material/colour/sheen is a draft, independent of the
            // selection. Rebuild its immutable preview against the last commit.
            PreviewWall();
        }

        void SelectWholeFinishRoom()
        {
            var roomId = finishFocusRoomId ?? project.ActiveRoom.Id;
            finishWallTargets.Clear();
            foreach (var target in AvailableFinishTargets().Where(target => target.RoomId == roomId)) finishWallTargets.Add(target);
            PreviewWall();
        }

        void CommitWallFinish(bool close)
        {
            if (!WallCoating.IsHex(wallHex, 6) || finishWallTargets.Count == 0) return;
            PreviewWall();
            if (!finishDraftValid || !project.CommitSurfacePreview(surfacePreview)) { RefreshFinishTargets(); return; }
            surfacePreview = null;
            var recent = PlayerPrefs.GetString(PaintKey, "").Split(',').Where(value => WallCoating.IsHex(value, 6));
            PlayerPrefs.SetString(PaintKey, string.Join(",", recent.Prepend(wallHex).Distinct().Take(5)));
            PlayerPrefs.Save();
            if (close)
            {
                CloseMaterialColourSheet(false);
                Show(Page.Editor);
                return;
            }
            // Apply starts the next cancel boundary without closing/rebuilding
            // the sheet or discarding the selected target/material draft.
            EnsureSurfacePreview();
            PreviewWall();
        }

        void CancelWallFinish()
        {
            CancelSurfaceEdit();
            CloseMaterialColourSheet(false);
            Show(Page.Editor);
        }

        internal bool IsFinishFaceSelected(string roomId, int edge) =>
            wallFinishActive && finishWallTargets.Contains(new SurfaceWallTarget(roomId, edge));

        void MakeSurfaceInk()
        {
            var clip = Place(layout, "Selected finish edge", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            clip.gameObject.AddComponent<RectMask2D>();
            var ink = Place(clip, "Finish edge ink", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            surfaceInk = ink.gameObject.AddComponent<MeasuredPlanInk>();
            surfaceInk.Configure(font);
        }

        void UpdateSurfaceInk()
        {
            if (!surfaceInk || project.ActiveRoom == null) return;
            var outlines = new List<MeasuredPlanInk.Outline>();
            var targets = wallFinishActive ? finishWallTargets.ToArray() : new[] { new SurfaceWallTarget(project.ActiveRoom.Id, surfaceEdge) };
            foreach (var target in targets)
            {
                var room = project.Floor.Rooms.FirstOrDefault(value => value.Id == target.RoomId);
                if (room == null) continue;
                var loop = room.Inside();
                if (target.Edge < 0 || target.Edge >= loop.Length) continue;
                var from = loop[target.Edge]; var to = loop[(target.Edge + 1) % loop.Length];
                var inward = (to - from).Left * (.041 / (to - from).Length);
                var fill = Accent; fill.a = .36f;
                outlines.Add(new MeasuredPlanInk.Outline(new[] { from, to, to + inward, from + inward }, Accent, fill));
            }
            PlaceOnStage((RectTransform)surfaceInk.transform.parent);
            surfaceInk.Show(preview.Camera, outlines, Array.Empty<PlanPoint>(), default, default, Ink, project.LevelOffset);
        }

        internal bool CanPickSurfaceWall(Vector2 screenPoint) => FinishEditorOpen
            ? TryFinishTargetAt(screenPoint, out _) : SurfaceWallAt(screenPoint) >= 0;

        internal bool PickSurfaceWall(Vector2 screenPoint)
        {
            if (FinishEditorOpen) return TryPickFinishTarget(screenPoint);
            int edge = SurfaceWallAt(screenPoint);
            if (edge < 0) return false;
            if (page == Page.TrimSurface) trimOnFace = true;
            SelectSurfaceEdge(edge);
            return true;
        }

        int SurfaceWallAt(Vector2 screenPoint)
        {
            if (page is not (Page.WallSurface or Page.TrimSurface)) return -1;
            if (preview.View != RoomView.Plan)
                return WallFacePicking.TryPick(project, preview, screenPoint, out var face) && face.RoomId == project.ActiveRoom.Id ? face.Edge : -1;
            if (!preview.TryFloorPoint(screenPoint, out var hit)) return -1;
            var inside = project.ActiveRoom.Inside();
            var point = new PlanPoint(hit.x, hit.z);
            int edge = Enumerable.Range(0, inside.Length)
                .OrderBy(index => PlanGeometry.DistanceToSegment(point, inside[index], inside[(index + 1) % inside.Length])).First();
            return PlanGeometry.DistanceToSegment(point, inside[edge], inside[(edge + 1) % inside.Length]) <= .28 ? edge : -1;
        }

        void SelectSurfaceEdge(int edge)
        {
            if (FinishEditorOpen)
            {
                ToggleFinishTarget(new SurfaceWallTarget(project.ActiveRoom.Id, edge).StableId); return;
            }
            surfaceEdge = edge;
            if (page == Page.WallSurface) ReadWallFinish();
            else ReadTrim();
            ShowAtOffset(page, ScrollOffset);
        }

        void StartTrim()
        {
            if (!project.Editable) return;
            surfaceEdge = 0;
            trimOnFace = false;
            ReadTrim();
            Show(Page.TrimSurface);
        }

        void ReadTrim()
        {
            ReleaseTrimPhoto();
            var spec = trimOnFace ? Decorations.Trim(surfaceEdge) : Decorations.TrimDefault ?? TrimSpec.Default;
            (trimProfile, trimSheen, trimHex) = (spec.Profile, spec.Sheen, spec.Colour);
            trimHeight = Measurement.Format(spec.Height, unit);
            trimProjection = Measurement.Format(spec.Projection, unit, 3);
            savedPhoto = spec.Photo;
            referenceLength = spec.Photo == null ? "" : Measurement.Format(spec.Photo.ReferenceMetres, unit);
            referencePixels = spec.Photo?.ReferencePixels.ToString() ?? "";
            if (savedPhoto == null) return;
            try { trimPhoto = TrimPhotoFiles.Reopen(project.ReferenceDirectory, savedPhoto); }
            catch (IOException) { }
        }

        void ReleaseTrimPhoto()
        {
            if (trimPhoto) Destroy(trimPhoto);
            trimPhoto = null;
            pendingPhotoPath = pendingPhotoHash = null;
        }

        void TrimControls(RectTransform body)
        {
            if (trimOnFace) MakeSurfaceInk();
            ActionAt(body, trimOnFace ? $"Wall {surfaceEdge + 1}" : "Room default", 2, () =>
            {
                trimOnFace = !trimOnFace;
                ReadTrim();
                ShowAtOffset(page, ScrollOffset);
            }, 0, .5f, inset: 12, id: "Trim scope");
            ActionAt(body, trimProfile.ToString(), 2, () =>
            {
                trimProfile = NextEnum(trimProfile);
                ShowAtOffset(page, ScrollOffset);
            }, .5f, 1, inset: 12, id: "Next trim profile");
            var currentTrim = trimOnFace ? Decorations.Trim(surfaceEdge) : Decorations.TrimDefault ?? TrimSpec.Default;
            var heightField = SurfaceField(body, "Height" + UnitCaption, "Trim height", 49, 0, trimHeight);
            heightField.onValueChanged.AddListener(value => trimHeight = value);
            BindMeasurementKeypad(heightField, "Trim height", currentTrim.Height, .02, .35);
            var projectionField = SurfaceField(body, "Projection" + UnitCaption, "Trim projection", 49, .5f, trimProjection);
            projectionField.onValueChanged.AddListener(value => trimProjection = value);
            BindMeasurementKeypad(projectionField, "Trim projection", currentTrim.Projection, .003, .08, decimalPlaces: 3);
            SurfaceField(body, "HEX colour", "Trim HEX", 116, 0, trimHex).onValueChanged.AddListener(value => trimHex = value.TrimStart('#'));
            ActionAt(body, trimSheen.ToString(), 137, () => { trimSheen = NextEnum(trimSheen); ShowAtOffset(page, ScrollOffset); },
                .5f, 1, inset: 12, id: "Next trim sheen");
            var feedback = Label(body, "", 183, 30, 12, Accent, inset: 12);
            ActionAt(body, "Apply trim", 216, Apply, 0, 1, primary: true, inset: 12);

            ActionAt(body, trimPhoto ? "Replace photo" : "Choose reference photo", 268, () =>
            {
                string source = TrimPhotoFiles.Pick();
                if (string.IsNullOrEmpty(source)) return;
                try
                {
                    var imported = TrimPhotoFiles.Read(source);
                    ReleaseTrimPhoto();
                    (trimPhoto, pendingPhotoHash, pendingPhotoPath) = (imported.image, imported.sha, source);
                    savedPhoto = null;
                    ShowAtOffset(page, ScrollOffset);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    feedback.text = error.Message;
                }
            }, 0, .64f, inset: 12, id: "Choose trim photo");
            if (!trimPhoto) return;
            ActionAt(body, "Remove photo", 268, () =>
            {
                savedPhoto = null;
                ReleaseTrimPhoto();
                ShowAtOffset(page, ScrollOffset);
            }, .64f, 1, inset: 12);
            float height = Mathf.Min(122, 190f * trimPhoto.height / trimPhoto.width);
            AddPhoto(Left(body, "Trim reference preview", 12, 317, height * trimPhoto.width / trimPhoto.height, height), trimPhoto);
            var photoLength = SurfaceField(body, "Known span" + UnitCaption, "Reference span", 445, 0, referenceLength);
            photoLength.onValueChanged.AddListener(value => referenceLength = value);
            BindMeasurementKeypad(photoLength, "Reference span", savedPhoto?.ReferenceMetres ?? 1, .001, 5);
            var photoPixels = SurfaceField(body, "Span in pixels", "Reference pixels", 445, .5f, referencePixels);
            photoPixels.onValueChanged.AddListener(value => referencePixels = value);
            BindNumberKeypad(photoPixels, "Reference span in pixels", savedPhoto?.ReferencePixels ?? 1, 1, Mathf.Max(trimPhoto.width, trimPhoto.height));

            void Apply()
            {
                var source = trimOnFace ? Decorations.Trim(surfaceEdge) : Decorations.TrimDefault ?? TrimSpec.Default;
                if (!Measurement.Read(trimHeight, source.Height, unit, out double height) || height is < .02 or > .35 ||
                    !Measurement.Read(trimProjection, source.Projection, unit, out double projection, 3) || projection is < .003 or > .08 ||
                    !WallCoating.IsHex(trimHex, 6))
                {
                    feedback.text = "Check trim height, projection and HEX colour.";
                    return;
                }
                TrimPhoto reference = savedPhoto;
                if (trimPhoto)
                {
                    if (!Measurement.Read(referenceLength, savedPhoto?.ReferenceMetres ?? 0, unit, out double known) ||
                        known is <= 0 or > 5 || !int.TryParse(referencePixels, out int pixels) || pixels < 1 ||
                        pixels > Mathf.Max(trimPhoto.width, trimPhoto.height))
                    {
                        feedback.text = "Set the known photo span in metres or feet and pixels.";
                        return;
                    }
                    reference = new TrimPhoto(pendingPhotoHash ?? savedPhoto.Sha256, known, pixels);
                    if (pendingPhotoPath != null)
                        try { TrimPhotoFiles.Keep(pendingPhotoPath, project.ReferenceDirectory, pendingPhotoHash); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                        {
                            feedback.text = error.Message;
                            return;
                        }
                }
                var next = new TrimSpec(trimProfile, height, projection, trimHex, trimSheen, reference);
                if (next.SameAs(source)) { Show(Page.Editor); return; }
                if (project.ApplySurfaces(Decorations.WithTrim(trimOnFace ? surfaceEdge : null, next))) Show(Page.Editor);
                else feedback.text = project.Status;
            }
        }

        TMP_InputField SurfaceField(RectTransform body, string label, string id, float top, float left, string value)
        {
            Label(Top(body, label + " caption", top, 20, 12, left, left + .5f), label, 0, 20, 12, Muted);
            return Input(Top(body, id, top + 20, 44, 12, left, left + .5f), value);
        }

        static void AddPhoto(RectTransform target, Texture image)
        {
            var graphic = target.gameObject.AddComponent<RawImage>();
            graphic.texture = image;
            graphic.raycastTarget = false;
        }

        static T NextEnum<T>(T value) where T : struct, Enum
        {
            var values = (T[])Enum.GetValues(typeof(T));
            return values[(Array.IndexOf(values, value) + 1) % values.Length];
        }
    }
}

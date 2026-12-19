#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Explicit ordinary-player acceptance only. Normal startup does not enter
        // this path. Saves and renders are confined to the supplied isolated store.
        async void RunResizeAcceptanceReplay()
        {
            var args = Environment.GetCommandLineArgs();
            int create = Array.IndexOf(args, "-oisVerifyObjectResizing");
            if (create < 0) create = Array.IndexOf(args, "-oisVerifyPhoneRepairs");
            if (create < 0) create = Array.IndexOf(args, "-oisVerifyCameraRepairs");
            int reopen = Array.IndexOf(args, "-oisReopenObjectResizing");
            if (create < 0 && reopen < 0) return;
            string preferenceKey = CataloguePreferenceKey;
            bool hadPreference = PlayerPrefs.HasKey(preferenceKey);
            string originalPreference = PlayerPrefs.GetString(preferenceKey);
            string reportPath = null;
            var report = new JObject { ["phase"] = create >= 0 ? "create" : "reopen" };
            try
            {
                ResizeRequire((create >= 0) != (reopen >= 0), "Choose one resizing acceptance phase.");
                int mode = create >= 0 ? create : reopen;
                int save = Array.IndexOf(args, "-oisSaveDirectory");
                ResizeRequire(mode + 1 < args.Length && Path.IsPathFullyQualified(args[mode + 1]) &&
                    save >= 0 && save + 1 < args.Length && Path.IsPathFullyQualified(args[save + 1]),
                    "Acceptance needs absolute report and isolated save paths.");
                reportPath = args[mode + 1];
                string output = Path.GetDirectoryName(reportPath);
                string expectedPath = Path.Combine(output, "resize-expected.json");
                ResizeRequire(!File.Exists(reportPath), "Acceptance report already exists.");
                Application.runInBackground = true;
                unit = MeasurementUnit.Metres; // Local presentation only; never write preferences.
                PreviewProfile = new PhoneLayout.Profile(390, 844, 47, 34);
                await Task.Delay(80);
                Directory.CreateDirectory(output);
                if (create >= 0)
                {
                    ResizeRequire(!Directory.Exists(args[save + 1]) && !File.Exists(args[save + 1]) && !File.Exists(expectedPath),
                        "Create acceptance requires a fresh isolated save directory.");
                    await CreateResizingAcceptance(output, report);
                    var expected = ResizingSnapshot();
                    File.WriteAllText(expectedPath, expected.ToString(Formatting.Indented));
                    report["snapshot"] = expected;
                    ResizeRequire(project.Close(), "Could not close the saved sizing fixture.");
                }
                else
                {
                    ResizeRequire(File.Exists(expectedPath), "Missing first-process expected snapshot.");
                    ResizeRequire(project.OpenSaved(), "Could not reopen the first-process save.");
                    var expected = JObject.Parse(File.ReadAllText(expectedPath));
                    var actual = ResizingSnapshot();
                    ResizeRequire(JToken.DeepEquals(expected, actual), "Full-process reopening changed dimensions, mounts, source or floor state.");
                    report["snapshot"] = actual;
                    Show(Page.Editor);
                    await WaitForResizeModels();
                    foreach (var item in project.ActiveRoom.Furnishings) CheckResizedCollider(item);
                    preview.SelectFurniture("size-sofa-a");
                    Show(Page.Editor);
                    OpenFurnitureSize(project.Furniture("size-sofa-a"));
                    await Task.Delay(80);
                    await RenderResizeEvidence(Path.Combine(output, "06-reopened-size-panel.png"));
                    ResizeRequire(project.Save(), "The reopened sized project did not save.");
                    ResizeRequire(project.Close(), "Could not close the reopened fixture.");
                }
                report["passed"] = true;
                File.WriteAllText(reportPath, report.ToString(Formatting.Indented));
                Debug.Log("OIS object resizing acceptance PASS: " + report["phase"]);
                Application.Quit(0);
            }
            catch (Exception error)
            {
                report["passed"] = false;
                report["error"] = error.ToString();
                if (reportPath != null) File.WriteAllText(reportPath, report.ToString(Formatting.Indented));
                Debug.LogError("OIS object resizing acceptance FAILED: " + error);
                Application.Quit(1);
            }
            finally
            {
                if (hadPreference) PlayerPrefs.SetString(preferenceKey, originalPreference);
                else PlayerPrefs.DeleteKey(preferenceKey);
                PlayerPrefs.Save();
            }
        }

        async Task CreateResizingAcceptance(string output, JObject report)
        {
            var sofa = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design.chaise-return-sofa");
            var wallTable = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design.wall-fold-breakfast");
            var state = new RoomState(8, 7, 3.1, modelRevision: RoomState.BenchRevision, benchZ: 2.55, benchYaw: 25);
            var empty = new PlanRoom("size-room", "Object sizing", RoomShape.Rectangle, default, state);
            var a = new FurnitureItem("size-sofa-a", sofa.Revision, new(-2.15, 0), 37);
            var b = new FurnitureItem("size-sofa-b", sofa.Revision, new(2, 0), 0);
            var wall = FurnitureMount.OnFace(new FurnitureItem("size-wall", wallTable.Revision, default, 0), empty, 0, 4, .75);
            ResizeRequire(wall != null, "Could not mount the wall-table fixture.");
            var room = new PlanRoom(empty.Id, empty.Name, empty.Shape, empty.Center, state, furniture: new[] { a, b, wall });
            var ground = new MeasuredLevel("size-ground", "Ground floor", 0, default, new FloorPlan(new[] { room }), "resize-source:calibrated-ground");
            var upper = new MeasuredLevel("size-upper", "Upper floor", 3.4, new(.3, .2),
                FloorPlan.FromMeasured(new RoomState(5, 4, 2.8)), "resize-source:calibrated-upper");
            ResizeRequire(project.CreateHouse(new[] { ground, upper }, ground.Id), project.Status);
            if (Environment.GetCommandLineArgs().Contains("-oisVerifyPhoneRepairs") ||
                Environment.GetCommandLineArgs().Contains("-oisVerifyCameraRepairs"))
                await VerifyPhoneRepairFlow(output, report);
            if (Environment.GetCommandLineArgs().Contains("-oisVerifyCameraRepairs"))
                await VerifyCameraRepairFlow(output, report);
            SetView(RoomView.Plan);
            preview.SelectFurniture(a.Id);
            Show(Page.Editor);
            await WaitForResizeModels();
            await Task.Delay(80);
            await RenderResizeEvidence(Path.Combine(output, "01-selected-object.png"));
            var beforeFloor = project.Floor;
            PressResizeControl("Size");
            ResizeRequire(keepFurnitureProportions, "Size must start with proportions kept.");
            furnitureSizeInputs[0].text = "2.50";
            var expectedUniform = new FurnitureSize(2.5, a.Depth * 2.5 / a.Width, a.Height * 2.5 / a.Width);
            ResizeRequire(project.Floor == beforeFloor && project.Furniture(a.Id).SameAs(a) &&
                project.FurnitureResizePreview != null, "Live sizing preview changed the committed model.");
            CheckResizedCollider(project.FurnitureResizePreview);
            await Task.Delay(80);
            await RenderResizeEvidence(Path.Combine(output, "02-proportional-size-panel.png"));
            PressResizeControl("Apply");
            var resized = project.Furniture(a.Id);
            ResizeRequire(Math.Abs(resized.Width - expectedUniform.Width) < 1e-9 &&
                Math.Abs(resized.Depth - expectedUniform.Depth) < 1e-9 && Math.Abs(resized.Height - expectedUniform.Height) < 1e-9,
                "Proportional editing changed the source proportions.");
            ResizeRequire(project.Furniture(b.Id).SameAs(b), "A sibling instance changed size.");
            ResizeRequire(project.ActiveLevel.Id == ground.Id && project.ActiveRoom.Id == room.Id && preview.FurnitureId == a.Id,
                "Sizing changed editing selection or level.");
            CheckResizedCollider(resized);
            project.Undo(false);
            ResizeRequire(project.Furniture(a.Id).SameAs(a), "One Undo did not restore the original size.");
            project.Undo(true);
            ResizeRequire(project.Furniture(a.Id).SameAs(resized), "Redo did not restore the sized instance.");
            ResizeRequire(project.Save(), "Could not save the uniform resize.");
            var savedFloor = project.Floor;
            OpenFurnitureSize(project.Furniture(a.Id));
            furnitureSizeInputs[0].text = "2.30";
            PressResizeControl("Cancel");
            ResizeRequire(project.Floor == savedFloor && !project.Dirty, "Cancel changed history or dirty state.");
            OpenFurnitureSize(project.Furniture(a.Id));
            PressResizeControl("Apply");
            ResizeRequire(project.Floor == savedFloor && !project.Dirty, "No-op Apply created an edit.");
            OpenFurnitureSize(project.Furniture(a.Id));
            PressResizeControl("Keep proportions");
            furnitureSizeInputs[0].text = "2.40";
            furnitureSizeInputs[1].text = "1.30";
            furnitureSizeInputs[2].text = "1.05";
            await Task.Delay(80);
            await RenderResizeEvidence(Path.Combine(output, "03-independent-size-panel.png"));
            PressResizeControl("Apply");
            ResizeRequire(project.Furniture(a.Id).Width == 2.4 && project.Furniture(a.Id).Depth == 1.3 && project.Furniture(a.Id).Height == 1.05,
                "Independent dimensions were not applied.");
            await Task.Delay(80);
            await RenderResizeEvidence(Path.Combine(output, "04-resized-plan.png"));
            SetView(RoomView.Orbit);
            await Task.Delay(80);
            await RenderResizeEvidence(Path.Combine(output, "05-resized-3d.png"));

            var legacyId = FurnitureItem.LegacyId(room.Id);
            var legacy = project.Furniture(legacyId);
            var legacyEdit = project.BeginFurnitureResize(legacyId);
            ResizeRequire(project.ResizeFurniture(legacyEdit, new FurnitureSize(legacy.Width * 1.25, legacy.Depth * 1.25, legacy.Height * 1.25)),
                "The legacy bench could not resize: " + project.Status);
            ResizeRequire(!project.State.HasBench && project.ActiveRoom.Furniture.Any(item => item.Id == legacyId && item.Size != null),
                "The resized legacy bench was not promoted to explicit saved furniture.");
            var wallEdit = project.BeginFurnitureResize(wall.Id);
            ResizeRequire(project.ResizeFurniture(wallEdit, new FurnitureSize(wall.Width * 1.1, wall.Depth * .8, wall.Height * .9)),
                "The supported wall table could not resize: " + project.Status);
            var sizedWall = project.Furniture(wall.Id);
            ResizeRequire(sizedWall.Mount.Edge == wall.Mount.Edge && sizedWall.Mount.Offset == wall.Mount.Offset && sizedWall.Elevation == wall.Elevation,
                "The mounting anchor changed.");
            CheckResizedCollider(sizedWall);
            var invalid = project.BeginFurnitureResize(a.Id);
            var validFloor = project.Floor;
            ResizeRequire(!project.ResizeFurniture(invalid, new FurnitureSize(100, 100, 100)) && project.Floor == validFloor,
                "An invalid enlargement was not rejected atomically.");
            project.CancelFurnitureResize(invalid);
            ResizeRequire(project.ToggleFurnitureLock(b.Id) && project.BeginFurnitureResize(b.Id) == null,
                "Locked furniture allowed resizing.");
            ResizeRequire(project.ToggleFurnitureLock(b.Id), "Could not restore the fixture lock state.");
            ResizeRequire(project.SelectLevel(upper.Id) && project.SelectLevel(ground.Id), "Could not change levels after resizing.");
            preview.SelectFurniture(a.Id);
            ResizeRequire(project.ActiveLevel.SourceTag == ground.SourceTag &&
                (project.ActiveLevel.Alignment - ground.Alignment).Length < PlanGeometry.Epsilon,
                "Resizing changed source or alignment metadata.");
            ResizeRequire(project.Save(), "Could not save all resized items.");
            report["uniform"] = true;
            report["independentAxes"] = true;
            report["cancelAndNoop"] = true;
            report["oneStepUndoRedo"] = true;
            report["siblingIsolation"] = true;
            report["legacyPromotion"] = true;
            report["wallSupport"] = true;
            report["invalidAtomicity"] = true;
            report["locksAndLevels"] = true;
        }

        JObject ResizingSnapshot() => new()
        {
            ["activeLevel"] = project.ActiveLevel.Id,
            ["levels"] = JArray.FromObject(project.Levels)
        };

        void PressResizeControl(string name)
        {
            var button = FindObjectsByType<Button>(FindObjectsSortMode.None).SingleOrDefault(control => control.name == name);
            ResizeRequire(button && button.IsInteractable(), "Missing or disabled Size control: " + name);
            button.onClick.Invoke();
        }

        async Task WaitForResizeModels()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < 30)
            {
                if (project.ActiveRoom.Furnishings.All(item => project.FurnitureTransform(item.Id) is Transform root &&
                    root.GetComponentsInChildren<MeshFilter>().Any(filter => filter.sharedMesh))) return;
                await Task.Delay(30);
            }
            throw new IOException("A sizing acceptance model did not attach.");
        }

        void CheckResizedCollider(FurnitureItem item)
        {
            Physics.SyncTransforms();
            var root = project.FurnitureTransform(item.Id);
            ResizeRequire(root, "Missing resized object transform.");
            var box = root.GetComponent<BoxCollider>();
            var effective = Vector3.Scale(box.size, root.localScale);
            ResizeRequire(Math.Abs(effective.x - item.Width) < .001 && Math.Abs(effective.y - item.Height) < .001 &&
                Math.Abs(effective.z - item.Depth) < .001, "The physical collider does not match the instance size.");
        }

        async Task RenderResizeEvidence(string path, int width = 390, int height = 844)
        {
            // Render the actual scene and UI through Unity's camera into a private
            // render target. No screen/window/desktop capture API is used.
            var camera = preview.Camera;
            var oldMode = canvas.renderMode;
            var oldCamera = canvas.worldCamera;
            float oldPlane = canvas.planeDistance, oldAspect = camera.aspect;
            var oldRect = camera.rect;
            var previous = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.rect = new Rect(0, 0, 1, 1);
                camera.aspect = width / (float)height;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                // TMP caches scale for its SDF shader. Settle and regenerate the
                // glyph meshes after changing from overlay to camera rendering.
                int firstFrame = Time.frameCount;
                var settle = System.Diagnostics.Stopwatch.StartNew();
                while (Time.frameCount < firstFrame + 3 && settle.Elapsed.TotalSeconds < 5)
                    await Task.Delay(20);
                var labels = canvas.GetComponentsInChildren<TMP_Text>()
                    .Where(label => label.isActiveAndEnabled && !string.IsNullOrWhiteSpace(label.text)).ToArray();
                foreach (var label in labels) label.ForceMeshUpdate(true, true);
                Canvas.ForceUpdateCanvases();
                ResizeRequire(labels.Length > 0 && labels.All(label => label.textInfo.characterInfo
                    .Take(label.textInfo.characterCount).Any(character => character.isVisible) &&
                    label.textInfo.meshInfo.Any(mesh => mesh.vertexCount > 0)),
                    "UI text did not produce visible glyph geometry after settling.");
                if (page == Page.FurnitureSize)
                    ResizeRequire(furnitureSizeInputs.All(field => field.textComponent.text.TrimEnd('\u200B') == field.text &&
                        field.textComponent.textInfo.characterCount > 0), "Size field glyphs are not ready.");
                File.WriteAllText(Path.ChangeExtension(path, ".text.json"), JArray.FromObject(labels.Select(label => new
                {
                    text = label.text,
                    visibleGlyphs = label.textInfo.characterInfo.Take(label.textInfo.characterCount).Count(character => character.isVisible),
                    vertices = label.textInfo.meshInfo.Sum(mesh => mesh.vertexCount)
                })).ToString(Formatting.Indented));
                target.Create();
                var request = new RenderPipeline.StandardRequest { destination = target };
                ResizeRequire(RenderPipeline.SupportsRenderRequest(camera, request), "Offscreen rendering is unavailable.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                canvas.renderMode = oldMode;
                canvas.worldCamera = oldCamera;
                canvas.planeDistance = oldPlane;
                camera.rect = oldRect;
                camera.aspect = oldAspect;
                Canvas.ForceUpdateCanvases();
                foreach (var label in canvas.GetComponentsInChildren<TMP_Text>()) label.ForceMeshUpdate(true, true);
                target.Release();
                Destroy(target);
                Destroy(pixels);
            }
        }

        static void ResizeRequire(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message ?? "Object sizing acceptance failed.");
        }
    }
}
#endif

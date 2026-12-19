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
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Bounded ordinary-player smoke and private render evidence. No capture,
        // profiling loop, external socket or automatic normal-startup behaviour.
        async void RunEditorRedesignAcceptance()
        {
            var args = Environment.GetCommandLineArgs();
            bool reopen = args.Contains("-oisReopenEditorRedesign");
            int mode = Array.IndexOf(args, reopen ? "-oisReopenEditorRedesign" : "-oisVerifyEditorRedesign");
            int save = Array.IndexOf(args, "-oisSaveDirectory");
            string reportPath = null;
            var report = new JObject { ["phase"] = reopen ? "reopen" : "create", ["physicalPhoneTested"] = false };
            bool hadPreference = PlayerPrefs.HasKey(CataloguePreferenceKey);
            string preference = PlayerPrefs.GetString(CataloguePreferenceKey);
            var settings = InputSystem.settings;
            var oldBackground = settings.backgroundBehavior;
            var oldUpdate = settings.updateMode;
            bool oldRunInBackground = Application.runInBackground;
            Touchscreen touch = null;
            try
            {
                ResizeRequire(mode >= 0 && mode + 1 < args.Length && Path.IsPathFullyQualified(args[mode + 1]) &&
                    save >= 0 && save + 1 < args.Length && Path.IsPathFullyQualified(args[save + 1]), "Use absolute report and isolated save paths.");
                reportPath = args[mode + 1];
                ResizeRequire(!File.Exists(reportPath), "The acceptance report already exists.");
                string output = Path.GetDirectoryName(reportPath);
                string expected = Path.Combine(output, "expected-editor-floor.json");
                Directory.CreateDirectory(output);
                Application.runInBackground = true;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                unit = MeasurementUnit.Metres;
                PreviewProfile = new PhoneLayout.Profile(390, 844, 47, 34);
                await Task.Delay(150);
                if (reopen)
                {
                    ResizeRequire(File.Exists(expected) && project.OpenSaved(), "Could not reopen the isolated editor fixture.");
                    ResizeRequire(JToken.DeepEquals(JObject.Parse(File.ReadAllText(expected)), JObject.FromObject(project.Floor)),
                        "Fresh-process reopen changed the exact saved furniture/support/wall data.");
                    ResizeRequire(project.CanUndo, "Saved edit history was not restored.");
                    var reopened = project.Floor;
                    project.Undo(false); project.Undo(true);
                    ResizeRequire(JToken.DeepEquals(JObject.FromObject(reopened), JObject.FromObject(project.Floor)), "Reopened Undo/redo changed the fixture.");
                    preview.SetView(RoomView.Plan); Show(Page.Editor);
                    await RenderResizeEvidence(Path.Combine(output, "07-fresh-reopen.png"));
                    report["exactReopenAndHistory"] = true;
                }
                else
                {
                    ResizeRequire(!Directory.Exists(args[save + 1]) && !File.Exists(expected), "Create requires a fresh isolated save directory.");
                    ResizeRequire(project.Create(new RoomState(6, 6, 3)), project.Status);
                    preview.SetView(RoomView.Plan); Show(Page.Editor);
                    PressResizeControl("Add");
                    var search = GameObject.Find("Search furniture").GetComponent<TMP_InputField>();
                    search.text = "Side table";
                    await Task.Delay(80);
                    PressResizeControl("Preview Side table");
                    await WaitForPendingRepairModel();
                    var pending = PendingFurniture;
                    ResizeRequire(pending != null && GameObject.Find("Place item") == null, "Placement still requires confirmation.");
                    touch = InputSystem.AddDevice<Touchscreen>();
                    await Task.Delay(100);
                    var point = (Vector2)preview.Camera.WorldToScreenPoint(new Vector3(1.4f, 0, 1.4f));
                    ResizeRequire(IsInStage(point), "Tap-away point is outside the editor stage.");
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 51, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                    await Task.Delay(100);
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 51, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                    await Task.Delay(100);
                    ResizeRequire(PendingFurniture == null && project.Furniture(pending.Id)?.SameAs(pending) == true,
                        "The ordinary touch event path did not keep the valid object.");
                    var table = project.Furniture(pending.Id);
                    var decor = new FurnitureItem("supported-decor", FurnitureAsset.Stool.Revision, table.Center, 0)
                        .WithSize(new FurnitureSize(.15, .15, .2));
                    decor = project.ResolveFurnitureSupport(decor);
                    ResizeRequire(decor?.Support?.ItemId == table.Id && project.SetFurniture(project.Floor, decor), "Supported placement failed.");
                    preview.SelectFurniture(table.Id); Show(Page.Editor);
                    await RenderResizeEvidence(Path.Combine(output, "01-selection-plan.png"));
                    OpenFurnitureSize(table);
                    var width = GameObject.Find("Width input").GetComponent<TMP_InputField>();
                    ExecuteEvents.Execute(width.gameObject, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
                    ResizeRequire(NumericKeypadOpen && width.shouldHideSoftKeyboard, "The in-app keypad did not open.");
                    await RenderResizeEvidence(Path.Combine(output, "02-numeric-keypad.png"));
                    foreach (string key in new[] { "0", ".", "8" }) PressResizeControl("Key " + key);
                    PressResizeControl("Keypad Done");
                    ResizeRequire(!NumericKeypadOpen, "Done did not close the keypad.");
                    await RenderResizeEvidence(Path.Combine(output, "03-scale-preview.png"));
                    PressResizeControl("Apply");
                    ResizeRequire(Math.Abs(project.Furniture(table.Id).Width - .8) < 1e-8, "Size was not applied.");
                    var resized = project.Floor;
                    project.Undo(false); ResizeRequire(project.Furniture(table.Id).SameAs(table), "Undo lost the original item.");
                    project.Undo(true); ResizeRequire(project.Floor == resized, "Redo lost the resized item.");
                    var pose = project.BeginFurniturePose(table.Id);
                    ResizeRequire(project.ApplyFurniturePose(pose, new(.5, .5), 45, 0), "Position and rotation failed.");
                    ResizeRequire(project.Furniture(decor.Id).Support.ItemId == table.Id, "Support identity changed.");
                    var walls = project.Floor.Walls().Where(wall => wall.Faces[0].Edge is 1 or 2).ToArray();
                    ResizeRequire(project.ApplyWallEdit(project.Floor, project.Floor.WithoutWalls(walls)), "Permanent wall delete failed.");
                    ResizeRequire(project.Walls.Count(wall => wall.Removed) == 2, "Deleted walls remain present.");
                    preview.ClearSelection(); Show(Page.Editor);
                    await RenderResizeEvidence(Path.Combine(output, "04-deleted-walls-plan.png"));
                    preview.SetView(RoomView.Orbit); preview.SelectFurniture(table.Id); Show(Page.Editor);
                    await RenderResizeEvidence(Path.Combine(output, "05-selection-glass-3d.png"));
                    ResizeRequire(project.Save(), project.Status);
                    File.WriteAllText(expected, JObject.FromObject(project.Floor).ToString(Formatting.Indented));
                    report["tapAwayIdentity"] = report["keypad"] = report["resizeUndoRedo"] = report["supportedPose"] = report["permanentWallDeletion"] = true;
                }
                report["passed"] = true;
                File.WriteAllText(reportPath, report.ToString(Formatting.Indented));
                Application.Quit(0);
            }
            catch (Exception error)
            {
                report["passed"] = false; report["error"] = error.ToString();
                if (reportPath != null) File.WriteAllText(reportPath, report.ToString(Formatting.Indented));
                Debug.LogError("Editor redesign acceptance failed: " + error); Application.Quit(1);
            }
            finally
            {
                if (touch?.added == true) InputSystem.RemoveDevice(touch);
                settings.backgroundBehavior = oldBackground; settings.updateMode = oldUpdate;
                Application.runInBackground = oldRunInBackground;
                if (hadPreference) PlayerPrefs.SetString(CataloguePreferenceKey, preference); else PlayerPrefs.DeleteKey(CataloguePreferenceKey);
                PlayerPrefs.Save();
            }
        }
    }
}
#endif

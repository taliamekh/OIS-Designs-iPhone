#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Optional local content-authoring recipe. Every mutation goes through the
        // same validated, undoable project commands used by the ordinary editor.
        // Room polygons and names are never supplied to recognition by this recipe.
        async Task AuthorShowcase(JObject recipe, JObject result, string reportPath)
        {
            result["showcaseRecipe"] = recipe.DeepClone();
            SetView(RoomView.Orbit);
            var operations = new JArray();
            result["showcaseOperations"] = operations;
            foreach (JObject edit in recipe["roomEdits"] ?? new JArray())
            {
                SelectShowcaseRoom(edit);
                var before = project.State;
                double width = edit.Value<double?>("width") ?? before.Width;
                double depth = edit.Value<double?>("depth") ?? before.Depth;
                double height = edit.Value<double?>("height") ?? before.Height;
                string name = edit.Value<string>("name") ?? project.ActiveRoom.Name;
                var affected = project.AffectedConnectedRoomNames(width, depth);
                bool connected = edit.Value<bool?>("connected") == true;
                bool accepted = connected ? project.ResizeConnectedLayout(width, depth, height, name)
                    : project.EditRoom(name, width, depth, height);
                operations.Add(new JObject { ["operation"] = "room-edit", ["level"] = project.ActiveLevel.Name,
                    ["room"] = name, ["before"] = new JArray(before.Width, before.Depth, before.Height),
                    ["requested"] = new JArray(width, depth, height), ["connectedPreview"] = JArray.FromObject(affected),
                    ["connectedConfirmedByRecipe"] = connected, ["accepted"] = accepted,
                    ["basis"] = edit["basis"]?.DeepClone(), ["status"] = project.Status });
                Check(accepted, "Showcase room correction: " + project.Status);
            }
            foreach (JObject opening in recipe["openings"] ?? new JArray())
            {
                SelectShowcaseRoom(opening);
                int edge = opening.Value<int>("edge");
                var wall = project.Walls.Where(w => w.Faces.Any(f => f.Room.Id == project.ActiveRoom.Id && f.Edge == edge))
                    .OrderByDescending(w => w.Length).First();
                var face = wall.Faces.First(f => f.Room.Id == project.ActiveRoom.Id && f.Edge == edge);
                var proposal = PlanOpening.OnWall(opening.Value<string>("id"), wall, face,
                    Enum.Parse<OpeningKind>(opening.Value<string>("kind")), opening.Value<double>("offset"),
                    opening.Value<double>("width"), opening.Value<double?>("height") ?? 2.1,
                    opening.Value<double?>("sill") ?? 0, true, opening.Value<bool?>("intoRoom") ?? true);
                bool accepted = project.ApplyOpening(proposal);
                operations.Add(new JObject { ["operation"] = "opening", ["request"] = opening.DeepClone(),
                    ["accepted"] = accepted, ["status"] = project.Status });
                Check(accepted, "Showcase opening correction: " + project.Status);
            }
            foreach (JObject finish in recipe["finishes"] ?? new JArray())
            {
                SelectShowcaseRoom(finish);
                var floor = Enum.Parse<FloorFinish>(finish.Value<string>("floor"));
                var surfaces = new RoomSurfaces(finish.Value<double?>("repeat") ?? SurfaceLibrary.Repeat(floor),
                    finish.Value<double?>("angle") ?? 0,
                    new TrimSpec(Enum.Parse<TrimProfile>(finish.Value<string>("trim") ?? "Flat"), .08, .006, "F3F0E8", FinishSheen.Satin));
                var material = Enum.Parse<WallMaterial>(finish.Value<string>("wallMaterial") ?? "Plaster");
                for (int edge = 0; edge < project.ActiveRoom.Inside().Length; edge++)
                    surfaces = surfaces.WithWall(edge, new WallCoating(material,
                        finish.Value<string>("wallColour") ?? "F2EEE5", FinishSheen.Matte));
                bool accepted = project.ApplySurfaces(surfaces, floor);
                operations.Add(new JObject { ["operation"] = "finish", ["level"] = project.ActiveLevel.Name,
                    ["room"] = project.ActiveRoom.Name, ["accepted"] = accepted, ["status"] = project.Status });
                Check(accepted, "Showcase finish " + project.ActiveRoom.Name + ": " + project.Status);
            }
            foreach (JObject placement in recipe["furniture"] ?? new JArray())
            {
                SelectShowcaseRoom(placement);
                var asset = FurnitureAsset.Browse.Single(a => a.CatalogueId == placement.Value<string>("asset"));
                var point = placement["position"];
                var local = new PlanPoint(point?[0].Value<double>() ?? 0, point?[1].Value<double>() ?? 0);
                if (placement.Value<bool?>("world") == true) local -= project.ActiveRoom.Center;
                var item = new FurnitureItem(placement.Value<string>("id"), asset.Revision, local,
                    placement.Value<double?>("yaw") ?? 0);
                if (placement["mount"] is JObject mount)
                    item = FurnitureMount.OnFace(item, project.ActiveRoom, mount.Value<int>("edge"),
                        mount.Value<double>("offset"), mount.Value<double>("elevation"));
                Check(item != null, "Cannot mount " + asset.Name);
                if (placement["colours"] is JObject colours)
                    foreach (var colour in colours.Properties()) item = item.WithColour(colour.Name, colour.Value.Value<string>());
                string error = project.PreviewFurniture(item);
                bool accepted = error == null && (project.Furniture(item.Id)?.SameAs(item) == true ||
                    project.SetFurniture(project.Floor, item));
                operations.Add(new JObject { ["operation"] = "furniture", ["id"] = item.Id,
                    ["level"] = project.ActiveLevel.Name, ["room"] = project.ActiveRoom.Name,
                    ["asset"] = asset.CatalogueId, ["revision"] = asset.Revision,
                    ["pose"] = JToken.FromObject(item), ["accepted"] = accepted,
                    ["error"] = error ?? (accepted ? null : project.Status) });
                Check(accepted, "Showcase placement " + item.Id + " (" + asset.Name + "): " + (error ?? project.Status));
            }
            Check(project.Save(), "Cannot save the furnished showcase.");
            string slot = Path.GetDirectoryName(project.ReferenceDirectory);
            File.WriteAllText(Path.Combine(slot, "title.txt"), PlanImportSession.CleanName(
                recipe.Value<string>("title"), "Wilford Light", 50));
            string expected = ShowcaseSnapshot();
            result["showcaseSnapshot"] = JToken.Parse(expected);
            result["showcaseTitle"] = recipe.Value<string>("title");
            result["showcaseProjectDirectory"] = slot;
            result["showcaseRecipe"] = recipe.DeepClone();
            Check(project.Close() && project.OpenSaved(project.HomeStore.ForProject(result.Value<string>("projectId"))),
                "Cannot reopen the furnished showcase.");
            Check(ShowcaseSnapshot() == expected, "In-process reopen changed the furnished project.");
            result["savedReopened"] = true;
            result["disposition"] = "furnished-source-reviewed-showcase";
            await CaptureShowcase(recipe, reportPath, result);
            Check(project.Close(), "Cannot close the furnished showcase.");
            Show(Page.Projects);
        }

        void SelectShowcaseRoom(JObject instruction)
        {
            SetView(RoomView.Orbit);
            string levelName = instruction.Value<string>("level");
            var level = project.Levels.Single(l => l.Name == levelName);
            Check(project.SelectLevel(level.Id), "Cannot select " + levelName);
            string roomName = instruction.Value<string>("room");
            var room = project.Floor.Rooms.Single(r => r.Name == roomName);
            Check(project.SelectRoom(room.Id), "Cannot select " + roomName);
        }

        string ShowcaseSnapshot() => JsonConvert.SerializeObject(project.Levels, Formatting.None);

        async void RunShowcaseReview()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-oisReviewShowcase");
            int continuation = Array.IndexOf(args, "-oisContinueShowcase");
            if (index < 0 && continuation < 0) return;
            if (continuation >= 0) index = continuation;
            try
            {
                Application.runInBackground = true;
                await Task.Yield();
                string path = Path.GetFullPath(args[index + 1]);
                var source = JArray.Parse(File.ReadAllText(path)).OfType<JObject>().Single(r => r["showcaseRecipe"] != null);
                Check(project.OpenSaved(project.HomeStore.ForProject(source.Value<string>("projectId"))), "Cannot open retained showcase.");
                if (continuation >= 0)
                {
                    int recipeIndex = Array.IndexOf(args, "-oisShowcaseRecipe");
                    Check(recipeIndex >= 0, "Specify the local authoring recipe manifest.");
                    var recipeManifest = JObject.Parse(File.ReadAllText(Path.GetFullPath(args[recipeIndex + 1])));
                    var recipe = (JObject)recipeManifest["cases"][0]["showcase"];
                    source.Remove("error");
                    int destination = Array.IndexOf(args, "-oisReplayReport");
                    string report = destination >= 0 ? Path.GetFullPath(args[destination + 1]) : path;
                    try { await AuthorShowcase(recipe, source, report); }
                    catch (Exception error)
                    {
                        source["error"] = error.Message;
                        SetView(RoomView.Orbit);
                        source["partialAuthoringSaved"] = project.Save();
                    }
                    WriteRealPlanReport(report, new JArray(source));
                    Application.Quit(source["error"] == null ? 0 : 1);
                    return;
                }
                Check(JToken.DeepEquals(JToken.Parse(ShowcaseSnapshot()), source["showcaseSnapshot"]),
                    "Full-process reopen changed furniture, materials, names, dimensions or level placement.");
                var verification = new JObject { ["projectId"] = source["projectId"], ["fullProcessReopen"] = true,
                    ["snapshotEqual"] = true, ["unity"] = Application.unityVersion,
                    ["verifiedUtc"] = DateTime.UtcNow.ToString("O") };
                await CaptureShowcase((JObject)source["showcaseRecipe"], path, verification);
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(path), "showcase-reopen-verification.json"), verification.ToString());
                SetView(RoomView.Orbit);
                project.SelectLevel(project.Levels[0].Id);
                project.SelectRoom(project.Floor.Rooms.Single(r => r.Name == "Dining/Lounge").Id);
                preview.Fit(RoomFit.Room);
                Show(Page.Editor);
                if (Array.IndexOf(args, "-oisCaptureExit") >= 0) Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogError("OIS showcase review FAILED: " + error);
                Application.Quit(1);
            }
        }

        async Task CaptureShowcase(JObject recipe, string reportPath, JObject result)
        {
            string folder = Path.Combine(Path.GetDirectoryName(reportPath), "showcase-captures");
            var args = Environment.GetCommandLineArgs();
            int directory = Array.IndexOf(args, "-oisShowcaseCaptureDirectory");
            if (directory >= 0) folder = Path.GetFullPath(args[directory + 1]);
            Directory.CreateDirectory(folder);
            var captures = new JArray();
            result["showcaseCaptures"] = captures;
            foreach (JObject capture in recipe["captures"] ?? new JArray())
            {
                SelectShowcaseRoom(capture);
                var view = Enum.Parse<RoomView>(capture.Value<string>("view"));
                SetView(view);
                if (view != RoomView.Walk) preview.Fit(view == RoomView.House ? RoomFit.House :
                    capture.Value<bool?>("wholeFloor") == true ? RoomFit.Floor : RoomFit.Room);
                Show(capture["uiPage"] != null ? Enum.Parse<Page>(capture.Value<string>("uiPage")) : Page.Editor);
                await Task.Delay(1200);
                await WaitShowcaseModels();
                string name = capture.Value<string>("name");
                string output = Path.Combine(folder, name + ".png");
                if (capture.Value<bool?>("ui") == true)
                {
                    ScreenCapture.CaptureScreenshot(output);
                    await Task.Delay(300);
                }
                else RenderShowcase(output, capture);
                captures.Add(new JObject { ["name"] = name, ["path"] = output,
                    ["level"] = project.ActiveLevel.Name, ["mode"] = view.ToString(),
                    ["actualUnityRender"] = true, ["includesEditorUI"] = capture.Value<bool?>("ui") == true,
                    ["captureMethod"] = capture.Value<bool?>("ui") == true ? "Unity screen framebuffer with ordinary editor UI" :
                        capture["eye"] != null ? "Custom camera pose; actual project geometry in Unity URP" : "Unity URP floor-plan camera",
                    ["requestedCamera"] = capture["eye"] != null ? new JObject { ["eye"] = capture["eye"].DeepClone(),
                        ["look"] = capture["look"].DeepClone(), ["fov"] = capture["fov"]?.DeepClone() } : null });
                if (view == RoomView.Walk)
                {
                    Check(!project.Editable, "Walk mode allowed editing.");
                    var before = preview.Camera.transform.position;
                    preview.Step(.2f);
                    if (Vector3.Distance(before, preview.Camera.transform.position) < .001f)
                        preview.MoveWalk(new Vector2(-.2f, 0), .24f);
                    if (Vector3.Distance(before, preview.Camera.transform.position) < .001f)
                        preview.MoveWalk(new Vector2(.2f, 0), .24f);
                    if (Vector3.Distance(before, preview.Camera.transform.position) < .001f)
                        preview.Step(-.2f);
                    captures.Last["walkStepDistance"] = Vector3.Distance(before, preview.Camera.transform.position);
                    Check(Vector3.Distance(before, preview.Camera.transform.position) > .001f,
                        "The ordinary Walk camera could not move in " + project.ActiveRoom.Name);
                }
            }
        }

        async Task WaitShowcaseModels()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 30)
            {
                bool loaded = true;
                foreach (var level in project.Levels)
                {
                    var renderer = project.RendererFor(level.Id);
                    if (!renderer) continue;
                    foreach (var room in level.Plan.Rooms)
                    foreach (var item in room.Furnishings)
                    {
                        var root = renderer.FurnitureTransform(item.Id);
                        if (!root || item.Asset.Entry != null && !root.Find("Model")) loaded = false;
                    }
                }
                if (loaded) return;
                await Task.Delay(40);
            }
            throw new IOException("One or more showcase catalogue models did not attach in 30 seconds.");
        }

        void RenderShowcase(string output, JObject instruction)
        {
            var camera = preview.Camera;
            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            var viewport = camera.rect;
            float field = camera.fieldOfView, size = camera.orthographicSize, aspect = camera.aspect;
            int width = instruction.Value<int?>("width") ?? 1920, height = instruction.Value<int?>("height") ?? 1080;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            try
            {
                camera.rect = new Rect(0, 0, 1, 1);
                camera.aspect = (float)width / height;
                if (instruction["eye"] is JArray eye && instruction["look"] is JArray look)
                {
                    Vector3 Point(JArray a) => new(a[0].Value<float>(), a[1].Value<float>(), a[2].Value<float>());
                    var at = Point(eye);
                    camera.transform.SetPositionAndRotation(at, Quaternion.LookRotation(Point(look) - at));
                    camera.fieldOfView = instruction.Value<float?>("fov") ?? 58;
                }
                else if (camera.orthographic)
                {
                    var bounds = project.FitBounds(RoomFit.Floor);
                    camera.orthographicSize = Mathf.Max(bounds.size.z * .57f, bounds.size.x * .57f / camera.aspect);
                    camera.transform.SetPositionAndRotation(bounds.center + Vector3.up * 15, Quaternion.Euler(90, 0, 0));
                }
                project.UpdateShell(preview.View, camera.transform.position);
                target.Create();
                var request = new RenderPipeline.StandardRequest { destination = target };
                Check(RenderPipeline.SupportsRenderRequest(camera, request), "Renderer cannot capture the showcase.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                var colors = pixels.GetPixels32();
                Check(colors.Max(c => c.r + c.g + c.b) - colors.Min(c => c.r + c.g + c.b) > 30, "Blank showcase render.");
                File.WriteAllBytes(output, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = active;
                camera.transform.SetPositionAndRotation(position, rotation);
                camera.rect = viewport;
                camera.fieldOfView = field;
                camera.orthographicSize = size;
                camera.aspect = aspect;
                project.UpdateShell(preview.View, position);
                target.Release();
                Destroy(target);
                Destroy(pixels);
            }
        }
    }
}
#endif

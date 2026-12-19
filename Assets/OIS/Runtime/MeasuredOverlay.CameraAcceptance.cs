#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Only the central exclusive -oisVerifyCameraRepairs mode enters this
        // isolated ordinary-player acceptance. Normal launch injects no inputs.
        async Task VerifyCameraRepairFlow(string output, JObject report)
        {
            SetView(RoomView.Orbit); Show(Page.Editor);
            preview.Fit(RoomFit.Room);
            preview.Navigate(new Vector2(97, -12), false);
            preview.SetZoom(1.17f);
            preview.SelectFurniture("size-sofa-a");
            await Task.Delay(100);
            var camera = preview.Camera;
            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            float lens = camera.fieldOfView;
            var floor = project.Floor;
            bool dirty = project.Dirty;
            string selected = preview.FurnitureId;
            await RenderResizeEvidence(Path.Combine(output, "13-free-before-walk.png"));
            PressResizeControl("Camera ball");
            await Task.Delay(100);
            ResizeRequire(preview.View == RoomView.Walk, "The production motion control did not enter Walk.");
            float horizontal = Camera.VerticalToHorizontalFieldOfView(camera.fieldOfView, camera.aspect);
            ResizeRequire(horizontal >= 40 && horizontal <= 55 && camera.fieldOfView <= 95,
                "Portrait Walk still uses an excessively narrow lens.");
            ResizeRequire(Math.Abs(camera.transform.position.y - project.LevelOffset.y - 1.62) < .001,
                "Walk changed real-scale eye height.");
            await RenderResizeEvidence(Path.Combine(output, "14-walk-portrait.png"));
            PressResizeControl("Camera ball");
            await Task.Delay(100);
            ResizeRequire(preview.View == RoomView.Orbit && Vector3.Distance(camera.transform.position, position) < .002 &&
                Quaternion.Angle(camera.transform.rotation, rotation) < .05 && Math.Abs(camera.fieldOfView - lens) < .001 &&
                Math.Abs(preview.Zoom - 1.17f) < .001 && preview.FurnitureId == selected,
                "Normal Walk exit did not restore the production Free camera/lens/selection.");
            ResizeRequire(project.Floor == floor && project.Dirty == dirty,
                "Camera-only interaction changed the committed project.");
            await RenderResizeEvidence(Path.Combine(output, "15-free-restored.png"));
            var geometry = project.RendererFor(project.ActiveLevel.Id);
            var walls = project.Floor.Walls();
            var visibility = walls.Select(w => geometry.WallVisual(w).gameObject.activeInHierarchy).ToArray();
            preview.Navigate(new Vector2(720, 0), false);
            await Task.Delay(80);
            ResizeRequire(Quaternion.Angle(camera.transform.rotation, rotation) > 140,
                "Free navigation remains clamped to its original side.");
            ResizeRequire(!walls.Select(w => geometry.WallVisual(w).gameObject.activeInHierarchy).SequenceEqual(visibility),
                "Foreground walls did not change after a half turn.");
            await RenderResizeEvidence(Path.Combine(output, "16-free-opposite-side.png"));
            project.SetCutaway(false);
            ResizeRequire(walls.All(w => geometry.WallVisual(w).gameObject.activeInHierarchy), "Show walls did not restore the complete shell.");
            project.SetCutaway(true);
            preview.Navigate(new Vector2(720, 0), false);
            await Task.Delay(80);
            ResizeRequire(Quaternion.Angle(camera.transform.rotation, rotation) < .05,
                "A full Free turn did not return to the original heading.");
            PressResizeControl("Camera ball");
            ResizeRequire(preview.View == RoomView.Walk && project.SelectLevel("size-upper"), project.Status);
            PressResizeControl("Camera ball");
            await Task.Delay(80);
            ResizeRequire(preview.View == RoomView.Orbit && project.ActiveLevel.Id == "size-upper",
                "Leaving Walk discarded the explicitly chosen upper level.");
            await RenderResizeEvidence(Path.Combine(output, "17-upper-context-retained.png"));
            ResizeRequire(project.SelectLevel("size-ground"), project.Status);
            SetView(RoomView.Plan); Show(Page.Editor);
            report["cameraRepairs"] = new JObject {
                ["portraitHorizontalFov"] = horizontal, ["normalReturnPoseLensSelection"] = true,
                ["fullAroundFree"] = true, ["angleDependentWalls"] = true,
                ["showWallsRestoresShell"] = true, ["explicitWalkLevelRetained"] = true,
                ["cameraDoesNotEditModel"] = true, ["actualWindow"] = new JArray(Screen.width, Screen.height),
                ["nativeDeviceAcceptance"] = false
            };
        }
    }
}
#endif

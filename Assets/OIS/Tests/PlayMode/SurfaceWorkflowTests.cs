using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class SurfaceWorkflowTests
    {
        static readonly string[] Portraits = { "320 stress", "13", "13 Pro Max" };

        [UnityTest]
        public IEnumerator SurfacesStayMeasuredAndReopen([ValueSource(nameof(Portraits))] string portrait)
        {
            string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ois-finish-" + Guid.NewGuid().ToString("N"))).FullName;
            string output = Application.isEditor ? null : Environment.GetEnvironmentVariable("OIS_PHASE10_CAPTURE");
            int initialUnit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            string initialPaint = PlayerPrefs.GetString(MeasuredOverlay.PaintKey, "");
            var initialWindow = (Screen.width, Screen.height, Screen.fullScreenMode);
            var profile = PhoneLayoutTests.ProfileFor(portrait);
            if (output != null && portrait != "13") output = Path.Combine(output, portrait.Replace(' ', '-'));
            try
            {
                PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
                if (output != null)
                {
                    Screen.SetResolution(profile.Width, profile.Height, FullScreenMode.Windowed);
                    for (int frame = 0; frame < 30 && (Screen.width != profile.Width || Screen.height != profile.Height); frame++)
                        yield return null;
                }
                var maps = Enum.GetValues(typeof(FloorFinish)).Cast<FloorFinish>()
                    .Select(finish => SurfaceLibrary.Load(SurfaceLibrary.Id(finish))).ToArray();
                Assert.That(maps.Length, Is.EqualTo(30));
                Assert.That(maps.All(m => m && m.mainTexture && m.GetTexture("_BumpMap") && m.GetTexture("_MetallicGlossMap")), Is.True);
                Assert.That(maps.Select(m => m.mainTexture).Distinct().Count(), Is.EqualTo(29), "Oak herringbone reuses authentic oak grain on a different physical board pattern.");

                var store = Seed(folder);
                if (output != null && portrait == "13") Seed(Path.Combine(output, "fixture"));
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = profile;
                project.UseStore(store);
                yield return Press("Settings");
                yield return Press("Done");
                yield return Press("Open saved room");
                yield return CatalogueImportTests.Until(() => project.ActiveRoom.Furniture.All(item =>
                    project.FurnitureTransform(item.Id)?.GetComponentInChildren<MeshRenderer>() != null));
                Assert.That(project.State.Width, Is.EqualTo(3.2));
                yield return Press("3D");
                yield return Capture("orbit");
                yield return Press("Surfaces");
                yield return Press("Flooring");
                yield return Capture("floors");
                yield return Press("Choose floor material");
                yield return Press("Oak herringbone");
                yield return Press("Done");
                yield return Press("Apply floor layout");
                Assert.That(project.State.Finish, Is.EqualTo(FloorFinish.Herringbone));
                yield return Press("Surfaces");
                yield return Press("Flooring");
                Edit("Floor repeat", "1.50");
                Edit("Floor angle", "90");
                yield return Press("Apply floor layout");
                Assert.That(project.ActiveRoom.Surfaces.Repeat, Is.EqualTo(1.5));
                Assert.That(project.ActiveRoom.Surfaces.Angle, Is.EqualTo(90));
                var floor = GameObject.Find("Kitchen floor").GetComponent<MeshFilter>().sharedMesh;
                var (a, b) = (floor.vertices[0], floor.vertices[1]);
                Vector2 change = floor.uv[1] - floor.uv[0];
                Assert.That(change.magnitude, Is.EqualTo((b - a).magnitude / 1.5f).Within(.001));
                Assert.That(Mathf.Abs(change.x), Is.LessThan(.001));

                yield return Press("Surfaces");
                yield return Press("Walls");
                yield return Press("Finish target kitchen:wall:0");
                yield return Press("Finish target kitchen:wall:2");
                yield return Press("Category Paint");
                yield return Press(SurfaceLibrary.Name(WallMaterial.Plaster));
                yield return Press("Wall finish sheen");
                yield return Press("Category Colours");
                yield return ChooseWallColour("779382");
                yield return Capture("walls");
                yield return Press("Finish Done");
                Assert.That(project.ActiveRoom.Surfaces.Wall(2).Colour, Is.EqualTo("779382"));
                Assert.That(project.ActiveRoom.Surfaces.Wall(0).Colour, Is.EqualTo("EEECE6"));
                Assert.That(project.Floor.Rooms[1].Surfaces, Is.Null);
                var shading = GameObject.Find("Kitchen wall face 3").GetComponent<MeshRenderer>();
                Assert.That(shading.sharedMaterial.name, Does.Contain("779382"));

                yield return Press("Build");
                yield return Press("Trim");
                yield return Press("Next trim profile");
                Edit("Trim height", ".12");
                Edit("Trim projection", ".02");
                yield return Capture("trim");
                yield return Press("Apply trim");
                var room = project.ActiveRoom;
                Assert.That(room.Surfaces.TrimDefault.Height, Is.EqualTo(.12));
                Assert.That(room.Surfaces.TrimDefault.Projection, Is.EqualTo(.02));
                var runs = TrimRun.Along(room, 0, room.Surfaces.TrimDefault, project.Walls).ToArray();
                Assert.That(runs.Length, Is.EqualTo(2), "The trim terminates at both ends of the doorway casing.");
                Assert.That(runs[0].End, Is.LessThan(.73));

                var photo = new Texture2D(164, 90);
                photo.Apply();
                byte[] png = photo.EncodeToPNG();
                Object.Destroy(photo);
                string original = Path.Combine(folder, "ruler-photo.png");
                File.WriteAllBytes(original, png);
                var imported = TrimPhotoFiles.Read(original);
                TrimPhotoFiles.Keep(original, project.ReferenceDirectory, imported.sha);
                var reference = new TrimPhoto(imported.sha, .1, 120);
                Object.Destroy(imported.image);
                var previous = room.Surfaces.TrimDefault;
                Assert.That(project.ApplySurfaces(room.Surfaces.WithTrim(null,
                    new TrimSpec(previous.Profile, previous.Height, previous.Projection, previous.Colour, previous.Sheen, reference))), Is.True);

                yield return Press("Save");
                Assert.That(File.ReadAllText(Path.Combine(folder, "room.json")), Does.Contain("\"Version\":5"));
                yield return Press("Projects");
                yield return Press("Open saved room");
                Assert.That(project.ActiveRoom.Surfaces.TrimDefault.Photo.ReferenceMetres, Is.EqualTo(.1));
                var reopened = TrimPhotoFiles.Reopen(project.ReferenceDirectory, project.ActiveRoom.Surfaces.TrimDefault.Photo);
                Assert.That(reopened.width, Is.EqualTo(164));
                Object.Destroy(reopened);
                Assert.That(project.ActiveRoom.Surfaces.Wall(2).Colour, Is.EqualTo("779382"));
                Assert.That(project.ActiveRoom.Surfaces.Angle, Is.EqualTo(90));
                Assert.That(project.ActiveRoom.Surfaces.Wall(0).Colour, Is.EqualTo("EEECE6"));
                yield return Press("Undo");
                Assert.That(project.ActiveRoom.Surfaces.TrimDefault.Photo, Is.Null);
                yield return Press("Redo");
                Assert.That(project.ActiveRoom.Surfaces.TrimDefault.Photo.ReferencePixels, Is.EqualTo(120));

                project.Close(true);
                if (output != null && portrait == "13")
                {
                    project.UseStore(Seed(Path.Combine(output, "fixture")));
                    Assert.That(project.OpenSaved(), Is.True);
                    yield return CatalogueImportTests.Until(() => project.ActiveRoom.Furniture.All(item =>
                        project.FurnitureTransform(item.Id)?.GetComponentInChildren<MeshRenderer>() != null));
                    preview.SetView(RoomView.Walk);
                    preview.enabled = false;
                    preview.Overlay.enabled = false;
                    preview.Overlay.GetComponent<Canvas>().enabled = false;
                    Object.FindAnyObjectByType<RoomInput>().enabled = false;
                    Screen.SetResolution(654, 1282, FullScreenMode.Windowed);
                    for (int frame = 0; frame < 30 && (Screen.width != 654 || Screen.height != 1282); frame++)
                        yield return null;
                    var camera = preview.Camera;
                    camera.rect = new Rect(0, 0, 1, 1);
                    camera.fieldOfView = 98;
                    var eye = new Vector3(.5f, 2.1f, -1.28f);
                    camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(new Vector3(-.45f, 1.0f, .99f) - eye));
                    for (int frame = 0; frame < 8; frame++) yield return null;
                    yield return Capture("reference-camera", true);
                }

                IEnumerator Capture(string state, bool fullFrame = false)
                {
                    if (output == null) yield break;
                    yield return new WaitForEndOfFrame();
                    var screen = new Rect(0, 0, Screen.width, Screen.height);
                    var frame = fullFrame ? screen : profile.Fit(screen);
                    var screenshot = new Texture2D(Mathf.RoundToInt(frame.width), Mathf.RoundToInt(frame.height), TextureFormat.RGB24, false);
                    screenshot.ReadPixels(frame, 0, 0);
                    screenshot.Apply();
                    Directory.CreateDirectory(output);
                    File.WriteAllBytes(Path.Combine(output, state + ".png"), screenshot.EncodeToPNG());
                    Object.Destroy(screenshot);
                }
            }
            finally
            {
                if (initialPaint.Length == 0) PlayerPrefs.DeleteKey(MeasuredOverlay.PaintKey);
                else PlayerPrefs.SetString(MeasuredOverlay.PaintKey, initialPaint);
                if (initialUnit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
                else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, initialUnit);
                if (output != null) Screen.SetResolution(initialWindow.width, initialWindow.height, initialWindow.fullScreenMode);
                Directory.Delete(folder, true);
            }
        }

        static RoomSaveStore Seed(string path)
        {
            var store = new RoomSaveStore(path);
            if (store.HasSave) return store;
            var walls = RoomSurfaces.Default.WithTrim(null, new TrimSpec(TrimProfile.Ogee, .10, .015, "F5EEE2", FinishSheen.Satin));
            for (int edge = 0; edge < 4; edge++)
                walls = walls.WithWall(edge, new WallCoating(WallMaterial.SmoothPaint, "EEECE6", FinishSheen.Matte));
            walls = walls.WithWall(1, new WallCoating(WallMaterial.Tile, "FFFFFF", FinishSheen.Satin));
            var kitchen = new PlanRoom("kitchen", "Kitchen", RoomShape.Rectangle, default, new RoomState(3.2, 2.79, 2.6, finish: FloorFinish.Marble),
                surfaces: walls);
            var dining = new PlanRoom("dining", "Dining room", RoomShape.Rectangle, new PlanPoint(0, -3.025),
                new RoomState(3.2, 3.02, 2.6));
            var plan = new FloorPlan(new[] { kitchen, dining });
            var shared = plan.Walls().Single(wall => wall.Shared);
            var north = plan.Walls().Single(wall => wall.Faces.Count == 1 && wall.Faces[0].Room.Id == kitchen.Id && wall.Faces[0].Edge == 2);
            plan = plan.WithOpening(PlanOpening.OnWall("between", shared, shared.Faces.Single(face => face.Room.Id == kitchen.Id),
                OpeningKind.Doorway, .72, 1.76, 2.26));
            plan = plan.WithOpening(PlanOpening.OnWall("north-window", north, north.Faces[0], OpeningKind.Window, .23, 2.68, .83, 1.11));
            plan = plan.WithFurniture(kitchen.Id, Item("deep-drawer-base", -.99, .99, 0).WithColour("wood", "D2C2A9"));
            plan = plan.WithFurniture(kitchen.Id, Item("farmhouse-sink-base", -.075, .99, 0).WithColour("wood", "49645F"));
            plan = plan.WithFurniture(kitchen.Id, Item("integrated-dishwasher", .71, .965, 0));
            plan = plan.WithFurniture(kitchen.Id, Item("six-burner-range", -1.172, .115, 270));
            plan = plan.WithFurniture(kitchen.Id, Item("deep-drawer-base", 1.2, .16, 90, "right-back-drawers").WithColour("wood", "D2C2A9"));
            plan = plan.WithFurniture(kitchen.Id, Item("deep-drawer-base", 1.2, -.65, 90, "right-front-drawers").WithColour("wood", "D2C2A9"));
            plan = plan.WithFurniture(kitchen.Id, Item("deep-drawer-base", -1.172, -.77, 270, "left-front-drawers").WithColour("wood", "D2C2A9"));
            plan = plan.WithFurniture(dining.Id, Item("oval-trestle-coffee", 0, -.25, 90));
            Assert.That(plan.Validate(), Is.Null);
            store.Save(new FloorHistory(plan), 0);
            return store;

            static FurnitureItem Item(string suffix, double x, double z, double yaw, string id = null)
            {
                var asset = FurnitureAsset.Browse.Single(asset => asset.CatalogueId == "ois.design." + suffix);
                return new FurnitureItem(id ?? suffix, asset.Revision, new PlanPoint(x, z), yaw);
            }
        }

        static IEnumerator ChooseWallColour(string hex)
        {
            yield return Press("Custom colour");
            Assert.That(ColorUtility.TryParseHtmlString("#" + hex, out var colour), Is.True);
            Color.RGBToHSV(colour, out float hue, out float saturation, out float value);
            var wheel = Object.FindAnyObjectByType<WallColourWheel>();
            Assert.That(wheel, Is.Not.Null);
            var rect = wheel.rectTransform;
            var scrolling = wheel.GetComponentInParent<ScrollRect>();
            Canvas.ForceUpdateCanvases(); PhoneLayout.Reveal(scrolling, rect);
            yield return null; Canvas.ForceUpdateCanvases();
            float angle = hue * 2 * Mathf.PI;
            foreach (var normalized in new[] { new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * .85f,
                new Vector2(saturation - .5f, value - .5f) })
            {
                Vector2 local = rect.rect.center + normalized * (Mathf.Min(rect.rect.width, rect.rect.height) * .5f);
                var pointer = new PointerEventData(EventSystem.current)
                { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(local)), button = PointerEventData.InputButton.Left };
                var hits = new System.Collections.Generic.List<RaycastResult>();
                EventSystem.current.RaycastAll(pointer, hits);
                Assert.That(hits.FirstOrDefault().gameObject, Is.SameAs(wheel.gameObject), "The unified colour wheel must receive the real pointer.");
                ExecuteEvents.Execute(wheel.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                yield return null;
            }
        }

        static IEnumerator Press(string name) => PhoneLayoutTests.Press(name);
        static void Edit(string name, string text) => GameObject.Find(name).GetComponent<TMP_InputField>().text = text;
    }
}

using System;
using Ois.Rooms;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;

namespace Ois.RoomPreview.Editor
{
    static class MeasuredRoomSetup
    {
        const string ScenePath = "Assets/OIS/Scenes/MeasuredRoom.unity";
        const string PreviewScene = "Assets/OIS/Scenes/Phase4Room.unity";

        [MenuItem("OIS/Rebuild measured room scene")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color32(181, 184, 178, 255);
            var camera = new GameObject("Room camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(222, 230, 226, 255);
            camera.nearClipPlane = .035f;
            camera.farClipPlane = 180f;
            camera.fieldOfView = 50;
            Light("Key light", new(51, -33, 0), new(255, 244, 225, 255), 1.28f, LightShadows.Soft);
            Light("Fill light", new(34, 149, 0), new(222, 233, 255, 255), .31f, LightShadows.None);

            var bench = new GameObject("Bench placement");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/OIS/Models/Bench.glb");
            if (!model) throw new InvalidOperationException("The original bench GLB is missing.");
            PrefabUtility.InstantiatePrefab(model, bench.transform);
            RoomPreviewSetup.VerifyBench(bench.transform);
            var collider = bench.AddComponent<BoxCollider>();
            collider.size = new((float)RoomState.BenchWidth, (float)RoomState.BenchHeight, (float)RoomState.BenchDepth);
            collider.center = Vector3.up * collider.size.y * .5f;
            var room = new GameObject("Measured geometry").AddComponent<MeasuredGeometry>();
            var floor = Group("Floor", room.transform);
            var plan = Group("Plan walls", room.transform);
            var near = Group("South and east walls", room.transform);
            var far = Group("North and west walls", room.transform);
            room.Configure(floor, plan, near, far, bench.transform,
                new[] {Surface("Oak sand"), Surface("Oak straw"), Surface("Oak wheat"), Surface("Oak honey")},
                new[]
                {
                    RoomPreviewSetup.Surface("Walnut medium", new(121, 82, 60, 255)),
                    RoomPreviewSetup.Surface("Walnut dark", new(102, 67, 49, 255)),
                    RoomPreviewSetup.Surface("Walnut warm", new(133, 91, 65, 255))
                }, Surface("Warm plaster"), Surface("Plan outline"), Surface("Door jamb"), Surface("Window blue"));

            var controller = new GameObject("Room controller");
            var preview = controller.AddComponent<RoomPreview>();
            preview.Configure(camera, bench.transform, near.gameObject, far.gameObject);
            var project = controller.AddComponent<MeasuredProject>();
            project.Configure(preview, room);
            preview.UseProject(project);
            controller.AddComponent<RoomInput>().Configure(preview);

            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            if (!font) throw new InvalidOperationException("Liberation Sans is missing.");
            new GameObject("Phone overlay", typeof(RectTransform)).AddComponent<MeasuredOverlay>().Configure(project, preview, font);
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("Could not save the measured scene.");
            EditorBuildSettings.scenes = new[] {new EditorBuildSettingsScene(ScenePath, true), new EditorBuildSettingsScene(PreviewScene, true)};
            AssetDatabase.SaveAssets();
        }

        [MenuItem("OIS/Build Windows x64 measured room")]
        public static void BuildWindows() => RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase5/OisMeasuredRoom.exe");

        [MenuItem("OIS/Build Windows x64 finishes")]
        public static void BuildFinishesWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase10/OisFinishes.exe");
        }

        [MenuItem("OIS/Build Windows x64 house editor")]
        public static void BuildHouseWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS House Review";
                RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase11/OisHouse.exe");
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 floor-plan import")]
        public static void BuildPlanImportWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Floor Plan Review";
                RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase12/OisPlanImport.exe");
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 offline plan recognition")]
        public static void BuildPlanRecognitionWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Offline Plan Review";
                RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase13/OisOfflinePlans.exe");
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 personal demo")]
        public static void BuildPersonalDemoWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            const string output = "Builds/Phase14-Final/OisDesigns.exe";
            if (System.IO.File.Exists(output))
                throw new InvalidOperationException("Move the previous Phase 14 build before writing a new one.");
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Designs Personal Demo";
                RoomPreviewSetup.BuildWindows(ScenePath, output);
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 real plan review")]
        public static void BuildRealPlanReviewWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Real Plan Review";
                RoomPreviewSetup.BuildWindows(ScenePath, "Builds/RealPlanReview/OisDesigns.exe");
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 personal real plans")]
        public static void BuildPersonalRealPlansWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            const string output = "Builds/RealPlanPersonal/OisDesigns.exe";
            if (System.IO.File.Exists(output))
                throw new InvalidOperationException("Preserve the previous personal real-plan build before creating another.");
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Designs Personal Demo";
                RoomPreviewSetup.BuildWindows(ScenePath, output);
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 mobile editor")]
        public static void BuildMobileWindows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            string product = PlayerSettings.productName;
            try
            {
                // Give the review player separate Unity preferences as well as its own review save.
                PlayerSettings.productName = "OIS Mobile Editor Review";
                RoomPreviewSetup.BuildWindows(ScenePath, "Builds/MobileGlass/OisMobileEditor.exe");
            }
            finally { PlayerSettings.productName = product; }
        }

        [MenuItem("OIS/Build Windows x64 catalogue")]
        public static void BuildCatalogueWindows()
        {
            CatalogueBuild.Verify();
            RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase9/OisCatalogue.exe");
        }

        [MenuItem("OIS/Build Windows x64 furniture placement")]
        public static void BuildFurnitureWindows() => RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase8/OisFurnish.exe");

        [MenuItem("OIS/Build Windows x64 openings")]
        public static void BuildOpeningsWindows() => RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase7/OisOpenings.exe");

        [MenuItem("OIS/Build Windows x64 floor plan")]
        public static void BuildFloorPlanWindows() => RoomPreviewSetup.BuildWindows(ScenePath, "Builds/Phase6/OisFloorPlan.exe");

        static Material Surface(string name) =>
            AssetDatabase.LoadAssetAtPath<Material>($"Assets/OIS/Materials/{name}.mat");

        static Transform Group(string name, Transform parent)
        {
            var group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        static void Light(string name, Vector3 angles, Color32 color, float power, LightShadows shadows)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(angles);
            light.color = color;
            light.intensity = power;
            light.shadows = shadows;
            light.shadowStrength = shadows == LightShadows.None ? 1f : .65f;
            light.shadowBias = .023f;
            light.shadowNormalBias = .20f;
        }
    }
}

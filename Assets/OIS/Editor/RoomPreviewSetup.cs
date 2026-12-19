using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;

namespace Ois.RoomPreview.Editor
{
    static class RoomPreviewSetup
    {
        const string ScenePath = "Assets/OIS/Scenes/Phase4Room.unity";
        const string BenchPath = "Assets/OIS/Models/Bench.glb";
        const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        const string MaterialFolder = "Assets/OIS/Materials";

        [MenuItem("OIS/Rebuild Phase 4 scene")]
        public static void CreateScene()
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(BenchPath);
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (!source || !font) throw new InvalidOperationException("Import the bench GLB and Liberation Sans before creating the scene.");
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            Directory.CreateDirectory(MaterialFolder);
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var baseFloor = Surface("Floor edge", new(132, 106, 78, 255));
            var planks = new[]
            {
                Surface("Oak sand", new(202, 173, 135, 255)),
                Surface("Oak straw", new(191, 158, 120, 255)),
                Surface("Oak wheat", new(210, 179, 143, 255)),
                Surface("Oak honey", new(196, 165, 127, 255)),
            };
            var wall = Surface("Warm plaster", new(217, 211, 199, 255), .29f);
            var trim = Surface("Window and baseboard", new(245, 241, 230, 255));
            var glass = Surface("Window blue", new(196, 212, 214, 255));
            var entry = Surface("Door jamb", new(153, 122, 89, 255));
            var footprint = Surface("Plan outline", new(80, 88, 84, 255));

            var room = new GameObject("4 × 3 × 2.6 m room").transform;
            Block("Floor slab", room, new(0, -.061f, 0), new(4.04f, .10f, 3.04f), baseFloor);
            var boards = new GameObject("Floor boards").transform;
            boards.SetParent(room, false);
            for (int row = 0; row < 15; row++)
            {
                float z = -1.4f + row * .2f;
                float seam = row % 3 * .66f - .66f;
                Block("Left board", boards, new((-2f + seam) / 2f, -.01f, z),
                    new(2f + seam - .006f, .02f, .195f), planks[row % 4]);
                Block("Right board", boards, new((2f + seam) / 2f, -.01f, z),
                    new(2f - seam - .006f, .02f, .195f), planks[(row + 1) % 4]);
            }
            Block("North floor outline", room, new(0, .008f, 1.51f), new(4.05f, .016f, .022f), footprint);
            Block("South floor outline", room, new(0, .008f, -1.51f), new(4.05f, .016f, .022f), footprint);
            Block("West floor outline", room, new(-2.01f, .008f, 0), new(.022f, .016f, 3.02f), footprint);
            Block("East floor outline", room, new(2.01f, .008f, 0), new(.022f, .016f, 3.02f), footprint);

            var back = new GameObject("Back walls").transform;
            back.SetParent(room, false);
            Block("West wall", back, new(-2.06f, 1.30f, 0), new(.12f, 2.60f, 3f), wall);
            Block("West baseboard", back, new(-1.986f, .055f, 0), new(.028f, .11f, 3f), trim);
            Block("North below window", back, new(0, .48f, 1.56f), new(4.24f, .96f, .12f), wall);
            Block("North above window", back, new(0, 2.39f, 1.56f), new(4.24f, .42f, .12f), wall);
            Block("North west pier", back, new(-1.345f, 1.57f, 1.56f), new(1.55f, 1.22f, .12f), wall);
            Block("North east pier", back, new(1.345f, 1.57f, 1.56f), new(1.55f, 1.22f, .12f), wall);
            Block("Window panel", back, new(0, 1.57f, 1.56f), new(1.14f, 1.22f, .036f), glass);
            Block("Window sill", back, new(0, .96f, 1.50f), new(1.23f, .05f, .16f), trim);
            Block("Window head", back, new(0, 2.18f, 1.50f), new(1.23f, .05f, .14f), trim);
            Block("Window left frame", back, new(-.57f, 1.57f, 1.50f), new(.05f, 1.22f, .12f), trim);
            Block("Window right frame", back, new(.57f, 1.57f, 1.50f), new(.05f, 1.22f, .12f), trim);
            Block("Window mullion", back, new(0, 1.57f, 1.50f), new(.042f, 1.22f, .075f), trim);
            Block("North baseboard", back, new(0, .055f, 1.486f), new(4f, .11f, .028f), trim);

            var front = new GameObject("Walk side walls").transform;
            front.SetParent(room, false);
            Block("East wall", front, new(2.06f, 1.30f, 0), new(.12f, 2.60f, 3f), wall);
            Block("East baseboard", front, new(1.986f, .055f, 0), new(.028f, .11f, 3f), trim);
            Block("South west pier", front, new(-.76f, 1.30f, -1.56f), new(2.72f, 2.60f, .12f), wall);
            Block("South east pier", front, new(1.80f, 1.30f, -1.56f), new(.64f, 2.60f, .12f), wall);
            Block("Door header", front, new(1.04f, 2.35f, -1.56f), new(.88f, .50f, .12f), wall);
            Block("Left jamb", front, new(.60f, 1.05f, -1.54f), new(.055f, 2.1f, .16f), entry);
            Block("Right jamb", front, new(1.48f, 1.05f, -1.54f), new(.055f, 2.1f, .16f), entry);
            Block("Head jamb", front, new(1.04f, 2.1f, -1.54f), new(.935f, .055f, .16f), entry);

            var bench = new GameObject("Bench placement");
            bench.transform.position = new(-.45f, 0f, .55f);
            PrefabUtility.InstantiatePrefab(source, bench.transform);
            var hitbox = bench.AddComponent<BoxCollider>();
            hitbox.center = new Vector3(0, .2605f, 0);
            hitbox.size = new Vector3(1f, .521f, .46f);
            VerifyBench(bench.transform);

            var camera = new GameObject("Room camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(222, 230, 226, 255);
            camera.nearClipPlane = .035f;
            camera.farClipPlane = 40f;
            camera.fieldOfView = 50f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color32(173, 176, 175, 255);
            RenderSettings.fog = false;
            Sundial("Key light", new(51, -33, 0), new(255, 244, 225, 255), 1.18f, LightShadows.Soft);
            Sundial("Fill light", new(34, 149, 0), new(222, 233, 255, 255), .48f, LightShadows.None);

            var controller = new GameObject("Room controller");
            var preview = controller.AddComponent<RoomPreview>();
            preview.Configure(camera, bench.transform, front.gameObject, back.gameObject);
            preview.ResetView();
            controller.AddComponent<RoomInput>().Configure(preview);
            new GameObject("Phone overlay", typeof(RectTransform)).AddComponent<RoomOverlay>().Configure(preview, font);
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Could not save " + ScenePath);
            if (!EditorBuildSettings.scenes.Any(entry => entry.path == ScenePath && entry.enabled))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes
                    .Where(entry => entry.path != ScenePath)
                    .Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
            AssetDatabase.SaveAssets();
        }

        [MenuItem("OIS/Build Windows x64 preview")]
        public static void BuildWindows()
        {
            BuildWindows(ScenePath, "Builds/Phase4/OisRoomPreview.exe");
        }

        internal static void BuildWindows(string scenePath, string output)
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] {scenePath},
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64
            };
            var summary = BuildPipeline.BuildPlayer(options).summary;
            if (summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Windows build {summary.result}: {summary.totalErrors} errors.");
            Debug.Log($"Windows build succeeded ({summary.totalSize} bytes): {summary.outputPath}");
        }

        internal static void VerifyBench(Transform bench)
        {
            var mesh = bench.GetComponentsInChildren<MeshRenderer>();
            if (mesh.Length == 0) throw new InvalidOperationException("GLB imported without geometry.");
            var bounds = mesh[0].bounds;
            foreach (var renderer in mesh) bounds.Encapsulate(renderer.bounds);
            var names = mesh.SelectMany(renderer => renderer.sharedMaterials).Select(material => material.name).ToArray();
            var trayRenderer = mesh.Single(renderer => renderer.sharedMaterials.Any(material => material.name == "Tray"));
            var trayIndex = Array.FindIndex(trayRenderer.sharedMaterials, material => material.name == "Tray");
            var geometry = trayRenderer.GetComponent<MeshFilter>().sharedMesh;
            var points = geometry.vertices;
            var trayPoints = geometry.GetIndices(trayIndex)
                .Select(index => trayRenderer.transform.TransformPoint(points[index]).x).ToArray();
            float trayX = (trayPoints.Min() + trayPoints.Max()) * .5f - bench.position.x;
            if ((bounds.size - new Vector3(1f, .521f, .46f)).magnitude > .001f ||
                Mathf.Abs(bounds.min.y) > .001f || Mathf.Abs(trayX - (-.397f)) > .001f ||
                !names.SequenceEqual(new[] {"Oak", "Linen", "Tray"}))
                throw new InvalidOperationException($"Bench import differs from fixture: {bounds}, tray X {trayX}, slots {string.Join(", ", names)}.");
            Debug.Log($"GLB verified: size {bounds.size.ToString("F3")} m, bottom {bounds.min.y:F3} m, " +
                $"tray X {trayX:F3} m relative to placement, materials Oak/Linen/Tray.");
        }

        internal static Material Surface(string name, Color32 color, float smoothness = .16f)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.color = color;
            material.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(material);
            return material;
        }

        static void Block(string name, Transform parent, Vector3 center, Vector3 size, Material material)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.SetParent(parent, false);
            block.transform.localPosition = center;
            block.transform.localScale = size;
            block.GetComponent<Renderer>().sharedMaterial = material;
            UnityEngine.Object.DestroyImmediate(block.GetComponent<Collider>());
        }

        static void Sundial(string name, Vector3 angle, Color32 color, float intensity, LightShadows shadows)
        {
            var light = new GameObject(name, typeof(Light)).GetComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(angle);
            light.color = color;
            light.intensity = intensity;
            light.shadows = shadows;
        }
    }
}

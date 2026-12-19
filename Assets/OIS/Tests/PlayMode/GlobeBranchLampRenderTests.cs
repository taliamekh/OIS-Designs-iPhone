using System.Collections;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class GlobeBranchLampRenderTests
    {
        GameObject parent;
        FurnitureVisuals.Instance instance;
        Material wallMaterial, floorMaterial;
        GlobeBranchLampEvidence.Capture capture;

        [TearDown]
        public void ReleaseEvidenceResources()
        {
            capture?.Dispose(); capture = null;
            instance?.Dispose(); instance = null;
            if (parent) Object.Destroy(parent);
            if (wallMaterial) Object.Destroy(wallMaterial);
            if (floorMaterial) Object.Destroy(floorMaterial);
        }

        [UnityTest]
        public IEnumerator ActualThreeGlobeMeshHasCoherentEmissionAndBoundedWallIllumination()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            preview.enabled = false;
            preview.Overlay.enabled = false;
            preview.Overlay.GetComponent<Canvas>().enabled = false;
            Object.FindAnyObjectByType<RoomInput>().enabled = false;
            foreach (var geometry in Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include, FindObjectsSortMode.None)) geometry.Hide();
            parent = new GameObject("Exact three-globe controlled evidence");
            var visuals = new FurnitureVisuals(null, null, null);
            instance = visuals.Create(GlobeBranchLampEvidence.Asset, parent.transform);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null);
            wallMaterial = new Material(shader);
            floorMaterial = new Material(shader);
            var camera = preview.Camera;
            camera.orthographic = true; camera.orthographicSize = 1.35f;
            camera.nearClipPlane = .05f; camera.farClipPlane = 30;
            Box("Controlled wall", new Vector3(0, 1.3f, 0), new Vector3(6, 2.6f, .12f), wallMaterial);
            Box("Controlled floor", new Vector3(0, -.06f, -1.5f), new Vector3(6, .12f, 4), floorMaterial);
            floorMaterial.SetColor("_BaseColor", new Color(.46f, .35f, .23f));
            wallMaterial.SetFloat("_Smoothness", .1f); floorMaterial.SetFloat("_Smoothness", .2f);
            var metrics = new JArray();
            var before = GlobeBranchLampEvidence.Before();
            try
            {
                yield return CatalogueImportTests.Until(() => instance.Ready || instance.Failed);
                Assert.That(instance.Failed, Is.False, "Render the exact packaged 67,492-byte GLB.");
                var emitter = instance.Root.GetComponent<FurnitureLampEmitter>();
                var current = emitter.Definition;
                var opal = GlobeBranchLampEvidence.Opal(instance.Root);
                var source = opal.sharedMaterial;
                Assert.That(source.name, Is.EqualTo("opal"));
                Assert.That(source.GetColor("emissiveFactor").maxColorComponent, Is.EqualTo(0));
                capture = new GlobeBranchLampEvidence.Capture(camera, GlobeBranchLampEvidence.Output("controlled"));
                capture.Settings["cases"] = metrics;
                capture.Settings["before"] = new JObject { ["lightCount"] = 1, ["totalIntensity"] = .5,
                    ["range"] = 2.8, ["position"] = new JArray(-.22, 1.65, 0), ["colour"] = new JArray(1, .79, .53),
                    ["glow"] = "Three radius .018 octahedra inside opaque radius .11 globes; no surface emission." };
                var poses = new[] {
                    (name: "cream-near-yaw0", yaw: 0f, gap: .18f, scale: Vector3.one, green: false),
                    (name: "cream-middle-yaw120", yaw: 120f, gap: .45f, scale: Vector3.one, green: false),
                    (name: "cream-far-yaw240", yaw: 240f, gap: .9f, scale: Vector3.one, green: false),
                    (name: "cream-near-yaw120", yaw: 120f, gap: .18f, scale: Vector3.one, green: false),
                    (name: "cream-near-yaw240", yaw: 240f, gap: .18f, scale: Vector3.one, green: false),
                    (name: "green-near-yaw0", yaw: 0f, gap: .18f, scale: Vector3.one, green: true),
                    (name: "cream-resized-yaw45", yaw: 45f, gap: .45f, scale: new Vector3(1.25f, .85f, 1.1f), green: false) };
                foreach (var pose in poses)
                {
                    wallMaterial.SetColor("_BaseColor", pose.green ? new Color(.60f, .91f, .37f) : new Color(.79f, .74f, .61f));
                    instance.Root.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0, pose.yaw, 0));
                    instance.Root.localScale = pose.scale;
                    // Gap is measured from the transformed actual globe surface,
                    // not a guessed root offset. Rotated poses remain comparably near.
                    float maxZ = opal.GetComponent<MeshFilter>().sharedMesh.vertices.Max(vertex => opal.transform.TransformPoint(vertex).z);
                    instance.Root.position = new Vector3(0, 0, -.06f - pose.gap - maxZ);
                    var focus = instance.Root.position + Vector3.up * .95f;
                    camera.transform.SetPositionAndRotation(focus + new Vector3(2.8f, 1.8f, -4.5f),
                        Quaternion.LookRotation(new Vector3(-2.8f, -1.8f, 4.5f)));
                    emitter.Configure(before); emitter.SetBudgetAllowed(true);
                    Color[] baseline = null, off = null, on = null;
                    yield return capture.Frame(pose.name + "-before", pixels => baseline = pixels);
                    emitter.Configure(current); emitter.SetBudgetAllowed(false);
                    yield return capture.Frame(pose.name + "-off", pixels => off = pixels);
                    emitter.SetBudgetAllowed(true);
                    GlobeBranchLampEvidence.AssertAligned(emitter);
                    yield return capture.Frame(pose.name + "-after", pixels => on = pixels);
                    var bulbDeltas = new JArray();
                    for (int i = 0; i < current.PracticalPositions.Count; i++)
                    {
                        var world = instance.Root.TransformPoint(current.PracticalPositions[i]);
                        float delta = capture.DiscMean(on, world) - capture.DiscMean(off, world);
                        bulbDeltas.Add(delta);
                        Assert.That(delta, Is.GreaterThan(.05f), pose.name + " globe " + i + " must visibly illuminate its actual surface.");
                    }
                    float oldPeak = capture.WallPeakDelta(baseline, off, instance.Root);
                    float newPeak = capture.WallPeakDelta(on, off, instance.Root);
                    metrics.Add(new JObject { ["name"] = pose.name, ["yaw"] = pose.yaw, ["globeToWallGapMetres"] = pose.gap,
                        ["position"] = GlobeBranchLampEvidence.Capture.Vector(instance.Root.position),
                        ["scale"] = GlobeBranchLampEvidence.Capture.Vector(pose.scale), ["bulbLuminanceDeltas"] = bulbDeltas,
                        ["oldWallPeakDelta"] = oldPeak, ["newWallPeakDelta"] = newPeak,
                        ["wallPeakRatio"] = oldPeak > 0 ? newPeak / oldPeak : 0 });
                    Assert.That(oldPeak, Is.GreaterThan(.001f), "Before/off wall illumination must actually be present.");
                    Assert.That(newPeak, Is.GreaterThan(.0001f), "A practical must still light the room.");
                    Assert.That(newPeak, Is.LessThan(oldPeak), pose.name + " must reduce the detached bright wall patch.");
                    Assert.That(source.GetColor("emissiveFactor").maxColorComponent, Is.EqualTo(0), "Never mutate the shared catalogue material.");
                }
                emitter.SetBudgetAllowed(false);
                Assert.That(opal.sharedMaterial, Is.SameAs(source), "Revoking the real-light budget also turns the actual globes off.");
            }
            finally
            {
                ReleaseEvidenceResources();
            }

            GameObject Box(string name, Vector3 position, Vector3 scale, Material material)
            {
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = name; box.transform.SetParent(parent.transform, false);
                box.transform.localPosition = position; box.transform.localScale = scale;
                box.GetComponent<MeshRenderer>().sharedMaterial = material;
                return box;
            }
        }
    }
}

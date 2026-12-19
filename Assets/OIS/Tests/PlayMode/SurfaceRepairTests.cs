using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class SurfaceRepairTests
    {
        [UnityTest]
        public IEnumerator UnchangedSurfaceFormsPreserveGeometryHistoryAndExactTrim()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-surface-noop-" + Guid.NewGuid().ToString("N"));
            int previousUnit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            try
            {
                PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(4, 3, 2.6))), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                var preview = Object.FindAnyObjectByType<RoomPreview>();
                preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
                project.UseStore(store);
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                yield return PhoneLayoutTests.Press("Open saved room");
                var initial = project.Floor;
                AssertUncoatedWallsMatchTheFormDefault();
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Trim");
                yield return PhoneLayoutTests.Press("Apply trim");
                Assert.That(project.Floor, Is.SameAs(initial));
                Assert.That(project.CanUndo, Is.False);
                yield return PhoneLayoutTests.Press("Surfaces");
                yield return PhoneLayoutTests.Press("Walls");
                yield return PhoneLayoutTests.Press("Finish Done");
                Assert.That(project.Floor, Is.SameAs(initial));
                Assert.That(project.Dirty, Is.False);
                AssertUncoatedWallsMatchTheFormDefault();

                const double projection = .015923456789;
                var trim = new TrimSpec(TrimProfile.Flat, .1234567, projection, "F2EFE9", FinishSheen.Satin);
                var settings = RoomSurfaces.Default.WithTrim(null, trim);
                Assert.That(project.ApplySurfaces(settings), Is.True);
                Assert.That(project.Save(), Is.True);
                var changed = project.Floor;
                yield return PhoneLayoutTests.Press("Build");
                yield return PhoneLayoutTests.Press("Trim");
                Assert.That(GameObject.Find("Trim projection").GetComponent<TMP_InputField>().text, Is.EqualTo("0.016"));
                yield return PhoneLayoutTests.Press("Apply trim");
                Assert.That(project.Floor, Is.SameAs(changed));
                Assert.That(project.ActiveRoom.Surfaces.TrimDefault.Projection, Is.EqualTo(projection));
                Assert.That(project.Dirty, Is.False);

                Assert.That(project.ApplySurfaces(settings.WithFloor(1.5, 35)), Is.True);
                project.Undo(false);
                Assert.That(project.CanRedo, Is.True);
                var beforeNoop = project.Floor;
                Assert.That(project.ApplySurfaces(new RoomSurfaces(2, 0,
                    new TrimSpec(trim.Profile, trim.Height, trim.Projection, trim.Colour, trim.Sheen))), Is.True);
                Assert.That(project.Floor, Is.SameAs(beforeNoop));
                Assert.That(project.CanRedo, Is.True, "An unchanged committed form must not discard Redo.");
                project.Undo(true);
                Assert.That(project.ActiveRoom.Surfaces.Angle, Is.EqualTo(35));
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(beforeNoop));
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(initial), "Only the two real edits add history entries.");
                preview.SetView(RoomView.Walk);
                Assert.That(project.Editable, Is.True);
                Assert.That(project.ApplySurfaces(settings), Is.True, "Walk supports the same surface transaction as the other room views.");
                Assert.That(project.Floor, Is.Not.SameAs(initial));
                Assert.That(project.ActiveRoom.Surfaces.TrimDefault.Projection, Is.EqualTo(projection));
                Assert.That(project.Floor.Validate(), Is.Null);
                Assert.That(project.CanUndo, Is.True);
                Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
                project.Undo(false);
                Assert.That(project.Floor, Is.SameAs(initial));
                Assert.That(project.CanUndo, Is.False, "The Walk edit adds exactly one reversible history entry.");
                Assert.That(preview.View, Is.EqualTo(RoomView.Walk));
                project.Close(true);
            }
            finally
            {
                if (previousUnit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
                else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, previousUnit);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [UnityTest]
        public IEnumerator TrimEndsCloseAndMatchingConcaveMitresMeet()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ois-trim-joins-" + Guid.NewGuid().ToString("N"));
            try
            {
                var room = new PlanRoom("trim-room", "Trim test", RoomShape.LShape, default, new RoomState(4, 3, 2.6));
                var store = new RoomSaveStore(folder);
                store.Save(new FloorHistory(new FloorPlan(new[] { room })), 0);
                yield return SceneManager.LoadSceneAsync("MeasuredRoom");
                var project = Object.FindAnyObjectByType<MeasuredProject>();
                project.UseStore(store);
                Assert.That(project.OpenSaved(), Is.True);
                AssertUncoatedWallsMatchTheFormDefault();
                var flat = new TrimSpec(TrimProfile.Flat, .10, .02, "FFFFFF", FinishSheen.Satin);
                Assert.That(project.ApplySurfaces(RoomSurfaces.Default.WithTrim(0, flat)), Is.True);
                yield return null;
                var lone = TrimMeshes();
                Assert.That(lone.Length, Is.EqualTo(1));
                AssertClosed(lone, "A per-face strip with no neighbours needs both end caps.");

                Assert.That(project.ApplySurfaces(RoomSurfaces.Default.WithTrim(null, flat)), Is.True);
                yield return null;
                var matching = TrimMeshes();
                Assert.That(matching.Length, Is.EqualTo(6));
                AssertClosed(matching, "All matching sections must meet at convex and concave mitres.");
                var ogee = new TrimSpec(TrimProfile.Ogee, .16, .03, "FFFFFF", FinishSheen.Satin);
                Assert.That(project.ApplySurfaces(project.ActiveRoom.Surfaces.WithTrim(0, ogee)), Is.True);
                yield return null;
                var different = TrimMeshes().Single(mesh => mesh.name.Contains("Ogee"));
                AssertClosed(new[] { different }, "A different height/profile/projection needs closed step returns.");
                project.Close(true);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

            static MeshFilter[] TrimMeshes() => Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(mesh => mesh.gameObject.activeSelf && mesh.name.StartsWith("Trim test ") && mesh.name.Contains(" trim ")).ToArray();
        }

        static void AssertClosed(IEnumerable<MeshFilter> parts, string message)
        {
            var uses = new Dictionary<string, int>();
            foreach (var part in parts)
            {
                var mesh = part.sharedMesh;
                var vertices = mesh.vertices.Select(vertex => part.transform.TransformPoint(vertex)).ToArray();
                var triangles = mesh.triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                for (int edge = 0; edge < 3; edge++)
                {
                    string a = Point(vertices[triangles[i + edge]]), b = Point(vertices[triangles[i + (edge + 1) % 3]]);
                    if (a == b) continue;
                    string key = string.CompareOrdinal(a, b) < 0 ? a + "/" + b : b + "/" + a;
                    uses[key] = uses.TryGetValue(key, out int count) ? count + 1 : 1;
                }
            }
            Assert.That(uses.Count, Is.GreaterThan(0));
            Assert.That(uses.Values.All(value => value == 2), Is.True, message);
            static string Point(Vector3 p) => $"{Mathf.RoundToInt(p.x * 100000)},{Mathf.RoundToInt(p.y * 100000)},{Mathf.RoundToInt(p.z * 100000)}";
        }

        static void AssertUncoatedWallsMatchTheFormDefault()
        {
            var walls = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(renderer => renderer.sharedMaterial && renderer.sharedMaterial.name == "Warm plaster").ToArray();
            Assert.That(walls, Is.Not.Empty, "The fixture must exercise an uncoated legacy or polygon wall.");
            foreach (var renderer in walls)
            {
                var material = renderer.sharedMaterial;
                Assert.That(ColorUtility.ToHtmlStringRGB(material.GetColor("_BaseColor")), Is.EqualTo(WallCoating.Default.Colour),
                    "An unchanged wall form must describe the colour actually rendered by uncoated walls.");
                Assert.That(material.GetFloat("_Smoothness"), Is.EqualTo(SurfaceLibrary.Smoothness(WallCoating.Default.Sheen)).Within(.000001),
                    "An unchanged wall form must describe the sheen actually rendered by uncoated walls.");
            }
        }

        [Test]
        public void PhotoHeadersRejectOversizedDecodedImagesBeforeAllocation()
        {
            var png = new byte[24];
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 }.CopyTo(png, 0);
            Set32(png, 16, 10000);
            Set32(png, 20, 10000);
            Assert.That(() => TrimPhotoFiles.Dimensions(png), Throws.TypeOf<IOException>().With.Message.Contains("dimensions"));
            Set32(png, 16, 8192);
            Set32(png, 20, 8192);
            Assert.That(() => TrimPhotoFiles.Dimensions(png), Throws.TypeOf<IOException>().With.Message.Contains("dimensions"));
            Set32(png, 16, 2048);
            Set32(png, 20, 1024);
            Assert.That(TrimPhotoFiles.Dimensions(png), Is.EqualTo((2048, 1024)));
            Set32(png, 16, 0);
            Assert.That(() => TrimPhotoFiles.Dimensions(png), Throws.TypeOf<IOException>());

            var jpeg = new byte[24];
            new byte[] { 255, 216, 255, 192, 0, 17, 8, 39, 16, 39, 16, 3 }.CopyTo(jpeg, 0);
            Assert.That(() => TrimPhotoFiles.Dimensions(jpeg), Throws.TypeOf<IOException>().With.Message.Contains("dimensions"));
            jpeg[7] = 4; jpeg[8] = 0; jpeg[9] = 8; jpeg[10] = 0;
            Assert.That(TrimPhotoFiles.Dimensions(jpeg), Is.EqualTo((2048, 1024)));
            jpeg[4] = 255;
            Assert.That(() => TrimPhotoFiles.Dimensions(jpeg), Throws.TypeOf<IOException>());

            static void Set32(byte[] bytes, int offset, uint value)
            {
                bytes[offset] = (byte)(value >> 24); bytes[offset + 1] = (byte)(value >> 16);
                bytes[offset + 2] = (byte)(value >> 8); bytes[offset + 3] = (byte)value;
            }
        }
    }
}

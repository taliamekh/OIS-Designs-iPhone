#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class ProjectCoverTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator SaveRefreshesTheRealCardAndDiscardKeepsThePreviousImage()
        {
            if (!Application.isBatchMode) Assert.Ignore("Uses the isolated game view.");
            string root = Path.Combine(Path.GetTempPath(), "ois-cover-" + Guid.NewGuid().ToString("N"));
            var store = new RoomSaveStore(root);
            store.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(5, 4, 2.6).WithBench(0, 0, 0))), 0);
            store.SaveProjectTitle("Living room");
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            project.UseStore(store);
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            using var view = GlassAppRenderingTests.EditorGameViewScope.ConfigureCanonical();
            try
            {
                for (int i = 0; i < 120 && !view.HasActualPixels; i++)
                {
                    view.Repaint();
                    yield return new WaitForSecondsRealtime(.025f);
                }
                Assert.That(view.HasActualPixels, Is.True);
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                Assert.That(GameObject.Find("OIS logo").GetComponent<RawImage>().texture, Is.Not.Null);
                Assert.That(Card().mainTexture, Is.EqualTo(Texture2D.whiteTexture));
                yield return PhoneLayoutTests.Press("Open saved room");
                yield return PhoneLayoutTests.Press("3D");
                Assert.That(overlay.GetComponentsInChildren<GlassPlate>(true), Is.Empty);
                Assert.That(GameObject.Find("Add").transform.Find("Fill").GetComponent<Image>().color.a, Is.EqualTo(1f));
                Assert.That(project.Apply(project.State.Resize(5.5, 4, 2.6)), Is.True);
                yield return null;
                for (int i = 0; i < 120 && UnityEditor.ShaderUtil.anythingCompiling; ++i)
                {
                    view.Repaint();
                    yield return new WaitForSecondsRealtime(.1f);
                }
                yield return Capture("before");
                Assert.That(project.Save(), Is.True);
                var first = File.ReadAllBytes(store.PreviewPath);
                Assert.That(project.Apply(project.State.Resize(3.5, 6, 2.6)), Is.True);
                yield return null;
                yield return Capture("editor");
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Save and close");
                var second = File.ReadAllBytes(store.PreviewPath);
                Assert.That(second.Skip(8).SequenceEqual(first.Skip(8)), Is.False);
                Assert.That(BitConverter.ToInt64(second, 0), Is.EqualTo(store.Load().Revision));
                Assert.That(Card().mainTexture.width, Is.EqualTo(640));
                yield return Capture("projects");
                yield return PhoneLayoutTests.Press("Open saved room");
                Assert.That(project.Apply(project.State.Resize(5, 4, 2.6)), Is.True);
                yield return PhoneLayoutTests.Press("Projects");
                yield return PhoneLayoutTests.Press("Discard changes");
                CollectionAssert.AreEqual(second, File.ReadAllBytes(store.PreviewPath));
                Assert.That(Card().mainTexture.width, Is.EqualTo(640));
                File.WriteAllBytes(store.PreviewPath, first);
                yield return PhoneLayoutTests.Press("Settings");
                yield return PhoneLayoutTests.Press("Done");
                Assert.That(Card().mainTexture, Is.EqualTo(Texture2D.whiteTexture));
                Assert.That(store.Load().Floor.Current.Rooms[0].Interior.Depth, Is.EqualTo(6));
            }
            finally
            {
                overlay.enabled = false;
                if (project.IsOpen) project.Close(true);
                project.enabled = false;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }

            ProjectCover Card() => GameObject.Find("Open saved room").GetComponentInChildren<ProjectCover>();

            IEnumerator Capture(string name)
            {
                string output = Environment.GetEnvironmentVariable("OIS_COVER_EVIDENCE");
                if (string.IsNullOrEmpty(output)) yield break;
                view.Repaint();
                yield return new WaitForSecondsRealtime(.2f);
                var target = view.ActualTarget;
                var previous = RenderTexture.active;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    image.Apply();
                    if (SystemInfo.graphicsUVStartsAtTop)
                    {
                        var pixels = image.GetPixels32();
                        Array.Reverse(pixels);
                        for (int i = 0; i < pixels.Length; i += target.width) Array.Reverse(pixels, i, target.width);
                        image.SetPixels32(pixels);
                        image.Apply();
                    }
                    Directory.CreateDirectory(output);
                    File.WriteAllBytes(Path.Combine(output, name + ".png"), image.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; Object.DestroyImmediate(image); }
            }
        }
    }
}
#endif

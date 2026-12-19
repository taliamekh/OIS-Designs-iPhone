#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using Ois.Rooms;
using Ois.Rooms.Scanning;
using Ois.RoomPreview.Scanning;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using static Ois.RoomPreview.Tests.PhoneLayoutTests;

namespace Ois.RoomPreview.Tests
{
    public sealed class ScanPreviewTests : CataloguePreferenceFixture
    {
        [Test]
        public void SquareClosureChecksNormalizedTurnAndOnlyAlignsPendingCorner()
        {
            var host=new GameObject("Scanner geometry",typeof(RectTransform));
            try
            {
                var sim=host.AddComponent<ScanSimulator>();
                for (int i=0;i<4;i++) sim.PlacePoint();
                sim.Toggle();
                sim.AimAt(ScanSimulator.Room[3]+Vector3.right*.079f);
                Assert.That(sim.Aim.x,Is.EqualTo(sim.Points[0].x).Within(.00001));
                sim.AimAt(ScanSimulator.Room[3]+Vector3.right*.081f);
                Assert.That(sim.Aim.x,Is.EqualTo(-1.719f).Within(.00001));
                sim.Toggle();
                sim.AimAt(ScanSimulator.Room[3]+Vector3.right*.001f);
                sim.PlacePoint();
                Assert.That(sim.Snapped,Is.True);
                sim.Toggle();
                Assert.That(sim.Snapped,Is.False);
                Assert.That(sim.Ready,Is.False);
                sim.PlacePoint();
                Assert.That(sim.Closed,Is.False);
                sim.Toggle();
                Assert.That(sim.Snapped,Is.True);
                Assert.That(sim.Points[3].x,Is.EqualTo(-1.799f).Within(.00001));
                sim.History(true);
                sim.AimAt(ScanSimulator.Room[3]+Vector3.right*.00025f);
                sim.PlacePoint();
                sim.Toggle();
                Assert.That(sim.Snapped,Is.True);
            }
            finally { Object.Destroy(host); }
        }

        [UnityTest]
        public IEnumerator GuidedScanThroughReviewAndImport()
        {
            string folder = Path.Combine(Path.GetTempPath(),"ois-preview-"+Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            var overlay = preview.Overlay;
            var store = new RoomSaveStore(folder);
            string evidence=Environment.GetEnvironmentVariable("OIS_SCAN_CAPTURES");
#if UNITY_EDITOR
            using var view=Application.isBatchMode && !string.IsNullOrEmpty(evidence)
                ? GlassAppRenderingTests.EditorGameViewScope.ConfigureCanonical() : null;
            if (view!=null)
            {
                for (int i=0;i<120 && !view.HasActualPixels;i++)
                {
                    view.Repaint();
                    yield return new WaitForSecondsRealtime(.025f);
                }
                Assert.That(view.HasActualPixels,Is.True,view.Diagnostics);
            }
#endif
            try
            {
                project.UseStore(store);
                overlay.PreviewProfile = new PhoneLayout.Profile(320,568,0,0);
                yield return Press("New project");
                yield return Press("Scan Room");
                yield return Press("Preview scanner");
                var sim = Object.FindAnyObjectByType<ScanSimulator>();
                Assert.That(sim,Is.Not.Null);
                Assert.That(sim.Crosshair,Is.False);
                yield return Capture("01-floor");
                var pointer = new PointerEventData(EventSystem.current);
                Vector2 ScreenPoint(Vector3 p) => RectTransformUtility.WorldToScreenPoint(null,
                    sim.rectTransform.TransformPoint(sim.Project(p)));
                pointer.position = ScreenPoint(ScanSimulator.Room[1]);
                sim.OnPointerClick(pointer);
                Assert.That(sim.Aim,Is.EqualTo(ScanSimulator.Room[1]));
                Assert.That(sim.Points,Is.Empty);
                var slider=Object.FindAnyObjectByType<ElevationDrag>();
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,slider.transform.TransformPoint(Vector3.up*70));
                slider.OnPointerDown(pointer);
                Assert.That(sim.Offset,Is.Zero);
                slider.Advance(1);
                slider.OnCancel(pointer);
                slider.Advance(1);
                Assert.That(sim.Offset,Is.EqualTo(.36f).Within(.00001));
                Assert.That(slider.Thumb.anchoredPosition,Is.EqualTo(Vector2.zero));
                pointer.position=RectTransformUtility.WorldToScreenPoint(null,slider.transform.TransformPoint(Vector3.down*70));
                slider.OnPointerDown(pointer);
                slider.Advance(.5f);
                slider.OnPointerUp(pointer);
                slider.Advance(1);
                Assert.That(sim.Aim.y,Is.EqualTo(.18f).Within(.00001));
                Assert.That(sim.Aim.z,Is.EqualTo(ScanSimulator.Room[1].z));
                yield return Press("Place point");
                yield return Press("Restart scan");
                yield return Press("Restart");
                Assert.That(sim.Points,Is.Empty);
                Assert.That(sim.Offset,Is.Zero);
                yield return Press("Place point");
                Assert.That(sim.AimingTop,Is.True);
                Assert.That(sim.Crosshair,Is.False);
                yield return Capture("02-ceiling");
                yield return Press("Place point");
                Assert.That(sim.Crosshair,Is.True);
                yield return Press("Place point");
                var previous = sim.Points[1];
                yield return Press("Corner mode");
                Assert.That(sim.Square,Is.True);
                sim.AimAt(new Vector3(1,0,0));
                Assert.That(sim.Aim.x,Is.EqualTo(previous.x).Within(.001));
                Assert.That(sim.Points[1],Is.EqualTo(previous));
                yield return Capture("03-corners");
                yield return Press("Place point");
                yield return Press("Place point");
                Assert.That(sim.Snapped,Is.True);
                pointer.position=ScreenPoint(sim.Points[0]+Vector3.up*2);
                sim.OnPointerClick(pointer);
                Assert.That(sim.Snapped,Is.True);
                yield return Capture("04-snap");
                yield return Press("Place point");
                Assert.That(sim.Closed,Is.True,sim.Message);
                yield return Press("Undo point");
                Assert.That(sim.Closed,Is.False);
                yield return Press("Redo point");
                yield return Press("Adjust ceiling");
                sim.AimAt(Vector3.up*2.8f);
                Assert.That(sim.PreviewHeight,Is.EqualTo(2.8f));
                yield return Capture("04a-height");
                yield return Press("Place point");
                Assert.That(sim.Editing,Is.False);
                pointer.pressPosition=ScreenPoint(previous);
                pointer.position=ScreenPoint(previous+Vector3.left*.35f);
                sim.OnBeginDrag(pointer);
                sim.OnDrag(pointer);
                sim.OnEndDrag(pointer);
                Assert.That(sim.Editing,Is.True);
                yield return Capture("04b-moving");
                Assert.That(sim.Points[1],Is.EqualTo(previous));
                yield return Press("Place point");
                Assert.That(sim.Points[1].x,Is.EqualTo(previous.x-.35f).Within(.001),sim.Message);
                yield return Press("Undo point");
                Assert.That(sim.Points[1],Is.EqualTo(previous));
                overlay.PreviewProfile = null;
                yield return null;
                yield return Capture("05-closed");
                yield return Press("Finish preview");
                Assert.That(project.IsOpen,Is.False);
                yield return Capture("06-review");
                yield return Press("Create room");
                Assert.That(project.IsOpen,Is.True,project.Status);
                Assert.That(preview.View,Is.EqualTo(RoomView.Plan));
                Assert.That(project.ActiveRoom.Interior.Height,Is.EqualTo(2.8).Within(.001));
                string json=ScanProjectArchive.ReadVerified(store.ForProject(project.LastScanProjectId));
                Assert.That(ScanCaptureJson.TryRead(json,out var saved,out var error),Is.True,error);
                Assert.That(saved.SourceRevision,Is.EqualTo("unity-simulator"));
                Assert.That(saved.Reviewed.Accepted,Is.True);
                Assert.That(saved.Reviewed.Method,Is.EqualTo("capture-review"));
                yield return Capture("07-import");
            }
            finally
            {
                if (project.IsOpen) project.Close(true);
                overlay.enabled=false;
                if (Directory.Exists(folder)) Directory.Delete(folder,true);
            }

            IEnumerator Capture(string name)
            {
                if (string.IsNullOrEmpty(evidence)) yield break;
                Directory.CreateDirectory(evidence);
                string path=Path.Combine(evidence,name+".png");
                if (Application.isBatchMode)
                {
#if UNITY_EDITOR
                    Canvas.ForceUpdateCanvases();
                    for (int i=0;i<3;i++)
                    {
                        view.Repaint();
                        yield return new WaitForSecondsRealtime(.05f);
                    }
                    Assert.That(view.HasActualPixels,Is.True,view.Diagnostics);
                    var target=view.ActualTarget;
                    var previous=RenderTexture.active;
                    var image=new Texture2D(target.width,target.height,TextureFormat.RGBA32,false,!target.sRGB);
                    try
                    {
                        RenderTexture.active=target;
                        image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                        // Normalize the top-origin D3D GameView once, before PNG export.
                        if (SystemInfo.graphicsUVStartsAtTop)
                        {
                            var pixels=image.GetPixels32();
                            int width=image.width, height=image.height;
                            for (int y=0;y<height/2;y++)
                            for (int x=0;x<width;x++)
                            {
                                int a=y*width+x, b=(height-1-y)*width+x;
                                (pixels[a],pixels[b])=(pixels[b],pixels[a]);
                            }
                            image.SetPixels32(pixels);
                        }
                        image.Apply();
                        File.WriteAllBytes(path,image.EncodeToPNG());
                    }
                    finally { RenderTexture.active=previous; Object.Destroy(image); }
#endif
                    yield break;
                }
                yield return new WaitForEndOfFrame();
                var shot=ScreenCapture.CaptureScreenshotAsTexture();
                try { File.WriteAllBytes(path,shot.EncodeToPNG()); }
                finally { Object.Destroy(shot); }
            }
        }
    }
}
#endif

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class FollowupVisualReviewTests : CataloguePreferenceFixture
    {
        [UnityTest]
        public IEnumerator RenderActualDecorAndSurfaceMaterialsAndMeasureSelectionCost()
        {
            string output=Environment.GetEnvironmentVariable("OIS_FOLLOWUP_REVIEW");
            if (string.IsNullOrEmpty(output)) Assert.Ignore("Optional bounded in-engine visual evidence capture.");
            Directory.CreateDirectory(output);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var preview=Object.FindAnyObjectByType<RoomPreview>();
            var geometry=Object.FindObjectsByType<MeasuredGeometry>(FindObjectsInactive.Include).Single();
            preview.enabled=false;
            preview.Overlay.enabled=false;
            var canvas=preview.Overlay.GetComponent<Canvas>();
            canvas.enabled=false;
            Object.FindAnyObjectByType<RoomInput>().enabled=false;
            var camera=preview.Camera;
            var original=(camera.targetTexture,camera.rect,camera.aspect,camera.fieldOfView);
            var target=new RenderTexture(720,720,24,RenderTextureFormat.ARGB32);
            var image=new Texture2D(720,720,TextureFormat.RGB24,false);
            var previous=RenderTexture.active;
            var samples=new List<object>();
            var timings=new List<double>();
            try
            {
                target.Create(); camera.targetTexture=target; camera.rect=new Rect(0,0,1,1); camera.aspect=1;
                camera.orthographic=false; camera.fieldOfView=35; camera.nearClipPlane=.005f;
                camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.94f,.93f,.90f);
                foreach (var asset in FurnitureAsset.Browse.Where(a=>a.CatalogueId.StartsWith("ois.decor.",StringComparison.Ordinal)))
                {
                    using var lease=FurniturePayload.Shared.OpenModel(asset.Entry);
                    yield return CatalogueImportTests.Until(()=>lease.Ready.IsCompleted);
                    Assert.That(lease.Ready.IsCompletedSuccessfully,Is.True,asset.Name);
                    var root=new GameObject("Actual decor review").transform;
                    root.position=new Vector3(100,0,100);
                    var ink=new GameObject("Selection cost",typeof(RectTransform),typeof(CanvasRenderer)).AddComponent<FurnitureSelectionGraphic>();
                    ink.transform.SetParent(canvas.transform,false);
                    var rect=ink.rectTransform; rect.anchorMin=Vector2.zero; rect.anchorMax=Vector2.one; rect.offsetMin=rect.offsetMax=Vector2.zero;
                    try
                    {
                        lease.Ready.Result.Instantiate(root);
                        yield return null;
                        File.WriteAllText(Path.Combine(output,asset.CatalogueId+"-bindings.json"),JsonConvert.SerializeObject(
                            root.GetComponentsInChildren<Renderer>().Select(renderer=>new { renderer=renderer.name,
                                materials=renderer.sharedMaterials.Select(material=>new { material=material.name,id=material.GetEntityId().ToString(),shader=material.shader.name,
                                    factor=material.HasProperty("baseColorFactor") ? material.GetColor("baseColorFactor").ToString() : "absent",
                                    textures=material.GetTexturePropertyNames().ToDictionary(property=>property,property=>
                                    { var texture=material.GetTexture(property); return texture ? texture.name+" #"+texture.GetEntityId()+" "+texture.width+"x"+texture.height : "null"; }) }) }),Formatting.Indented));
                        var bounds=FurnitureSelectionBounds.Calculate(root);
                        Vector3 center=root.TransformPoint(bounds.center);
                        float span=Mathf.Max(bounds.size.x,Mathf.Max(bounds.size.y,bounds.size.z));
                        if (asset.CatalogueId=="ois.decor.citrus-bowl")
                        {
                            foreach (var material in root.GetComponentsInChildren<Renderer>().SelectMany(r=>r.sharedMaterials).Distinct())
                            {
                                var texture=material.GetTexture("baseColorTexture");
                                if (!texture) continue;
                                Graphics.Blit(texture,target); RenderTexture.active=target;
                                image.ReadPixels(new Rect(0,0,720,720),0,0); image.Apply();
                                File.WriteAllBytes(Path.Combine(output,"albedo-"+material.name+".png"),image.EncodeToPNG());
                            }
                        }
                        for (int angle=0;angle<2;angle++)
                        {
                            camera.transform.position=center+Quaternion.Euler(0,angle*95,0)*new Vector3(1,.65f,-1.7f).normalized*(span*2.25f);
                            camera.transform.LookAt(center);
                            yield return Capture(asset.CatalogueId+"-"+angle);
                        }
                        canvas.enabled=true;
                        var times=new List<double>(); var watch=new System.Diagnostics.Stopwatch();
                        for (int frame=0;frame<24;frame++)
                        {
                            camera.transform.RotateAround(center,Vector3.up,.8f);
                            watch.Restart(); ink.Show(camera,root,bounds,Color.cyan,1); Canvas.ForceUpdateCanvases(); watch.Stop();
                            if (frame>=4) times.Add(watch.Elapsed.TotalMilliseconds);
                        }
                        canvas.enabled=false;
                        times.Sort(); double p95=times[(int)(times.Count*.95)-1];
                        samples.Add(new { asset=asset.CatalogueId,triangles=asset.Entry.Triangles,
                            sourceVertices=ink.SourceVertexCount,cachedVertices=ink.CachedVertexCount,
                            medianMs=times[times.Count/2],p95Ms=p95 });
                        timings.Add(p95);
                        File.WriteAllText(Path.Combine(output,"selection-cpu.json"),JsonConvert.SerializeObject(samples,Formatting.Indented));
                    }
                    finally { Object.DestroyImmediate(ink.gameObject); Object.DestroyImmediate(root.gameObject); }
                }
                foreach (FloorFinish finish in Enum.GetValues(typeof(FloorFinish)))
                {
                    var room=PlanRoom.FromMeasured(new RoomState(4,3,2.6,finish:finish)).WithSurfaces(new RoomSurfaces(SurfaceLibrary.Repeat(finish),0));
                    geometry.Show(new FloorPlan(new[]{room}),room); geometry.SetView(RoomView.Plan);
                    camera.orthographic=true; camera.orthographicSize=2.25f;
                    camera.transform.SetPositionAndRotation(new Vector3(0,5,0),Quaternion.Euler(90,0,0));
                    yield return Capture("floor-"+SurfaceLibrary.Id(finish));
                }
                foreach (WallMaterial finish in Enum.GetValues(typeof(WallMaterial)))
                {
                    camera.orthographic=false;
                    var room=PlanRoom.FromMeasured(new RoomState(4,3,2.6)).WithSurfaces(RoomSurfaces.Default.WithWall(2,new WallCoating(finish,"FFFFFF",FinishSheen.Eggshell)));
                    geometry.Show(new FloorPlan(new[]{room}),room); geometry.SetView(RoomView.Walk);
                    camera.transform.position=new Vector3(.3f,1.4f,-1.25f); camera.transform.LookAt(new Vector3(0,1.3f,1.5f)); camera.fieldOfView=42;
                    yield return Capture("wall-"+SurfaceLibrary.Id(finish));
                }
                File.WriteAllText(Path.Combine(output,"selection-cpu.json"),JsonConvert.SerializeObject(samples,Formatting.Indented));
                Assert.That(timings.Max(),Is.LessThan(50),"Selection CPU budget across current decor.");
            }
            finally
            {
                RenderTexture.active=previous; camera.targetTexture=original.targetTexture; camera.rect=original.rect;
                camera.aspect=original.aspect; camera.fieldOfView=original.fieldOfView;
                Object.DestroyImmediate(image); target.Release(); Object.DestroyImmediate(target);
            }
            IEnumerator Capture(string name)
            {
                // GPU Resident Drawer updates its renderer/material/culling data
                // at frame boundaries. Capture the ordinary production render,
                // rather than issuing multiple off-loop camera poses per frame.
                yield return null; yield return null;
                RenderTexture.active=target; image.ReadPixels(new Rect(0,0,720,720),0,0); image.Apply();
                File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
            }
        }
    }
}

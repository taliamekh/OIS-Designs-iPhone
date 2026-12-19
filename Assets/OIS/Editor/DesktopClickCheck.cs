#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Editor
{
    // Opt-in smoke check for interactive desktop review. No native mouse events.
    internal static class DesktopClickCheck
    {
        const string Folder = "Logs/editor-followup/";
        static Mouse mouse;
        static IEnumerator run;
        static int frame;
        static double deadline;
        internal static void Start()
        {
            if (!Environment.GetCommandLineArgs().Contains("-oisVerifyDesktopClicks")) return;
            File.WriteAllText(Folder+"desktop-clicks.log","Starting\n");
            deadline = EditorApplication.timeSinceStartup + 80;
            frame = Time.frameCount;
            run = Exercise();
            EditorApplication.update += Tick;
        }
        static void Tick()
        {
            try
            {
                if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup > deadline)
                    throw new InvalidOperationException("Interactive check timed out or Play stopped.");
                if (frame == Time.frameCount) return;
                frame = Time.frameCount;
                if (run.MoveNext()) return;
            }
            catch (Exception e) { Log(e.ToString()); Debug.LogException(e); }
            EditorApplication.update -= Tick;
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            mouse = null;
        }
        static void Log(string line) => File.AppendAllText(Folder+"desktop-clicks.log",line+"\n");
        static IEnumerator Press(string name, string next)
        {
            var button=GameObject.Find(name);
            if (!button) throw new InvalidOperationException("Missing "+name);
            var rect=(RectTransform)button.transform;
            Vector2 p=rect.TransformPoint(rect.rect.center);
            Log("Click "+name+" at "+p);
            var input = new MouseState { position=p };
            InputSystem.QueueStateEvent(mouse,input);
            yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse,input.WithButton(MouseButton.Left));
            yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse,new MouseState { position=p });
            for(int i=0; i<30 && !GameObject.Find(next); ++i) yield return null;
            if(!GameObject.Find(next)) throw new InvalidOperationException("Click on "+name+" did not show "+next);
            Log("Reached "+next);
            yield return null; yield return null;
        }
        static IEnumerator Exercise()
        {
            var game = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();
            for(int i=0;i<10;i++) yield return null;
            var project=Object.FindAnyObjectByType<MeasuredProject>();
            Log("Module "+EventSystem.current?.currentInputModule+" focused "+Application.isFocused+" mouse "+Mouse.current);
            mouse=InputSystem.AddDevice<Mouse>();
            var step=Press("New project","Upload floor plan");
            while(step.MoveNext()) yield return null;
            step=Press("Back","New project");
            while(step.MoveNext()) yield return null;
            var demo=project.HomeStore.ForProject("phase11-demo");
            if(Environment.GetCommandLineArgs().Contains("-oisPreviewEmptyDemo") && !demo.HasSave && !demo.HasDraft &&
                GameObject.Find("Open demo house")?.transform.Find("Project caption"))
            {
                step=Press("Open demo house","All rooms");
                while(step.MoveNext()) yield return null;
                var ready=typeof(MeasuredProject).GetMethod("FurnitureReady",BindingFlags.Instance|BindingFlags.NonPublic);
                var ids=project.Floor.Rooms.SelectMany(r=>r.Furnishings).Select(f=>f.Id).ToArray();
                var preview=Object.FindAnyObjectByType<RoomPreview>();
                preview.SetView(RoomView.Orbit);
                preview.ResetView();
                for(int i=0;i<600 && (ShaderUtil.anythingCompiling || !ids.All(id=>(bool)ready.Invoke(project,new object[]{id})));++i)
                    yield return null;
                for(int i=0;i<15;++i) yield return null;
                if(!project.Save() || !File.Exists(demo.PreviewPath)) throw new InvalidOperationException("Demo preview unavailable.");
                Log("Saved demo with "+ids.Length+" items");
                step=Press("All rooms","All projects");
                while(step.MoveNext()) yield return null;
                step=Press("All projects","New project");
                while(step.MoveNext()) yield return null;
            }
            step=Press("Settings","Done");
            while(step.MoveNext()) yield return null;
            step=Press("Done","New project");
            while(step.MoveNext()) yield return null;
            for(int i=0;i<6;++i) yield return null;
            var source=EditorRenderReadiness.Texture;
            var previous=RenderTexture.active;
            var image=new Texture2D(source.width,source.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active=source;
                image.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
                image.Apply();
                File.WriteAllBytes(Folder+"projects.png",image.EncodeToPNG());
            }
            finally { RenderTexture.active=previous; Object.Destroy(image); }
            Log("Passed "+DateTime.UtcNow.ToString("o"));
        }
    }
}
#endif

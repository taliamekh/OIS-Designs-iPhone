#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Ois.Rooms;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ois.RoomPreview.Editor
{
    // Separate desktop activation. Never configures or selects a Remote device.
    [InitializeOnLoad]
    public static class DesktopTestingSession
    {
        const string Pending = "Ois.DesktopTesting.Start";
        static double deadline, quietSince;
        static int frames;
        static DesktopTestingSession()
        {
            if (!SessionState.GetBool(Pending,false)) return;
            EditorApplication.playModeStateChanged += Changed;
            EditorApplication.delayCall += Start;
        }
        public static void Prepare()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Use an idle new Editor with a saved scene for desktop activation.");
            Directory.CreateDirectory("Logs/editor-followup");
            PhoneTestingSession.ConfigureGameView(PhoneTestingProfile.Load());
            EditorSceneManager.OpenScene("Assets/OIS/Scenes/MeasuredRoom.unity");
            SessionState.SetBool(Pending,true);
            EditorApplication.playModeStateChanged -= Changed;
            EditorApplication.playModeStateChanged += Changed;
            Start();
        }
        static void Start() { quietSince = EditorApplication.timeSinceStartup; deadline = quietSince+120; EditorApplication.update -= Idle; EditorApplication.update += Idle; }
        static void Idle()
        {
            if (EditorApplication.timeSinceStartup>deadline) { Stop(); Debug.LogError("Desktop activation timed out."); return; }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                quietSince = EditorApplication.timeSinceStartup;
                return;
            }
            if (EditorApplication.timeSinceStartup - quietSince < 4) return;
            EditorApplication.update -= Idle;
            EditorApplication.isPlaying = true;
        }
        static void Changed(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) { Stop(); return; }
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            frames = 0; deadline = EditorApplication.timeSinceStartup+45;
            EditorApplication.update += Ready;
        }
        static void Ready()
        {
            PhoneTestingSession.ApplyViewportProfile();
            Application.runInBackground = true;
            var overlayType = AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Ois.RoomPreview.MeasuredOverlay")).FirstOrDefault(t=>t!=null);
            var overlay = overlayType == null ? null : UnityEngine.Object.FindAnyObjectByType(overlayType);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var profile=PhoneTestingProfile.Load();
            bool layoutReady=overlay && profile.Matches(UnityEngine.Device.Screen.width,UnityEngine.Device.Screen.height,
                (Rect)overlayType.GetField("safePixels",flags).GetValue(overlay),(float)overlayType.GetField("scale",flags).GetValue(overlay));
            bool ready = layoutReady && EditorRenderReadiness.Matches(1170,2532);
            frames = ready ? frames+1 : 0;
            if (frames<4 && EditorApplication.timeSinceStartup<deadline) return;
            File.WriteAllText("Logs/editor-followup/desktop-activation.json",JsonConvert.SerializeObject(new {
                ready=frames>=4, project=Application.dataPath, play=EditorApplication.isPlaying, actualRender=EditorRenderReadiness.Snapshot(),
                layoutReady, safe=overlay ? Convert.ToString(overlayType.GetField("safePixels",flags).GetValue(overlay)) : "",
                pointsScale=overlay ? overlayType.GetField("scale",flags).GetValue(overlay) : null,
                screen=new[]{UnityEngine.Device.Screen.width,UnityEngine.Device.Screen.height},
                page=overlayType?.GetField("page",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(overlay)?.ToString(), utc=DateTime.UtcNow.ToString("o")
            },Formatting.Indented));
            if (frames>=4) DesktopClickCheck.Start();
            if (frames>=4 && Environment.GetCommandLineArgs().Contains("-oisAuditSavedCopies")) AuditSavedCopies();
            Stop();
        }
        static void AuditSavedCopies()
        {
            var args=Environment.GetCommandLineArgs(); int at=Array.IndexOf(args,"-oisSaveDirectory");
            if (at<0 || at+1>=args.Length || !Directory.Exists(args[at+1])) return;
            string folder=args[at+1];
            Dictionary<string,string> Hashes() => Directory.GetFiles(folder,"*",SearchOption.AllDirectories)
                .Where(file=>Path.GetFileName(file)!="room.lock")
                .OrderBy(file=>file,StringComparer.Ordinal).ToDictionary(file=>Path.GetRelativePath(folder,file),file=>
                { using var sha=SHA256.Create(); using var stream=File.OpenRead(file); return Convert.ToBase64String(sha.ComputeHash(stream)); });
            var before=Hashes(); var records=new List<object>(); int passed=0;
            var directories=Directory.GetFiles(folder,"*.json",SearchOption.AllDirectories)
                .Where(file=>Path.GetFileName(file) is "room.json" or "room.previous.json" or "draft.json")
                .Select(Path.GetDirectoryName).Distinct().ToArray();
            foreach (string directory in directories)
            {
                try
                {
                    var store=new RoomSaveStore(directory); var opened=store.HasSave ? store.Load() : null;
                    var draft=store.HasDraft ? store.LoadDraft() : null;
                    records.Add(new { saved=opened!=null,draft=draft!=null,recovered=opened?.Recovered ?? false,
                        levels=opened?.Levels.Count ?? 0, furniture=opened?.Levels.Sum(level=>level.Current.Plan.Rooms.Sum(room=>room.Furnishings.Count())) ?? 0 });
                    passed++;
                }
                catch (Exception error) { records.Add(new { failure=error.GetType().Name }); }
            }
            var after=Hashes();
            File.WriteAllText("Logs/editor-followup/saved-copy-audit.json",JsonConvert.SerializeObject(new {
                passed, total=directories.Length, unchanged=before.Count==after.Count && before.All(pair=>after.TryGetValue(pair.Key,out var hash)&&hash==pair.Value), records
            },Formatting.Indented));
        }
        static void Stop()
        {
            SessionState.EraseBool(Pending);
            EditorApplication.update -= Ready; EditorApplication.update -= Idle;
            EditorApplication.playModeStateChanged -= Changed;
        }
    }
}
#endif

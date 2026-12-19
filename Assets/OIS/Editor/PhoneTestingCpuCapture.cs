#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;

namespace Ois.RoomPreview.Editor
{
    // Bounded use of Unity's built-in CPU profiler, never deep profiling.
    internal static class PhoneTestingCpuCapture
    {
        static bool active, priorEnabled, priorEditor, priorCpu;
        static double deadline;
        static int firstFrame;
        internal static void Start()
        {
            if (active) return;
            if (ProfilerDriver.deepProfiling) { Debug.LogWarning("Phone CPU capture skipped: existing deep profiling is enabled."); return; }
            priorEnabled = ProfilerDriver.enabled;
            priorEditor = ProfilerDriver.profileEditor;
            priorCpu = ProfilerDriver.IsAreaEnabled(ProfilerArea.CPU);
            firstFrame = ProfilerDriver.lastFrameIndex;
            ProfilerDriver.SetAreaEnabled(ProfilerArea.CPU, true);
            ProfilerDriver.profileEditor = true;
            ProfilerDriver.enabled = true;
            deadline = EditorApplication.timeSinceStartup + 15;
            active = true;
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Cancel;
            EditorApplication.quitting += Cancel;
        }
        static void Tick()
        {
            if (EditorApplication.timeSinceStartup < deadline) return;
            int last = ProfilerDriver.lastFrameIndex;
            var frames = new List<(int frame, double ms)>();
            for (int index = Math.Max(firstFrame + 1, last - 180); index <= last; index++)
            {
                using var data = ProfilerDriver.GetRawFrameDataView(index, 0);
                if (data.valid && data.sampleCount > 0) frames.Add((index, data.GetSampleTimeMs(0)));
            }
            var results = new List<object>();
            foreach (var frame in frames.OrderByDescending(f => f.ms).Take(3))
            {
                using var data = ProfilerDriver.GetRawFrameDataView(frame.frame, 0);
                var samples = new List<object>();
                for (int i = 0; i < data.sampleCount; i++)
                    samples.Add(new { index = i, name = data.GetSampleName(i), ms = data.GetSampleTimeMs(i), children = data.GetSampleChildrenCount(i) });
                results.Add(new { frame = frame.frame, frame.ms, thread = data.threadName, samples });
            }
            Cancel();
            Directory.CreateDirectory("Logs/phone-testing");
            File.WriteAllText("Logs/phone-testing/cpu-capture.json", JsonConvert.SerializeObject(new { utc = DateTime.UtcNow.ToString("o"), capturedFrames = frames.Count, worstFrames = results }, Formatting.Indented));
        }
        static void Cancel()
        {
            if (!active) return;
            active = false;
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Cancel;
            EditorApplication.quitting -= Cancel;
            ProfilerDriver.enabled = priorEnabled;
            ProfilerDriver.profileEditor = priorEditor;
            ProfilerDriver.SetAreaEnabled(ProfilerArea.CPU, priorCpu);
        }
    }
}
#endif

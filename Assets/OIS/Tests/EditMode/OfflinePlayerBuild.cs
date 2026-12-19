using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools;
using UnityEngine;
using UnityEngine.TestTools;

[assembly: TestPlayerBuildModifier(typeof(Ois.Rooms.Tests.OfflinePlayerBuild))]
[assembly: PostBuildCleanup(typeof(Ois.Rooms.Tests.OfflinePlayerBuild))]

namespace Ois.Rooms.Tests
{
    // Explicit opt-in CI player: local XML replaces Editor networking.
    public sealed class OfflinePlayerBuild : ITestPlayerBuildModifier, IPostBuildCleanup
    {
        static bool building;

        public BuildPlayerOptions ModifyOptions(BuildPlayerOptions options)
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-oisOfflineTestPlayer");
            if (index < 0) return options;
            if (index + 1 >= args.Length || !Path.IsPathFullyQualified(args[index + 1]) ||
                !args.Contains("-doNotReportTestResultsBackToEditor"))
                throw new InvalidOperationException("Specify an absolute offline test-player path and disable remote result reporting.");
            options.options &= ~(BuildOptions.AutoRunPlayer | BuildOptions.ConnectToHost |
                BuildOptions.WaitForPlayerConnection | BuildOptions.AllowDebugging);
            options.locationPathName = args[index + 1];
            foreach (var listener in Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(component =>
                component && component.gameObject.scene.IsValid() &&
                (component.GetType().Name == "PlayerQuitHandler" || component.GetType().Name == "RemoteTestResultSender")).ToArray())
            {
                var scene = listener.gameObject.scene;
                UnityEngine.Object.DestroyImmediate(listener);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            building = true;
            return options;
        }

        public void Cleanup()
        {
            if (building && Application.isBatchMode)
                EditorApplication.delayCall += () => EditorApplication.Exit(0);
        }
    }
}

using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if UNITY_IOS
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;
#endif

namespace Ois.RoomPreview.Editor
{
    public static class MobileXcodeExport
    {
        const string Scene = "Assets/OIS/Scenes/MeasuredRoom.unity";

        [MenuItem("OIS/Export measured room Xcode project")]
        public static void Export()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.iOS)
                throw new BuildFailedException("Switch to iOS in File > Build Profiles before exporting.");

            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-oisXcodeOutput");
            string path;
            if (index >= 0)
            {
                if (index + 1 >= args.Length || args[index + 1].StartsWith("-", StringComparison.Ordinal))
                    throw new BuildFailedException("-oisXcodeOutput must be followed by an output directory.");
                path = args[index + 1];
            }
            else if (Application.isBatchMode)
            {
                throw new BuildFailedException("Pass -oisXcodeOutput followed by an empty output directory.");
            }
            else
            {
                path = EditorUtility.SaveFolderPanel("Export measured room Xcode project", "Builds", "OisMobileGlass-iOS");
                if (string.IsNullOrEmpty(path)) return;
            }

            path = Path.GetFullPath(path);
            if (File.Exists(path) || Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
                throw new BuildFailedException("Choose a new or empty output directory: " + path);

            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            var sdk = PlayerSettings.iOS.sdkVersion;
            var device = PlayerSettings.iOS.targetDevice;
            try
            {
                PlayerSettings.iOS.sdkVersion = Array.IndexOf(args, "-oisXcodeSimulator") >= 0
                    ? iOSSdkVersion.SimulatorSDK : iOSSdkVersion.DeviceSDK;
                PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { Scene },
                    locationPathName = path,
                    target = BuildTarget.iOS,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("iOS Xcode export ended with " + report.summary.result + ".");
                Debug.Log("OIS Xcode project exported to " + path);
            }
            finally { PlayerSettings.iOS.sdkVersion = sdk; PlayerSettings.iOS.targetDevice = device; }
        }

#if UNITY_IOS
        [PostProcessBuild(1000)]
        public static void ConfigureNativeControls(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;
            const string sourceName = "OISMobileGlass.mm";
            var libraries = Path.Combine(path, "Libraries");
            var sources = Directory.Exists(libraries)
                ? Directory.GetFiles(libraries, sourceName, SearchOption.AllDirectories)
                : Array.Empty<string>();
            if (sources.Length != 1)
                throw new BuildFailedException("Expected one exported " + sourceName + " in Libraries. Check the iOS plug-in importer.");

            var projectPath = PBXProject.GetPBXProjectPath(path);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            var framework = project.GetUnityFrameworkTargetGuid();
            var main = project.GetUnityMainTargetGuid();
            if (string.IsNullOrEmpty(framework) || string.IsNullOrEmpty(main))
                throw new BuildFailedException("OIS iOS export requires Unity's Unity-iPhone / UnityFramework Xcode project.");

            var pluginPath = Path.GetRelativePath(path, sources[0]).Replace('\\', '/');
            var plugin = project.FindFileGuidByRealPath(pluginPath) ?? project.FindFileGuidByProjectPath(pluginPath) ??
                project.AddFile(pluginPath, pluginPath, PBXSourceTree.Source);
            project.RemoveFileFromBuild(main, plugin);
            project.AddFileToBuild(framework, plugin);
            var flags = project.GetCompileFlagsForFile(framework, plugin) ?? new System.Collections.Generic.List<string>();
            if (!flags.Contains("-fobjc-arc")) flags.Add("-fobjc-arc");
            project.SetCompileFlagsForFile(framework, plugin, flags);
            project.AddFrameworkToProject(framework, "UIKit.framework", false);
            project.SetBuildProperty(main, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "YES");
            project.SetBuildProperty(project.ProjectGuid(), "IPHONEOS_DEPLOYMENT_TARGET", PlayerSettings.iOS.targetOSVersionString);
            var gameAssembly = project.TargetGuidByName("GameAssembly");
            if (!string.IsNullOrEmpty(gameAssembly))
                project.SetBuildProperty(gameAssembly, "IPHONEOS_DEPLOYMENT_TARGET", PlayerSettings.iOS.targetOSVersionString);
            project.WriteToFile(projectPath);

            var plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetBoolean("UIDesignRequiresCompatibility", false);
            plist.WriteToFile(plistPath);
        }
#endif
    }
}

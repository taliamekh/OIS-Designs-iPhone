using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Ois.RoomPreview.Editor
{
    public static class NativeReviewBuild
    {
        public static void Windows()
        {
            var args = Environment.GetCommandLineArgs();
            int requested = Array.IndexOf(args, "-oisWindowsOutput");
            string output = "Builds/NativeRecognition/OisDesigns.exe";
            if (requested >= 0)
            {
                if (requested + 1 >= args.Length || !Path.IsPathFullyQualified(args[requested + 1]))
                    throw new BuildFailedException("Specify a new absolute Windows review output path.");
                output = args[requested + 1];
            }
            VerifyDestination(output);
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            RoomPreviewSetup.BuildWindows("Assets/OIS/Scenes/MeasuredRoom.unity",
                output);
        }

        public static void Android()
        {
            const string output = "Builds/NativeRecognition-Android/OisDesigns-arm64-debug.apk";
            VerifyDestination(output);
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                throw new BuildFailedException("Install the pinned official Android Build Support module and dependencies.");
            var architectures = PlayerSettings.Android.targetArchitectures;
            var minimum = PlayerSettings.Android.minSdkVersion;
            var target = PlayerSettings.Android.targetSdkVersion;
            var backend = PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android);
            var development = EditorUserBuildSettings.development;
            bool customKey = PlayerSettings.Android.useCustomKeystore;
            try
            {
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel31;
                PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)36;
                PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.useCustomKeystore = false;
                EditorUserBuildSettings.development = true;
                var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/OIS/Scenes/MeasuredRoom.unity" },
                    target = BuildTarget.Android, locationPathName = output, options = BuildOptions.Development
                });
                if (result.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Android local debug build failed.");
            }
            finally
            {
                PlayerSettings.Android.targetArchitectures = architectures;
                PlayerSettings.Android.minSdkVersion = minimum;
                PlayerSettings.Android.targetSdkVersion = target;
                PlayerSettings.Android.useCustomKeystore = customKey;
                PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, backend);
                EditorUserBuildSettings.development = development;
            }
        }

        static void VerifyDestination(string output)
        {
            if (File.Exists(output)) throw new BuildFailedException("A review artifact already exists at " + output);
        }
    }
}

#if UNITY_IOS
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace Ois.RoomPreview.Editor
{
    public static class PlanImportXcodeExport
    {
        [PostProcessBuild(1001)]
        public static void LinkPlanImport(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;

            const string sourceName = "OISMobilePlanImport.mm";
            string libraries = Path.Combine(path, "Libraries");
            string[] sources = Directory.Exists(libraries)
                ? Directory.GetFiles(libraries, sourceName, SearchOption.AllDirectories)
                : Array.Empty<string>();
            if (sources.Length != 1)
                throw new BuildFailedException("Expected one exported " + sourceName + " in Libraries.");

            string projectPath = PBXProject.GetPBXProjectPath(path);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);
            string framework = project.GetUnityFrameworkTargetGuid();
            string main = project.GetUnityMainTargetGuid();
            if (string.IsNullOrEmpty(framework) || string.IsNullOrEmpty(main))
                throw new BuildFailedException("The plan importer needs the UnityFramework Xcode target.");

            string pluginPath = Path.GetRelativePath(path, sources[0]).Replace('\\', '/');
            string plugin = project.FindFileGuidByRealPath(pluginPath) ?? project.FindFileGuidByProjectPath(pluginPath) ??
                project.AddFile(pluginPath, pluginPath, PBXSourceTree.Source);
            project.RemoveFileFromBuild(main, plugin);
            project.AddFileToBuild(framework, plugin);
            var flags = project.GetCompileFlagsForFile(framework, plugin) ?? new List<string>();
            if (!flags.Contains("-fobjc-arc")) flags.Add("-fobjc-arc");
            project.SetCompileFlagsForFile(framework, plugin, flags);

            foreach (string dependency in new[] { "UIKit.framework", "PhotosUI.framework", "PDFKit.framework", "CoreGraphics.framework",
                         "ImageIO.framework", "UniformTypeIdentifiers.framework", "Vision.framework" })
                project.AddFrameworkToProject(framework, dependency, false);
            string[] textSources = Directory.GetFiles(libraries, "OISPlanText.mm", SearchOption.AllDirectories);
            if (textSources.Length != 1) throw new BuildFailedException("Expected the local Vision text plug-in.");
            string textPath = Path.GetRelativePath(path, textSources[0]).Replace('\\', '/');
            string textFile = project.FindFileGuidByRealPath(textPath) ?? project.FindFileGuidByProjectPath(textPath) ??
                project.AddFile(textPath, textPath, PBXSourceTree.Source);
            project.RemoveFileFromBuild(main, textFile);
            project.AddFileToBuild(framework, textFile);
            var textFlags = project.GetCompileFlagsForFile(framework, textFile) ?? new List<string>();
            if (!textFlags.Contains("-fobjc-arc")) textFlags.Add("-fobjc-arc");
            project.SetCompileFlagsForFile(framework, textFile, textFlags);
            project.WriteToFile(projectPath);
        }
    }
}
#endif

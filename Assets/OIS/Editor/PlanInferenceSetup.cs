using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace Ois.RoomPreview.Editor
{
    public static class PlanInferenceSetup
    {
        static AddRequest request;

        public static void ResolvePinnedPackage()
        {
            request = Client.Add("com.unity.ai.inference@2.6.1");
            EditorApplication.update += AwaitPackage;
        }

        static void AwaitPackage()
        {
            if (!request.IsCompleted) return;
            EditorApplication.update -= AwaitPackage;
            if (request.Status == StatusCode.Success)
            {
                Debug.Log("Resolved inference package " + request.Result.version + ": " + request.Result.resolvedPath);
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError("Inference package resolution failed: " + request.Error.message);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }
    }
}

#if UNITY_EDITOR_WIN
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

namespace Ois.RoomPreview.Editor
{
    internal static class EditorRenderReadiness
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        internal static RenderTexture Texture
        {
            get
            {
                var gameType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                var game = Resources.FindObjectsOfTypeAll(gameType).FirstOrDefault();
                if (!game) return null;
                for (var type = gameType; type != null; type = type.BaseType)
                {
                    foreach (var property in type.GetProperties(All | BindingFlags.DeclaredOnly))
                        if (property.PropertyType == typeof(RenderTexture) && property.GetIndexParameters().Length == 0)
                            try { if (property.GetValue(game) is RenderTexture result) return result; } catch (TargetInvocationException) { }
                    foreach (var field in type.GetFields(All | BindingFlags.DeclaredOnly))
                        if (field.FieldType == typeof(RenderTexture) && field.GetValue(game) is RenderTexture result) return result;
                }
                return null;
            }
        }
        internal static bool Minimized => IsIconic(Process.GetCurrentProcess().MainWindowHandle);
        internal static bool Matches(int width, int height) => !Minimized && Texture is { } texture && texture.IsCreated() && texture.width == width && texture.height == height;
        internal static object Snapshot() { var texture = Texture; return new { minimized = Minimized, width = texture ? texture.width : 0, height = texture ? texture.height : 0 }; }
    }
}
#endif

using UnityEditor;
using System;

namespace Ois.RoomPreview.Editor
{
    public static class ShowcaseBuild
    {
        public static void Windows()
        {
            CatalogueBuild.Verify();
            SurfaceMaterialSetup.Verify();
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Designs Personal Demo";
                RoomPreviewSetup.BuildWindows("Assets/OIS/Scenes/MeasuredRoom.unity", "Builds/WilfordShowcase/OisDesigns.exe");
            }
            finally { PlayerSettings.productName = product; }
        }
    }
}

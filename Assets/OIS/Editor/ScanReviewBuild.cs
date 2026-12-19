using UnityEditor;

namespace Ois.RoomPreview.Editor
{
    public static class ScanReviewBuild
    {
        // Keep review-player preferences separate from installed production and other review apps.
        public static void Windows()
        {
            string product = PlayerSettings.productName;
            try
            {
                PlayerSettings.productName = "OIS Combined Review";
                NativeReviewBuild.Windows();
            }
            finally { PlayerSettings.productName = product; }
        }
    }
}

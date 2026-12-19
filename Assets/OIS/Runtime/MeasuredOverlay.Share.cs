using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        bool sharingImage;

        void ShareRoomImage()
        {
            if (!sharingImage) StartCoroutine(CaptureRoomImage());
        }

        IEnumerator CaptureRoomImage()
        {
            sharingImage = true;
            canvas.enabled = false;
            if (nativeShown) MobileNative.Clear();
            yield return new WaitForEndOfFrame();

            Texture2D screenshot = null;
            try
            {
                screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                if (!screenshot) throw new InvalidOperationException("No visible room.");
                Rect pixels = preview.Camera.pixelRect;
                var view = new RectInt(Mathf.RoundToInt(pixels.x), Mathf.RoundToInt(pixels.y),
                    Mathf.RoundToInt(pixels.width), Mathf.RoundToInt(pixels.height));
                var width = Mathf.Min(view.width, screenshot.width - view.x);
                var height = Mathf.Min(view.height, screenshot.height - view.y);
                if (width <= 0 || height <= 0) throw new InvalidOperationException("No visible room.");
                byte[] bytes;
                if (view.x == 0 && view.y == 0 && width == screenshot.width && height == screenshot.height)
                    bytes = screenshot.EncodeToPNG();
                else
                {
                    var crop = new Texture2D(width, height, TextureFormat.RGB24, false);
                    try
                    {
                        crop.SetPixels(screenshot.GetPixels(view.x, view.y, width, height));
                        crop.Apply();
                        bytes = crop.EncodeToPNG();
                    }
                    finally { Destroy(crop); }
                }
                string directory = Path.Combine(Application.persistentDataPath, "Shared room images");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "Room " + DateTime.Now.ToString("yyyy-MM-dd HHmmssfff") + ".png");
                File.WriteAllBytes(path, bytes);
                if (!MobileNative.ShareImage(path))
                {
                    GUIUtility.systemCopyBuffer = path;
                    project.Report("Room image saved. File path copied.");
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or UnityException)
            {
                project.Report("The room image could not be saved.");
            }
            finally
            {
                if (screenshot) Destroy(screenshot);
                canvas.enabled = true;
                sharingImage = false;
            }
        }
    }
}

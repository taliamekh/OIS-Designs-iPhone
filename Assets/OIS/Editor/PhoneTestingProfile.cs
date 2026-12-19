#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace Ois.RoomPreview.Editor
{
    [Serializable]
    internal sealed class PhoneTestingProfile
    {
        public string id, editorBuildTarget, compression, resolution;
        public int pointWidth, pointHeight, pixelsPerPoint, pixelWidth, pixelHeight, topPoints, bottomPoints;
        public bool requireInputCompatibility;
        public static PhoneTestingProfile Load() => Parse(File.ReadAllText("ProjectSettings/OisPhoneTestingProfile.json"));
        public static PhoneTestingProfile Parse(string json)
        {
            var profile = JsonUtility.FromJson<PhoneTestingProfile>(json);
            profile.Validate();
            return profile;
        }
        public void Validate()
        {
            if (id != "iphone13-remote" || editorBuildTarget != "iOS" || pointWidth != 390 || pointHeight != 844 || pixelsPerPoint != 3 ||
                pixelWidth != pointWidth * pixelsPerPoint || pixelHeight != pointHeight * pixelsPerPoint ||
                topPoints != 47 || bottomPoints != 34 || compression != "PNG" || resolution != "Normal" || !requireInputCompatibility)
                throw new InvalidDataException("Invalid iPhone13 Remote profile: preserve 390x844 points, 1170x2532 pixels, proportional safe insets, PNG/Normal and input compatibility.");
        }
        public Rect SafePixels => new(0, bottomPoints * pixelsPerPoint, pixelWidth,
            (pointHeight - topPoints - bottomPoints) * pixelsPerPoint);
        public bool Matches(int width, int height, Rect safe, float scale) => width == pixelWidth && height == pixelHeight &&
            Mathf.Abs(scale - pixelsPerPoint) < .001f && (safe.position - SafePixels.position).sqrMagnitude < .01f &&
            (safe.size - SafePixels.size).sqrMagnitude < .01f;
    }
}
#endif

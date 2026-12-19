using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Ois.Rooms.Tests
{
    public sealed class PhoneTestingProfileTests
    {
        // Explicit focused checks in the same Editor lane; no synthetic touches,
        // app projects or test-only input routing. Normal launch does not run tests.
        public static void CheckAndPrepare()
        {
            var instance = new PhoneTestingProfileTests();
            instance.PhysicalRenderAndSafeAreaUseOnePixelCoordinateSpace();
            instance.LogicalPointsCannotReplacePhysicalPixels();
            instance.MissingCompatibilityAndLossyOrDownsizedQualityAreRejected();
            Directory.CreateDirectory("Logs/phone-testing");
            File.WriteAllText("Logs/phone-testing/contract-checks.json", "{\"passed\":3,\"failed\":0,\"method\":\"NUnit contract methods invoked in Editor\"}");
            var session = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Ois.RoomPreview.Editor.PhoneTestingSession")).First(t => t != null);
            session.GetMethod("Prepare").Invoke(null, null);
        }

        static Type Profile => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Ois.RoomPreview.Editor.PhoneTestingProfile")).First(t => t != null);
        static string Json => File.ReadAllText(Path.Combine(Application.dataPath, "../ProjectSettings/OisPhoneTestingProfile.json"));
        static object Parse(string json) => Profile.GetMethod("Parse").Invoke(null, new object[] { json });

        [Test]
        public void PhysicalRenderAndSafeAreaUseOnePixelCoordinateSpace()
        {
            var profile = Parse(Json);
            var safe = (Rect)Profile.GetProperty("SafePixels").GetValue(profile);
            Assert.That(safe, Is.EqualTo(new Rect(0, 102, 1170, 2289)));
            Assert.That(Profile.GetMethod("Matches").Invoke(profile, new object[] { 1170, 2532, safe, 3f }), Is.True);
            Assert.That(Profile.GetMethod("Matches").Invoke(profile, new object[] { 2556, 1389, safe, 3f }), Is.False);
            Assert.That(Profile.GetMethod("Matches").Invoke(profile, new object[] { 390, 844, safe, 1f }), Is.False);
        }

        [Test]
        public void LogicalPointsCannotReplacePhysicalPixels()
        {
            var json = JObject.Parse(Json);
            json["pixelWidth"] = 390; json["pixelHeight"] = 844;
            var error = Assert.Throws<TargetInvocationException>(() => Parse(json.ToString()));
            Assert.That(error.InnerException, Is.TypeOf<InvalidDataException>());
        }

        [Test]
        public void MissingCompatibilityAndLossyOrDownsizedQualityAreRejected()
        {
            foreach (var change in new[] { ("requireInputCompatibility", (JToken)false), ("compression", (JToken)"JPEG"), ("resolution", (JToken)"Downsize"), ("topPoints", (JToken)0), ("editorBuildTarget", (JToken)"StandaloneWindows64") })
            {
                var json = JObject.Parse(Json); json[change.Item1] = change.Item2;
                Assert.Throws<TargetInvocationException>(() => Parse(json.ToString()), change.Item1);
            }
        }
    }
}

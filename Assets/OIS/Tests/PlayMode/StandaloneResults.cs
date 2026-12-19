
using System;
using System.IO;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.TestRunner;

[assembly: TestRunCallback(typeof(Ois.RoomPreview.Tests.StandaloneResults))]

namespace Ois.RoomPreview.Tests
{
    // Preserve the player's own results even when the Editor connection drops.
    public sealed class StandaloneResults : ITestRunCallback
    {
        public void RunStarted(ITest testsToRun) { }
        public void TestStarted(ITest test) { }
        public void TestFinished(ITestResult result) { }

        public void RunFinished(ITestResult result)
        {
            string destination = Environment.GetEnvironmentVariable("OIS_PLAYER_RESULTS")
                ?? Environment.GetEnvironmentVariable("OIS_PHASE7_PLAYER_RESULTS");
            if (!Application.isEditor && !string.IsNullOrEmpty(destination))
            {
                File.WriteAllText(destination, result.ToXml(true).OuterXml);
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-oisOfflineTestRun") >= 0)
                    Application.Quit(result.FailCount == 0 ? 0 : 1);
            }
        }
    }
}

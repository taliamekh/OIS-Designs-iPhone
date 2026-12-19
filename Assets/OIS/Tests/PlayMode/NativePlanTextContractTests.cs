using System;
using System.Collections;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Ois.RoomPreview.Tests
{
    public sealed class NativePlanTextContractTests
    {
        const string Good = "{\"Width\":300,\"Height\":200,\"Lines\":[{\"Text\":\"BEDROOM 2\",\"Points\":[{\"X\":10,\"Y\":20},{\"X\":90,\"Y\":40},{\"X\":86,\"Y\":56},{\"X\":6,\"Y\":36}]}]}";

        [Test]
        public void NativeCornersPreserveTheRectifiedRasterAndProviderProvenance()
        {
            var result = PlanTextRecognition.Parse(Good, 300, 200, "apple-vision-accurate-en-v1");
            var line = result.Lines[0];
            Assert.That(result.Engine, Is.EqualTo("apple-vision-accurate-en-v1"));
            Assert.That((result.Width, result.Height), Is.EqualTo((300, 200)));
            Assert.That((line.Bounds.Left, line.Bounds.Top, line.Bounds.Width, line.Bounds.Height),
                Is.EqualTo((6d, 20d, 84d, 36d)));
            Assert.That(line.AngleDegrees, Is.EqualTo(14.036243).Within(.00001));
            Assert.That(line.Words[0].Text, Is.EqualTo("BEDROOM 2"));
            Assert.That(line.RequiresReview, Is.True);
        }

        [Test]
        public void MismatchedOrMalformedProviderFramesAreRejected()
        {
            Assert.Throws<IOException>(() => PlanTextRecognition.Parse(Good, 200, 300, "test"));
            Assert.Throws<IOException>(() => PlanTextRecognition.Parse("{", 300, 200, "test"));
            Assert.Throws<IOException>(() => PlanTextRecognition.Parse(Good.Replace("\"X\":90", "\"X\":900"), 300, 200, "test"));
            Assert.Throws<IOException>(() => PlanTextRecognition.Parse(Good.Replace("\"X\":90", "\"X\":\"NaN\""), 300, 200, "test"));
            Assert.Throws<IOException>(() => PlanTextRecognition.Parse(Good.Replace("BEDROOM 2", "BEDROOM\\n2"), 300, 200, "test"));
            Assert.Throws<IOException>(() => PlanTextRecognition.Parse(new string('x', 1024 * 1024 + 1), 300, 200, "test"));
        }

        [Test]
        public void InputBoundsAndNativeErrorAreExplicit()
        {
            Assert.Throws<ArgumentException>(() => PlanTextRecognition.Validate(new byte[2], 2, 2));
            Assert.Throws<ArgumentException>(() => PlanTextRecognition.Validate(new byte[2049], 2049, 1));
            var error = Assert.Throws<IOException>(() => PlanTextRecognition.Parse("{\"Error\":\"local model unavailable\"}", 300, 200, "test"));
            Assert.That(error.Message, Does.Contain("local model unavailable"));
            Assert.Throws<OperationCanceledException>(() => PlanTextRecognition.Parse("{\"Canceled\":true}", 300, 200, "test"));
            Assert.Throws<IOException>(() => PlanRegionRenderer.Validate(0, 0, double.NaN, 1));
            Assert.Throws<IOException>(() => PlanRegionRenderer.Validate(.4, .2, .3, .8));
            Assert.Throws<IOException>(() => PlanRegionRenderer.Validate(0, -.1, 1, 1));
        }

        [UnityTest]
        public IEnumerator CancellationDiscardsLateNativeOutputAndReleasesOwnership()
        {
            using var cancellation = new CancellationTokenSource();
            var job = new Job();
            Task task = PlanTextRecognition.ReadAsync(job, 300, 200, cancellation.Token);
            cancellation.Cancel();
            while (!task.IsCompleted) yield return null;
            Assert.That(task.IsCanceled, Is.True);
            Assert.That((job.Canceled, job.Disposed), Is.EqualTo((1, 1)));
            Assert.That(job.Polls, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator TimeoutAndMalformedCompletionReleaseNativeResources()
        {
            var pending = new Job();
            Task timeout = PlanTextRecognition.ReadAsync(pending, 300, 200, default, timeoutMilliseconds: 1);
            while (!timeout.IsCompleted) yield return null;
            Assert.That(timeout.Exception?.GetBaseException(), Is.TypeOf<IOException>());
            Assert.That((pending.Canceled, pending.Disposed), Is.EqualTo((1, 1)));
            var malformed = new Job { Result = "{}" };
            Task failure = PlanTextRecognition.ReadAsync(malformed, 300, 200, default);
            while (!failure.IsCompleted) yield return null;
            Assert.That(failure.Exception?.GetBaseException(), Is.TypeOf<IOException>());
            Assert.That((malformed.Canceled, malformed.Disposed), Is.EqualTo((1, 1)));
        }

        [UnityTest]
        public IEnumerator SuccessfulCompletionReleasesJobWithoutCancelingIt()
        {
            var completed = new Job { Result = Good };
            var task = PlanTextRecognition.ReadAsync(completed, 300, 200, default);
            while (!task.IsCompleted) yield return null;
            Assert.That(task.GetAwaiter().GetResult().Engine, Is.EqualTo(completed.Engine));
            Assert.That((completed.Canceled, completed.Disposed, completed.Polls), Is.EqualTo((0, 1, 1)));
        }

        // Exercises transport ownership only. It does not recognize text or stand in for a native OCR run.
        sealed class Job : IPlanTextJob
        {
            internal int Canceled, Disposed, Polls;
            internal string Result;
            public string Engine => "contract-test";
            public string Poll() { Polls++; return Result; }
            public void Cancel() => Canceled++;
            public void Dispose() => Disposed++;
        }
    }
}

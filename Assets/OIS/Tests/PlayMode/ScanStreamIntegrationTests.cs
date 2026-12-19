using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ois.Rooms;
using Ois.RoomPreview.Scanning;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class ScanStreamIntegrationTests : CataloguePreferenceFixture
    {
        string folder;
        static string Fixture(string name) => Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/Scanning", name));
        static string[] Lines() => File.ReadAllLines(Fixture("asymmetric.oisreplay"));
        static JObject Packet(string type, long sequence, int generation = 0) => new()
        {
            ["protocol"] = "ois.scan.stream", ["version"] = 1, ["type"] = type,
            ["sessionId"] = "5ec951b1-728b-4330-b4ad-fdbd49c61221", ["generation"] = generation,
            ["sequence"] = sequence, ["timestamp"] = sequence, ["payload"] = new JObject()
        };
        static ScanStreamProtocol Paired()
        {
            var protocol = new ScanStreamProtocol("replay");
            protocol.Accept(Lines()[0]);
            return protocol;
        }

        [Test] public void ReplayAndDirectCaptureUseIdenticalCanonicalImport()
        {
            var replay = new ScanReviewSession(); var direct = new ScanReviewSession();
            Assert.That(replay.LoadFile(Fixture("asymmetric.oisreplay")), Is.True, replay.Error);
            Assert.That(direct.LoadFile(Fixture("asymmetric.json")), Is.True, direct.Error);
            Assert.That(JToken.DeepEquals(JObject.FromObject(replay.Import.Level), JObject.FromObject(direct.Import.Level)), Is.True);
            Assert.That(replay.Import.ProvenanceJson, Is.EqualTo(direct.Import.ProvenanceJson));
            Assert.That(replay.Complete, Is.True);
            Assert.That(Math.Abs(PlanGeometry.Area(replay.Import.Level.Plan.Rooms[0].Inside())), Is.EqualTo(27.5).Within(1e-9));
        }

        [Test] public void ResetClearsResultAndRejectsStaleGeneration()
        {
            var session = new ScanReviewSession(); var protocol = Paired();
            foreach (var line in Lines().Skip(1).SkipLast(1)) session.Accept(protocol.Accept(line));
            Assert.That(session.Import, Is.Not.Null);
            Assert.That(session.Complete, Is.False);
            session.Accept(protocol.Accept(Packet("reset", 11, 1).ToString(Formatting.None)));
            Assert.That(session.Import, Is.Null);
            Assert.Throws<InvalidDataException>(() => protocol.Accept(Packet("end", 12).ToString(Formatting.None)));
        }

        [Test] public void PairingOrderingMalformedAndNonfinitePacketsAreRejected()
        {
            Assert.Throws<InvalidDataException>(() => new ScanStreamProtocol("private").Accept(Lines()[0]));
            var paired = Paired();
            Assert.Throws<InvalidDataException>(() => paired.Accept(Lines()[0]));
            Assert.Throws<InvalidDataException>(() => Paired().Accept(Lines()[1].Replace("\"sequence\":1", "\"sequence\":0")));
            Assert.Throws<InvalidDataException>(() => Paired().Accept(Lines()[1].Replace("10.0", "NaN")));
            Assert.Throws<InvalidDataException>(() => Paired().Accept(Lines()[1].Replace("\"version\":1", "\"version\":1,\"version\":1")));
            Assert.Throws<InvalidDataException>(() => Paired().Accept(Lines()[1] + " {}"));
            Assert.Throws<InvalidDataException>(() => Paired().Accept(new string('x', ScanStreamProtocol.MaxLineBytes + 1)));
        }

        [Test] public void CornersRequireMatchingTrackedFrameAndResultCannotBeFollowedByMoreCorners()
        {
            Assert.Throws<InvalidDataException>(() => Paired().Accept(Lines()[2]));
            var protocol = Paired();
            protocol.Accept(Lines()[1].Replace("\"normal\"", "\"limited\""));
            Assert.Throws<InvalidDataException>(() => protocol.Accept(Lines()[2]));
            var complete = Paired();
            foreach (var line in Lines().Skip(1).SkipLast(1)) complete.Accept(line);
            var extra = JObject.Parse(Lines()[1]); extra["sequence"] = 10; extra["timestamp"] = 13;
            Assert.Throws<InvalidDataException>(() => complete.Accept(extra.ToString(Formatting.None)));
        }

        [Test] public void WildcardReceiverAndIncompleteReplayAreRejected()
        {
            using var receiver = new ScanStreamReceiver();
            Assert.Throws<ArgumentException>(() => receiver.Start(IPAddress.Any));
            folder = Path.Combine(Path.GetTempPath(), "ois-scan-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "truncated.oisreplay");
            File.WriteAllLines(path, Lines().SkipLast(1));
            Assert.Throws<InvalidDataException>(() => ScanStreamReceiver.Replay(path));
        }

        [Test] public void ResultMustMatchItsEnvelopeSequenceAndCaptureTimestamp()
        {
            var staleSequence = JObject.Parse(Lines()[9]);
            staleSequence["payload"]["sequence"] = 8;
            Assert.Throws<InvalidDataException>(() => Paired().Accept(staleSequence.ToString(Formatting.None)));
            var staleTimestamp = JObject.Parse(Lines()[9]);
            staleTimestamp["payload"]["timestamp"] = 11;
            Assert.Throws<InvalidDataException>(() => Paired().Accept(staleTimestamp.ToString(Formatting.None)));
        }

        [UnityTest] public IEnumerator PairedTcpUsesTheSameReviewPath()
        {
            using var receiver = new ScanStreamReceiver();
            receiver.Start(IPAddress.Loopback, 0);
            using var client = new TcpClient();
            var connection = client.ConnectAsync(IPAddress.Loopback, receiver.Port);
            yield return Wait(connection);
            var hello = JObject.Parse(Lines()[0]); hello["payload"]["token"] = receiver.PairingToken;
            string text = hello.ToString(Formatting.None) + "\n" + Lines()[9] + "\n" + Lines()[10] + "\n";
            var send = client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(text), 0, Encoding.UTF8.GetByteCount(text));
            yield return Wait(send);
            yield return Wait(receiver.Completion);
            Assert.That(receiver.Error, Is.Null);
            var review = new ScanReviewSession();
            while (receiver.TryTake(out var packet)) review.Accept(packet);
            Assert.That(review.Complete, Is.True, review.Error);
            Assert.That(review.Import, Is.Not.Null);
        }

        [UnityTest] public IEnumerator ScanEntryAndBackDoNotCreateAProjectOrStartCapture()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-scan-test-" + Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            preview.Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(new RoomSaveStore(folder));
            yield return PhoneLayoutTests.Press("New project");
            yield return PhoneLayoutTests.Press("Scan Room");
            Assert.That(GameObject.Find("Open capture"), Is.Not.Null);
            Assert.That(Object.FindAnyObjectByType<ScanNativeBridge>(), Is.Null);
            Assert.That(project.IsOpen, Is.False);
            yield return PhoneLayoutTests.Press("Back");
            Assert.That(GameObject.Find("Create room or floor plan"), Is.Not.Null);
            Assert.That(Directory.Exists(folder), Is.False);
        }

        [UnityTest] public IEnumerator ReviewedCaptureCreatesAnEditableProjectWithItsOwnCover()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-scan-test-" + Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(new RoomSaveStore(folder));
            yield return PhoneLayoutTests.Press("New project");
            yield return PhoneLayoutTests.Press("Scan Room");
            Assert.That(overlay.ReviewScanFile(Fixture("asymmetric.json")), Is.True);
            yield return null;
            Assert.That(project.ScannedProjects(), Is.Empty);
            yield return PhoneLayoutTests.Press("Create room");
            Assert.That(project.IsOpen, Is.True, project.Status);
            string id = project.LastScanProjectId;
            Assert.That(project.ApplySurfaces(RoomSurfaces.Default, FloorFinish.Walnut), Is.True, project.Status);
            var expected = JArray.FromObject(project.Levels);
            yield return PhoneLayoutTests.Press("Projects");
            yield return PhoneLayoutTests.Press("Save and close");
            Assert.That(project.ScannedProjects().Single().Id, Is.EqualTo(id));
            string card = "Open scanned room " + id;
            Assert.That(GameObject.Find(card).GetComponentInChildren<ProjectCover>().mainTexture.width, Is.EqualTo(640));
            yield return PhoneLayoutTests.Press(card);
            Assert.That(project.IsOpen, Is.True, project.Status);
            Assert.That(JToken.DeepEquals(expected, JArray.FromObject(project.Levels)), Is.True);
        }

        [UnityTest] public IEnumerator LocalScanAddsAnotherLevelAndReopensWithOriginalIntact()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-scan-level-" + Guid.NewGuid().ToString("N"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            project.UseStore(new RoomSaveStore(folder));
            yield return PhoneLayoutTests.Press("New project");
            yield return PhoneLayoutTests.Press("Scan Room");
            Assert.That(overlay.ReviewScanFile(Fixture("asymmetric.json")), Is.True);
            yield return PhoneLayoutTests.Press("Create room");
            var target = project.HomeStore.ForProject(project.LastScanProjectId);
            var source = ScanProjectArchive.ReadVerified(target);
            var first = JToken.FromObject(project.ActiveLevel);
            yield return PhoneLayoutTests.Press("Levels");
            yield return PhoneLayoutTests.Press("Add level");
            yield return PhoneLayoutTests.Press("Upload floor plan");
            yield return PhoneLayoutTests.Press("Cancel");
            yield return PhoneLayoutTests.Press("Scan Room");
            Assert.That(overlay.ReviewScanFile(Fixture("asymmetric.json")), Is.True, project.Status);
            yield return PhoneLayoutTests.Press("Add level");
            Assert.That(project.Levels.Count, Is.EqualTo(2), project.Status);
            Assert.That(project.Levels[0].Id, Is.Not.EqualTo(project.Levels[1].Id));
            Assert.That(project.Save() && project.Close() && project.OpenSaved(target), Is.True, project.Status);
            Assert.That(project.Levels.Count, Is.EqualTo(2));
            Assert.That(JToken.DeepEquals(first, JToken.FromObject(project.Levels[0])), Is.True);
            Assert.That(ScanProjectArchive.ReadVerified(target), Is.EqualTo(source));
        }

        [UnityTest] public IEnumerator ReviewedRoomEditsSaveAndReopenExactlyWithoutTouchingHome()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-scan-test-" + Guid.NewGuid().ToString("N"));
            var home = new RoomSaveStore(folder);
            home.Save(new FloorHistory(FloorPlan.FromMeasured(new RoomState(4, 3, 2.6))), 0);
            byte[] homeBefore = File.ReadAllBytes(Path.Combine(folder, "room.json"));
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            var preview = Object.FindAnyObjectByType<RoomPreview>();
            project.UseStore(home);
            Assert.That(preview.Overlay.ReviewScanFile(Fixture("asymmetric.oisreplay")), Is.True);
            Assert.That(project.IsOpen, Is.False, "Review must not create a project.");
            Assert.That(preview.Overlay.FinishScan(), Is.True, project.Status);
            var target = home.ForProject(project.LastScanProjectId);
            string sourceBefore = ScanProjectArchive.ReadVerified(target);
            Assert.That(project.ApplySurfaces(RoomSurfaces.Default.WithWall(0,
                new WallCoating(WallMaterial.SmoothPaint, "AABBCC", FinishSheen.Matte)), FloorFinish.Walnut), Is.True, project.Status);
            var walls = project.Walls.Where(w => !w.Shared).ToArray();
            Assert.That(project.ApplyOpening(PlanOpening.OnWall("scan-door", walls[0], walls[0].Faces[0],
                OpeningKind.SingleSwing, .6, .8, 2.04)), Is.True, project.Status);
            Assert.That(project.ApplyOpening(PlanOpening.OnWall("scan-window", walls[2], walls[2].Faces[0],
                OpeningKind.Window, .8, .9, .8, 1)), Is.True, project.Status);
            var furniture = new FurnitureItem("known-stool", FurnitureAsset.Stool.Revision, new(-.5, -.5), 33)
                .WithSize(new FurnitureSize(.6, .4, .6));
            Assert.That(project.SetFurniture(project.Floor, furniture), Is.True, project.Status);
            Assert.That(project.ToggleFurnitureLock(furniture.Id), Is.True);
            var expected = JArray.FromObject(project.Levels);
            Assert.That(project.Save() && project.Close() && project.OpenSaved(target), Is.True, project.Status);
            Assert.That(JToken.DeepEquals(expected, JArray.FromObject(project.Levels)), Is.True);
            Assert.That(project.CanUndo, Is.True);
            Assert.That(project.ActiveRoom.Furnishings.Single().Locked, Is.True);
            Assert.That(ScanProjectArchive.ReadVerified(target), Is.EqualTo(sourceBefore));
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "room.json")), Is.EqualTo(homeBefore));
            Assert.That(project.CreateScannedRoom(new ScanReviewSession()), Is.False);
            project.Close(true);
            preview.Overlay.enabled = false;
        }

        static IEnumerator Wait(System.Threading.Tasks.Task task)
        {
            float deadline = Time.realtimeSinceStartup + 5;
            while (!task.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(task.IsCompleted, Is.True, "Bounded transport operation timed out.");
            if (task.IsFaulted) throw task.Exception;
        }

        [TearDown] public void RemovePrivateFixture()
        {
            var project = Object.FindAnyObjectByType<MeasuredProject>();
            if (project && project.IsOpen) project.Close(true);
            var overlay = Object.FindAnyObjectByType<MeasuredOverlay>();
            if (overlay) overlay.enabled = false;
            if (folder != null && Path.GetDirectoryName(Path.GetFullPath(folder)) == Path.GetTempPath().TrimEnd('\\', '/') &&
                Path.GetFileName(folder).StartsWith("ois-scan-test-", StringComparison.Ordinal) && Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }
}

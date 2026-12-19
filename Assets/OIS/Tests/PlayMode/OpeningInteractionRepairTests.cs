using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    // Real scene + isolated house store. Screen rays go through the actual
    // Camera and opening input contract; no floor-centre surrogate placement.
    public sealed class OpeningInteractionRepairTests : CataloguePreferenceFixture
    {
        string folder;
        int unit;
        MeasuredProject project;
        RoomPreview preview;
        MeasuredOverlay Overlay => preview.Overlay;

        [UnitySetUp]
        public IEnumerator OpenUpperFloor()
        {
            folder = Path.Combine(Path.GetTempPath(), "ois-opening-interaction-" + Guid.NewGuid().ToString("N"));
            unit = PlayerPrefs.GetInt(MeasuredOverlay.UnitKey, -1);
            PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, 0);
            var first = new PlanRoom("first", "First", RoomShape.Rectangle, default, new RoomState(5, 4, 3));
            var second = new PlanRoom("second", "Second", RoomShape.Rectangle, new PlanPoint(4.62, -.35), new RoomState(4, 3, 3));
            var store = new RoomSaveStore(folder);
            var plan = new FloorPlan(new[] { first, second });
            store.SaveHouse(new[] { new LevelHistory(new MeasuredLevel("upper", "Upper", 3.15, new PlanPoint(1.4, -.6), plan)) }, "upper", 0);
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            project = Object.FindAnyObjectByType<MeasuredProject>();
            preview = Object.FindAnyObjectByType<RoomPreview>();
            project.UseStore(store);
            Overlay.PreviewProfile = PhoneLayoutTests.ProfileFor("13");
            yield return PhoneLayoutTests.Press("Settings");
            yield return PhoneLayoutTests.Press("Done");
            yield return PhoneLayoutTests.Press("Open saved room");
            if (preview.View != RoomView.Orbit) yield return PhoneLayoutTests.Press("3D");
            project.SetCutaway(false);
            // Each API call still uses the real camera. Disabling its per-frame
            // orbit animator lets fixtures choose inside-face inspection rays.
            preview.enabled = false;
            yield return null;
        }

        [TearDown]
        public void Cleanup()
        {
            if (preview && Overlay) Overlay.enabled = false;
            var input = Object.FindAnyObjectByType<RoomInput>();
            if (input) input.enabled = false;
            if (project && project.IsOpen) project.Close(true);
            if (unit < 0) PlayerPrefs.DeleteKey(MeasuredOverlay.UnitKey);
            else PlayerPrefs.SetInt(MeasuredOverlay.UnitKey, unit);
            PlayerPrefs.Save();
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator WindowPreviewStyleInvalidCancelDeleteUndoAndReopenKeepItsIdentity()
        {
            var before = project.Floor;
            yield return OpenVisualPalette(true);
            Assert.That(GameObject.Find("Width input"), Is.Null);
            Assert.That(Overlay.OpeningProposal, Is.Not.Null, "Preset must immediately show its real wall-snapped preview.");
            yield return PhoneLayoutTests.Press("Advanced opening dimensions");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            var screen = LookAt(new Vector3(0, 1.45f, 2), new Vector3(0, 1.45f, -1));
            Assert.That(Overlay.BeginOpeningPointer(screen), Is.True);
            Overlay.EndOpeningPointer(false);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(project.CanUndo, Is.False);
            Assert.That(Overlay.OpeningProposal.RoomId, Is.EqualTo("first"));
            Assert.That(Overlay.OpeningProposal.Edge, Is.EqualTo(2));
            string id = Overlay.OpeningProposal.Id;
            Assert.That(Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Any(filter => filter.name == "Fixed glazing"), Is.True, "A real transient cut/pane must be rendered before Add.");
            Field("Sill height input").text = "3";
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(GameObject.Find("Invalid opening proposal " + id), Is.Not.Null);
            yield return PhoneLayoutTests.Press("Commit opening", false);
            Assert.That(project.CanUndo, Is.False);
            Field("Sill height input").text = ".9";
            yield return PhoneLayoutTests.Press("Opening visual style");
            Assert.That(Overlay.OpeningProposal.VisualStyleId, Is.EqualTo("window.casement"));
            yield return PhoneLayoutTests.Press("Commit opening");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            var saved = project.Floor.Openings.Single();
            Assert.That(saved.Id, Is.EqualTo(id));
            Assert.That(saved.Sill, Is.EqualTo(.9));
            Assert.That(saved.VisualStyleId, Is.EqualTo("window.casement"));
            project.Undo(false);
            Assert.That(project.Floor.Openings, Is.Empty);
            project.Undo(true);
            Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo(id));
            Assert.That(Overlay.TrySelectOpening(LookAt(Center(saved), new Vector3(0, 1.4f, -1))), Is.True);
            yield return PhoneLayoutTests.Press("Advanced opening dimensions");
            yield return PhoneLayoutTests.Press("Opening visual style");
            Assert.That(Overlay.OpeningProposal.VisualStyleId, Is.EqualTo("window.sliding"));
            yield return PhoneLayoutTests.Press("Done");
            Assert.That(project.Floor.Openings.Single().VisualStyleId, Is.EqualTo("window.casement"), "Cancel/Done discards the uncommitted style draft.");
            Assert.That(Overlay.TrySelectOpening(LookAt(Center(saved), new Vector3(0, 1.4f, -1))), Is.True);
            yield return PhoneLayoutTests.Press("Delete opening");
            Assert.That(project.Floor.Openings, Is.Empty);
            yield return PhoneLayoutTests.Press("Undo");
            Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo(id));
            Assert.That(project.Save(), Is.True);
            Assert.That(project.Close(), Is.True);
            Assert.That(project.OpenSaved(), Is.True);
            Assert.That(project.ActiveLevel.Id, Is.EqualTo("upper"));
            Assert.That(project.Floor.Openings.Single().Id, Is.EqualTo(id));
            Assert.That(project.Floor.Openings.Single().VisualStyleId, Is.EqualTo("window.casement"));
            Assert.That(project.Floor.Openings.Single().Sill, Is.EqualTo(.9));
        }

        [UnityTest]
        public IEnumerator CapturedWallDragMovesWindowBothAxesOnceAndOnlyReanchorsWhenArmed()
        {
            var initial = project.Floor;
            var wall = project.Walls.Single(w => w.Faces.Any(f => f.Room.Id == "first" && f.Edge == 2));
            var face = wall.Faces.First(f => f.Room.Id == "first");
            var original = PlanOpening.OnWall("window-drag", wall, face, OpeningKind.Window, 1.2, 1.2, 1, .8,
                visualStyleId: "window.casement");
            Assert.That(project.ApplyOpening(original), Is.True);
            var before = project.Floor;
            Assert.That(Overlay.TrySelectOpening(LookAt(Center(original), new Vector3(0, 1.3f, -1))), Is.True);
            var press = LookAt(Center(original), new Vector3(0, 1.3f, -1));
            Assert.That(Overlay.BeginOpeningPointer(press), Is.True);
            Assert.That(WallFacePicking.TryProjectToFace(project, preview, press, original.RoomId, original.Edge, out var grab), Is.True);
            var inside = grab.Face.Room.Inside();
            var directed = inside[(grab.Edge+1)%inside.Length]-inside[grab.Edge];
            directed *= 1/directed.Length;
            var finish = grab.Point+MeasuredGeometry.World(directed*.25, .2);
            Vector2 screenEnd = preview.Camera.WorldToScreenPoint(project.LevelOffset+finish);
            var camera = (preview.Camera.transform.position, preview.Camera.transform.rotation, preview.Zoom);
            Overlay.UpdateOpeningPointer(Vector2.Lerp(press, screenEnd, .5f));
            Overlay.UpdateOpeningPointer(screenEnd);
            Assert.That(project.Floor, Is.SameAs(before));
            Assert.That(Overlay.OpeningProposal.RoomId, Is.EqualTo(original.RoomId));
            Assert.That(Overlay.OpeningProposal.Edge, Is.EqualTo(original.Edge));
            Overlay.EndOpeningPointer(false);
            var moved = project.Floor.Openings.Single();
            Assert.That(moved.Id, Is.EqualTo(original.Id));
            Assert.That(moved.Offset, Is.EqualTo(original.Offset+.25).Within(.011));
            Assert.That(moved.Sill, Is.EqualTo(original.Sill+.2).Within(.011));
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            Assert.That(Vector3.Distance(preview.Camera.transform.position,camera.position), Is.LessThan(.001f));
            Assert.That(Quaternion.Angle(preview.Camera.transform.rotation,camera.rotation), Is.LessThan(.01f));
            Assert.That(preview.Zoom, Is.EqualTo(camera.Zoom));
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(before), "All pointer updates form one history step.");
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(initial));
            project.Undo(true); project.Undo(true);
            Assert.That(Overlay.TrySelectOpening(LookAt(Center(moved), new Vector3(0, 1.3f, -1))), Is.True);
            yield return PhoneLayoutTests.Press("Reanchor opening");
            var otherWall = LookAt(new Vector3(-2.5f, 1.5f, -.2f), new Vector3(0, 1.5f, -.2f));
            Assert.That(Overlay.BeginOpeningPointer(otherWall), Is.True);
            Assert.That(Overlay.OpeningProposal.Id, Is.EqualTo(original.Id));
            Assert.That(Overlay.OpeningProposal.Edge, Is.EqualTo(3));
            Overlay.EndOpeningPointer(false);
            Assert.That(project.Floor.Openings.Single().Edge, Is.EqualTo(3));
            Assert.That(project.Floor.Openings.Single().VisualStyleId, Is.EqualTo("window.casement"));
            yield return PhoneLayoutTests.Press("Undo");
            var restored = project.Floor.Openings.Single();
            Assert.That(restored.Edge, Is.EqualTo(2));
            Assert.That(Overlay.TrySelectOpening(LookAt(Center(restored), new Vector3(0, 1.3f, -1))), Is.True);
            press = LookAt(Center(restored), new Vector3(0, 1.3f, -1));
            Assert.That(Overlay.BeginOpeningPointer(press), Is.True);
            var savedFloor = project.Floor;
            var invalid = preview.Camera.WorldToScreenPoint(project.LevelOffset+new Vector3(9, 3.5f, 2));
            Overlay.UpdateOpeningPointer(invalid);
            Assert.That(Overlay.OpeningProposal.Edge, Is.EqualTo(2), "A ray crossing another wall cannot reanchor a captured gesture.");
            Overlay.EndOpeningPointer(true);
            Assert.That(project.Floor, Is.SameAs(savedFloor));
            Assert.That(Overlay.OpeningProposal.Id, Is.EqualTo(restored.Id));
            Assert.That(Overlay.OpeningProposal.Offset, Is.EqualTo(restored.Offset));
            Assert.That(Overlay.OpeningProposal.Sill, Is.EqualTo(restored.Sill));
        }

        [UnityTest]
        public IEnumerator AllDoorMotionChoicesStayInThreeDimensionsAndVisibleLeavesCanBeSelected()
        {
            yield return OpenVisualPalette(false);
            Assert.That(GameObject.Find("Width input"), Is.Null);
            yield return PhoneLayoutTests.Press("Advanced opening dimensions");
            var screen = LookAt(new Vector3(0,1.2f,2),new Vector3(0,1.2f,-1));
            Assert.That(Overlay.BeginOpeningPointer(screen), Is.True);
            Overlay.EndOpeningPointer(false);
            foreach (var kind in new[] { OpeningKind.SingleSwing, OpeningKind.DoubleSwing, OpeningKind.SurfaceSliding, OpeningKind.PocketSliding, OpeningKind.Doorway })
            {
                Assert.That(Overlay.OpeningProposal.Kind, Is.EqualTo(kind));
                Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
                Assert.That(project.Floor.Openings, Is.Empty);
                yield return PhoneLayoutTests.Press("Opening motion type");
            }
            Assert.That(Overlay.OpeningProposal.Kind, Is.EqualTo(OpeningKind.SingleSwing));
            yield return PhoneLayoutTests.Press("Opening visual style");
            string id = Overlay.OpeningProposal.Id;
            yield return PhoneLayoutTests.Press("Commit opening");
            var cut = project.Walls.SelectMany(w=>w.Cuts).Single(c=>c.Opening.Id==id);
            var panel = cut.Panels().Single();
            var midpoint = (panel[0]+panel[2])*.5;
            screen = LookAt(MeasuredGeometry.World(midpoint,1.1),new Vector3(0,1.1f,0));
            Assert.That(OpeningScreenPicking.TryPick(project,preview,screen,out var picked), Is.True);
            Assert.That(picked.Opening.Id, Is.EqualTo(id));
            Assert.That(Overlay.TrySelectOpening(screen), Is.True);
            Assert.That(Overlay.OpeningProposal.Id, Is.EqualTo(id));
            Assert.That(Overlay.OpeningProposal.VisualStyleId, Is.EqualTo("door.plain"));
            yield return PhoneLayoutTests.Press("Done");
        }

        [UnityTest]
        public IEnumerator FinitePickerKeepsFarSideAndSharedReverseRoomFacesOnTheUpperFloor()
        {
            foreach (int edge in new[] { 0, 1, 2, 3 })
            {
                var wall = project.Walls.First(w => w.Faces.Any(f => f.Room.Id == "first" && f.Edge == edge));
                var face = wall.Faces.First(f => f.Room.Id == "first" && f.Edge == edge);
                var points = face.Room.Inside();
                var p = (points[edge]+points[(edge+1)%points.Length])*.5;
                var screen = LookAt(MeasuredGeometry.World(p,1.6), new Vector3(0,1.6f,0));
                Assert.That(WallFacePicking.TryPick(project,preview,screen,out var hit,true), Is.True, "edge "+edge);
                Assert.That(hit.RoomId, Is.EqualTo("first")); Assert.That(hit.Edge, Is.EqualTo(edge));
                Assert.That(hit.Elevation, Is.EqualTo(1.6).Within(.0002));
                Assert.That(Vector3.Distance(hit.Point,MeasuredGeometry.World(p,1.6)), Is.LessThan(.001f));
            }
            var shared = project.Walls.Single(w => w.Shared);
            var reverse = shared.Faces.First(f => f.Room.Id == "second");
            var opening = PlanOpening.OnWall("reverse-window",shared,reverse,OpeningKind.Window,1.0,.9,.9,1,
                visualStyleId:"window.sliding");
            Assert.That(project.ApplyOpening(opening), Is.True);
            var screenReverse = LookAt(Center(opening),new Vector3(4.62f,1.45f,-.35f));
            Assert.That(WallFacePicking.TryPick(project,preview,screenReverse,out var reverseHit,true), Is.True);
            Assert.That(reverseHit.RoomId, Is.EqualTo("second")); Assert.That(reverseHit.Edge, Is.EqualTo(3));
            Assert.That(OpeningScreenPicking.TryPick(project,preview,screenReverse,out var selected), Is.True);
            Assert.That(selected.Opening.Id, Is.EqualTo(opening.Id));
            Assert.That(WallFacePicking.TryProjectToFace(project,preview,screenReverse,"second",3,out var projected), Is.True);
            Assert.That(projected.StableId, Is.EqualTo(reverseHit.StableId));
            Assert.That(projected.Elevation, Is.EqualTo(1.45).Within(.001));
            yield return null;
        }

        [UnityTest]
        public IEnumerator PreviewCommandsRejectInvalidAndStaleEditsAndDeleteLegacyDoorsInOneStep()
        {
            var before = project.Floor;
            var wall = project.Walls.First(w => w.Faces.Any(f => f.Room.Id == "first" && f.Edge == 2));
            var face = wall.Faces.First(f => f.Room.Id == "first");
            var candidate = PlanOpening.OnWall("draft",wall,face,OpeningKind.Window,.01,1,1,.9,visualStyleId:"window.fixed");
            var edit = project.BeginOpeningPreview();
            Assert.That(project.PreviewOpening(edit,candidate,wall,face), Does.Contain("corner or join"));
            Assert.That(project.CommitOpeningPreview(edit), Is.False);
            Assert.That(project.Floor, Is.SameAs(before)); Assert.That(project.CanUndo, Is.False);
            project.CancelOpeningPreview(edit);
            edit = project.BeginOpeningPreview();
            Assert.That(project.PreviewOpening(edit,candidate.WithOffset(1),wall,face), Is.Null);
            Assert.That(project.Apply(project.State.WithFinish(FloorFinish.Walnut)), Is.True);
            project.ClearStaleOpeningPreview();
            Assert.That(edit.Closed, Is.True);
            Assert.That(project.CommitOpeningPreview(edit), Is.False);
            Assert.That(project.Floor.Openings, Is.Empty);
            Assert.That(project.Apply(project.State.WithDoor(1)), Is.True);
            var legacy = project.Walls.SelectMany(w => w.Cuts).Single(c => c.Legacy);
            var withLegacy = project.Floor;
            Assert.That(project.RemoveOpening(legacy.Opening.Id), Is.True);
            Assert.That(project.Walls.SelectMany(w => w.Cuts).Any(c => c.Opening.Id==legacy.Opening.Id), Is.False);
            project.Undo(false);
            Assert.That(project.Floor, Is.SameAs(withLegacy));
            Assert.That(project.Walls.SelectMany(w => w.Cuts).Single(c=>c.Legacy).Opening.Id, Is.EqualTo(legacy.Opening.Id));
            yield return null;
        }

        IEnumerator OpenVisualPalette(bool window)
        {
            var screen = LookAt(new Vector3(0, 1.45f, 2), new Vector3(0, 1.45f, -1));
            Assert.That(Overlay.TryOpenSurfaceContext(screen), Is.True);
            yield return PhoneLayoutTests.Press("Opening");
            yield return PhoneLayoutTests.Press(window ? "Add window" : "Add door");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
            yield return PhoneLayoutTests.Press(window ? "Opening choice Window window.fixed" : "Opening choice SingleSwing door.plain");
            Assert.That(preview.View, Is.EqualTo(RoomView.Orbit));
        }

        Vector2 LookAt(Vector3 target, Vector3 eye)
        {
            preview.Camera.transform.position = project.LevelOffset+eye;
            preview.Camera.transform.LookAt(project.LevelOffset+target);
            return preview.Camera.WorldToScreenPoint(project.LevelOffset+target);
        }
        Vector3 Center(PlanOpening opening)
        {
            var cut = project.Walls.SelectMany(w=>w.Cuts).Single(c=>c.Opening.Id==opening.Id);
            return MeasuredGeometry.World(cut.Point((cut.Start+cut.End)/2,
                (cut.Anchor.Forward?1:-1)*PlanGeometry.HalfWall),opening.Sill+opening.Height/2);
        }
        static TMP_InputField Field(string name) => GameObject.Find(name).GetComponent<TMP_InputField>();
    }
}

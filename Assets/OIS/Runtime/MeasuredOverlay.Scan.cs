using System;
using System.Globalization;
using System.Linq;
using System.Net;
using Ois.RoomPreview.Scanning;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        readonly ScanReviewSession scanReview = new();
        ScanStreamReceiver scanReceiver;
        ScanNativeBridge scanNative;
        string scanTitle, scanMessage = "", scanAddress = "127.0.0.1";
        long scanDrawRevision;
        Texture2D scanPreview;
        RawImage scanPreviewImage;

        void StartScan()
        {
            if (project.IsOpen != (levelPlacement != null) || project.Draft != null) return;
            CloseCreationProjectTitleKeyboard();
            scanTitle = ChosenCreationProjectTitle;
            StopScan();
            scanMessage = "";
            Show(Page.Scan);
        }

        internal bool ReviewScanFile(string path)
        {
            StopScan();
            bool valid = scanReview.LoadFile(path);
            scanMessage = scanReview.Error ?? "";
            Show(Page.Scan);
            return valid;
        }

        void StopScan()
        {
            scanReceiver?.Dispose();
            scanReceiver = null;
            if (scanNative) scanNative.Cancel();
            scanNative = null;
            if (scanPreview) Destroy(scanPreview);
            scanPreview = null;
            scanPreviewImage = null;
            scanReview.Clear();
        }

        void DrawScan()
        {
            scanDrawRevision = scanReview.Revision;
            var body = FullPage(scanReview.Import != null ? "Review scan" : "Scan room", 900,
                () => Show(levelPlacement == null ? Page.NewProject : Page.LevelDetails));
            if (scanReview.Import != null)
            {
                var room = scanReview.Import.Level.Plan.Rooms[0];
                var panel = Top(body, "Scan outline", 12, 240, 20);
                Fill(panel, Surface, round: true).sprite = floatingPill;
                var outline = Top(panel, "Measured walls", 12, 216, 12).gameObject.AddComponent<ScanOutlineGraphic>();
                outline.Show(room.Inside(), Ink);
                string dimensions = string.Format(CultureInfo.InvariantCulture, "{0:0.###} × {1:0.###} × {2:0.###} [m]",
                    room.Interior.Width, room.Interior.Depth, room.Interior.Height);
                Label(body, "Measurements", 264, 34, 22, Ink, true, 20, center: true);
                Label(body, dimensions, 302, 34, 16, Ink, true, 20, center: true);
                float y = 344;
                var points = room.Inside();
                for (int i = 0; i < points.Length; i++)
                {
                    double length = (points[(i + 1) % points.Length] - points[i]).Length;
                    Label(Top(body, "Wall label", y, 39, 0, 0, .5f), "Wall " + (i + 1) + " [m]",
                        0, 39, 14, Ink, center: true);
                    Label(Top(body, "Wall length", y, 39, 0, .5f, 1), length.ToString("0.###", CultureInfo.InvariantCulture),
                        0, 39, 14, Ink, true, center: true);
                    Fill(Top(body, "Divider", y + 39, 1, 20), Line);
                    y += 40;
                }
                ActionAt(body, levelPlacement == null ? "Create room" : "Add level", y + 12,
                    () => FinishScan(), primary: true, inset: 20).interactable = scanReview.Complete;
#if UNITY_IOS && !UNITY_EDITOR
                ActionAt(body, "Scan again", y + 68, () => { StopScan(); Show(Page.Scan); }, inset: 20);
#else
                ActionAt(body, "Choose another capture", y + 68, ChooseScanFile, inset: 20);
#endif
                var issue = Label(body, scanMessage, y + 128, 80, 13, Muted, inset: 20, center: true);
                issue.richText = false;
                scroll.content.sizeDelta = new Vector2(0, y + 234);
            }
            else
            {
#if UNITY_IOS && !UNITY_EDITOR
                if (ScanNativeBridge.Supported)
                {
                    ActionAt(body, "Start scan", 20, BeginNativeScan, primary: true, inset: 20);
                }
#else
#if UNITY_EDITOR || UNITY_STANDALONE
                ActionAt(body, "Preview scanner", 20, ShowScannerPreview, primary: true, inset: 20);
#endif
                ActionAt(body, "Open capture", 76, ChooseScanFile, inset: 20);
#endif
#if !UNITY_IOS || UNITY_EDITOR
                if (!Environment.GetCommandLineArgs().Contains("-oisScanReceiver"))
                {
                    Label(body, scanMessage, 130, 90, 13, Muted, inset: 20, center: true).richText = false;
                    scroll.content.sizeDelta = new Vector2(0, 228);
                    return;
                }
                var address = Input(Top(body, "Receiver address", 160, 44, 20), scanAddress, "Local receiver address");
                address.onValueChanged.AddListener(value => scanAddress = value);
                ActionAt(body, scanReceiver == null ? "Receive stream" : "Stop receiving", 220, () =>
                {
                    if (scanReceiver != null) { StopScan(); scanMessage = ""; Show(Page.Scan); return; }
                    try
                    {
                        if (!IPAddress.TryParse(scanAddress, out var ip)) throw new ArgumentException("Enter a numeric local interface address.");
                        scanReceiver = new ScanStreamReceiver();
                        scanReceiver.Start(ip);
                        scanMessage = "";
                    }
                    catch (Exception problem) when (problem is ArgumentException or System.Net.Sockets.SocketException or InvalidOperationException)
                    { scanReceiver?.Dispose(); scanReceiver = null; scanMessage = problem.Message; }
                    Show(Page.Scan);
                }, inset: 20);
                if (scanReceiver != null)
                {
                    var pairing = Label(body, scanAddress + ":" + scanReceiver.Port + "\n" + scanReceiver.PairingToken,
                        284, 72, 13, Ink, inset: 20);
                    pairing.richText = false;
                }
                scanPreviewImage = null;
                if (scanReceiver != null)
                {
                    var previewBox = Top(body, "Camera preview", 386, 240, 20);
                    scanPreviewImage = RoomOverlay.Child("Camera image", previewBox).gameObject.AddComponent<RawImage>();
                    scanPreviewImage.raycastTarget = false;
                    scanPreviewImage.texture = scanPreview;
                    scanPreviewImage.enabled = scanPreview;
                    var aspect = scanPreviewImage.gameObject.AddComponent<AspectRatioFitter>();
                    aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    aspect.aspectRatio = scanPreview ? (float)scanPreview.width / scanPreview.height : 1;
                }
                var feedback = Label(body, scanMessage, scanReceiver != null ? 646 : 386, 126, 13, Muted, inset: 20, center: true);
                feedback.richText = false;
#else
                if (!ScanNativeBridge.Supported && string.IsNullOrEmpty(scanMessage)) scanMessage = "Capture is unavailable in this build.";
                scroll.content.sizeDelta = new Vector2(0, 216);
                var feedback = Label(body, scanMessage, 78, 126, 13, Muted, inset: 20, center: true);
                feedback.richText = false;
#endif
            }
        }

        void BeginNativeScan()
        {
            StopScan();
            scanMessage = "";
            scanNative = ScanNativeBridge.Present(json =>
            {
                scanReview.LoadCapture(json);
                scanMessage = scanReview.Error ?? "";
                if (isActiveAndEnabled && page == Page.Scan) Show(Page.Scan);
            }, message => { scanMessage = message; if (isActiveAndEnabled && page == Page.Scan) Show(Page.Scan); });
        }

        void ChooseScanFile()
        {
            string path = ScanFilePicker.Pick();
            if (!string.IsNullOrEmpty(path)) ReviewScanFile(path);
        }

        internal bool FinishScan()
        {
            bool added = levelPlacement != null
                ? project.AddScannedLevel(levelPlacement, scanReview)
                : project.CreateScannedRoom(scanReview, scanTitle);
            if (!added)
            { scanMessage = project.Status; Show(Page.Scan); return false; }
            StopScan();
            preview.SetView(RoomView.Plan);
            Show(Page.Editor);
            return true;
        }

        void RefreshScan()
        {
            if (page != Page.Scan || scanReceiver == null) return;
            if (scanReceiver.Error is string problem)
            {
                scanReview.Fail(problem);
                scanMessage = problem;
                scanReceiver.Dispose();
                scanReceiver = null;
                Show(Page.Scan);
                return;
            }
            while (scanReceiver.TryTake(out var packet))
            {
                scanReview.Accept(packet);
                if (packet.Type == "frame" && packet.Payload["jpegBase64"] != null)
                {
                    if (!scanPreview) scanPreview = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    if (ImageConversion.LoadImage(scanPreview, Convert.FromBase64String((string)packet.Payload["jpegBase64"]), true) && scanPreviewImage)
                    {
                        scanPreviewImage.texture = scanPreview;
                        scanPreviewImage.enabled = true;
                        scanPreviewImage.GetComponent<AspectRatioFitter>().aspectRatio = (float)scanPreview.width / scanPreview.height;
                    }
                }
                if (packet.Type == "reset" && scanPreview) { Destroy(scanPreview); scanPreview = null; }
            }
            if (scanDrawRevision != scanReview.Revision)
            { scanMessage = scanReview.Error ?? ""; Show(Page.Scan); }
        }
    }
}

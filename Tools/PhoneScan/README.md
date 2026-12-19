# Phone scan on Windows

Use **Launch.cmd** with Windows, Node.js 22 or newer and Edge or Chrome. No npm installation, Mac, signing or Unity Editor is needed. If the browser does not open, copy the loopback URL from the console. Keep the console open.

## First run

1. Click **Try sample**. Check the 27.50 m² floor, 6.00 m wall and 5.10 m angled wall.
2. Choose **Review in Unity**. Check the asymmetric outline and height of 2.7 m. Unity may reverse the wall order during normalization. **Create room** creates a separate editable review project. Close Unity before launching another review.
3. Click **Stop & clear**. Choose **Measured rectangle** for the walkthrough below.

## Live iPhone

1. Install [DroidCam Webcam & OBS Camera](https://apps.apple.com/ca/app/droidcam-webcam-obs-camera/id1510258102) on the iPhone. Standard definition is free. Use a trusted private Wi-Fi network shared with Windows. Open DroidCam, allow camera and local network access when prompted and keep the app open. Use the rear camera.
2. Type the phone's numeric WiFi IP into the viewer and choose **Connect**. The Windows viewer requests the [documented video feed](https://droidcam.app/help/) at http://PHONE-IP:4747/video. No Windows DroidCam client is required for this path. It expects multipart MJPEG. This HTTP feed is unencrypted and other network users may be able to view it. Avoid public or campus Wi-Fi. Use USB below for private rooms.
3. Aim at a wall-floor junction. **Freeze** immediately or **Freeze in 8 s** to position the phone. Click a corner. **Resume**, aim and repeat in perimeter order for all four corners. Thumbnails retain the marks across views. You can also click several corners in one frame.
4. Enter tape measurements for walls 1–2 and 2–3 and the ceiling height in metres. The rectangular model assumes right angles and equal opposite walls. The marks identify corner order only. Check the lengths and area, then **Review in Unity** or **Save JSON** for later.
5. **Stop & clear** ends the viewer's connection and clears marks. Close DroidCam on the phone too. Freeze alone leaves the source active. Press Ctrl+C in the console to stop the viewer.

If the feed fails, check the numeric address, default port, local network permission and client isolation. Try the documented feed directly in a Windows browser and close that tab before reconnecting. No firewall changes or network discovery are necessary. Do not expose this port to the internet.

## USB or local image

[Camo's free edition](https://camo.com/support/camo/camo-getting-started) supports an iPhone over USB with Camo Camera on iOS and Camo Studio for Windows. Connect with a data cable, follow the device prompts, check the Studio preview and select Camo in the viewer's camera menu. Click **Start camera**. If the browser hides camera names [before permission](https://developer.mozilla.org/en-US/docs/Web/API/MediaDevices/enumerateDevices), Start camera can open the default webcam. Grant access only when ready, then select Camo and start again. Stop the viewer and Camo after use.

**Open photo** accepts a local JPEG, PNG or WebP. A new source clears previous measurements. For an offline exercise use the sample or an image that shows the full footprint.

## Project a nonrectangular outline

Use **Floor projection** only if the entire boundary and a large, measured rectangle on the same flat floor fit in one frame. A taped rectangle or rectangular mat works. Use the regular lens, avoid a grazing view and keep corners away from the image edges.

1. Freeze. Click the reference corners clockwise from the top left. Enter its actual AB and BC lengths and the room height in metres.
2. Click 3 to 32 floor corners in perimeter order, without repeating the first. Review the plan, every wall and the area. **Undo mark** fixes the last point. Resuming clears the projection because camera movement invalidates calibration.
3. Check multiple independent spans and a diagonal with a tape before relying on any result. Discard poor fits. Errors increase with lens distortion, small references, occlusion and extrapolation. This prototype has no verified physical tolerance.

The projection solves a planar homography from four point pairs. It cannot reconstruct unseen walls, depth, camera motion or ceiling height. Both modes encode manual geometry in a local right-handed frame with +Y up and +Z toward the bottom of the plan. The v1 coordinate tag denotes the axis convention only. The source revision names the manual method, timestamps use a monotonic local clock and scale stays unverified. Raw and reviewed outlines start identical. There are no fabricated AR frames, poses, raycasts or native stream messages.

[ARKit world tracking](https://developer.apple.com/documentation/arkit/understanding-world-tracking) combines tracked poses with real-world surface queries. That independent native path still needs a signed build and device acceptance. [Xcode Cloud](https://developer.apple.com/documentation/Xcode/Xcode-Cloud) is a possible later build and TestFlight route with project access and signing setup. It was not used here.

## Integration and checks

Copy this directory as PhoneScan directly beside OisScan.exe in the review package. The source checkout also searches Builds/ScanReviewFinal and the sibling Scan-integration review package. The loopback server serves only the viewer files and requests the specified private IPv4 address on port 4747. It does not save video or thumbnails. JSON exports contain geometry only. **Review in Unity** writes a fresh file under %LOCALAPPDATA%\OIS Combined Review\captures and invokes -oisScanReplay with that JSON, -oisSaveDirectory under OIS Combined Review\projects and the 390 by 844 portrait preview. The browser confirms process start only. Unity validates the file again. Alternatively use **New project → Scan Room → Open capture** with the saved JSON in the isolated review player.

From this directory run:

- `node --test test.mjs` for geometry, rejection, local relay and export boundary tests.
- `node verify-player.mjs` for synthetic Windows review, edits, isolated persistence and fresh reopen in a unique temporary directory. It uses the same sample generator as the viewer.

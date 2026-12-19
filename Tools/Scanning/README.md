# Windows scan review

Open `PhoneScan\Launch.cmd` and keep its console open. Choose **Try sample → Review in Unity → Create room** for a camera-free test. Edit the room, then choose **All rooms → All projects → Save and close**. Close Unity before launching another review. The packaged `PhoneScan\README.md` covers the iPhone video feed, measured rectangle, floor projection and USB option. This viewer requires Node.js 22 or newer.

`Launch-OIS.cmd` opens Projects. Reopen a saved design from its card or choose **New project → Scan Room → Open capture** to review a capture. Check the shape and dimensions before choosing **Create room**.

`Launch-Scan.cmd` beside `OisScan.exe` opens the synthetic asymmetric replay. It contains no real camera footage or physical measurement evidence. Back returns to project creation, where Scan Room can open another canonical capture or receive an explicitly paired stream.

Review projects use `%LOCALAPPDATA%/OIS Combined Review/projects`. Each accepted scan creates a new project slot. Later launches retain those saved projects. The review app uses separate Unity preferences from the installed app.

The desktop window uses 390 by 844 [px] with the iPhone 13 logical safe-area profile. Automated offscreen evidence exports at 1170 by 2532 [px]. This avoids the laptop display clamping an oversized portrait window.

Build locally with `Ois.RoomPreview.Editor.ScanReviewBuild.Windows` and an absolute `-oisWindowsOutput` destination. Copy this README, `Launch-OIS.cmd`, `Launch-Scan.cmd`, `Launch-Scan.ps1` and `asymmetric.oisreplay` beside the executable. Copy `Tools/PhoneScan` there as `PhoneScan` and include `docs/scanning`. Keep the data and runtime folders together.

The capture and transport formats are documented in `docs/scanning`. Native capture requires a prepared signed iOS component and fresh user presence. Desktop replay does not establish physical accuracy or phone performance.

# Install OIS or open the Unity project

[User guide](Guide.md) · [Windows](#try-it-on-a-windows-laptop) · [iPhone](#install-on-iphone-from-windows) · [Unity](#open-the-source-in-unity) · [Build on Mac](#run-on-iphone) · [Testing](#check-that-a-new-build-works)

Click a picture to enlarge it. Red circles show where to tap in OIS. The diagrams for signing and installation show the steps outside OIS.

## Try it on a Windows laptop

![Download the Windows ZIP, extract all files and run Open OIS.cmd. Expected result for each action appears on the right.](images/setup-steps/windows.png)

- Download [OIS-Windows-Preview.zip](https://github.com/taliamekh/OIS-Designs-iPhone/releases/download/iphone-4/OIS-Windows-Preview.zip). Sign in with repository access if prompted.
- Right-click the ZIP → **Extract All** → open the extracted folder → run **Open OIS.cmd**. Keep the files together.
- **Projects** opens. You can run this preview without installing Unity.

![Demo arrow circled on Projects. A separate example plan shows the circled 3D button and expected outcome.](images/setup-steps/open-demo.png)

- Open **Six-room house demo** with its arrow.
- If a plan appears, click **3D**. The plan picture is a separate T-shaped demo example.

![The same T-shaped example before and after switching from plan to 3D, with 3D and the round camera control circled.](images/setup-steps/look-around.png)

- Drag empty space to look around.
- Click the round camera control to switch **Free → Walk**. Drag the control to move.
![The same living room viewed in Free and Walk. The round movement control switches modes.](images/inventory/walk-table.png)

- In **Walk**, the camera moves inside the room.
- Continue with [placing a desk](Walkthrough.md#make-a-home-office). Click wherever the walkthrough says to tap.
- **Scan Room → Preview scanner** uses a virtual room. Camera measurement needs a compatible iPhone. See the [scan review example](#check-that-a-new-build-works).

## Install on iPhone from Windows

Start on your **Windows PC**. Have your iPhone **(iOS 17 or later)**, a USB data cable and your Apple Account ready. A free account works. You can skip Unity and Xcode.

### Download the iPhone app to your PC

1. Sign in to GitHub with access to this project. [Download **OIS-iPhone-4.ipa**](https://github.com/taliamekh/OIS-Designs-iPhone/releases/download/iphone-4/OIS-iPhone-4.ipa). Leave it in **Downloads**. You’ll drag this file into Sideloadly in step 7.

### Install three programs on Windows

Sideloadly installs OIS on your phone. It needs the [web versions of iTunes and iCloud](https://sideloadly.io/). If you installed either from the Microsoft Store, let your files finish syncing and uninstall the Store version first. Skip any programs you already installed from the links below.

2. [Download iTunes](https://www.apple.com/itunes/download/win64). Double-click **iTunes64Setup.exe** and follow the prompts.
3. [Download iCloud](https://updates.cdn-apple.com/2020/windows/001-39935-20200911-1A70AA56-F448-11EA-8CC0-99D41950005E/iCloudSetup.exe). Run **iCloudSetup.exe**. Restart the PC if asked.
4. [Download Sideloadly](https://sideloadly.io/SideloadlySetup64.exe). Run **SideloadlySetup64.exe**, then open **Sideloadly**.

These links are for 64-bit Windows. For 32-bit Windows, use [iTunes 32-bit](https://www.apple.com/itunes/download/win32) and [Sideloadly’s 32-bit option](https://sideloadly.io/).

### Transfer OIS to your iPhone

5. Unlock your iPhone and connect it to the PC by USB. If prompted, click **Continue** in iTunes, then tap **Trust** on your iPhone and enter your passcode.
6. Select your iPhone in Sideloadly’s device list. If it’s missing, [check the USB connection and trust settings](https://support.apple.com/en-ca/109054).
7. Open **File Explorer → Downloads**. Drag **OIS-iPhone-4.ipa** into Sideloadly.
8. Enter your Apple Account email in **Apple ID** and click **Start**. Complete any password and verification prompts. Wait for **Done** before unplugging. Stop if asked to revoke another app’s certificate.

### Open OIS for the first time

9. Tap **OIS Room Preview** on your iPhone. If **Projects** opens, you’re ready. Follow steps 10 and 11 only if you see those messages.
10. **Untrusted Developer** — Go to **Settings → General → VPN & Device Management**. Under **Developer App**, tap the email from step 8, tap **Trust** and confirm. Open OIS again.
11. **Developer Mode Required** — Go to **Settings → Privacy & Security → [Developer Mode](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device)**. Turn it on and tap **Restart**. Unlock your phone, confirm and enter your passcode. Reopen OIS.

Allow camera access when you first [scan a room](Walkthrough.md#scan-a-room).

### Renew without deleting your projects

With a free Apple Account, OIS needs [renewal every seven days](https://sideloadly.io/faq). If it doesn’t refresh automatically, back up important projects and repeat steps **5–8**. **Keep OIS installed**, use the same Apple Account and leave the app identifier unchanged.

## Open the source in Unity

- For editing and library development, use [Custom inventory](Custom-inventory.md#add-a-new-design-to-the-library). To try OIS, use the [Windows preview](#try-it-on-a-windows-laptop).

![Schematic covers Hub and Python installation, editor version selection, iOS Build Support and source extraction, each with an expected result.](images/setup-steps/unity-install.png)

- Install [Unity Hub](https://unity.com/download) and **Python 3.12**.
- Install **Unity 6000.6.5f1** through the [Unity archive](https://unity.com/releases/editor/archive). Include **iOS Build Support** for iPhone export.
- If Unity Hub suggests a newer version, choose **6000.6.5f1** to match this project.
- [Download the project with the example files](https://github.com/taliamekh/OIS-Designs-iPhone/archive/refs/heads/main.zip) → extract → find `Assets`, `Packages`, `ProjectSettings` and `Tools`. Their parent folder is the project root.

![Schematic pairs virtual environment creation, Pillow installation, furniture hydration and optional local source with their expected results.](images/setup-steps/furniture.png)

- Before opening Unity, open a terminal in the root. Run the commands for your system.

**Windows PowerShell**

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install Pillow==12.3.0
.\.venv\Scripts\python.exe Tools/hydrate-furniture.py
```

**macOS Terminal**

```sh
python3.12 -m venv .venv
.venv/bin/python -m pip install Pillow==12.3.0
.venv/bin/python Tools/hydrate-furniture.py
```

- Wait for **346 designs and 93 additional variants** to download and verify from the [pinned library](https://github.com/taliamekh/OIS-Designs/tree/8608f9c94039874ba1cd6fe99f26af7fc1580b5c).
- For a local library, append `--source /path/to/OIS-Designs` to the last command. Match the linked revision and download its Git LFS files first.
- The furniture library is ready. [Add your own GLB](Custom-inventory.md#add-a-new-design-to-the-library).

### Open the room scene and press Play

![Schematic shows Hub Add project from disk, import completion, MeasuredRoom scene selection, Play, Game and stopping Play, with results.](images/setup-steps/unity-play.png)

- **Hub → Projects → Add → Add project from disk** → select root → open with **6000.6.5f1**.
- Wait for package and asset imports.
- In the Project window, open [MeasuredRoom.unity](../Assets/OIS/Scenes/MeasuredRoom.unity).
- Press **Play** → select **Game**. **Projects** and the demo appear, as in the [real Projects capture](images/setup-steps/open-demo.png).
- Press **Play** again. Play mode stops.

## Run on iPhone

- Build from source on a **Mac** after the Unity setup above.

![Schematic shows Xcode and Node prerequisites, iOS platform switching, OIS export to an empty Xcode folder and scanner preparation results.](images/setup-steps/mac-export.png)

- Install **Xcode with iOS SDK**, **Node.js 22 or later**, and connect a compatible iPhone.
- **File → Build Profiles → iOS** → switch platform.
- **OIS → Export measured room Xcode project** → choose a new empty `Xcode` folder in the project root.
- Run this command once from the project folder after each new export.

```sh
node Tools/Scanning/prepare-iphone.mjs Xcode
```

- The script checks the catalogue and camera permission, then adds the scanner.

![Schematic shows opening the Xcode project, selecting the app target, signing, team, bundle identifier, phone, scheme and Product Run, with results.](images/setup-steps/xcode.png)

- Open `Xcode/Unity-iPhone.xcodeproj` → **Unity-iPhone** app target.
- **Signing & Capabilities → automatic signing** → development team → bundle identifier registered to that team. Keep credentials outside the project.
- Connect and trust the unlocked phone → choose **Unity-iPhone** scheme → phone destination.
- Enable Developer Mode if prompted → **Product → Run**.
- OIS installs and opens on the selected phone.

![Schematic shows the prepared clean root, unsigned build command, OIS.ipa output and signing before installation.](images/setup-steps/unsigned.png)

- To create an unsigned package, run this in the clean project folder after preparing the scanner.

```sh
bash Tools/Scanning/build-iphone.sh
```

- Native checks run and `OIS.ipa` is created when the build succeeds. [Sign before installing](#install-on-iphone-from-windows).

## Check that a new build works

![Visual checklist pairs scanning, independent measurements, tracking, editing, Undo and Redo, saving and reopening with expected outcomes.](images/setup-steps/build-check.png)

- On iPhone, [scan a room](Walkthrough.md#scan-a-room). Compare outline, wall lengths and height with independent measurements before creating it.
- Test camera tracking and gestures on the phone. The desktop preview cannot verify them.

![Tap Create room in the scanner preview. The same room appears in the editable 2D plan.](images/capture-steps/action-390-before-Create-room.png)

- **Create room** accepts the review. **Choose another capture** retries. An editable room opens after creation.
- [Add a table](Custom-inventory.md#find-your-object-in-a-room) or choose an existing piece from **+ Add**.

![The new table before and after the selection controls close.](images/inventory/see-table.png)

![Undo removes the oak table. Redo puts the table back in its original position.](images/inventory/undo-table.png)

- Tap **Undo**. The piece disappears. Tap **Redo** and check that it returns to the same spot.

![Undo, Redo and All rooms circled in the room, followed by the actual Close room prompt with Save and close circled.](images/setup-steps/save-check.png)

- **All rooms → Save and close** → quit OIS → reopen the saved project.
![Save the room and use the project arrow to open it. The same table is still beside the sofa.](images/inventory/reopen-table.png)

- The measurements, furniture and its finish should stay the same. **Cancel** returns to editing. **Discard changes** closes without saving those edits.

![Schematic shows Edit Mode and Play Mode test suites plus the three command checks, each with the result to inspect.](images/setup-steps/automated-checks.png)

- After catalogue setup, run **Edit Mode** and **Play Mode** suites in **Unity Test Runner**. Review failures before release.
- Run these checks in the project folder with Unity closed.

```sh
node Native/RoomScanner/Checks/check-source.mjs
node Tools/ScanFixtures/verify-fixtures.mjs
node --test Tools/PhoneScan/test.mjs
```

- Check the exit code after each command. Open any failed test in Test Runner to read its error.

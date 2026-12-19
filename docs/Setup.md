# Set up OIS Designs

Choose **one** option. If you want to try OIS on a Windows computer, start with the first link.

- [**Windows app**](#try-it-on-a-windows-laptop) — Open the app and explore a furnished house. No Unity installation needed.
- [**iPhone from Windows**](#install-on-iphone-from-windows) — Install OIS on your phone to scan a real room.
- [**Unity on Windows or Mac**](#open-the-source-in-unity) — Run the editable project and try the newer floor plan reader.
- [**Mirror Unity on your iPhone**](#mirror-ois-on-your-iphone-with-unity-remote-5) — Try OIS by touch over USB without installing OIS on the phone.
- [**iPhone from a Mac**](#run-on-iphone) — Put your own Unity changes on an iPhone.

If a download opens a **404** page, sign in to GitHub with an account that has access to OIS Designs, then click the link again.

## Try it on a Windows laptop

### Download and open the app

1. [Download **OIS-Windows-Preview.zip**](https://github.com/taliamekh/OIS-Designs-iPhone/releases/download/iphone-4/OIS-Windows-Preview.zip).
2. In **File Explorer → Downloads**, right-click **OIS-Windows-Preview.zip**. Choose **Extract All**, then **Extract**.
3. Open the extracted folder and double-click **Open OIS.cmd**. Windows may show the name as **Open OIS**. Keep it in the folder with **OisScan.exe** and the other files.
4. When **Projects** appears, click the **picture** of **Six-room house demo**. Clicking the name lets you rename it.

![The circled picture opens the six-room demo. The view on the right shows the house in 3D.](images/project-steps/steps-60.png)

### Walk through the house

5. If you see a floor plan, click **3D** in the lower left. If you already see the walls in 3D, drag an empty area to look around.
6. Click the round control marked **Free** at the bottom. When it says **Walk**, drag the black dot to move through the room. Click the control again to return to **Free**.

![The bottom centre control is circled in both views. Click it to enter Walk, then drag the dot to move.](images/inventory/walk-table.png)

### Try the scanner on your computer

1. Click **All rooms** to return to **Projects**. If OIS asks about changes you want to keep, choose **Save and close**.
2. Click **+ New project → Scan Room → Preview scanner**.
3. Click a floor corner in the virtual room to aim the grid. Click the green **+** to place your first point. [Follow the scanner walkthrough](controls/Capture.md#preview-scanner-on-desktop) to finish the room.

![Preview scanner is circled on the left. The virtual room opens with the floor grid and green plus button.](images/capture-steps/action-321-before-Preview-scanner.png)

To start your own design, [draw a room](Walkthrough.md#draw-walls), [upload a floor plan](controls/Capture.md#upload-floor-plan) or [choose a task in the illustrated guide](Guide.md).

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

Use this option on **Windows or Mac** to run OIS in the editor or change the app. If you only want to try the [Windows app](#try-it-on-a-windows-laptop), you can skip this section.

### Download OIS with the furniture included

1. [Download **OIS-Designs-Unity-Project.zip**](https://github.com/taliamekh/OIS-Designs-iPhone/releases/download/iphone-4/OIS-Designs-Unity-Project.zip). This ZIP includes all 439 furniture models and previews. GitHub’s **Source code** ZIP leaves them out.
2. On Windows, right-click the ZIP and choose **Extract All → Extract**. On Mac, double-click the ZIP in **Finder**.
3. Open the extracted folder. Find **Assets**, **Packages** and **ProjectSettings** side by side. Keep this folder open so you can select it in Unity Hub.

### Install the matching Unity editor

4. Download **Unity Hub** for your computer. Open the downloaded file, install Unity Hub and sign in.

   - **Windows** — Choose [Windows x64](https://public-cdn.cloud.unity3d.com/hub/prod/UnityHubSetup-x64.exe) for an Intel or AMD computer. For a Snapdragon computer, choose [Windows ARM64](https://public-cdn.cloud.unity3d.com/hub/prod/UnityHubSetup-arm64.exe). You can check **Settings → System → About → System type**.
   - **Mac** — Open **Apple menu → About This Mac**. If you see an Apple M-series chip, choose [Mac with Apple silicon](https://public-cdn.cloud.unity3d.com/hub/prod/UnityHubSetup-arm64.dmg). If you see Intel, choose [Mac with Intel](https://public-cdn.cloud.unity3d.com/hub/prod/UnityHubSetup-x64.dmg). Drag Unity Hub into **Applications**.
5. Open the [Unity 6000.6.5f1 download page](https://unity.com/releases/editor/whats-new/6000.6.5f1). Click **Install** and allow your browser to open Unity Hub. If this version is already installed, go to step 7.
6. For a computer preview, keep the default selections and click **Install**. If you plan to build for iPhone on a Mac, also select **iOS Build Support**. Wait for the installation to finish.

### Start OIS inside Unity

7. In Unity Hub, click **Projects → Add → Add project from disk**. Choose the folder from step 3 that contains **Assets**, **Packages** and **ProjectSettings**. Selecting **Assets** itself won’t open the project.
8. If the editor hasn’t opened yet, click the project in Unity Hub. Choose **6000.6.5f1** if prompted. Stay online while Unity downloads packages and imports the project for the first time.
9. In the editor’s **Project** panel, open **Assets → OIS → Scenes**. Double-click **MeasuredRoom**. If the panel is hidden, choose **Window → General → Project**.
10. Click **▶ Play** at the top of the editor, then select the **Game** tab. On **Projects**, click **Six-room house demo** or **+ New project**.
11. To keep your edits, choose **All rooms → Save and close** inside OIS. Click **Play** again to stop the preview.

![Save and close is circled on the left. The saved room appears at the top of Projects on the right.](images/project-steps/steps-47.png)

[Walk through the house](#walk-through-the-house) · [Try the scanner](#try-the-scanner-on-your-computer) · [Import a floor plan](Walkthrough.md#import-a-plan)

### Mirror OIS on your iPhone with Unity Remote 5

Using this method you can run OIS runs on your computer on unity, and have the app mirror onto your phone so you can test it without downloading it to your phone. Note that scanner won't work through this method. The only app you need on the phone is **Unity Remote 5**. You can skip the OIS iPhone download, Sideloadly and Xcode.

1. **On your computer**, [open the OIS project in Unity](#open-the-source-in-unity) and double-click **MeasuredRoom** as shown in step 9 above. If OIS is running, click **Play** to stop it.
2. **On Windows**, [install iTunes](https://www.apple.com/itunes/download/win64) if you don’t already have it. On a Mac, skip this step.
3. **On your iPhone**, [get Unity Remote 5 from the App Store](https://apps.apple.com/ca/app/unity-remote-5/id871767552). Open it and leave it on screen.
4. Connect the unlocked iPhone to your computer with a USB cable that transfers data. If asked, tap **Trust** on the phone and enter your passcode.
5. **In Unity on the computer**, choose **Edit → Project Settings → Editor**. Scroll to **Unity Remote**, open **Device** and select your iPhone by name. Close Project Settings.
6. From the top menu, choose **OIS → Unity Remote → Enable input compatibility for this session**. Repeat this step each time you reopen the editor.
7. Click **▶ Play** and select the **Game** tab. When **Projects** appears on both screens, and you can now test the app on your phone.
8. When you’re finished, save any changes in OIS, click **Play** on the computer to stop, then unplug the phone. Projects you save during this preview stay on the computer.

**If your iPhone is missing from Device**, leave Unity Remote 5 open, reconnect the cable and check the list again. If the picture looks blurry, set **Unity Remote → Resolution** to **Normal**. [Unity Remote setup and troubleshooting](https://docs.unity3d.com/6000.6/Documentation/Manual/UnityRemote5.html)

**To try scanning**, choose **+ New project → Scan Room → Preview scanner**. This opens a [virtual room](#try-the-scanner-on-your-computer). To measure a real room with the iPhone camera, [install OIS on the phone](#install-on-iphone-from-windows).

<details>
<summary>Optional · Set up Python to add your own furniture</summary>

The included furniture works without Python. Follow these steps only if you want to add your own 3D files.

1. Close Unity and work in a copy of the project. Install [Python 3.12](https://www.python.org/downloads/release/python-31210/) using the Windows or macOS installer for your computer.
2. Open the folder from step 3 above. On Windows, type `powershell` in the File Explorer address bar and press **Enter**. On Mac, right-click the folder in Finder and choose **New Terminal at Folder**.
3. Run the two lines for your computer, one at a time.

**Windows**

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\Activate.ps1
```

**Mac**

```sh
python3.12 -m venv .venv
source .venv/bin/activate
```

Keep that window open and follow [Add your own 3D furniture](Custom-inventory.md).

</details>

<a id="run-on-iphone"></a>

## Install your own Unity build on iPhone from a Mac

Use this route if you changed the project and want to try those changes on your phone. To install the ready-made app from a PC, follow [Install on iPhone from Windows](#install-on-iphone-from-windows).

### Set up the Mac

1. [Open the project in Unity](#open-the-source-in-unity) on your Mac. If you skipped **iOS Build Support**, close the editor. In Unity Hub, go to **Installs**, click the gear beside **6000.6.5f1**, choose **Add modules** and install **iOS Build Support**. Reopen the project.
2. [Install Xcode](https://apps.apple.com/ca/app/xcode/id497799835). Open it once and finish installing the iOS components. In **Xcode → Settings → Apple Accounts**, sign in with your Apple Account.
3. [Download Node.js](https://nodejs.org/en/download) for macOS. Choose the **LTS** installer, version 22 or later, and run it. You’ll use it to connect the room scanner to the app.

### Export the app and connect the scanner

4. In Unity, stop Play mode. Choose **File → Build Profiles**, select **iOS** and click **Switch Platform**. If you’re using an iOS build profile, click **Switch Profile**. Wait until iOS is active.
5. Choose **OIS → Export measured room Xcode project**. In the folder containing **Assets** and **Packages**, create an empty folder named **Xcode** and select it. Wait for Unity to finish exporting.
6. Open **Terminal** on the Mac. Type `cd` followed by a space. Drag the folder containing **Assets**, **Tools** and **Xcode** from Finder into Terminal. Press **Return**.
7. Paste this command and press **Return**. Run it once per fresh export.

```sh
node Tools/Scanning/prepare-iphone.mjs Xcode
```

Wait for **Prepared iOS 17 project** before continuing.

### Run OIS on the phone

8. Connect your unlocked iPhone by USB. Tap **Trust** if asked. On the Mac, open the **Xcode** folder from step 5 and double-click **Unity-iPhone.xcodeproj**.
9. Click the blue **Unity-iPhone** project in the left sidebar. Under **Targets**, select **Unity-iPhone → Signing & Capabilities**. Check **Automatically manage signing** and select your team. For a free account, choose your **Personal Team**. If Xcode says the **Bundle Identifier** is unavailable, enter a unique name such as `com.yourname.oispreview`, replacing `yourname` with your own letters. This installs a separate copy with its own projects.
10. In the top toolbar, select **Unity-iPhone** and choose your connected iPhone as the destination. Click **Product → Run**.
11. If your phone asks for [Developer Mode](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device), open **Settings → Privacy & Security → Developer Mode**. Turn it on, restart and confirm. Click **Product → Run** again.
12. When OIS opens, tap **+ New project → Scan Room**. Allow camera access and [follow the room scanning guide](Walkthrough.md#scan-a-room).

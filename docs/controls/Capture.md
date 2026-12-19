# Capture rooms

[← User guide](../Guide.md)

- Pictures use nonpersonal demo plans and the desktop scanner simulation.
- Each pair shows the action on the left and its result on the right.
- Red circles mark controls. Open a picture to enlarge it.

- [Import a PDF or image](#files-and-photos)
- [Enter dimensions when the keypad won’t open](#scale)
- [Check the proposed floor](#suggest)
- [Scan a room on iPhone](#scan-room-on-iphone)
- [Practise with a simulated room](#preview-scanner-on-desktop)

<a id="choose-a-starting-point"></a>
## Start a project

![New project. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-032-before-New-project.png)

![New project. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-393-before-New-project.png)

![All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-558-before-Projects.png)

![All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-564-before-Projects.png)

![New project. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-603-before-New-project.png)

- Open **Projects**.
- Tap **New project**.
- To name the project, tap **Project name (optional)**, type the name and tap **Done**.
- Choose **Upload floor plans** for a PDF or image.
- Choose **Scan Room** to measure a room with the camera.

For an existing house, open **All rooms** → **Add level** instead.

<details>
<summary>Project names and adding a level</summary>

- A blank project name becomes **Untitled project**.
- Project names accept up to 80 characters.
- Finish an open room draft before adding a level.
- Check **Level name**.
- Check **Elevation**.
- Check **X alignment** and **Z alignment**.
- Choose **Scan Room** or **Upload floor plan**.
- Back from capture or import returns to this form.
- Check dimensions against independent measurements before relying on them.

</details>

<a id="files-and-photos"></a>
## Open a PDF or photo

![Upload floor plans. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-396-before-Upload-floor-plan.png)

![Files. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-399-before-Files.png)

![Upload floor plans. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-606-before-Upload-floor-plan.png)

![Photos. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-609-before-Photos.png)


- Tap **Files** for a PDF, PNG or JPEG.
- Choose the drawing in the system picker.
- Confirm the selection in that picker.

Use **Photos** for an image already in your iPhone library. There is no take-photo button here.

### Detect rooms in a single drawing

- Tap **Auto-detect rooms**. If OIS highlights two measurements, compare the numbers and both ends of each line with the drawing.
- If they match, tap **Confirm & detect rooms**. [Check each room and opening](#suggest) before creating the house.
- If a measurement is missing or wrong, [enter the two lengths yourself](#scale). You can still use automatic room detection.

### Choose the right pages from a PDF


- Choose the PDF once.
- Leave the cover out of the selected levels.
- Keep Ground floor and Upper floor.
- Review each floor separately.

**Image will not open**

- Download a local copy.
- Try an unlocked PDF or a fresh PNG/JPEG.
- Convert the file before importing a different format.

Renaming a file extension does not convert it.

<details>
<summary>Picker differences, file limits and cancelling</summary>

- **Cancel** dismisses the source dialog.
- iPhone **Files** opens the document picker.
- iPhone **Photos** opens an image-only library picker.
- Converted library images may appear as **Photo 01**, **Photo 02** and so on.
- Android opens the document picker for either source.
- Android multiple selection depends on the provider.
- Windows opens **Choose floor plans or reference drawings** for either source.
- Select one or more files in Windows.
- Other desktops may show “Opening floor plans is unavailable in this build.”
- The picker’s confirmation wording depends on the device.
- Cancelling the picker returns to **Projects** or **Add level**.
- Select at most 20 files.
- Keep the combined size within 25 MiB.
- Keep the combined page count within 40, including covers and notes.
- Extra files may be skipped or the selection refused.
- A PDF exceeding the page limit can be rejected in full.
- Split a large PDF before retrying.
- Close another open panel if the picker is busy.
- Free storage if opening or previewing fails.
- **Cancel import** discards the entire import review.
- The progress screen’s **back arrow** also discards it.
- Keep the originals. OIS works from temporary copies.

</details>

<a id="upload-floor-plan"></a>
## Choose floors

![Review. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-035-before-Review-level-1.png)

![Back. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-136-before-Back.png)

![Back. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-139-before-Back.png)

![Move earlier. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-402-before-Move-level-2-earlier.png)

![Move later. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-405-before-Move-level-1-later.png)

![Review. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-411-before-Review-level-1.png)

![Undo corner. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-470-before-Undo-corner.png)

![Review. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-481-before-Review-level-2.png)

![Undo corner. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-517-before-Undo-corner.png)

![Untitled project​ Imported house. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-561-before-Open-imported-house-plan-1bc71fcf08cc4b97814149e4a7c6e526.png)

![Review. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-612-before-Review-level-1.png)

![Back. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-615-before-Back.png)

![Back. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-618-before-Back.png)

- Find each drawing in the source thumbnails.
- Tap **Select page** for a missing floor.
- Tap **Remove level** for an unwanted selection.
- Enter a distinct **Level name** for each floor.
- Use **Move earlier** to move a floor lower.
- Use **Move later** to move a floor higher.
- Tap **Review** beside Ground floor.

**Floors appear backwards**

- Put the lowest floor first.
- Check the page number beside each source.
- Use **Move earlier** or **Move later** to fix the order.

<details>
<summary>Automatic page choices and batch controls</summary>

- Scroll between the selected levels and source thumbnails.
- An available page is not necessarily selected.
- Check file names, page numbers and page labels.
- Check any inferred order or duplicate-page warning.
- Check conflicting labels and competing pages for one level.
- Leave covers, legends, schedules, indexes and notes unselected.
- OIS may select floors from names or page labels. Check every assignment.
- Select a removed page again to restore it.
- Recheck its position after restoring it.
- A failed thumbnail has no selection button.
- Other readable pages remain available.
- Retry **Review** if a full preview fails.
- Leave a page out if it remains unreadable.
- Select at most 12 levels for one house.
- Remove a selection before adding another at capacity.
- Level names need 1–32 characters.
- Capitalization alone does not make names distinct.
- An added house level initially uses the name from **Add level**.
- **Move earlier** and **Move later** are disabled at the outer ends.
- **Check scale** means the floor still needs two measurements.
- **Suggest or trace rooms** means it needs editable rooms.
- **Review suggestion** means the proposed rooms need checking.
- **Ready** means the floor can proceed to creation.
- **Auto-detect rooms** opens the first unfinished, unscaled floor.
- **Review floor** opens that floor once scaled.
- These shortcuts disappear when all floors are ready.
- **Suggest levels** appears for several selected floors when a verified, empty floor lacks a suggestion.
- It processes eligible floors only.
- Review every result, including named failures.
- **Create house**, **Add level** and **Add levels** check the whole selection.
- The list’s **back arrow** ends import and loses uncommitted work.

</details>

<a id="review-floor-plan"></a>
## Zoom the drawing

![2×. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-045-before-2-.png)

![Fit. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-093-before-Fit.png)

- Check the level name at the top.
- Tap **2×** or **4×** for a closer view.
- Drag the enlarged picture to move around it.
- Tap **Fit** to see the whole drawing again.

**Back** returns to the floor list with your work. Submit entered lengths before leaving.

<details>
<summary>Zoom, scrolling and review tabs</summary>

- Start both fingers on the image to pinch zoom.
- Lift both fingers before marking another point.
- At **Fit**, dragging scrolls the screen.
- While zoomed, drag outside the picture to reach lower controls.
- Taps inside the picture mark the active tool.
- Zoom and pan preserve existing marks.
- Recheck unsubmitted text after reopening a floor.
- **Align page** changes orientation and perspective.
- **Scale** checks two real distances.
- **Suggest** and **Trace** require a passing scale check.
- Review normally opens at **Scale**.
- A verified empty floor normally opens at **Suggest**.
- Existing rooms or an unfinished outline normally open at **Trace**.

</details>

<a id="align-page"></a>
## Align the page

![Align page. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-414-before-Align-page.png)

![Rotate right. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-417-before-Rotate-right.png)

![Reset page. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-420-before-Reset-page.png)

![Mark corners. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-423-before-Mark-corners.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-425-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-427-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-429-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-431-before-mark-point.png)

![Apply crop. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-434-before-Apply-crop.png)

![Rotate left. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-017-before-Rotate-left.png)

- Open **Align page**.
- Use **Rotate left** or **Rotate right** if needed.
- Tap **Mark corners**.
- Tap the upper left corner of the drawing area.
- Tap its upper right corner.
- Tap its lower right corner.
- Tap its lower left corner.
- Tap **Apply crop**.

Keep printed dimensions inside the chosen area. Rotate before cropping.

**Example of two plans on one sheet**

- Crop the left plan for Ground floor.
- Tap **Another level on this page**.
- Crop the right plan for Upper floor.
- Name both floors in the list.
- Check scale separately on each crop.

<details>
<summary>Crop proportions, resetting and disabled controls</summary>

- A fifth corner tap starts a new set.
- Switch tabs to leave corner marking without applying.
- **Width ÷ height** is optional.
- For an original 30 cm by 20 cm rectangle, enter **1.5**.
- Use a decimal point and a ratio from 0.05 to 20.
- Leave it blank to estimate proportions.
- If cropping fails, mark all four corners in order.
- Avoid crossing edges.
- Try a larger area.
- A successful page change clears scale, alignment and suggestions.
- A failed correction keeps the previous calibration.
- **Reset page** restores the original orientation and area.
- After cropping, reset before rotating or marking again.
- Page changes are disabled with rooms or draft corners present.
- Remove rooms and undo all draft corners before starting over.
- **Set scale** opens calibration outside corner-marking mode.
- The **Scale** tab opens it too.
- **Another level on this page** uses the original sheet for a separate assignment.
- The first assignment stays intact.
- This control is disabled at 12 selected levels.

</details>

<a id="scale"></a>
## Set scale

![First length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-038-before-Known-span.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-040-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-042-before-mark-point.png)

![Feet & inches. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-048-before-Import-feet.png)

![1. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-051-before-Key-1.png)

![8. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-054-before-Key-8.png)

![0 in. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-057-before-Keypad-inches.png)

![3. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-060-before-Key-3.png)

![Done. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-063-before-Keypad-Done.png)

![Metres. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-066-before-Import-metres.png)

![5. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-069-before-Key-5.png)

![.. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-072-before-Key--.png)

![5. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-075-before-Key-5.png)

![6. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-078-before-Key-6.png)

![2. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-081-before-Key-2.png)

![6. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-084-before-Key-6.png)

![Done. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-087-before-Keypad-Done.png)

![Set length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-090-before-Set-length.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-095-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-097-before-mark-point.png)

![Feet & inches. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-100-before-Import-feet.png)

![1. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-103-before-Key-1.png)

![5. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-106-before-Key-5.png)

![Done. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-109-before-Keypad-Done.png)

![Detect rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-112-before-Set-length.png)

![First length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-115-before-Known-span.png)

![Second length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-118-before-Check-span.png)

![0 in. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-121-before-Keypad-inches.png)

![1. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-124-before-Key-1.png)

![1. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-127-before-Key-1.png)

![Done. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-130-before-Keypad-Done.png)

![Detect rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-133-before-Set-length.png)

![Scale. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-437-before-Scale.png)

![First length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-440-before-Known-span.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-442-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-444-before-mark-point.png)

![Set length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-447-before-Set-length.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-449-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-451-before-mark-point.png)

![Set length & trace manually. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-454-before-Set-and-trace.png)

![Scale. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-484-before-Scale.png)

![First length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-487-before-Known-span.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-489-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-491-before-mark-point.png)

![Set length. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-494-before-Set-length.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-496-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-498-before-mark-point.png)

![Set length & trace manually. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-501-before-Set-and-trace.png)

**Can’t open the keypad?** Tap both ends of the dimension line first. The number field stays inactive until you’ve marked two points.


Use the measurements on your own plan. The pictured tracing demo uses 6 m across the top and 4.5 m down the side.

- Open **Scale**. If OIS suggests the wrong measurements, tap **Set scale manually**.
- Choose **First length**. Tap **A**, then **B** on the blue line.
- Choose **Metres → Enter length [m]**. Enter **6** and tap **Done → Set length**.
- Under **Second length**, tap **C**, then **D** on the green line.
- Tap **Enter length [m]**. Enter **4.5**, then tap **Done → Detect rooms**.

**Using feet and inches?** Choose **Feet & inches → Enter ft / in**. For 18′ 3″, type **18** in feet, switch to inches, enter **3**, then tap **Done**. [See the keypad controls](Projects.md#numeric-keypad).

To draw rooms yourself, use **Set length & trace manually** for the second length.

**The second check fails**

- Check the printed number and selected units.
- Check that both marks touch the dimension’s endpoints.
- Use a different span from the first measurement.
- Straighten an angled photo in **Align page**.

For a separate 5 m span, a 5.14 m check fails. The allowed difference is 0.10 m.

<details>
<summary>Suggested dimensions, units and correcting stretched drawings</summary>

- Check proposed endpoints, values and units against the drawing.
- **Confirm & detect rooms** accepts the proposed pair and starts detection if it passes.
- The horizontal proposal sets scale.
- The vertical proposal checks scale.
- **Set scale manually** replaces that proposal.
- If no pair appears, begin with **First length**.
- After two marks, another tap restarts that pair.
- Keep endpoints at least eight image pixels apart.
- Remove rooms and unfinished corners before changing the first length.
- **Feet & inches** switches entry units.
- **Enter ft / in** opens that entry field.
- Enter a real distance equivalent to 0.1–500 m.
- The entry field needs two endpoints first.
- Changing units retains the entered measurement.
- **Second length** requires the first scale.
- Prefer a perpendicular span.
- Reusing the first line or part of it can fail.
- **Detect rooms** submits the second length on an empty floor.
- **Set length & trace manually** checks it and opens **Trace**.
- With rooms already present, **Set length** checks without starting detection.
- The first span is blue.
- A checked span turns green on passing or red on failure.
- Allowed error is the larger of 0.05 m or 2% of the second length.
- **Recognize rooms** starts detection from verified **Scale** on an empty floor.
- **Trace rooms** opens manual tracing from there.
- **Correct drawing proportions** appears after a failed check.
- Use it for stretching with one nearly horizontal and one nearly vertical span.
- Either measurement can come first.
- Remove editable rooms and unfinished corners before correcting proportions.
- OIS adjusts the aspect ratio and remaps both measurements.
- It checks again and starts recognition when eligible.
- Use **Align page** first for an angled photograph.

</details>

<a id="suggest"></a>
## Review detected rooms

![Auto-detect rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-576-before-Auto-detect-rooms.png)

![Confirm & detect rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-579-before-Confirm---detect-rooms.png)

![1 · Unclear gap · 0.89 m. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-582-before-Inspect-opening-1.png)

![Doorway. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-585-before-Opening-1-Doorway.png)

![Window. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-588-before-Opening-1-Window.png)

![Omit. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-591-before-Opening-1-Omit.png)

![Omit undecided openings (1). Left: circled action. Right: resulting app screen.](../images/capture-steps/action-594-before-Omit-undecided-openings.png)

![Use suggested floor. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-597-before-Use-suggested-floor.png)


- Compare every proposed outline with the drawing.
- Tap an opening’s numbered row to locate it.
- Choose **Doorway**, **Window** or **Omit** for that gap.
- Repeat for every pending opening.
- Check the proposed **Room name** fields.
- Check **Ceiling height**.
- Tap **Use suggested floor**.
- Check the returned floor list.

**A doorway is mistaken for a window**

- Tap its numbered row.
- Check the highlighted gap on the plan.
- Tap **Doorway**.

**Rooms are missing or merged**

- Tap **Trace manually**.
- Follow [Trace walls through their centres](#trace).

<details>
<summary>Recognition, alignment and opening limits</summary>

- **Recognize rooms** needs verified scale, no rooms and no unfinished outline.
- Wait for the room, wall and opening counts.
- Inspect separate outlines, unused lines and marked gaps.
- For a blurry or oversized drawing, crop closer and recalibrate.
- Try a clearer original if no reliable rooms appear.
- **Trace manually** provides another route.
- With no rooms, the acceptance fields are absent.
- To detect again on an empty verified floor, open **Scale** → **Recognize rooms**.
- **Set alignment point** arms one tap on the drawing.
- Tap the same landmark on each floor, such as a stairwell corner.
- Tap the active button again before placing to cancel.
- Repeat to replace the alignment point.
- Multiple floors show whether this floor has a point.
- The point shifts the floor origin while keeping rooms aligned with the image.
- Suggested **Ceiling height** starts at 2.50 m.
- Enter a height equivalent to 2.2–5 m in the displayed units.
- Room names accept 1–32 characters.
- Check names such as **Room 1** after any text-reading warning.
- Name rooms yourself if text reading is busy, unavailable or times out.
- Opening rows show **Door cue**, **Window cue** or **Unclear gap** and the span.
- Selecting a row highlights its opening with a thicker stroke and endpoint dots.
- **Doorway** starts at a height of 2.10 m.
- **Window** starts at a height of 1.20 m with a 0.90 m sill.
- **Omit** keeps the wall uninterrupted there.
- Tap another choice to change a decision.
- Check highlighted defaults too.
- Green marks doorways. Blue marks windows. Grey marks omissions. Orange marks pending choices.
- **Omit undecided openings (count)** skips only pending gaps.
- Individual choices remain editable afterwards.
- **Use suggested floor** requires a valid floor and every opening decision.
- Read messages under flagged openings.
- Each opening needs one continuous supporting wall.
- Opening widths must be 0.30–30 m.
- Leave at least 0.10 m between openings on the same wall.
- Omit conflicting openings or trace manually.
- Each floor supports up to 64 rooms and 128 openings.
- After acceptance, reopen **Review** to remove and retrace a mistaken room.
- Clear every room and draft point before replacing the whole suggestion.

</details>

<a id="trace"></a>
## Trace rooms

![Set alignment point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-457-before-Set-alignment-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-459-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-461-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-463-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-465-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-467-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-472-before-mark-point.png)

![Finish room. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-475-before-Finish-room.png)

![Review levels. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-478-before-Review-levels.png)

![Set alignment point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-504-before-Set-alignment-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-506-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-508-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-510-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-512-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-514-before-mark-point.png)

![Mark the next point. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-519-before-mark-point.png)

![Finish room. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-522-before-Finish-room.png)

![Review levels. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-525-before-Review-levels.png)


- Open **Trace**, **Trace manually** or **Trace rooms**.
- Zoom in on the first corner.
- Tap where the wall centre lines meet.
- Tap each remaining corner in perimeter order.
- Enter **Room name**.
- Check **Ceiling height**.
- Tap **Finish room**.
- Repeat for the next room.
- Tap **Review levels**.

**The outline sits inside the walls**

- Tap **Undo corner** to remove misplaced draft points.
- Place them on the wall centre lines.

For an already finished room, **Remove** deletes it immediately. Trace it again. There is no import-level undo for removal.

<details>
<summary>Tracing limits, shared walls and alignment</summary>

- Use 3–32 corners at least 15 cm apart.
- Nearby taps may snap to an existing corner or wall.
- Zoom in for finer separation.
- Let **Finish room** make the final connection.
- **Undo corner** removes the last unfinished point.
- Repeat to clear a draft.
- It does nothing on an empty draft.
- There is no redo button here.
- A blank **Room name** becomes a numbered room.
- **Ceiling height [m]** or **Ceiling height [ft/in]** starts at 2.6 m.
- Enter a height equivalent to 2.2–5 m.
- Use **Undo corner** to fix short, crossing or overlapping edges.
- Retry **Finish room** after correction.
- Use the existing wall as the shared edge for an adjacent room.
- **Remove** also deletes openings attached to that room.
- Rebuild the suggestion if retracing is unsuitable.
- **Set alignment point** uses the next tap for the shared floor origin.
- Normal corner placement resumes after that tap.
- Tap the active button again before placing to cancel it.
- **Review levels** preserves unfinished corners.
- Finish or undo every remaining draft before creating the house.

</details>

<a id="create-house-or-add-levels"></a>
## Create the house

![Create house. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-408-before-Create-house.png)

![Create house. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-528-before-Create-house.png)

![Create house. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-600-before-Create-house.png)

- Check that every selected row says **Ready**.
- Check that every level name is distinct.
- Check the order from lowest to highest.
- Tap **Create house**.

The new project opens in plan view. In an existing house, use **Add level** or **Add levels** instead.

<details>
<summary>Creation checks, heights and save errors</summary>

- Every floor needs passing scale and at least one editable room.
- Finish or undo every unfinished outline.
- Resolve any validation message before retrying.
- **Create house** saves a separate project.
- Its first level begins at zero elevation.
- Each next floor begins 0.15 m above the previous floor’s tallest ceiling.
- **Add level** and **Add levels** use the pending elevation and alignment.
- Subsequent added floors use the same 0.15 m spacing.
- Keep the combined house within 12 levels.
- Deselect excess pages if needed.
- Check new names against the house’s existing names.
- On a storage or reference-save error, keep review open.
- Free space before retrying.
- Reopen a saved new project from **Projects**.
- There is no separate final import confirmation.

</details>

<a id="scan-room-on-iphone"></a>
## Scan a room

![New project · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-315-before-New-project.png)

![Scan Room · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-318-before-Scan-Room.png)

![Preview scanner · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-321-before-Preview-scanner.png)

![Show the guide · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-324-before-Replay-guide.png)

![Done · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-327-before-Finish-preview.png)

![OK · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-330-before-OK.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-333-before-Place-point.png)

![Restart · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-336-before-Restart-scan.png)

![Cancel · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-339-before-Cancel.png)

- Choose **Scan Room**.
- Tap **Start scan**.
- Allow camera access.
- Aim at a clear floor corner.
- Adjust **Floor elevation** until the grid matches the floor.
- Release the slider.
- Tap the green **+** to fix the floor point.
- Follow the vertical line to the ceiling. Tap **+** again to set the height.


- Tap **+** at the next floor corner to set your first wall.
- Choose **90°** for a square turn or **Free** for an angled wall. The setting applies to the corner you’re placing and later corners until you switch again. Earlier walls stay in place.
- Continue around the room in order.


The picture shows a simulation. On iPhone, the camera shows your room. Set the floor before placing the first point.

### Close the outline before tapping Done

- Aim at the first vertical line.
- Wait for the yellow **✓**.
- Tap **✓** once.
- Tap **Done** at the top right.


**Closure is blocked in 90° mode**

- Align the last corner with the first line.
- Switch to **Free** if the room needs an angled wall.
- Aim at the first line again.

### Move a misplaced corner

- Drag its vertical line after setting the ceiling.
- Release at the corrected position.

On iPhone, a valid release applies the move. In **Preview scanner**, press **✓** to commit the move.


To add a missing corner after closure, tap **Undo** first. To change height, use the **up/down double arrow**.

<details>
<summary>Camera access, floor slider and placement controls</summary>

- Camera scanning requires a supported device with world tracking.
- “Capture is unavailable in this build.” means use another input method.
- Close another panel or active scan before retrying.
- Camera permission explains that OIS locates floor corners while scanning.
- If denied, enable Camera in Settings and reopen **Scan**.
- Hold the **Floor elevation** thumb toward an up or down chevron to adjust.
- Release to stop. The thumb springs back and the grid keeps its adjustment.
- Keep the floor below the camera.
- Set the ceiling directly above the first floor point.
- Supported ceiling height is 2.2–5 m.
- A green centre target and **+** mean placement is ready.
- A white target and muted button mean it is not ready.
- Tapping an unavailable point can display aiming guidance.
- You can tap a valid camera-view spot directly.
- You can tap the displayed ring to accept its position.
- You can drag in empty space and release to place.
- **Free / 90°** appears after height is set while the outline is open.
- **Free** allows angled walls.
- The angle icon constrains the next turn to a right angle.
- Existing walls stay in place when changing mode.
- Closure needs at least three corners and a snap to the first vertical.
- A closed outline disables further placement.

</details>

<details>
<summary>Scan corrections, interruptions and errors</summary>

- **Cancel** at the top exits capture without creating a room.
- Bottom **Cancel** abandons only the current edit.
- The **circled i** asks “Watch the guide again?”
- Choose **Yes** to replay or **No** to continue.
- Some tips disappear after you have seen them.
- **Resume** replaces the bottom controls after an interruption or backgrounding.
- Return to the same room before tapping **Resume**.
- Move slowly while tracking recovers.
- The floor slider disappears while paused.
- **Done** is disabled while paused.
- Dragging a placed vertical moves its foot, even after closure.
- An invalid move keeps the old wall.
- The **up/down double arrow** reopens ceiling adjustment after height is set.
- Aim up the first line to the ceiling.
- Confirm with **✓** or abandon with bottom **Cancel**.
- **Done** and history controls are unavailable during edits.
- **Undo** and **Redo** cover placement, height, movement and closure.
- An arrow needs history in its direction.
- A new committed change clears redo.
- **Restart** asks “Restart this scan?”
- Choose **Restart** to clear the scan and history.
- Choose **Cancel** to keep them.
- Restart needs a point, floor adjustment or redo history.
- **Room incomplete** requires a closed space. Tap **OK** before correcting it.
- Use 3–32 distinct corners.
- Keep each wall at least 0.15 m long.
- Keep room spans within 0.5–30 m.
- Keep floor area at least 0.25 m².
- Undo crowded points, overlaps, backtracking and crossings.
- Walls must not touch away from their shared corner.
- **Unable to finish** shows a reason. Tap **OK** before correcting or waiting for tracking.
- For “Return to the original room or restart.”, return to the starting area.
- For “Tracking failed. Close Scan and start a new scan.”, reopen capture.

</details>

<a id="preview-scanner-on-desktop"></a>
## Try the simulator

![New project · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-315-before-New-project.png)

![Scan Room · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-318-before-Scan-Room.png)

![Preview scanner · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-321-before-Preview-scanner.png)

![Show the guide · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-324-before-Replay-guide.png)

![Done · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-327-before-Finish-preview.png)

![OK · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-330-before-OK.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-333-before-Place-point.png)

![Restart · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-336-before-Restart-scan.png)

![Cancel · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-339-before-Cancel.png)

![Restart · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-342-before-Restart-scan.png)

![Restart · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-345-before-Restart.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-348-before-Place-point.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-351-before-Place-point.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-354-before-Place-point.png)

![Free / 90° · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-357-before-Corner-mode.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-360-before-Place-point.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-363-before-Place-point.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-366-before-Place-point.png)

![Undo · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-369-before-Undo-point.png)

![Redo · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-372-before-Redo-point.png)

![Adjust ceiling · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-375-before-Adjust-ceiling.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-378-before-Place-point.png)

![Place or confirm the point · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-381-before-Place-point.png)

![Undo · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-384-before-Undo-point.png)

![Done · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-387-before-Finish-preview.png)

**Preview scanner** uses simulated dimensions. It does not measure your surroundings.

- Choose **Scan Room** → **Preview scanner**.
- Click in the room to aim at the floor target.
- Click the green **+** to place it.
- Accept the ceiling target with **+**.
- Accept the remaining corner targets in order.
- Aim at the first vertical line.
- Click the yellow **✓**.
- Click **Done**.

Moving the mouse to the button leaves the selected aim in place. The simulation can create a project from its example dimensions.

<details>
<summary>Desktop aiming and edit controls</summary>

- Preview is available in the desktop player or Unity Editor.
- The **left chevron** returns to **Scan room**.
- **i** brings tips back immediately.
- Adjust **Floor elevation** before the first point.
- Lower it if placement becomes unavailable.
- Click or drag in the scene to aim.
- Releasing leaves the target selected.
- The simulator offers the next target automatically.
- Click near a virtual corner to snap.
- Click anywhere on the first vertical to target closure.
- **Free / 90°**, **Undo**, **Redo** and closure **✓** work as in camera capture.
- Aim lower for “Aim at the floor.”
- Aim nearer for “Aim closer to the room.”
- Invalid targets and out-of-range height disable placement.
- A closed room disables placement outside an edit.
- Drag a vertical and release to preview a move.
- Press **✓** to commit or **Cancel** to discard.
- The **double arrow** reopens ceiling aiming after height is set.
- Confirm or cancel that edit the same way.
- History and corner mode are unavailable during edits.
- **Restart** needs points or a floor offset.
- Confirm **Restart** or choose **Cancel** to keep working.
- **Done** opens review.
- If prompted to finish an edit or close the room, tap **OK**.
- Correct the issue before retrying.

</details>

<a id="open-capture-and-review-scan"></a>
## Review a scan

![Create room · Desktop simulator. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-390-before-Create-room.png)

- Compare the outline with your room.
- Compare **Measurements** with independent measurements.
- Check every **Wall … [m]** value.
- Scroll below the walls.
- Tap **Create room**, or **Add level** for the open house.


For a bad result, choose **Scan again** on iPhone or **Choose another capture** elsewhere.

<details>
<summary>Opening a saved capture or replay and review errors</summary>

- **Open capture** appears outside the iPhone workflow.
- Its file picker works in the Windows player and Unity Editor.
- It may do nothing on other non-iOS players.
- **Open scan capture or replay** accepts one reviewed OIS `.json` capture up to 1 MiB.
- It also accepts a complete `.ndjson` or `.oisreplay` recording up to 64 MiB.
- A replay must contain the final end event.
- Cancel the picker to keep the current screen.
- Choose a fresh complete export for malformed, unsupported, incomplete or unreviewed data.
- Invalid wall references, openings or furniture attachments can block import too.
- Selecting a replacement clears the old review even if the replacement fails.
- **Review scan** shows a read-only outline.
- **Measurements** gives width × depth × height [m].
- Wall rows give each wall length [m].
- **Scan again** clears the result and returns to **Start scan**.
- **Choose another capture** reopens the picker.
- The top **back arrow** leaves review and discards the session.
- Re-enter **Scan Room** to repeat a simulation.
- Creation requires a complete result.
- **Create room** saves a separate project.
- **Add level** uses the pending placement in the open house.
- Both open the plan on success.
- A save error keeps review available.
- Check storage or placement before retrying.

</details>

<a id="plan-reference"></a>
## Show the drawing

![All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-531-before-Levels.png)

![Plan reference. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-534-before-Hide-plan-reference.png)

![Close All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-537-before-Close-All-rooms.png)

![All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-540-before-Levels.png)

![Plan reference. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-543-before-Show-plan-reference.png)

![Close All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-546-before-Close-All-rooms.png)

![All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-549-before-Levels.png)

![Upper flat · 2.75 m. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-552-before-Choose-level-972ff94e6a4c41de92c40a500cc586b0.png)

![Close All rooms. Left: circled action. Right: resulting app screen.](../images/capture-steps/action-555-before-Close-All-rooms.png)

- Open **All rooms**.
- Select an imported level.
- Switch to plan view.
- Scroll to **Plan reference**.
- Tap **Plan reference** to show or hide the drawing.

<details>
<summary>Missing reference drawing or disabled toggle</summary>

- The control appears when the house contains a plan reference.
- It is disabled outside plan view.
- It is disabled while designing a level.
- It is disabled on a level without an imported drawing.
- Highlighted means shown.
- Hiding it does not delete the source.
- The reference follows plan position and zoom.
- It has no separate drag, opacity or editing controls.
- If blank, check the active level, view and toggle.
- A scan alone supplies no reference drawing.
- A missing or unreadable saved reference can stay blank while enabled.

</details>

<a id="optional-paired-test-setup"></a>
## Pair a test scanner

![Diagram of the test receiver and capture app controls, from Receive stream through Export result.](../images/capture-steps/test-pairing.png)

<details>
<summary>Advanced receiver setup, test capture and export</summary>

Only specially configured test builds support this workflow. The ordinary iPhone scanner has no pairing form. Pair with a trusted receiver because the stream includes camera images and tracking data.

### Connect the test app

- Enter one numeric local interface address in **Local receiver address**.
- The default `127.0.0.1` is for the same device.
- For another phone, use the receiver’s reachable local address.
- Tap **Receive stream** on the receiving **Scan room** screen.
- Copy the displayed address, port and pairing token.
- A preview appears when frames arrive.
- **Stop receiving** ends listening and clears review.
- In the separate **OIS Capture** test app, open **Local receiver**.
- Fill **Numeric host**, **Port** and **Pairing token** from the receiver.
- Use a valid numeric port and 32 token characters.
- Tap **Start paired scan**.
- Allow camera and local network access.
- Camera permission covers marking corners and a local preview.
- Network permission covers sending the preview and synchronized ARKit evidence to the receiver.
- **Scan offline** uses the ordinary wall workflow instead.

### Mark and review test corners

- Follow “Find a floor corner.”
- Hold steady until “Corner ready.” enables **+**.
- Mark distinct corners at least 0.15 m apart.
- After three points, use **Review** to close the room.
- If “Corner already marked. Choose Review to close the room.” appears, choose **Review**.
- **Reset** clears the run without the wall scanner’s restart dialog.
- While paused, **Reset**, **+** and **Review** are unavailable.
- **Resume** restores tracking.
- **Cancel** exits.
- **Review** pauses capture.
- Inspect the outline.
- Edit **Height [m]**, initially 2.44, if needed.
- Edit individual **Wall … [m]** fields if needed.
- Wall lengths must be 0.15–43 m and close along the measured directions.
- Adjust opposite lengths together for a rectangle.
- Correct red warnings before **Confirm**.
- **Confirm** is unavailable with validation errors.
- **Back** resumes capture.
- Both buttons wait during submission.

### Export or reconnect

- **Export result** appears after a result in the test app.
- Save as **room-capture** or choose another name in the system exporter.
- Cancel the exporter to skip saving.
- Retry after an export error.
- The receiver needs the final stream event before creation.
- Reset clears the previous result.
- Reconnect with a new session after pairing errors or a disconnect.
- Do the same for a full receiver, invalid packets or “Result was not sent.”
- Copy the current token again.

</details>

[← User guide](../Guide.md)

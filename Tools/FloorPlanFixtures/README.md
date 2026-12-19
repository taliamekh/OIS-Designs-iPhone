# Floor-plan import fixtures

These 20 acceptance files use synthetic plans drawn in `generate.py`. The building names, measurements, page annotations, scans and photographed-paper effects were created for this project. The files contain no real addresses, private plans, customer information, or third-party plan or photo assets. They can be copied and modified for project testing. Keep their measurements out of importer implementation and training inputs so this set remains held out for acceptance.

## Prepare the complete set

The `fixtures` directory contains 19 compact files totalling about 3.1 MB. Generate the byte-limit case `generated/18-over-byte.png` locally before running the matrix. The generator also rebuilds and opens all the compact cases, verifies the limit conditions and writes their SHA-256 digests to `manifest.json`. The checked-in files were generated with Python 3.12.14 and the package versions in `requirements.txt`.

Run from the project root with Python 3.12 and the packages in `Tools/FloorPlanFixtures/requirements.txt`.

```powershell
$fixturePython = 'python'
& $fixturePython 'Tools/FloorPlanFixtures/generate.py'
& $fixturePython 'Tools/FloorPlanFixtures/generate.py' --verify-only
```

Use `--output` with another directory to regenerate independently. Its `fixtures`, `generated` and `manifest.json` will have the same relative paths. Compare manifest digests if reproducing on a different build of a native image library.

## Locate the measurement marks

Each measured floor page shows two dimension lines with diagonal endpoint ticks. Calibrate using the line above the original plan. Check the line at the original left side as a separate span. On rotated pages those directions rotate with the artwork. Click the crossing of each tick and its dimension line. The dimension labels are the known metre values. The independent length comes from a separate authored wall span perpendicular to the calibration span. Keep its metre value out of the scale-setting operation. Check `abs(measured - expected) <= max(0.02 * expected, 0.05 m)`. In this set the tolerance applies to the independent dimension using the calibrated overlay.

The manifest uses one-based page numbers and top-left pixel-edge coordinates, with `x` to the right and `y` down. Each measured page has `sizePx`, `calibration` and `independent`. Each span records `startPx`, `endPx`, `lengthPx` and `metres`. Convert a reference point to normalized page coordinates by dividing its components by `sizePx` before applying your preview, crop or straighten transform.

- `displayed-pdf-at-144dpi` is the rendered PDF display coordinate frame. One PDF point is two reference pixels. The generator subtracts the authored top-left crop offset and then applies the page's clockwise `/Rotate`. The scanned PDF embeds a raster at the same reference size.
- `oriented-image` is the decoded image after EXIF orientation. Case 11 stores its JPEG sideways and includes orientation 6. Case 08 is exactly 6,000 × 4,000 px. Reduce its displayed preview to a 2,048 px maximum side while preserving the normalized coordinates.
- `rectified-paper` is the synthetic 1,200 × 800 px paper plane. For cases 12 and 13 use `cornersInOrientedImagePx` in top-left, top-right, bottom-right, bottom-left order and set the target aspect ratio to **3:2**. The manifest also gives the projected raw-photo positions of both spans so they can be located before rectification. Use the rectified coordinates and the output width and height to locate them after rectification. Cases 10 and 11 are front-facing photos with a 3:2 paper rectangle. Their manifest coordinates work directly on the oriented preview.
- Case 14 has an authored footprint but no dimension labels. Preview it and exercise the unverified state. Its internal design lengths appear only as `referenceOnlyMetres` for audit.

## Import matrix

| Case | Expected result |
| --- | --- |
| 01 | Vector PDF previews and passes both spans. |
| 02 | Scanned PDF previews and passes both spans. The page is a raster image with simulated scan grain. |
| 03 | The preview follows the PDF's clockwise 90° viewing rotation. Calibrate in that orientation and check the independent span. |
| 04 | Nonzero PDF crop and clockwise 270° rotation are both reflected in the preview. Both ticks and labels remain visible and both spans pass. |
| 05 | Three PDF thumbnails in order. Skip the Cover page and assign Ground and Upper to their respective floors. Page 2 carries a PDF text annotation outside the dimension marks. Calibrate and check each floor separately. |
| 06–07 | Select the matching ground and upper PDF files together. Assign, calibrate and check the two floors. |
| 06 + 08 | Select a PDF and the exact-limit PNG together and assign their respective floors. Case 08 depicts the same upper floor as case 07. Test the preview size cap. |
| 09 | Clean JPEG previews and passes both spans. |
| 10–11 | Front-facing photos preview in their normalized orientation and pass both spans. Exercise crop and straighten while keeping both dimension marks in view. |
| 12–13 | Angled photos preview, accept four-corner rectification and pass the independent span with the paper aspect ratio set to 3:2. |
| 14 | Unmeasured sketch previews. Leave its scale unverified and check that it cannot be treated as a calibrated result. |
| 15 | Exactly 20 PDF pages preview. Skip the 19 notes pages and assign the final Loft page. Calibrate and check its spans. |
| 16 | Reject the truncated PDF. |
| 17 | Reject the password-protected PDF. The generator verifies that it opens with its synthetic password outside the importer. |
| 18 | Reject the structurally valid 26,214,401-byte PNG at the file-size check. Its dimensions are 1,200 × 800. |
| 19 | Reject the valid 21-page PDF at the page limit. |
| 20 | Reject the valid 6,000 × 4,001 px PNG at the pixel limit. |

Check rejection and cancellation for crashes, partial saves and leftovers in private import storage. In each two-floor selection, attempt to assign a third floor and verify the floor limit. For representative successful cases, trace a wall from the calibrated overlay and reopen the result in the shared editor. Record platform, app revision, case, expected and actual disposition, clicked or automated span values, local-bytes-to-preview time and incremental preview memory. Summarize the supported cases by vector, raster and photo. The Phase 12 gate requires p95 preview at most 3 seconds and incremental preview memory at most 128 MiB on the tested targets.

# Scan capture contract v1

Status: pinned implementation interface. Capture JSON is identical in native callbacks, replay files and stream `result.payload`. Transport framing belongs to `STREAM-PROTOCOL.md`.

## Canonical API

Namespace `Ois.Rooms.Scanning`, compiled into `Ois.Rooms` through the Core assembly reference.

- `ScanCaptureJson.TryRead(string json, out ScanCapture capture, out string error)` parses bounded JSON without importing.
- `ScanGeometry.TryProcess(ScanCapture capture, out ScanProcessedRoom room, out string error)` validates and normalizes the reviewed outline, or raw outline for preview.
- `ScanImporter.TryImport(ScanCapture capture, out ScanImportResult result, out string error)` requires an accepted review and returns `result.Level`, `result.Walls`, `result.Corners` and `result.ProvenanceJson`.
- `ScanImporter.TryImportJson(string json, out ScanImportResult result, out string error)` combines parsing and import.
- `ScanCaptureJson.Write(ScanCapture capture)` emits the same schema. DTO properties use PascalCase in C# and camelCase in JSON.

No Unity engine calls, file writes, project replacement or transport state live in this API. The integration owner must match `sessionId` and `generation` against the active receiver before calling import, then use existing project/save APIs with an explicitly isolated destination. The geometry API is stateless. `ScanImportResult` also exposes `CaptureId`, `SessionId`, `Generation`, `Sequence`, `Timestamp`, `Geometry` and source/domain furniture and opening ID dictionaries.

## Required capture fields

```json
{
  "schemaVersion": 1,
  "captureId": "capture-1",
  "sessionId": "session-1",
  "generation": 0,
  "sequence": 1,
  "timestamp": 12.5,
  "sourceRevision": "d73c8abfd6024fff2b312c7d063096c33de95c9c",
  "units": "m",
  "coordinateSystem": "arkit-gravity-right-handed",
  "boundaryKind": "clear-interior",
  "scaleStatus": "unverified",
  "origin": { "x": 0, "y": 0, "z": 0 },
  "raw": {
    "height": 2.44,
    "corners": [
      { "id": "c0", "x": 0, "y": 0, "z": 0 },
      { "id": "c1", "x": 4, "y": 0, "z": 0 },
      { "id": "c2", "x": 4, "y": 0, "z": 3 },
      { "id": "c3", "x": 0, "y": 0, "z": 3 }
    ],
    "walls": [
      { "id": "w0", "startCornerId": "c0", "endCornerId": "c1" },
      { "id": "w1", "startCornerId": "c1", "endCornerId": "c2" },
      { "id": "w2", "startCornerId": "c2", "endCornerId": "c3" },
      { "id": "w3", "startCornerId": "c3", "endCornerId": "c0" }
    ]
  },
  "reviewed": {
    "accepted": true,
    "method": "manual",
    "height": 2.44,
    "corners": [
      { "id": "c0", "x": 0, "y": 0, "z": 0 },
      { "id": "c1", "x": 4, "y": 0, "z": 0 },
      { "id": "c2", "x": 4, "y": 0, "z": 3 },
      { "id": "c3", "x": 0, "y": 0, "z": 3 }
    ],
    "walls": [
      { "id": "w0", "startCornerId": "c0", "endCornerId": "c1", "measuredLength": 4 },
      { "id": "w1", "startCornerId": "c1", "endCornerId": "c2", "measuredLength": 3 },
      { "id": "w2", "startCornerId": "c2", "endCornerId": "c3", "measuredLength": 4 },
      { "id": "w3", "startCornerId": "c3", "endCornerId": "c0", "measuredLength": 3 }
    ]
  }
}
```

Optional `roomId` and `roomName` default to a stable derived room ID and `Scanned room`. `reviewed` may be omitted for preview, never editable import. `accepted` must be explicit and true for import. `method` is `manual` or `capture-review`. Height [m] comes from the placed floor and ceiling guide in local wall capture. Paired development capture can supply an entered height. `scaleStatus` is `unverified` or `reference-measured`. Acceptance does not establish physical accuracy.

`timestamp` is monotonic AR session time [s], not wall-clock time. Generation increments on reset. Sequence is nonnegative and increases within the transport generation. IDs are nonempty strings up to 128 characters with no control characters. Allocate corner, wall and furniture IDs once. Keep them through reconstruction and review. Capture IDs identify an immutable accepted result. Changed accepted results require a new capture ID. Source room IDs may repeat between revisions, so domain IDs derive from session ID plus source ID, independent of capture ID, sequence, winding and origin.

## Coordinates and topology

Raw and reviewed positions remain absolute ARKit world coordinates [m], right-handed with +Y up. `origin.y` is the accepted floor height. Normalize exactly once as Unity X = source X - origin X, Unity Y = source Y - origin Y, Unity Z = -(source Z - origin Z). No quaternion alone represents this reflection. Bounds are limited to absolute source coordinates of 10000 [m]. Corner floor deviations must be within 0.05 [m] of `origin.y` and are projected onto that floor for room construction. Raw coordinates remain unchanged in provenance.

Corners are ordered around the room without repeating the first point. Walls have exactly one outgoing edge for each corner and name the next corner, including the closing edge. Wall array order is irrelevant. Both windings are accepted. Reviewed topology must preserve raw corner IDs, wall IDs and unordered endpoint pairs. Reversing order is supported, silently adding or deleting corners is rejected in v1. The processor performs no collinear deletion or right-angle snapping, preserving arbitrary angles and associations.

Each optional `measuredLength` is a constraint [m] on its wall. The canonical processor walks the selected outline's original unit headings using these lengths and the unchanged lengths of unconstrained walls. A closure gap above 0.00001 [m] rejects the constraints. It never spreads closure error or buckets headings. Final endpoint lengths are authoritative everywhere. They must agree with each supplied constraint within 0.00001 [m], a numerical tolerance, not a capture accuracy claim. Incompatible constraints require corrected review input.

After the reflection and any length edits, choose the longest wall, breaking numerical ties by ordinal source wall ID. Rotate the entire plan about the rebased origin to put that wall on the nearest X or Z axis. At 45 degrees prefer X. For angle a [rad], map (x, z) to (x cos a - z sin a, x sin a + z cos a). Apply the same rotation to furniture pivots and subtract a in degrees from reflected Unity yaw. Wall-relative offsets are unchanged by rotation. Provenance version 2 records `referenceWallId` and `gridRotationRadians`. The capture schema remains v1.

Validation requires 3 to 32 distinct corners, edges at least 0.15 [m], simple polygons without crossing, touching or backtracking edges, area at least 0.25 [m²], clear X/Z spans 0.5 to 30 [m] and height 2.2 to 5 [m]. Finite values are mandatory. Domain wall-offset and floor-plan validators run again before import succeeds. Unsupported geometry returns an error, never a bounding rectangle.

The processed polygon is counterclockwise in Unity X/Z. Its first corner and measurement-walk anchor are the lexicographically smallest source corner ID, making cyclic shifts deterministic. Each source wall maps to a domain room ID, edge, canonical length and `reversed` direction flag relative to the selected source wall. Each source corner maps to a canonical corner index. The imported drawn profile stores the clear boundary directly. The existing Unity floor triangulator and fixed 0.12 [m] wall generation remain authoritative.

## Optional reviewed content

Absent arrays mean empty. All references use stable source IDs. Domain enum values use existing names as JSON strings. Numeric enum values are rejected.

- `openings`: objects with `id`, `wallId`, `kind` (`SingleSwing`, `DoubleSwing`, `SurfaceSliding`, `PocketSliding`, `Doorway`, `Window`), `offset`, `width`, `height`, `sill`, `atStart`, `intoRoom`. Offset [m] is from the selected source wall start to the opening's near edge. Reversing a wall maps offset to length - offset - width and toggles `atStart`. `intoRoom` remains physical interior/exterior intent.
- `wallFinishes`: objects with `wallId`, `coating` and optional `trim`. Coating uses existing `WallCoating` fields `material`, `colour`, `sheen`. Trim uses existing `TrimSpec` fields. All existing domain validation applies.
- `removedSpans`: objects with `wallId`, `start`, `end`. Fractions are relative to the full source wall's clear interior edge. They reverse as [1-end, 1-start] and are projected onto the domain reference edge for `WallGap`. Full [0,1] removal covers the full reference wall.
- `floorFinish`: an existing `FloorFinish` enum name.
- `furniture`: objects with `id`, optional `category`, `accepted`, `catalogueRevision`, `center` (`x`,`y`,`z`), `headingRadians`, `width`, `depth`, `height`, optional `locked`, `slotColours`, `mount`, `support`, `bottomHeight`. Width is the source heading/long axis dimension [m], depth is its perpendicular dimension [m]. The source heading axis is (cos heading, sin heading) in X/Z. Unity yaw is derived from its reflected vector, equivalent to heading in degrees modulo 360. Furniture centers are absolute floor-frame pivots, then rebased relative to `PlanRoom.Center`. Center Y must lie on the floor frame. Elevation [m] uses `bottomHeight`, mount or support, with the existing domain mutual-exclusion rules.

Furniture suggestions remain optional and are ignored unless `accepted` is true. Accepted items require an installed exact catalogue revision and explicit dimensions. There is no guessed category-to-model mapping. Preserve colours, locks and source IDs. `mount` fields are `wallId`, `offset`, `elevation`, with offset [m] to the furniture pivot from the selected source wall start. Reverse as length - offset. The transformed supplied pose must match the domain wall attachment, otherwise reject without nudging. `support` fields are `itemId`, `surfaceIndex`, `elevation`, with the parent source furniture ID mapped to its stable domain ID. Existing containment, overlap, catalogue, mount and support validation must all pass.

## Provenance and saves

`ScanImportResult.ProvenanceJson` includes the unchanged capture DTO, normalized endpoints and dimensions, source/domain maps and the normalization version. Persist it separately from `RoomSaveStore`'s bounded room save. `MeasuredLevel.SourceTag` is a compact opaque capture identifier. Existing room save schema is unchanged. The stable mapping and source capture must remain alongside saves for later source associations, while ordinary domain edges, furniture metadata and openings survive the existing save API.

JSON size is limited to 1 [MiB], depth to 32, and duplicate JSON properties, unknown fields, invalid versions and nonfinite numbers are rejected. This result DTO does not carry camera images or frame matrices. Synchronized camera, tracking, timestamp, pose, raycast and reset evidence belong to the stream envelope contract.

## Regression fixtures

`Tools/ScanFixtures` contains synthetic v1 payloads and a lightweight harness against the actual C# source. These are not physical scans. `Assets/OIS/Tests/EditMode/Scan*.cs` covers canonical geometry, associations and existing save compatibility. Unity execution belongs exclusively to the integration owner.

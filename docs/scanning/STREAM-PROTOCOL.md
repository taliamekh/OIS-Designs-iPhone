# Local scan transport v1

This development route carries ARKit evidence and reviewed capture results into the canonical Unity scan importer. Camera images alone do not establish metric geometry. All publication stays local.

## Connection and limits

TCP with UTF-8 newline-delimited JSON, one compact object per line. Default endpoint is `127.0.0.1:18743`. The receiver starts only on an explicit action. An actual phone needs an explicitly chosen numeric LAN address bound to that single interface and a fresh presence confirmation. No wildcard bind, discovery, cloud relay, firewall changes or automatic camera start.

One connection per receiver session. The receiver creates a random 32-character hexadecimal pairing token. The sender's first packet must be `hello` with `payload.token` equal to that token. Never log or persist the token. Replays use a non-secret literal `replay` in place of the live token. Live recording is opt-in and outside Git. Replay and imported JSON remain unverified until a user reviews and creates a new project.

Maximum line size is 4 [MiB], maximum preview JPEG is 512 [KiB] and 2048 by 2048 [px], maximum replay file is 64 [MiB], maximum replay events is 10000 and maximum JSON nesting is 48. A bounded queue holds at most 8 pending events. Disconnect rather than silently dropping corner, reset or result events. Preview is optional and sender-limited to at most 5 [frames/s]. A result is at most 1 [MiB]. After result, only end, reset or error may follow.

## Envelope

Every packet has these fields, using these exact lower-camel names:

```json
{"protocol":"ois.scan.stream","version":1,"type":"hello","sessionId":"uuid","generation":0,"sequence":0,"timestamp":0.0,"payload":{"token":"replay"}}
```

`sessionId` is a UUID stable for the connection. `generation` is a nonnegative integer. `sequence` increases strictly across the connection including reset, starting at zero. `timestamp` is a finite nonnegative ARSession monotonic time [s], nondecreasing within a generation. A reset packet must increase generation by exactly one. Other packets must match the current generation. Reconnect starts a new receiver session and clears review state. Stale, malformed, out-of-order, unpaired or unsupported packets close the connection and invalidate pending results.

## Packet payloads

- `hello`: `token` only. Establishes the session and generation zero. No camera data is needed.
- `frame`: `cameraTransform` contains 16 column-major numbers for ARKit camera-to-world, `intrinsics` contains 9 column-major numbers, `displayTransform` contains 9 column-major numbers for the image-to-viewport affine transform, `tracking` is `normal`, `limited` or `unavailable`, `orientation` is `portrait`, `portraitUpsideDown`, `landscapeLeft` or `landscapeRight`, `imageWidth`, `imageHeight`, `viewportWidth`, `viewportHeight` are positive integers. Optional `jpegBase64` is an oriented preview JPEG, with `previewOrientation` equal to `upright`. Image and evidence refer to the same captured ARFrame. Camera and intrinsics remain in the original ARKit image basis, displayTransform maps that basis to the declared viewport. Preview bytes are for display only.
- `corner`: `cornerId` is stable, `position` is a numeric array `[x,y,z]` in [m] in the ARKit world basis, `frameSequence` refers to a preceding accepted frame in this generation. `raycastPosition` is also a numeric array `[x,y,z]` in [m], `raycastSource` is `existingPlane` or `estimatedPlane`. These stream arrays differ from the canonical DTO's position objects. A normal tracked frame is required. No corner may cite a future or old-generation frame.
- `reset`: `payload` is an empty object. Invalidate all prior frame/corner/result/review state and advance the generation.
- `result`: `payload` is the canonical capture DTO JSON object defined in `DATA-CONTRACT.md`. The transport does not define a second room DTO. The capture's session, generation, sequence and timestamp must match the envelope exactly. It must retain raw/reviewed evidence and stable identities. Unity validates and reviews this result before import. A valid result can be replayed without preview frames when its own capture evidence is complete.
- `end`: `payload` is an empty object. Stop accepting packets. Preserve the latest complete result for review.
- `error`: `payload.message` is a short recovery message. Stop accepting packets and invalidate review state.

All numbers must be finite. Source ARKit coordinates remain unchanged in transport. The canonical geometry adapter normalizes origin, floor and handedness exactly once on desktop and iOS.

## Native bridge

Unity calls C exports `OISScanPresent(const char *gameObjectName)`, `OISScanCancel(void)` and `OISScanIsSupported(void)`. Present is an explicit capture action. The bridge uses `UnitySendMessage` on that persistent GameObject with `OnOISScanResult` carrying the canonical DTO JSON or `OnOISScanError` carrying a short error string. Cancel stops capture and invalidates pending work. Callbacks must be generation checked in native code. The receiver GameObject remains alive until cancellation/completion so late callbacks cannot target a newer review.

The standalone native sender accepts a manually supplied numeric host, port and pairing token and starts only from an explicit paired action. It uses Network.framework TCP and serializes the exact envelope above. The native Unity callback and TCP result use the same canonical JSON. Native compilation/signing and physical capture require a Mac/build host and fresh user presence.

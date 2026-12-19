"""Create the deterministic synthetic ARKit-evidence replay used by local acceptance."""
import json
from pathlib import Path

root = Path(__file__).resolve().parent
session = "5ec951b1-728b-4330-b4ad-fdbd49c61221"
points = [(10, 0.4, -3), (16, 0.4, -3), (15, 0.4, 2), (10, 0.4, 2)]
corners = [dict(id=f"c{i}", x=x, y=y, z=z) for i, (x, y, z) in enumerate(points)]
walls = [dict(id=f"w{i}", startCornerId=f"c{i}", endCornerId=f"c{(i + 1) % 4}") for i in range(4)]
outline = dict(height=2.7, corners=corners, walls=walls)
capture = dict(schemaVersion=1, captureId="synthetic-asymmetric-v1", sessionId=session,
               generation=0, sequence=9, timestamp=12.0,
               sourceRevision="d73c8abfd6024fff2b312c7d063096c33de95c9c", units="m",
               coordinateSystem="arkit-gravity-right-handed", boundaryKind="clear-interior",
               scaleStatus="unverified", origin=dict(x=10, y=0.4, z=-3),
               roomId="asymmetric", roomName="Replay room", raw=outline,
               reviewed=dict(accepted=True, method="capture-review", **outline))

def packet(kind, seq, timestamp, payload):
    return dict(protocol="ois.scan.stream", version=1, type=kind, sessionId=session,
                generation=0, sequence=seq, timestamp=timestamp, payload=payload)

packets = [packet("hello", 0, 0, dict(token="replay"))]
for i, point in enumerate(points):
    seq = 1 + i * 2
    frame = dict(cameraTransform=[1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 12, 1.5, -1, 1],
                 intrinsics=[1000, 0, 0, 0, 1000, 0, 960, 720, 1],
                 displayTransform=[1, 0, 0, 0, 1, 0, 0, 0, 1], tracking="normal",
                 orientation="portrait", imageWidth=1920, imageHeight=1440,
                 viewportWidth=390, viewportHeight=844)
    packets.append(packet("frame", seq, 10 + i * 0.4, frame))
    packets.append(packet("corner", seq + 1, 10 + i * 0.4 + 0.1,
                          dict(cornerId=f"c{i}", position=point, frameSequence=seq,
                               raycastPosition=point, raycastSource="existingPlane")))
packets.extend([packet("result", 9, 12, capture), packet("end", 10, 12.1, {})])
(root / "asymmetric.oisreplay").write_text("".join(json.dumps(p, separators=(",", ":")) + "\n" for p in packets), encoding="utf-8")
(root / "asymmetric.json").write_text(json.dumps(capture, indent=2) + "\n", encoding="utf-8")
print("Wrote synthetic asymmetric capture and synchronized replay, no camera images.")

import Foundation
import simd

/// A single camera ray in ARKit world space. All distances are in metres.
struct WallAim {
    let origin: SIMD3<Float>
    let direction: SIMD3<Float>

    private static let maxDistance: Float = 30

    init?(origin: SIMD3<Float>, direction: SIMD3<Float>) {
        let length = simd_length(direction)
        guard origin.x.isFinite, origin.y.isFinite, origin.z.isFinite,
              length.isFinite, length > 1e-6 else { return nil }
        self.origin = origin
        self.direction = direction / length
    }

    func floorPoint(y: Float) -> SIMD3<Float>? {
        // Nearly horizontal rays amplify tiny pitch changes into large jumps.
        guard direction.y < -0.035, y < origin.y else { return nil }
        let t = (y - origin.y) / direction.y
        guard t > 0, t <= Self.maxDistance else { return nil }
        let hit = origin + direction * t
        return SIMD3(hit.x, y, hit.z)
    }

    // Minimize horizontal distance to the infinite vertical line through the base.
    // Each new view contributes only the height. The base never follows the camera.
    private func approach(to base: SIMD3<Float>) -> Float? {
        let heading = SIMD2(direction.x, direction.z)
        let offset = SIMD2(base.x - origin.x, base.z - origin.z)
        let squared = simd_dot(heading, heading)
        guard squared > 1e-8 else { return nil }
        return simd_dot(offset, heading) / squared
    }

    private func withinAim(_ point: SIMD3<Float>, at t: Float) -> Bool {
        guard t > 0, t <= Self.maxDistance else { return false }
        // Approximately two degrees, capped at both ends for hand-held targeting.
        let radius = min(0.28, max(0.10, t * 0.035))
        return simd_distance(origin + direction * t, point) <= radius
    }

    func ceilingPoint(above base: SIMD3<Float>) -> SIMD3<Float>? {
        // Looking straight up provides no reliable depth along the guide.
        guard base.y.isFinite, abs(direction.y) < 0.995,
              let t = approach(to: base) else { return nil }
        let top = SIMD3(base.x, origin.y + direction.y * t, base.z)
        guard top.y > base.y, withinAim(top, at: t) else { return nil }
        // Allow a continuous preview while raising the aim. Validate height on commit.
        return top
    }

    /// Test the whole guide, even while aiming above the horizon or just past an end.
    func targetsLine(base: SIMD3<Float>, height: Float) -> Bool {
        guard height.isFinite, height > 0, base.y.isFinite else { return false }
        let top = base + SIMD3(0, height, 0)
        if let t = approach(to: base) {
            let y = origin.y + direction.y * t
            if y >= base.y, y <= top.y, withinAim(SIMD3(base.x, y, base.z), at: t) {
                return true
            }
        }
        // Outside the segment or parallel to it, test each endpoint against the ray.
        return withinAim(base, at: simd_dot(base - origin, direction))
            || withinAim(top, at: simd_dot(top - origin, direction))
    }
}

/// The slider moves only world Y. Free aiming intersects the original plane
/// so neither changing the offset nor releasing the thumb changes depth.
struct FloorPreview {
    private var foot: SIMD3<Float>?
    private var baseline: Float?
    private var adjusted = false

    var hasFoot: Bool { foot != nil }

    func adjustedLevel(measuredY: Float, offset: Float) -> Float {
        (adjusted || offset != 0 ? baseline ?? measuredY : measuredY) + offset
    }

    mutating func point(aim: WallAim, measuredY: Float?, offset: Float = 0,
                        locked: Bool = false) -> SIMD3<Float>? {
        guard let y = measuredY, y.isFinite, y < aim.origin.y - 0.25,
              offset.isFinite else { return nil }
        if locked && foot != nil { adjusted = true }
        if !locked {
            if (!adjusted && offset == 0) || baseline == nil { baseline = y }
            foot = aim.floorPoint(y: baseline ?? y)
        }
        guard let foot, (foot.y + offset).isFinite else { return nil }
        return foot + SIMD3(0, offset, 0)
    }
}

/// Trace coordinates stay in the world basis of the first placement. Every frame
/// supplies one rigid mapping for rays, guide projection, rendering and export.
struct TraceFrame {
    let worldFromTrace: simd_float4x4
    private let traceFromWorld: simd_float4x4

    init() {
        worldFromTrace = matrix_identity_float4x4
        traceFromWorld = matrix_identity_float4x4
    }

    init?(original: SIMD3<Float>, live: simd_float4x4) {
        let x = live.columns.0
        let p = live.columns.3
        guard hypot(x.x, x.z) > 0.5, x.x.isFinite, x.z.isFinite,
              p.x.isFinite, p.y.isFinite, p.z.isFinite, simd_length(original).isFinite else { return nil }
        let yaw = simd_quatf(angle: -atan2(x.z, x.x), axis: SIMD3<Float>(0, 1, 0))
        var pose = simd_float4x4(yaw)
        pose.columns.3 = SIMD4<Float>(SIMD3(p.x, p.y, p.z) - yaw.act(original), 1)
        worldFromTrace = pose
        traceFromWorld = simd_inverse(pose)
    }

    func worldPoint(_ point: SIMD3<Float>) -> SIMD3<Float> {
        let p = worldFromTrace * SIMD4<Float>(point, 1)
        return SIMD3(p.x, p.y, p.z)
    }

    func aim(origin: SIMD3<Float>, direction: SIMD3<Float>) -> WallAim? {
        let o = traceFromWorld * SIMD4<Float>(origin, 1)
        let d = traceFromWorld * SIMD4<Float>(direction, 0)
        return WallAim(origin: SIMD3(o.x, o.y, o.z), direction: SIMD3(d.x, d.y, d.z))
    }

    func worldTaps(_ taps: [RoomTap]) -> [RoomTap] {
        taps.map { tap in
            RoomTap(point: RoomPoint3D(worldPoint(tap.point.simd), id: tap.id),
                    kind: tap.kind, sequenceIndex: tap.sequenceIndex)
        }
    }
}

/// Count independent camera frames only. Never coast on a missing hit or
/// accept an old majority when the current measurement is on another surface.
struct FloorSamples {
    private var samples: [Float] = []
    private(set) var time: TimeInterval?
    private(set) var level: Float?

    mutating func observe(_ y: Float?, at timestamp: TimeInterval) {
        if let time {
            guard timestamp > time else { return }
            if timestamp - time > 0.25 { samples.removeAll() }
        }
        time = timestamp
        level = nil
        guard let y, y.isFinite else { samples.removeAll(); return }
        if samples.count == 9 { samples.removeFirst() }
        samples.append(y)
        let median = samples.sorted()[samples.count / 2]
        if abs(y - median) < 0.025 && samples.filter({ abs($0 - median) < 0.025 }).count >= 5 {
            level = median
        }
    }
}

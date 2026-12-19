import Foundation

/// Confirmed world-space geometry only. Camera motion and previews never write to history.
struct WallTrace {
    private struct State {
        var taps: [RoomTap] = []
        var height: Float?
        var closed = false
    }

    private var current = State()
    private var past: [State] = []
    private var future: [State] = []

    init() {}

    var taps: [RoomTap] { current.taps }
    var height: Float? { current.height }
    var closed: Bool { current.closed }
    var canUndo: Bool { !past.isEmpty }
    var canRedo: Bool { !future.isEmpty }

    mutating func place(_ base: SIMD3<Float>) -> String? {
        guard !closed else { return "Undo the closing wall first." }
        guard taps.isEmpty || height != nil else { return "Set the ceiling first." }
        guard taps.count < 32 else { return "Corner limit reached. Close the room or undo." }
        guard let point = onFloor(base) else { return "Aim at the floor again." }
        var next = current
        next.taps.append(RoomTap(point: RoomPoint3D(point), kind: .floorCorner, sequenceIndex: taps.count))
        return commit(next)
    }

    mutating func setHeight(_ value: Float) -> String? {
        guard !taps.isEmpty else { return "Place the floor point first." }
        guard value.isFinite, (2.2...5).contains(value) else { return "Check the ceiling point and try again." }
        guard value != height else { return nil }
        var next = current
        next.height = value
        return commit(next)
    }

    mutating func move(_ index: Int, to base: SIMD3<Float>) -> String? {
        guard taps.indices.contains(index) else { return "Select a placed line." }
        guard let point = onFloor(base) else { return "Aim at the floor again." }
        guard taps[index].point.simd != point else { return nil }
        var next = current
        next.taps[index] = RoomTap(point: RoomPoint3D(point, id: taps[index].id),
                                   kind: .floorCorner, sequenceIndex: index)
        return commit(next)
    }

    mutating func close() -> String? {
        guard !closed else { return nil }
        guard taps.count >= 3, height != nil else { return "Place more corners before closing the room." }
        var next = current
        // The export connects the final tap to the first. Never append a duplicate tap.
        next.closed = true
        return commit(next)
    }

    mutating func undo() {
        guard let previous = past.popLast() else { return }
        future.append(current)
        current = previous
    }

    mutating func redo() {
        guard let next = future.popLast() else { return }
        past.append(current)
        current = next
    }

    private func onFloor(_ base: SIMD3<Float>) -> SIMD3<Float>? {
        guard base.x.isFinite, base.y.isFinite, base.z.isFinite,
              abs(base.x) <= 10000, abs(base.y) <= 10000, abs(base.z) <= 10000 else { return nil }
        return SIMD3(base.x, taps.first?.point.y ?? base.y, base.z)
    }

    private mutating func commit(_ next: State) -> String? {
        let points = FloorPlanProjector.project(taps: next.taps)
        if next.closed {
            guard let h = next.height, PolygonCleaner.validationError(points, height: h) == nil else {
                return "Check the wall positions. The outline cannot close here."
            }
        } else if let error = Self.openError(points) {
            return error
        }
        past.append(current)
        current = next
        future.removeAll()
        return nil
    }

    // The implicit last-to-first edge must not reject an unfinished concave room.
    private static func openError(_ points: [RoomPoint2D]) -> String? {
        for i in points.indices.dropFirst() {
            let a = points[i - 1], b = points[i]
            guard hypot(Double(b.x) - Double(a.x), Double(b.z) - Double(a.z)) >= 0.15 else {
                return "Move the lines farther apart."
            }
            guard i >= 2 else { continue }
            let previous = points[i - 2]
            if abs(PolygonCleaner.cross(previous, a, b)) <= 1e-8 &&
                (a.x - previous.x) * (b.x - a.x) + (a.z - previous.z) * (b.z - a.z) <= 0 {
                return "Keep walls from overlapping."
            }
            for j in 0..<(i - 2) where PolygonCleaner.intersects(points[j], points[j + 1], a, b) {
                return "Keep walls from crossing or touching."
            }
        }
        return nil
    }
}

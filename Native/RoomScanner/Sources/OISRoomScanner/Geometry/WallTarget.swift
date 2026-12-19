import Foundation
import simd

/// Only explicit commits can modify the trace. The projected preview is disposable.
enum WallTarget: Equatable {
    case floor(SIMD3<Float>)
    case ceiling(SIMD3<Float>)
    case corner(SIMD3<Float>)
    case move(Int, SIMD3<Float>)
    case close(SIMD3<Float>)

    var point: SIMD3<Float> {
        switch self {
        case let .floor(p), let .ceiling(p), let .corner(p), let .move(_, p), let .close(p): return p
        }
    }

    var snapped: Bool {
        if case .close = self { return true }
        return false
    }

    static func canCloseSquare(_ trace: WallTrace) -> Bool {
        let taps = trace.taps
        guard taps.count >= 3 else { return false }
        let last = taps[taps.count - 1].point.simd
        let incoming = last - taps[taps.count - 2].point.simd
        let closing = taps[0].point.simd - last
        return abs(simd_dot(simd_normalize(incoming), simd_normalize(closing))) <= 0.0001
    }

    static func resolve(trace: WallTrace, aim: WallAim, floor: Float?,
                        moving: Int? = nil, editingHeight: Bool = false, square: Bool = false) -> WallTarget? {
        guard let first = trace.taps.first?.point.simd else {
            guard let y = floor, let p = aim.floorPoint(y: y) else { return nil }
            return .floor(p)
        }
        guard let height = trace.height, !editingHeight else {
            guard let top = aim.ceilingPoint(above: first) else { return nil }
            return .ceiling(top)
        }
        if let index = moving {
            guard trace.taps.indices.contains(index), let p = aim.floorPoint(y: first.y) else { return nil }
            return .move(index, p)
        }
        guard !trace.closed else { return nil }
        // Aiming anywhere along the first vertical also works above the horizon.
        if trace.taps.count >= 3, aim.targetsLine(base: first, height: height) {
            return square && !canCloseSquare(trace) ? nil : .close(first)
        }
        guard let p = aim.floorPoint(y: first.y) else { return nil }
        guard square, trace.taps.count >= 2 else { return .corner(p) }
        let last = trace.taps[trace.taps.count - 1].point.simd
        let previous = trace.taps[trace.taps.count - 2].point.simd
        let axis = simd_normalize(last - previous)
        let normal = SIMD3<Float>(-axis.z, 0, axis.x)
        var run = simd_dot(p - last, normal)
        // Align the pending endpoint for an exact final turn, without refitting old walls.
        let closingRun = simd_dot(first - last, normal)
        if trace.taps.count >= 3 && abs(run - closingRun) < 0.08 { run = closingRun }
        return .corner(last + run * normal)
    }

    func apply(to trace: inout WallTrace) -> String? {
        switch self {
        case let .floor(p), let .corner(p): return trace.place(p)
        case let .ceiling(p):
            guard let first = trace.taps.first else { return "Place the floor point first." }
            return trace.setHeight(p.y - first.point.y)
        case let .move(index, p): return trace.move(index, to: p)
        case .close: return trace.close()
        }
    }
}

#if canImport(ARKit) && canImport(UIKit)
import ARKit
import Combine
import QuartzCore
import RealityKit
import UIKit
import simd

/// Local capture uses the same AR session for all placements. Only the first point
/// needs surface evidence. Subsequent camera rays address the fixed floor directly.
@MainActor
final class WallCaptureSession: NSObject, ObservableObject {
    @Published private(set) var trace = WallTrace()
    @Published private(set) var ready = false
    @Published private(set) var snapped = false
    @Published private(set) var isEditing = false
    @Published private(set) var warning: String?
    private static let guideKey = "Ois.NativeWallCapture.GuideShown"
    @Published private var guideActive = !UserDefaults.standard.bool(forKey: WallCaptureSession.guideKey)
    private static let floorPrompt = "Aim at a floor corner. Slide to level the grid, then tap +."
    private static let ceilingPrompt = "Follow the line up to the ceiling and tap +."
    private static let cornerPrompt = "Tap + at each floor corner. Aim at the first line and tap ✓ to close."

    private weak var view: ARView?
    private var overlay: WallOverlay?
    private var evidence: FrameEvidence?
    private var acceptAfter: CFTimeInterval = -.infinity
    private var target: WallTarget?
    private var moving: Int?
    private var editingHeight = false
    private var dragging = false
    private var finger: CGPoint?
    private var dragOffset = CGPoint.zero
    // Keep the original pose even after moving the first vertex or undoing it.
    private var reference: (anchor: ARAnchor, original: SIMD3<Float>)?
    private var basis = TraceFrame()
    private var samples = FloorSamples()
    @Published private(set) var square = false
    var showReticle: Bool { trace.height != nil && !editingHeight && !trace.closed }
    func toggleAngle() {
        square.toggle()
        notice = nil
        refresh()
    }

    private var floorPreview = FloorPreview()
    private var evidenceSession: UUID?
    @Published private(set) var floorOffset: Float = 0
    var levelingFloor = false

    func adjustFloor(_ value: Float) {
        guard trace.taps.isEmpty, value.isFinite else { return }
        floorOffset = value
        refresh()
    }
    private var notice: (text: String, until: TimeInterval)?
    private var lastPlacement: TimeInterval = -.infinity
    private var gestures: [UIGestureRecognizer] = []
    var hasReference: Bool { reference != nil }
    var canFinish: Bool { trace.closed && !isEditing && finger == nil }

    func attach(_ view: ARView) {
        // Recreating the view invalidates evidence. Keep the anchor identity
        // for history and require the new session to actually restore it.
        detach(removingReference: false)
        self.view = view
        overlay = WallOverlay(view: view)
        let pan = UIPanGestureRecognizer(target: self, action: #selector(drag(_:)))
        pan.maximumNumberOfTouches = 1
        let tap = UITapGestureRecognizer(target: self, action: #selector(tap(_:)))
        tap.require(toFail: pan)
        gestures = [tap, pan]
        for gesture in gestures { view.addGestureRecognizer(gesture) }
    }

    func detach(removingReference: Bool = true) {
        if view != nil { suspend() }
        if removingReference { removeReference() }
        for gesture in gestures { view?.removeGestureRecognizer(gesture) }
        gestures = []
        overlay?.clear()
        overlay = nil
        view = nil
        evidence = nil
    }

    func suspend() {
        acceptAfter = CACurrentMediaTime()
        evidence = nil
        cancelEdit()
    }

    private func clearFloorPreview() {
        levelingFloor = false
        if floorOffset != 0 { floorOffset = 0 }
        samples = FloorSamples()
        floorPreview = FloorPreview()
    }

    func reset() {
        guideActive = true
        square = false
        trace = WallTrace()
        removeReference()
        lastPlacement = -.infinity
        suspend()
        overlay?.clear()
    }

    private func removeReference() {
        if let reference { view?.session.remove(anchor: reference.anchor) }
        reference = nil
        basis = TraceFrame()
    }

    func undo() {
        guard !isEditing, trace.canUndo else { return }
        trace.undo()
        cancelEdit()
    }

    func redo() {
        guard !isEditing, trace.canRedo else { return }
        trace.redo()
        cancelEdit()
    }

    func editHeight() {
        guard trace.height != nil else { return }
        editingHeight = true
        isEditing = true
        notice = nil
        refresh()
    }

    func cancelEdit() {
        clearFloorPreview()
        dragging = false
        moving = nil
        editingHeight = false
        finger = nil
        dragOffset = .zero
        isEditing = false
        notice = nil
        refresh()
    }

    func update(_ next: FrameEvidence) {
        guard next.frame.timestamp > acceptAfter, next.frame.timestamp > (evidence?.frame.timestamp ?? -.infinity) else { return }
        if let previous = evidence,
           evidenceSession != view?.session.identifier ||
           previous.generation != next.generation || previous.epoch != next.epoch ||
           previous.orientation != next.orientation || previous.viewport != next.viewport ||
           !(0...0.5).contains(next.frame.timestamp - previous.frame.timestamp) {
            evidence = nil
            cancelEdit()
        }
        evidenceSession = view?.session.identifier
        evidence = next
        refresh()
    }

    // Count the first visible instruction, never camera denial or a tracking warning.
    func guideAppeared() {
        guard !UserDefaults.standard.bool(forKey: Self.guideKey) else { return }
        UserDefaults.standard.set(true, forKey: Self.guideKey)
    }

    func replayGuide() {
        // Resume at the applicable step without resetting any placed geometry.
        guideActive = true
    }

    var instruction: String? {
        guard !trace.closed || editingHeight else { return nil }
        guard guideActive || trace.height == nil || editingHeight else { return nil }
        if trace.taps.isEmpty { return Self.floorPrompt }
        if editingHeight { return "Aim up the first line to the ceiling and tap ✓." }
        if trace.height == nil { return Self.ceilingPrompt }
        return Self.cornerPrompt
    }

    private func issue(_ text: String) {
        notice = (text, CACurrentMediaTime() + 2.5)
        warning = text
    }

    private func aim(_ frame: FrameEvidence, at location: CGPoint) -> (WallAim, CGPoint)? {
        let p = CGPoint(x: location.x / frame.viewport.width, y: location.y / frame.viewport.height)
            .applying(frame.display.inverted())
        let ray = frame.frame.raycastQuery(from: p, allowing: .estimatedPlane, alignment: .horizontal)
        guard let aim = basis.aim(origin: ray.origin, direction: ray.direction) else { return nil }
        return (aim, p)
    }

    // Use the nearest classified floor patch to the aimed seam. Never extend
    // the lowest unclassified plane in the entire room through the reticle.
    private func floorLevel(_ evidence: FrameEvidence, sensor: CGPoint, aim: WallAim, session: ARSession) -> Float? {
        guard trace.taps.isEmpty, aim.direction.y < -0.035 else { return nil }
        let frame = evidence.frame
        var floor: (distance: Float, y: Float)?
        for case let plane as ARPlaneAnchor in frame.anchors where plane.alignment == .horizontal {
            guard case .floor = plane.classification else { continue }
            let center = plane.transform * SIMD4<Float>(plane.center, 1)
            guard center.y < aim.origin.y - 0.25, let hit = aim.floorPoint(y: center.y) else { continue }
            let distance = hypot(hit.x - center.x, hit.z - center.z)
            let extent = plane.planeExtent
            guard distance <= 0.5 * hypot(extent.width, extent.height) + 1 else { continue }
            if distance < (floor?.distance ?? .infinity) { floor = (distance, center.y) }
        }
        if let floor { return floor.y }
        // Sample below the seam first. Use only the elevation, never the depth
        // of this nearer ray. Reject tables and other classified non-floors.
        let screen = sensor.applying(evidence.display)
        let lower = CGPoint(x: screen.x, y: max(screen.y, 0.8)).applying(evidence.display.inverted())
        for target in [ARRaycastQuery.Target.existingPlaneGeometry, .estimatedPlane] {
            for p in [lower, sensor] {
                let query = frame.raycastQuery(from: p, allowing: target, alignment: .horizontal)
                guard let hit = session.raycast(query).first else { continue }
                if let plane = hit.anchor as? ARPlaneAnchor {
                    switch plane.classification {
                    case .floor, .none: break
                    default: continue
                    }
                }
                let y = hit.worldTransform.columns.3.y
                if y.isFinite, y < aim.origin.y - 0.25 { return y }
            }
        }
        return nil
    }

    private func fresh(_ frame: FrameEvidence, in view: ARView) -> Bool {
        guard evidenceSession == view.session.identifier,
              frame.viewport == view.bounds.size,
              frame.orientation == view.window?.windowScene?.interfaceOrientation,
              frame.tracking == "normal", let current = view.session.currentFrame,
              case .normal = current.camera.trackingState,
              (0...0.10).contains(current.timestamp - frame.frame.timestamp),
              (0...0.20).contains(CACurrentMediaTime() - frame.frame.timestamp) else { return false }
        if trace.taps.isEmpty { return true }
        guard let reference else { return false }
        return current.anchors.contains { $0.identifier == reference.anchor.identifier }
    }

    private func resolveBasis(_ frame: FrameEvidence) -> TraceFrame? {
        if trace.taps.isEmpty { return TraceFrame() }
        guard let reference, let live = frame.frame.anchors.first(where: {
            $0.identifier == reference.anchor.identifier
        }) else { return nil }
        return TraceFrame(original: reference.original, live: live.transform)
    }

    func worldFloor(for frame: FrameEvidence) -> Float? {
        guard evidence?.frame.timestamp == frame.frame.timestamp, let view, fresh(frame, in: view),
              let pose = resolveBasis(frame), let first = trace.taps.first else { return nil }
        return pose.worldPoint(first.point.simd).y
    }

    func snapshot() throws -> (taps: [RoomTap], timestamp: TimeInterval) {
        guard canFinish, let frame = evidence, let view, fresh(frame, in: view),
              let pose = resolveBasis(frame) else { throw ScanFailure.invalid("Return to the room and wait for tracking.") }
        return (pose.worldTaps(trace.taps), frame.frame.timestamp)
    }

    private func refresh() {
        guard let view, let frame = evidence else { show(nil, visible: false); return }
        guard fresh(frame, in: view) else {
            clearFloorPreview()
            if case .limited(.initializing) = frame.frame.camera.trackingState {
                show(nil, visible: false)
            } else {
                show(nil, warning: "Tracking paused. Move slowly.", visible: false)
            }
            return
        }
        guard let pose = resolveBasis(frame) else {
            show(nil, warning: "Return to the original room or restart.", visible: false)
            return
        }
        basis = pose
        let location = finger ?? CGPoint(x: frame.viewport.width / 2, y: frame.viewport.height / 2)
        guard let (ray, sensor) = aim(frame, at: location) else {
            clearFloorPreview()
            show(nil)
            return
        }
        if trace.taps.isEmpty {
            if samples.time != frame.frame.timestamp {
                samples.observe(floorLevel(frame, sensor: sensor, aim: ray, session: view.session),
                                at: frame.frame.timestamp)
            }
            guard let level = samples.level else { show(nil); return }
            // Direct touches intersect the adjusted plane. The slider alone
            // raises the preview vertically without altering its depth.
            if finger != nil {
                let y = floorPreview.adjustedLevel(measuredY: level, offset: floorOffset)
                show(ray.floorPoint(y: y).map { .floor($0) })
                return
            }
            let lock = levelingFloor && floorPreview.hasFoot
            let point = floorPreview.point(aim: ray, measuredY: level, offset: floorOffset, locked: lock)
            show(point.map { .floor($0) })
            return
        }
        let candidate = WallTarget.resolve(trace: trace, aim: ray, floor: nil,
                                           moving: moving, editingHeight: editingHeight, square: square)
        if square, candidate == nil, moving == nil, !editingHeight, !trace.closed,
           trace.taps.count >= 3, let height = trace.height,
           ray.targetsLine(base: trace.taps[0].point.simd, height: height) {
            show(nil, warning: "Align the last corner or switch to Free to close.")
            return
        }
        show(candidate)
    }

    private func show(_ candidate: WallTarget?, warning: String? = nil, visible: Bool = true) {
        if !visible {
            dragging = false
            finger = nil
            moving = nil
            dragOffset = .zero
            if isEditing != editingHeight { isEditing = editingHeight }
        }
        target = candidate
        let valid: Bool
        var height = trace.height
        if case let .ceiling(top) = candidate, let base = trace.taps.first {
            let rise = top.y - base.point.y
            valid = (2.2...5).contains(rise)
            if editingHeight { height = rise }
        } else if case let .floor(base) = candidate, let frame = evidence {
            valid = base.y < frame.frame.camera.transform.columns.3.y - 0.05
        } else { valid = candidate != nil }
        if valid != ready { ready = valid }
        let snap = candidate?.snapped == true
        if snapped != snap { snapped = snap }
        let temporary = notice.flatMap { CACurrentMediaTime() < $0.until ? $0.text : nil }
        let message = warning ?? temporary
        if self.warning != message { self.warning = message }
        overlay?.setVisible(visible)
        guard visible else { return }
        overlay?.update(worldFromTrace: basis.worldFromTrace, points: trace.taps.map { $0.point.simd }, height: height,
                        preview: editingHeight ? nil : candidate?.point, snapped: snap,
                        closed: trace.closed, moving: moving, editingHeight: editingHeight)
    }

    func place() {
        guard let frame = evidence, let view, fresh(frame, in: view), resolveBasis(frame) != nil else {
            show(nil, warning: "Waiting for tracking.", visible: false)
            return
        }
        guard frame.frame.timestamp - lastPlacement > 0.15 else { return }
        guard let target else {
            if warning != nil { return }
            if trace.taps.isEmpty { issue("Move slowly over a clear patch of floor.") }
            else if trace.height == nil || editingHeight { issue("Aim directly above the first point.") }
            else if !trace.closed || moving != nil { issue("Aim at the floor or the first line.") }
            return
        }
        if case let .floor(base) = target, base.y >= frame.frame.camera.transform.columns.3.y - 0.05 {
            issue("Lower the floor below the camera.")
            return
        }
        var next = trace
        if let error = target.apply(to: &next) { issue(error); return }
        if trace.taps.isEmpty {
            removeReference()
            var pose = matrix_identity_float4x4
            pose.columns.3 = SIMD4<Float>(target.point, 1)
            let marker = ARAnchor(name: "OIS room origin", transform: pose)
            view.session.add(anchor: marker)
            reference = (marker, target.point)
        }
        switch target {
        case .corner, .close: guideActive = false
        default: break
        }
        trace = next
        lastPlacement = frame.frame.timestamp
        UIImpactFeedbackGenerator(style: .light).impactOccurred()
        cancelEdit()
    }

    private func project(_ point: SIMD3<Float>, in frame: FrameEvidence) -> CGPoint? {
        let camera = frame.frame.camera
        let world = basis.worldPoint(point)
        guard (simd_inverse(camera.transform) * SIMD4<Float>(world, 1)).z < 0 else { return nil }
        let p = camera.projectPoint(world, orientation: frame.orientation, viewportSize: frame.viewport)
        return p.x.isFinite && p.y.isFinite ? p : nil
    }

    @objc private func tap(_ gesture: UITapGestureRecognizer) {
        guard let view, let frame = evidence, !levelingFloor, fresh(frame, in: view), !trace.closed || editingHeight else { return }
        let location = gesture.location(in: view)
        // Tapping the raised ring confirms the visible foot. Reprojecting the
        // same pixel onto the original floor would move it in depth.
        if (trace.height == nil || editingHeight), let target, let ring = project(target.point, in: frame),
           hypot(ring.x - location.x, ring.y - location.y) <= 22 {
            place()
            return
        }
        finger = location
        refresh()
        place()
        finger = nil
        refresh()
    }

    @objc private func drag(_ gesture: UIPanGestureRecognizer) {
        guard !levelingFloor else { return }
        guard let view, let frame = evidence, fresh(frame, in: view), resolveBasis(frame) != nil else { cancelEdit(); return }
        let location = gesture.location(in: view)
        switch gesture.state {
        case .began:
            dragging = true
            let delta = gesture.translation(in: view)
            let start = CGPoint(x: location.x - delta.x, y: location.y - delta.y)
            // Grabbing an existing vertical moves its foot by the same screen
            // displacement. A drag in empty space positions the next guide.
            if let height = trace.height, !editingHeight, let (ray, _) = aim(frame, at: start) {
                let matches = trace.taps.indices.filter {
                    ray.targetsLine(base: trace.taps[$0].point.simd, height: height)
                }
                if let index = matches.min(by: {
                    simd_distance(trace.taps[$0].point.simd, ray.origin) <
                    simd_distance(trace.taps[$1].point.simd, ray.origin)
                }), let foot = project(trace.taps[index].point.simd, in: frame) {
                    moving = index
                    dragOffset = CGPoint(x: foot.x - start.x, y: foot.y - start.y)
                    isEditing = true
                }
            }
            fallthrough
        case .changed, .ended:
            guard dragging, !trace.closed || isEditing else { return }
            finger = CGPoint(x: location.x + dragOffset.x, y: location.y + dragOffset.y)
            refresh()
            if gesture.state == .ended {
                guard dragging else { return }
                dragging = false
                place()
                // Invalid releases leave the old wall intact.
                finger = nil
                moving = nil
                dragOffset = .zero
                isEditing = editingHeight
                refresh()
            }
        default:
            cancelEdit()
        }
    }
}
#endif

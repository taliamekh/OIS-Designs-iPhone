//
//  RoomCaptureCoordinator.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, RoomCaptureCoordinator.swift, d73c8abf. See provenance.json.
#if canImport(ARKit) && canImport(UIKit)
import ARKit
import RealityKit
import Combine
import UIKit
import AVFoundation
import CoreImage
import simd

@MainActor
final class RoomCaptureCoordinator: NSObject, ObservableObject, @preconcurrency ARSessionDelegate {
    // The paired development stream still requires a raycast event per corner.
    // Local room capture can edit placements until the user explicitly closes it.
    let walls: WallCaptureSession?
    @Published private(set) var taps: [RoomTap] = []
    @Published private(set) var isReticleReady = false
    @Published private(set) var guidance = "Find a floor corner."
    @Published private(set) var detectedFurniture: [DetectedFurniture] = []
    @Published private(set) var paused = true
    private(set) var epoch = CaptureEpoch()
    let sessionId = UUID().uuidString.lowercased()
    private weak var arView: ARView?
    private let detector = FurnitureDetectionService()
    private let imageContext = CIContext(options: [.cacheIntermediates: false])
    private var recent: [SIMD3<Float>] = []
    private var latest: FrameEvidence?
    private var latestHit: ARHitTestHelper.Hit?
    private var lastStreamTime: TimeInterval = -.infinity
    private var streamedFrame: (timestamp: TimeInterval, sequence: Int)?
    private var permissionRequest = UUID()
    private var sender: LocalScanSender?
    private var configuredPair: (String, UInt16, String)?
    private var localSequence = 0
    private var rawHeight: Float = 2.44
    private var tracks: [Track] = []
    private var stopped = false
    var onResult: ((String) -> Void)?
    var onError: ((String) -> Void)?
    private struct Track {
        let id: UUID
        let type: FurnitureType
        var point: SIMD2<Float>
        var count: Int
        var confidence: Float
    }

    init(pair: (String, UInt16, String)? = nil) {
        walls = pair == nil ? WallCaptureSession() : nil
        configuredPair = pair
        super.init()
    }

    static var supported: Bool { ARWorldTrackingConfiguration.isSupported }

    static func configuration() -> ARWorldTrackingConfiguration {
        let config = ARWorldTrackingConfiguration()
        config.worldAlignment = .gravity
        config.planeDetection = [.horizontal, .vertical]
        config.isAutoFocusEnabled = true
        // No LiDAR, depth mesh, RoomPlan or scene reconstruction dependency.
        return config
    }

    func attach(_ view: ARView) {
        precondition(Thread.isMainThread)
        arView = view
        walls?.attach(view)
        view.session.delegateQueue = .main
        view.session.delegate = self
        guard Self.supported else { report("World tracking is unavailable on this device."); return }
        let request = UUID()
        permissionRequest = request
        switch AVCaptureDevice.authorizationStatus(for: .video) {
        case .authorized: authorized()
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .video) { [weak self] granted in
                DispatchQueue.main.async {
                    guard let self, self.permissionRequest == request, !self.stopped else { return }
                    if granted { self.authorized() }
                    else { self.report("Camera access is required. Enable Camera in Settings, then reopen Scan.") }
                }
            }
        default: report("Camera access is required. Enable Camera in Settings, then reopen Scan.")
        }
    }

    private func authorized() {
        guard !stopped else { return }
        if let pair = configuredPair {
            configuredPair = nil
            let connection = LocalScanSender(sessionId: sessionId)
            sender = connection
            connection.onError = { [weak self] message in
                self?.pause()
                self?.guidance = message
                self?.onError?(message)
            }
            do { try connection.connect(host: pair.0, port: pair.1, token: pair.2) { [weak self] in self?.resume() } }
            catch { report(error.localizedDescription) }
        } else { resume() }
    }

    func pause() {
        walls?.suspend()
        epoch.invalidate()
        paused = true
        recent.removeAll()
        latest = nil
        latestHit = nil
        isReticleReady = false
        arView?.session.pause()
    }

    func resume() {
        guard !stopped, AVCaptureDevice.authorizationStatus(for: .video) == .authorized,
              UIApplication.shared.applicationState == .active,
              sender == nil || sender?.ready == true else { return }
        paused = false
        recent.removeAll()
        arView?.session.run(Self.configuration())
        guidance = "Find a floor corner."
    }

    func reset() {
        guard !paused else { return }
        let timestamp = latest?.frame.timestamp ?? 0
        epoch.reset()
        walls?.reset()
        taps.removeAll()
        tracks.removeAll()
        detectedFurniture.removeAll()
        recent.removeAll()
        latest = nil
        latestHit = nil
        streamedFrame = nil
        isReticleReady = false
        if let sender, !sender.reset(timestamp: timestamp) { pause() }
        // Keep the AR world origin continuous. A tracking restart requires a new capture.
    }

    func stop() {
        guard !stopped else { return }
        stopped = true
        permissionRequest = UUID()
        pause()
        walls?.detach()
        sender?.close()
        arView?.session.delegate = nil
        onResult = nil
        onError = nil
    }

    func cancel() {
        let callback = onError
        stop()
        callback?("Capture cancelled.")
    }

    func placeCorner() {
        guard walls == nil, !paused, isReticleReady, taps.count < 32, let evidence = latest,
              let hit = latestHit, evidence.tracking == "normal",
              epoch.accepts(generation: evidence.generation, revision: evidence.epoch),
              let currentTime = arView?.session.currentFrame?.timestamp,
              currentTime - evidence.frame.timestamp <= 0.25 else { return }
        if let previous = taps.last, simd_distance(previous.point.simd, hit.point) < 0.15 {
            guidance = "Move at least 0.15 [m] from the previous corner."
            return
        }
        if taps.contains(where: { simd_distance($0.point.simd, hit.point) < 0.15 }) {
            guidance = "Corner already marked. Choose Review to close the room."
            return
        }
        let point = RoomPoint3D(hit.point)
        let tap = RoomTap(point: point, kind: .floorCorner, sequenceIndex: taps.count)
        if let sender {
            guard let frameSequence = stream(evidence, includePreview: false),
                  sender.send(type: "corner", timestamp: evidence.frame.timestamp, payload: [
                    "cornerId": point.id.uuidString.lowercased(),
                    "position": [point.x, point.y, point.z],
                    "frameSequence": frameSequence,
                    "raycastPosition": [hit.point.x, hit.point.y, hit.point.z],
                    "raycastSource": hit.source
                  ]) != nil else { return }
        }
        taps.append(tap)
        recent.removeAll()
        isReticleReady = false
    }

    func finishRoom() throws {
        guard !paused, !stopped, let walls, walls.canFinish,
              let height = walls.trace.height else { throw ScanFailure.invalid("Room incomplete") }
        let snapshot = try walls.snapshot()
        taps = snapshot.taps
        rawHeight = height
        pause()
        do {
            try accept(height: height, constraints: nil, capturedAt: snapshot.timestamp)
        } catch {
            resume()
            throw error
        }
    }

    func accept(height: Float, constraints: [Float]?, capturedAt: TimeInterval? = nil) throws {
        guard paused, !stopped else { throw ScanFailure.invalid("Pause capture before review.") }
        let points = FloorPlanProjector.project(taps: taps)
        let solved = constraints.map { MeasurementOverride.apply(to: points, lengths: $0, height: height) }
        if let error = solved?.error { throw ScanFailure.invalid(error) }
        let timestamp = capturedAt ?? arView?.session.currentFrame?.timestamp ?? 0
        let capture = try ScanCaptureExport.make(taps: taps, reviewed: solved?.points ?? points,
            rawHeight: rawHeight, height: height, constraints: constraints, sessionId: sessionId,
            generation: epoch.generation, sequence: sender?.nextSequence ?? localSequence, timestamp: timestamp)
        let bytes = try capture.encoded()
        guard let json = String(data: bytes, encoding: .utf8) else { throw ScanFailure.invalid("Encoding failed.") }
        if let sender {
            guard let object = try JSONSerialization.jsonObject(with: bytes) as? [String: Any],
                  sender.send(type: "result", timestamp: timestamp, payload: object) != nil
            else { throw ScanFailure.invalid("Result was not sent.") }
            sender.finish(timestamp: timestamp) { [weak self] in self?.onResult?(json) }
        } else {
            onResult?(json)
        }
        localSequence += 1
    }

    func session(_ session: ARSession, didUpdate frame: ARFrame) {
        precondition(Thread.isMainThread)
        guard !paused, !stopped, let view = arView, session === view.session, view.bounds.width > 0, view.bounds.height > 0,
              let orientation = view.window?.windowScene?.interfaceOrientation, orientation != .unknown else { return }
        let evidence = FrameEvidence(frame: frame, orientation: orientation, viewport: view.bounds.size,
                                     generation: epoch.generation, epoch: epoch.revision)
        latest = evidence
        if let walls {
            walls.update(evidence)
            if detector.isAvailable { detectFurniture(evidence, floor: walls.worldFloor(for: evidence)) }
            return
        }
        let center = CGPoint(x: 0.5, y: 0.5).applying(evidence.display.inverted())
        let hit = ARHitTestHelper.hit(frame: frame, sensorPoint: center, session: session)
        let floor = taps.first?.point.y ?? frame.anchors.compactMap { anchor -> Float? in
            guard let plane = anchor as? ARPlaneAnchor, plane.alignment == .horizontal else { return nil }
            return plane.transform.columns.3.y + plane.center.y
        }.min()
        latestHit = hit
        if evidence.tracking == "normal", let hit, let floor, abs(hit.point.y - floor) <= 0.05 {
            recent.append(hit.point)
            if recent.count > 8 { recent.removeFirst() }
            let average = recent.reduce(SIMD3<Float>.zero, +) / Float(recent.count)
            isReticleReady = recent.count >= 4 && recent.allSatisfy { simd_distance($0, average) <= 0.02 }
        } else {
            recent.removeAll()
            isReticleReady = false
        }
        guidance = evidence.tracking != "normal" ? "Move slowly while tracking recovers." :
            (isReticleReady ? "Corner ready." : "Hold steady on a floor corner.")
        if sender != nil, frame.timestamp - lastStreamTime >= 0.2 {
            _ = stream(evidence, includePreview: true)
            lastStreamTime = frame.timestamp
        }
        detectFurniture(evidence, floor: floor)
    }

    private func detectFurniture(_ evidence: FrameEvidence, floor: Float?) {
        guard let capturedFloor = floor, detector.isAvailable else { return }
        let frame = evidence.frame
        detector.detect(frame.capturedImage, timestamp: frame.timestamp, orientation: evidence.visionOrientation) { [weak self] detections in
            guard let self, !self.paused, !self.stopped,
                  self.epoch.accepts(generation: evidence.generation, revision: evidence.epoch),
                  evidence.tracking == "normal" else { return }
            self.handle(detections, evidence: evidence, floor: capturedFloor)
        }
    }

    private func stream(_ evidence: FrameEvidence, includePreview: Bool) -> Int? {
        guard let sender else { return nil }
        if streamedFrame?.timestamp == evidence.frame.timestamp { return streamedFrame?.sequence }
        let jpeg = includePreview ? evidence.previewJPEG(context: imageContext) : nil
        guard let sequence = sender.send(type: "frame", timestamp: evidence.frame.timestamp, payload: evidence.payload(jpeg: jpeg)) else { return nil }
        streamedFrame = (evidence.frame.timestamp, sequence)
        return sequence
    }

    private func handle(_ detections: [FrameDetection], evidence: FrameEvidence, floor: Float) {
        for detection in detections {
            let foot = CGPoint(x: detection.box.midX, y: detection.box.maxY)
            guard foot.y < 0.98, let hit = evidence.floorPoint(sensor: evidence.sensorPoint(foot), floorY: floor) else { continue }
            let pose = evidence.frame.camera.transform
            var forward = SIMD2<Float>(-pose.columns.2.x, -pose.columns.2.z)
            guard simd_length(forward) > 0.001 else { continue }
            forward = simd_normalize(forward)
            let center = SIMD2<Float>(hit.x, hit.z) + forward * detection.type.width / 2
            if let i = tracks.firstIndex(where: { $0.type == detection.type && simd_distance($0.point, center) < 0.7 }) {
                let weight = Float(min(tracks[i].count, 10))
                tracks[i].point = (tracks[i].point * weight + center) / (weight + 1)
                tracks[i].count += 1
                tracks[i].confidence = max(tracks[i].confidence, detection.confidence)
            } else if tracks.count < 64 {
                tracks.append(Track(id: UUID(), type: detection.type, point: center, count: 1, confidence: detection.confidence))
            }
        }
        detectedFurniture = tracks.filter { $0.count >= 3 }.map {
            DetectedFurniture(type: $0.type, position: RoomPoint2D(x: $0.point.x, z: $0.point.y, id: $0.id),
                              sightings: $0.count, confidence: $0.confidence, id: $0.id)
        }
    }

    func sessionShouldAttemptRelocalization(_ session: ARSession) -> Bool {
        walls?.hasReference == true
    }

    func sessionWasInterrupted(_ session: ARSession) {
        pause()
        guidance = "Capture interrupted. Return to the room, then choose Resume."
    }
    func sessionInterruptionEnded(_ session: ARSession) {
        guidance = "Choose Resume to relocalize, or start a new scan."
    }
    func session(_ session: ARSession, didFailWithError error: Error) {
        pause()
        report("Tracking failed. Close Scan and start a new scan.")
    }
    private func report(_ message: String) {
        guidance = message
        onError?(message)
    }
}
#endif

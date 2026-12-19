import XCTest
import simd
@testable import OISRoomScanner

final class WallAimTests: XCTestCase {
    private typealias Point = SIMD3<Float>

    private func aim(from camera: Point, at point: Point) throws -> WallAim {
        try XCTUnwrap(WallAim(origin: camera, direction: point - camera))
    }

    func testFloorLevelUsesWorldVerticalAcrossCameraMotionAndPlaneRefinement() throws {
        var preview = FloorPreview()
        var trace = WallTrace()
        let base = Point(2, -1, -3)
        let start = try aim(from: Point(1, 0.5, 0), at: base)
        let foot = try XCTUnwrap(preview.point(aim: start, measuredY: base.y))
        var last = foot
        for delta: Float in [0.1, -0.12, 0.24, 0, -0.15] {
            let camera = Point(1.2, 0.6 + delta / 2, 0.3)
            let ray = try aim(from: camera, at: base + Point(0, delta, 0))
            last = try XCTUnwrap(preview.point(aim: ray, measuredY: -0.95, offset: delta, locked: true))
            XCTAssertEqual(last.x, foot.x)
            XCTAssertEqual(last.z, foot.z)
            XCTAssertEqual(last.y, base.y + delta, accuracy: 1e-5)
            XCTAssertTrue(trace.taps.isEmpty)
        }
        XCTAssertNil(WallTarget.floor(last).apply(to: &trace))
        let top = try aim(from: Point(1, 0.5, 0), at: last + Point(0, 2.6, 0))
        let ceiling = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: top, floor: 0))
        XCTAssertNil(ceiling.apply(to: &trace))
        XCTAssertEqual(try XCTUnwrap(trace.height), 2.6, accuracy: 1e-5)
        let corner = try aim(from: Point(1, 0.5, 0), at: last + Point(2, 0, 0))
        let next = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: corner, floor: 0))
        XCTAssertEqual(next.point.y, last.y)
        XCTAssertEqual(next.point.x, last.x + 2, accuracy: 1e-5)
    }

    func testSliderLocksXZThenRestoresHorizontalAimAtAdjustedLevel() throws {
        let eye = Point(0, 1.5, 0)
        let start = try aim(from: eye, at: Point(0, 0, -3))
        let sideways = try aim(from: eye, at: Point(1, 0, -2))
        var preview = FloorPreview()
        let foot = try XCTUnwrap(preview.point(aim: start, measuredY: 0))
        XCTAssertNil(preview.point(aim: sideways, measuredY: nil, locked: true))
        let shifted = try XCTUnwrap(preview.point(aim: sideways, measuredY: 0.1, offset: 0.17, locked: true))
        XCTAssertEqual(shifted, foot + Point(0, 0.17, 0))
        let moved = try XCTUnwrap(preview.point(aim: sideways, measuredY: 0.1, offset: 0.17))
        XCTAssertEqual(moved.x, 1, accuracy: 1e-5)
        XCTAssertEqual(moved.z, -2, accuracy: 1e-5)
        XCTAssertEqual(moved.y, 0.17)
        XCTAssertNil(preview.point(aim: sideways, measuredY: .nan))
        XCTAssertNil(preview.point(aim: sideways, measuredY: 0, offset: .infinity))
        XCTAssertNotNil(preview.point(aim: sideways, measuredY: 0, offset: 0.51))
        XCTAssertNotNil(preview.point(aim: sideways, measuredY: 0, offset: -1.75))
    }

    func testFloorSliderNeedsFreshFootAfterResetAndDoesNotDriftOnRelease() throws {
        let eye = Point(0, 1.5, 0)
        let ray = try aim(from: eye, at: Point(0.3, 0, -2))
        var preview = FloorPreview()
        XCTAssertNil(preview.point(aim: ray, measuredY: 0, offset: 0.2, locked: true))
        let base = try XCTUnwrap(preview.point(aim: ray, measuredY: 0))
        for offset: Float in [-0.5, 0.5, -0.1, 0] {
            let held = try XCTUnwrap(preview.point(aim: ray, measuredY: 0.04, offset: offset, locked: true))
            let released = try XCTUnwrap(preview.point(aim: ray, measuredY: 0.04, offset: offset))
            XCTAssertEqual(held, base + Point(0, offset, 0))
            XCTAssertEqual(released, held)
        }
        preview = FloorPreview()
        XCTAssertNil(preview.point(aim: ray, measuredY: nil))
        XCTAssertNil(preview.point(aim: ray, measuredY: 0.25, offset: 0.1, locked: true))
        let fresh = try XCTUnwrap(preview.point(aim: ray, measuredY: 0.25))
        XCTAssertEqual(fresh.y, 0.25)
    }

    func testMetricRoomFromMovingCamera() throws {
        let base = Point(7, -1.25, -3)
        let targets = [base, base + Point(4, 0, 0), base + Point(4, 0, 3), base + Point(0, 0, 3)]
        let cameras = [Point(9, 0, -1), Point(8, 0.3, -2), Point(10, 0.5, -2), Point(9, -0.2, -1)]
        let corners = try zip(cameras, targets).map { camera, target in
            let ray = try aim(from: camera, at: target)
            return try XCTUnwrap(ray.floorPoint(y: base.y))
        }
        for i in corners.indices {
            XCTAssertEqual(corners[i].y, base.y)
            XCTAssertEqual(simd_distance(corners[i], corners[(i + 1) % 4]),
                           i.isMultiple(of: 2) ? 4 : 3, accuracy: 1e-5)
        }
        XCTAssertEqual(simd_distance(corners[0], corners[2]), 5, accuracy: 1e-5)
        for camera in cameras {
            let floorAim = try aim(from: camera, at: base)
            let foot = try XCTUnwrap(floorAim.floorPoint(y: base.y))
            XCTAssertLessThan(simd_distance(foot, base), 1e-5)
            let ceilingAim = try aim(from: camera, at: base + Point(0, 2.6, 0))
            let top = try XCTUnwrap(ceilingAim.ceilingPoint(above: corners[0]))
            XCTAssertEqual(top.x, corners[0].x)
            XCTAssertEqual(top.z, corners[0].z)
            XCTAssertEqual(top.y - base.y, 2.6, accuracy: 1e-5)
        }
    }

    func testCeilingPreviewTracksHeightWithoutMovingBase() throws {
        let camera = Point(0, 1.5, 0)
        let base = Point(0, 0, -3)
        for height: Float in [0.25, 1.5, 2.2, 2.8, 5.3] {
            let ray = try aim(from: camera, at: Point(0.04, height, -3))
            let top = try XCTUnwrap(ray.ceilingPoint(above: base))
            XCTAssertEqual(top.x, base.x)
            XCTAssertEqual(top.z, base.z)
            XCTAssertEqual(top.y, height, accuracy: 0.002)
        }
        XCTAssertNil(try aim(from: camera, at: Point(0.8, 2.6, -3)).ceilingPoint(above: base))
        XCTAssertNil(try aim(from: camera, at: Point(0, 2.6, 3)).ceilingPoint(above: base))
        XCTAssertNil(try aim(from: camera, at: Point(0, 2.6, -0.01)).ceilingPoint(above: Point(0, 0, -0.01)))
    }

    func testSnapIncludesMiddleAndEndsAndRejectsMisses() throws {
        let camera = Point(0, 1.5, 0)
        let base = Point(0, 0, -4)
        for y: Float in [-0.07, 0, 1.5, 2.6, 2.67] {
            let ray = try aim(from: camera, at: Point(0.06, y, -4))
            XCTAssertTrue(ray.targetsLine(base: base, height: 2.6))
        }
        for target in [Point(0.3, 1.5, -4), Point(0, 3, -4), Point(0, 1.5, 4)] {
            let ray = try aim(from: camera, at: target)
            XCTAssertFalse(ray.targetsLine(base: base, height: 2.6))
        }
        let horizontal = try aim(from: camera, at: Point(0, 1.5, -4))
        XCTAssertNil(horizontal.floorPoint(y: 0))
        XCTAssertTrue(horizontal.targetsLine(base: Point(0.09, 0, -1), height: 2.6))
        XCTAssertFalse(horizontal.targetsLine(base: Point(0.3, 0, -20), height: 2.6))
    }

    func testInvalidRaysAndUnstableFloorIntersections() throws {
        XCTAssertNil(WallAim(origin: .zero, direction: .zero))
        XCTAssertNil(WallAim(origin: Point(.nan, 0, 0), direction: Point(0, -1, 0)))
        XCTAssertNil(WallAim(origin: .zero, direction: Point(0, .infinity, 0)))
        let camera = Point(0, 1.5, 0)
        let down = try aim(from: camera, at: .zero)
        XCTAssertEqual(try XCTUnwrap(down.floorPoint(y: 0)), .zero)
        XCTAssertNil(down.floorPoint(y: 2))
        XCTAssertNil(down.floorPoint(y: .nan))
        XCTAssertNil(down.floorPoint(y: -31))
        XCTAssertNil(try aim(from: camera, at: Point(0, 2, -1)).floorPoint(y: 0))
        XCTAssertNil(try aim(from: camera, at: Point(0, 1.49, -1)).floorPoint(y: 1.4))
    }

    func testFloorConsensusRequiresDistinctFreshFrames() {
        var samples = FloorSamples()
        for _ in 0..<10 { samples.observe(-1, at: 0) }
        XCTAssertNil(samples.level)
        for i in 1...4 { samples.observe(-1, at: Double(i) / 60) }
        XCTAssertEqual(samples.level, -1)
        samples.observe(-0.4, at: 0.1)
        XCTAssertNil(samples.level)
        samples.observe(-1, at: 0.12)
        XCTAssertEqual(samples.level, -1)
        samples.observe(nil, at: 0.14)
        samples.observe(-1, at: 0.16)
        XCTAssertNil(samples.level)
        for i in 1...4 { samples.observe(-1, at: 0.16 + Double(i) / 60) }
        XCTAssertEqual(samples.level, -1)
        samples.observe(-1, at: 1)
        XCTAssertNil(samples.level)
    }

    func testTouchAfterLevellingIntersectsRaisedPlaneAtVisibleDepth() throws {
        var preview = FloorPreview()
        let eye = Point(0, 1.5, 0)
        let start = try aim(from: eye, at: Point(0, 0, -3))
        _ = preview.point(aim: start, measuredY: 0)
        let raised = try XCTUnwrap(preview.point(aim: start, measuredY: 0, offset: 0.5, locked: true))
        let touch = try aim(from: eye, at: raised)
        let level = preview.adjustedLevel(measuredY: 0.1, offset: 0.5)
        let point = try XCTUnwrap(touch.floorPoint(y: level))
        XCTAssertLessThan(simd_distance(point, raised), 1e-5)
        XCTAssertEqual(point.z, -3, accuracy: 1e-5)
    }

    func testRelocalizedTraceMovesHistoryAndExportShareOneBasis() throws {
        var trace = WallTrace()
        let original = Point(1, -1, -2)
        XCTAssertNil(trace.place(original))
        XCTAssertNil(trace.setHeight(2.6))
        XCTAssertNil(trace.place(original + Point(4, 0, 0)))
        XCTAssertNil(trace.place(original + Point(4, 0, 3)))
        XCTAssertNil(trace.place(original + Point(0, 0, 3)))
        XCTAssertNil(trace.close())
        let ids = trace.taps.map { $0.id }
        let yaw = simd_quatf(angle: .pi / 2, axis: Point(0, 1, 0))
        var live = simd_float4x4(yaw * simd_quatf(angle: 0.1, axis: Point(1, 0, 0)))
        live.columns.3 = SIMD4<Float>(10, 2, 5, 1)
        let pose = try XCTUnwrap(TraceFrame(original: original, live: live))
        XCTAssertLessThan(simd_distance(pose.worldPoint(original), Point(10, 2, 5)), 1e-5)
        let camera = Point(8, 3.5, 3)
        let destination = Point(10, 2, 4.75)
        let ray = try XCTUnwrap(pose.aim(origin: camera, direction: destination - camera))
        let move = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: ray, floor: nil, moving: 0))
        XCTAssertNil(move.apply(to: &trace))
        trace.undo()
        XCTAssertEqual(trace.taps[0].point.simd, original)
        trace.redo()
        let world = pose.worldTaps(trace.taps)
        XCTAssertEqual(world.map { $0.id }, ids)
        XCTAssertLessThan(simd_distance(world[0].point.simd, destination), 1e-5)
        XCTAssertLessThan(simd_distance(world[2].point.simd, Point(13, 2, 1)), 1e-5)
        let capture = try ScanCaptureExport.make(taps: world, reviewed: FloorPlanProjector.project(taps: world),
            rawHeight: 2.6, height: 2.6, constraints: nil, sessionId: "test", generation: 0, sequence: 0, timestamp: 1)
        XCTAssertEqual(capture.origin.z, 4.75, accuracy: 1e-5)
        XCTAssertEqual(capture.raw.corners[2].x, 13, accuracy: 1e-5)
        XCTAssertEqual(capture.reviewed.corners[2].y, 2, accuracy: 1e-5)
        live.columns.0 = .zero
        XCTAssertNil(TraceFrame(original: original, live: live))
    }
}

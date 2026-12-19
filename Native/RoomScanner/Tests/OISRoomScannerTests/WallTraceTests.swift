import XCTest
import simd
@testable import OISRoomScanner

final class WallTraceTests: XCTestCase {
    private func base(_ x: Float, _ z: Float, y: Float = -1.25) -> SIMD3<Float> {
        SIMD3(x, y, z)
    }

    private func start(_ x: Float = 0, _ z: Float = 0) -> WallTrace {
        var trace = WallTrace()
        XCTAssertNil(trace.place(base(x, z)))
        XCTAssertNil(trace.setHeight(2.6))
        return trace
    }

    func testFloorCeilingAndFirstWallAreIndependentReversibleActions() {
        var trace = WallTrace()
        XCTAssertFalse(trace.canUndo)
        XCTAssertNotNil(trace.setHeight(2.6))
        XCTAssertNotNil(trace.place(base(.nan, 0)))
        XCTAssertNil(trace.place(base(0, 0)))
        XCTAssertNotNil(trace.place(base(4, 0)))
        for h in [Float.nan, Float.infinity, 2.1, 5.1] {
            XCTAssertNotNil(trace.setHeight(h))
        }
        XCTAssertNil(trace.setHeight(2.6))
        XCTAssertNil(trace.place(base(4, 0, y: -1.2)))
        XCTAssertNotNil(trace.close())
        let points = trace.taps.map(\.point)
        XCTAssertEqual(points.map(\.y), [-1.25, -1.25])
        trace.undo()
        XCTAssertEqual(trace.taps.count, 1)
        XCTAssertEqual(trace.height, 2.6)
        trace.undo()
        XCTAssertNil(trace.height)
        trace.undo()
        XCTAssertTrue(trace.taps.isEmpty)
        XCTAssertFalse(trace.canUndo)
        trace.redo()
        trace.redo()
        trace.redo()
        XCTAssertEqual(trace.taps.map(\.point), points)
        XCTAssertEqual(trace.height, 2.6)
        XCTAssertFalse(trace.canRedo)
    }

    func testMovingFirstLinePreservesFloorAndIdentityAndOnlyCommitsClearRedo() {
        var trace = start()
        XCTAssertNil(trace.place(base(4, 0)))
        let original = trace.taps.map(\.point)
        XCTAssertNil(trace.move(0, to: base(1, 0, y: -2)))
        let moved = trace.taps.map(\.point)
        XCTAssertEqual(moved[0].simd, base(1, 0))
        XCTAssertEqual(moved[0].id, original[0].id)
        XCTAssertEqual(moved[1], original[1])
        trace.undo()
        XCTAssertEqual(trace.taps.map(\.point), original)
        XCTAssertNotNil(trace.move(-1, to: base(1, 0)))
        XCTAssertNotNil(trace.move(0, to: base(4, 0)))
        XCTAssertNil(trace.move(0, to: base(0, 0)))
        XCTAssertTrue(trace.canRedo)
        trace.redo()
        XCTAssertEqual(trace.taps.map(\.point), moved)
        trace.undo()
        XCTAssertNil(trace.place(base(4, 3)))
        XCTAssertFalse(trace.canRedo)
    }

    func testRejectsInvalidEditsWithoutClosingAcrossAnUnfinishedConcavity() {
        var trace = start(4, 0)
        XCTAssertNil(trace.place(base(4, 1)))
        XCTAssertNotNil(trace.place(base(4, 1.05)))
        XCTAssertNotNil(trace.place(base(4, 0.5)))
        XCTAssertNil(trace.place(base(1, 1)))
        XCTAssertNotNil(trace.place(base(4, 0.5)))
        XCTAssertNotNil(trace.place(base(5, 0)))
        XCTAssertNil(trace.place(base(1, 3)))
        XCTAssertNotNil(trace.move(3, to: base(5, 0)))
        XCTAssertNotNil(trace.close()) // Closing now would cross the second wall.
        XCTAssertFalse(trace.closed)
        XCTAssertEqual(trace.taps.count, 4)
        XCTAssertNil(trace.place(base(0, 3)))
        XCTAssertNil(trace.place(base(0, 0)))
        XCTAssertNil(trace.close())
        XCTAssertTrue(trace.closed)
        let points = trace.taps.map(\.point)
        XCTAssertNotNil(trace.place(base(0, 0)))
        XCTAssertNotNil(trace.move(3, to: base(5, 0)))
        XCTAssertEqual(trace.taps.map(\.point), points)
        XCTAssertNil(trace.setHeight(2.8))
        XCTAssertNil(trace.move(2, to: base(1.5, 1)))
        XCTAssertEqual(trace.taps.map(\.id), points.map(\.id))
        trace.undo()
        XCTAssertEqual(trace.taps.map(\.point), points)
        trace.undo()
        XCTAssertEqual(trace.height, 2.6)
        trace.undo()
        XCTAssertFalse(trace.closed)
        trace.redo()
        XCTAssertTrue(trace.closed)
    }

    func testMidWallStartExportsMeasuredClosedOutlineWithNoDuplicateTap() throws {
        var trace = start(9, -2)
        for p in [base(11, -2), base(11, 1), base(7, 1), base(7, -2)] {
            XCTAssertNil(trace.place(p))
        }
        let ids = trace.taps.map(\.id)
        XCTAssertNil(trace.close())
        XCTAssertEqual(trace.taps.map(\.id), ids)
        let points = FloorPlanProjector.project(taps: trace.taps)
        XCTAssertEqual(PolygonCleaner.signedArea(points), 12, accuracy: 1e-6)
        XCTAssertNotNil(PolygonTriangulator.indices(points))
        let h = try XCTUnwrap(trace.height)
        let walls = FloorPlanProjector.buildSegments(from: points, wallHeight: h)
        XCTAssertEqual(walls.map(\.arEstimatedLength), [2, 3, 4, 3, 2])
        XCTAssertEqual(simd_distance(points[1].simd, points[3].simd), 5)
        let capture = try ScanCaptureExport.make(taps: trace.taps, reviewed: points, rawHeight: h,
            height: h, constraints: nil, sessionId: "mid-wall", generation: 0, sequence: 0, timestamp: 1)
        XCTAssertEqual(capture.raw.height, 2.6, accuracy: 1e-6)
        XCTAssertEqual(capture.reviewed.height, capture.raw.height)
        XCTAssertEqual(capture.reviewed.walls.count, 5)
        XCTAssertEqual(capture.reviewed.walls.last?.endCornerId, capture.reviewed.corners.first?.id)
        XCTAssertTrue(capture.reviewed.walls.allSatisfy { $0.measuredLength == nil })
    }
}

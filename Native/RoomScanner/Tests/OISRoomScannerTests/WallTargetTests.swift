import XCTest
import simd
@testable import OISRoomScanner

final class WallTargetTests: XCTestCase {
    private typealias Point = SIMD3<Float>
    private func ray(_ camera: Point, _ point: Point) throws -> WallAim {
        try XCTUnwrap(WallAim(origin: camera, direction: point - camera))
    }

    func testRightAngleOnlyAffectsPendingEdge() throws {
        var trace = WallTrace()
        XCTAssertNil(trace.place(.zero))
        XCTAssertNil(trace.setHeight(2.6))
        XCTAssertNil(trace.place(Point(2, 0, 1)))
        let before = trace.taps.map { $0.point.simd }
        let aim = try ray(Point(1, 1.5, 0), Point(1.4, 0, 3))
        let free = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: aim, floor: nil))
        let square = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: aim, floor: nil, square: true))
        XCTAssertGreaterThan(simd_distance(free.point, square.point), 0.1)
        XCTAssertEqual(simd_dot(square.point - before[1], before[1] - before[0]), 0, accuracy: 1e-5)
        XCTAssertEqual(trace.taps.map { $0.point.simd }, before)
    }

    func testWalkingChangesOnlyPreviewThenSnapAndUndoClosure() throws {
        var trace = WallTrace()
        let camera = Point(2, 1.4, 1)
        let base = Point(0, 0, 0)
        let start = try ray(camera, base)
        XCTAssertNil(WallTarget.resolve(trace: trace, aim: start, floor: nil))
        let first = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: start, floor: 0))
        XCTAssertNil(first.apply(to: &trace))
        let locked = try XCTUnwrap(trace.taps.first?.point.simd)
        let up = try ray(camera, locked + Point(0, 2.6, 0))
        let ceiling = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: up, floor: nil))
        XCTAssertNil(ceiling.apply(to: &trace))
        XCTAssertEqual(try XCTUnwrap(trace.height), 2.6, accuracy: 1e-5)
        for end in [Point(4, 0, 0), Point(4, 0, 3), Point(0, 0, 3)] {
            let before = trace.taps.map(\.point)
            var last: WallTarget?
            for i in 0...20 {
                let eye = camera + Point(Float(i) / 40, 0, 0.2)
                let aim = try ray(eye, end)
                let preview = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: aim, floor: -10))
                XCTAssertFalse(preview.snapped)
                XCTAssertLessThan(simd_distance(preview.point, end), 1e-5)
                XCTAssertEqual(trace.taps.map(\.point), before)
                last = preview
            }
            XCTAssertNil(try XCTUnwrap(last).apply(to: &trace))
        }
        let side = try ray(camera, locked + Point(0.04, 1.4, 0))
        let snap = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: side, floor: nil))
        XCTAssertTrue(snap.snapped)
        XCTAssertEqual(snap.point, locked)
        XCTAssertFalse(trace.closed)
        XCTAssertNil(snap.apply(to: &trace))
        XCTAssertTrue(trace.closed)
        XCTAssertEqual(trace.taps.count, 4)
        XCTAssertNil(WallTarget.resolve(trace: trace, aim: side, floor: nil))
        trace.undo()
        XCTAssertFalse(trace.closed)
        trace.redo()
        XCTAssertTrue(trace.closed)
        XCTAssertEqual(trace.taps.first?.point.simd, locked)
    }

    func testEditingClosedRoomPreservesIdentityAndReplacesHeight() throws {
        var trace = WallTrace()
        XCTAssertNil(trace.place(.zero))
        XCTAssertNil(trace.setHeight(2.4))
        XCTAssertNil(trace.place(Point(3, 0, 0)))
        XCTAssertNil(trace.place(Point(3, 0, 4)))
        XCTAssertNil(trace.close())
        let ids = trace.taps.map(\.id)
        let camera = Point(2, 1.4, 1)
        let move = try ray(camera, Point(4, 0, 0))
        let replacement = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: move, floor: nil, moving: 1))
        XCTAssertNil(replacement.apply(to: &trace))
        XCTAssertEqual(trace.taps[1].point.x, 4, accuracy: 1e-5)
        let ceiling = try ray(camera, Point(0, 2.75, 0))
        let changed = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: ceiling, floor: nil, editingHeight: true))
        XCTAssertNil(changed.apply(to: &trace))
        XCTAssertEqual(try XCTUnwrap(trace.height), 2.75, accuracy: 1e-5)
        XCTAssertEqual(trace.taps.map(\.id), ids)
        XCTAssertTrue(trace.closed)
        trace.undo()
        trace.undo()
        XCTAssertEqual(trace.height, 2.4)
        XCTAssertEqual(trace.taps[1].point.x, 3)
    }

    func testSquareClosureRequiresAlignmentAndNeverRefitsOldEdges() throws {
        var trace = WallTrace()
        XCTAssertNil(trace.place(.zero))
        XCTAssertNil(trace.setHeight(2.6))
        XCTAssertNil(trace.place(Point(4, 0, 0)))
        XCTAssertNil(trace.place(Point(4, 0, 3)))
        let camera = Point(2, 1.5, 1)
        let close = try ray(camera, Point(0, 1, 0))
        XCTAssertNil(WallTarget.resolve(trace: trace, aim: close, floor: nil, square: true))
        XCTAssertTrue(WallTarget.resolve(trace: trace, aim: close, floor: nil)?.snapped == true)
        let old = trace.taps.map { $0.point }
        let almost = try ray(camera, Point(0.06, 0, 3.3))
        let last = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: almost, floor: nil, square: true))
        XCTAssertEqual(last.point, Point(0, 0, 3))
        XCTAssertNil(last.apply(to: &trace))
        let end = try XCTUnwrap(WallTarget.resolve(trace: trace, aim: close, floor: nil, square: true))
        XCTAssertTrue(end.snapped)
        XCTAssertNil(end.apply(to: &trace))
        XCTAssertEqual(trace.taps.prefix(3).map { $0.point }, old)
        XCTAssertEqual(trace.taps.count, 4)
        trace.undo()
        XCTAssertNil(trace.move(3, to: Point(0.04, 0, 3)))
        XCTAssertNil(WallTarget.resolve(trace: trace, aim: close, floor: nil, square: true))
        trace.undo()
        XCTAssertTrue(WallTarget.canCloseSquare(trace))
    }
}

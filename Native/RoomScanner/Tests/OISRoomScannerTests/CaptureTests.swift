import XCTest
import simd
@testable import OISRoomScanner

final class CaptureTests: XCTestCase {
    private func points(_ coordinates: [(Float, Float)]) -> [RoomPoint2D] {
        coordinates.map { RoomPoint2D(x: $0.0, z: $0.1) }
    }
    private var rectangle: [RoomPoint2D] { points([(0,0), (4,0), (4,3), (0,3)]) }
    private var concave: [RoomPoint2D] { points([(0,0), (4,0), (4,1), (1,1), (1,3), (0,3)]) }

    func testConcaveSignedAnglesAndBothWindings() {
        let l = concave
        XCTAssertEqual(PolygonCleaner.interiorAngleSumDegrees(l), 720, accuracy: 1e-6)
        XCTAssertEqual(PolygonCleaner.interiorAngleSumDegrees(Array(l.reversed())), 720, accuracy: 1e-6)
        XCTAssertNil(PolygonCleaner.validationError(l))
        XCTAssertNil(PolygonCleaner.validationError(Array(l.reversed())))
        XCTAssertEqual(PolygonCleaner.clean(points: l).points.map(\.id), l.map(\.id))
    }

    func testFloorTrianglesCoverOnlyActualBoundary() throws {
        for p in [rectangle, concave, Array(concave.reversed()), points([(0,0), (4,0), (5,2), (0,3)])] {
            let triangles = try XCTUnwrap(PolygonTriangulator.indices(p))
            XCTAssertEqual(triangles.count, (p.count - 2) * 3)
            let area = stride(from: 0, to: triangles.count, by: 3).reduce(0.0) { area, i in
                let a = p[Int(triangles[i])], b = p[Int(triangles[i + 1])], c = p[Int(triangles[i + 2])]
                let signed = PolygonCleaner.cross(a, b, c)
                XCTAssertLessThan(signed, 0, "X/Z triangle winding must face +Y.")
                return area + abs(signed) / 2
            }
            XCTAssertEqual(area, abs(PolygonCleaner.signedArea(p)), accuracy: 1e-5)
        }
        XCTAssertEqual(abs(PolygonCleaner.signedArea(concave)), 6, accuracy: 1e-6)
        let rotated = rectangle.map {
            RoomPoint2D(x: ($0.x - $0.z) / sqrt(2), z: ($0.x + $0.z) / sqrt(2), id: $0.id)
        }
        XCTAssertEqual(abs(PolygonCleaner.signedArea(rotated)), 12, accuracy: 1e-5)
        XCTAssertNotNil(PolygonTriangulator.indices(rotated))
    }

    func testIncompatibleLengthsAreRejectedWithoutChangingEvidence() {
        let p = rectangle
        let result = MeasurementOverride.apply(to: p, lengths: [4,3,5,3])
        XCTAssertNotNil(result.error)
        XCTAssertEqual(result.points, p)
        XCTAssertEqual(result.rawClosureGapMeters, 1, accuracy: 1e-6)
    }

    func testValidMeasurementsPreserveArbitraryHeadingsAndIdentity() {
        let p = points([(0,0), (4,0), (5,2), (0,3)])
        let lengths = p.indices.map { i in simd_distance(p[i].simd, p[(i + 1) % p.count].simd) }
        let result = MeasurementOverride.apply(to: p, lengths: lengths)
        XCTAssertNil(result.error)
        XCTAssertEqual(result.points.map(\.id), p.map(\.id))
        for i in p.indices {
            XCTAssertEqual(result.points[i].x, p[i].x, accuracy: 1e-5)
            XCTAssertEqual(result.points[i].z, p[i].z, accuracy: 1e-5)
        }
        let walls = FloorPlanProjector.buildSegments(from: result.points, wallHeight: 2.44)
        XCTAssertEqual(walls.map(\.id), FloorPlanProjector.buildSegments(from: p, wallHeight: 2.44).map(\.id))
        var wall = walls[0]
        wall.measuredLength = 99
        XCTAssertEqual(wall.effectiveLength, wall.arEstimatedLength)
    }

    func testValidationRejectsNonfiniteDuplicateCrossingTouchingBacktrackingAndRanges() {
        let invalid: [[RoomPoint2D]] = [
            points([(0,0), (4,3), (0,3), (4,0)]),
            points([(0,0), (4,0), (4,3), (0,0)]),
            points([(0,0), (4,0), (2,0), (2,3), (0,3)]),
            points([(0,0), (4,0), (4,3), (2,0), (0,3)]),
            points([(0,0), (.nan,0), (4,3), (0,3)]),
            points([(0,0), (.infinity,0), (4,3), (0,3)]),
            points([(0,0), (31,0), (31,3), (0,3)]),
            points([(0,0), (0.1,0), (0.1,3), (0,3)])
        ]
        for p in invalid {
            XCTAssertNotNil(PolygonCleaner.validationError(p))
            XCTAssertNil(PolygonTriangulator.indices(p))
        }
        for height in [Float.nan, Float.infinity, 0, 2.19, 5.01] {
            XCTAssertNotNil(PolygonCleaner.validationError(rectangle, height: height))
        }
        XCTAssertNotNil(MeasurementOverride.apply(to: rectangle, lengths: [4,3,.nan,3]).error)
    }

    func testImmutableCanonicalExportKeepsRawCoordinatesAndStableWallIDs() throws {
        let p = rectangle
        let taps = p.enumerated().map { i, p in
            RoomTap(point: RoomPoint3D(SIMD3(p.x + 7, -1.25, p.z - 2), id: p.id), kind: .floorCorner, sequenceIndex: i)
        }
        let projected = FloorPlanProjector.project(taps: taps)
        func capture() throws -> ScanCaptureExport {
            try ScanCaptureExport.make(taps: taps, reviewed: projected, rawHeight: 2.44, height: 2.6,
                constraints: nil, sessionId: "session-test", generation: 2, sequence: 9, timestamp: 42)
        }
        let a = try capture(), b = try capture()
        XCTAssertNotEqual(a.captureId, b.captureId)
        XCTAssertEqual(a.raw.corners.map(\.id), a.reviewed.corners.map(\.id))
        XCTAssertEqual(a.raw.walls.map(\.id), b.reviewed.walls.map(\.id))
        XCTAssertEqual(a.origin.y, -1.25)
        XCTAssertEqual(a.raw.corners[0].x, 7)
        XCTAssertEqual(a.raw.corners[0].z, -2)
        let data = try a.encoded()
        let roundTrip = try JSONDecoder().decode(ScanCaptureExport.self, from: data)
        XCTAssertEqual(roundTrip.captureId, a.captureId)
        XCTAssertTrue(roundTrip.reviewed.accepted)
        XCTAssertEqual(roundTrip.scaleStatus, "unverified")
        XCTAssertFalse(String(decoding: data, as: UTF8.self).contains("jpeg"))
    }

    func testResetAndPauseFenceInFlightWork() {
        var epoch = CaptureEpoch()
        let initial = epoch.revision
        epoch.invalidate()
        XCTAssertFalse(epoch.accepts(generation: 0, revision: initial))
        XCTAssertEqual(epoch.generation, 0)
        let paused = epoch.revision
        epoch.reset()
        XCTAssertEqual(epoch.generation, 1)
        XCTAssertFalse(epoch.accepts(generation: 0, revision: paused))
        XCTAssertTrue(epoch.accepts(generation: 1, revision: epoch.revision))
    }

    func testInferenceProjectsWithCapturedPoseAndOrientation() throws {
        let k = simd_float3x3(columns: (SIMD3(100,0,0), SIMD3(0,100,0), SIMD3(50,50,1)))
        var captured = matrix_identity_float4x4
        captured.columns.3 = SIMD4(1,1,2,1)
        let image = SIMD2<Float>(100,100)
        let foot = SIMD2<Float>(0.5,1)
        let hit = try XCTUnwrap(FrameProjection.floorPoint(sensor: foot, imageSize: image, intrinsics: k,
                                                          cameraToWorld: captured, floorY: 0))
        XCTAssertEqual(hit.x, 1, accuracy: 1e-6)
        XCTAssertEqual(hit.y, 0, accuracy: 1e-6)
        XCTAssertEqual(hit.z, 0, accuracy: 1e-6)
        var moved = captured
        moved.columns.3.x = 8
        let wrong = try XCTUnwrap(FrameProjection.floorPoint(sensor: foot, imageSize: image, intrinsics: k,
                                                            cameraToWorld: moved, floorY: 0))
        XCTAssertEqual(wrong.x - hit.x, 7, accuracy: 1e-6)
        XCTAssertEqual(CaptureOrientation.portrait.sensorPoint(SIMD2(0.2,0.7)), SIMD2(0.7,0.8))
        XCTAssertEqual(CaptureOrientation.landscapeLeft.sensorPoint(SIMD2(0.2,0.7)), SIMD2(0.2,0.7))
        XCTAssertNil(FrameProjection.floorPoint(sensor: SIMD2(0.5,0.5), imageSize: image,
            intrinsics: k, cameraToWorld: captured, floorY: 0))
    }

    func testSharedCanonicalFixtures() throws {
        guard let directory = ProcessInfo.processInfo.environment["OIS_SCAN_FIXTURES"] else {
            throw XCTSkip("Set OIS_SCAN_FIXTURES to Tools/ScanFixtures/captures.")
        }
        let accepted = ["rectangle", "rotated-rectangle", "concave-l", "angled-wall", "asymmetric", "reversed-winding"]
        let rejected = ["duplicate", "self-intersection", "touching", "unsupported-spans", "incompatible-lengths"]
        for name in accepted + rejected {
            let url = URL(fileURLWithPath: directory).appendingPathComponent(name + ".json")
            let fixture = try JSONDecoder().decode(ScanCaptureExport.self, from: Data(contentsOf: url))
            var identities: [String: UUID] = [:]
            let corners = fixture.reviewed.corners
            let points = corners.map { corner -> RoomPoint2D in
                if identities[corner.id] == nil { identities[corner.id] = UUID() }
                return RoomPoint2D(x: Float(corner.x), z: Float(corner.z), id: identities[corner.id]!)
            }
            let constraints = corners.indices.map { i -> Float in
                let wall = fixture.reviewed.walls.first { $0.startCornerId == corners[i].id }
                return wall?.measuredLength.map(Float.init) ?? simd_distance(points[i].simd, points[(i + 1) % points.count].simd)
            }
            let result = MeasurementOverride.apply(to: points, lengths: constraints, height: Float(fixture.reviewed.height))
            if accepted.contains(name) {
                XCTAssertNil(result.error, name)
                XCTAssertNotNil(PolygonTriangulator.indices(result.points), name)
            } else { XCTAssertNotNil(result.error, name) }
        }
        let nonfinite = URL(fileURLWithPath: directory).appendingPathComponent("nonfinite.json")
        XCTAssertThrowsError(try JSONDecoder().decode(ScanCaptureExport.self, from: Data(contentsOf: nonfinite)))
    }
}

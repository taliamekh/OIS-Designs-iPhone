import Foundation

// Exact Swift encoding of DATA-CONTRACT.md v1, not a separate native result schema.
struct ScanCaptureExport: Codable {
    let schemaVersion: Int
    let captureId: String
    let sessionId: String
    let generation: Int
    let sequence: Int
    let timestamp: Double
    let sourceRevision: String
    let units: String
    let coordinateSystem: String
    let boundaryKind: String
    let scaleStatus: String
    let origin: Position
    let raw: Outline
    let reviewed: Review

    struct Position: Codable {
        let x: Double
        let y: Double
        let z: Double
    }
    struct Corner: Codable {
        let id: String
        let x: Double
        let y: Double
        let z: Double
    }
    struct Wall: Codable {
        let id: String
        let startCornerId: String
        let endCornerId: String
        let measuredLength: Double?
    }
    struct Outline: Codable {
        let height: Double
        let corners: [Corner]
        let walls: [Wall]
    }
    struct Review: Codable {
        let accepted: Bool
        let method: String
        let height: Double
        let corners: [Corner]
        let walls: [Wall]
    }

    static let sourceRevision = "d73c8abfd6024fff2b312c7d063096c33de95c9c"

    static func make(taps: [RoomTap], reviewed: [RoomPoint2D], rawHeight: Float,
                     height: Float, constraints: [Float]?, sessionId: String,
                     generation: Int, sequence: Int, timestamp: Double) throws -> ScanCaptureExport {
        let rawPoints = FloorPlanProjector.project(taps: taps)
        guard PolygonCleaner.validationError(rawPoints, height: rawHeight) == nil,
              PolygonCleaner.validationError(reviewed, height: height) == nil,
              taps.map(\.id) == rawPoints.map(\.id),
              reviewed.map(\.id) == rawPoints.map(\.id),
              let first = taps.first, timestamp.isFinite, timestamp >= 0,
              generation >= 0, sequence >= 0,
              taps.allSatisfy({ $0.point.y.isFinite && abs($0.point.y) <= 10000 &&
                  abs($0.point.y - first.point.y) <= 0.05 })
        else { throw ScanFailure.invalid("Capture is invalid.") }
        if let constraints {
            let solved = MeasurementOverride.apply(to: rawPoints, lengths: constraints, height: height)
            guard solved.error == nil, solved.points == reviewed else {
                throw ScanFailure.invalid(solved.error ?? "Reviewed geometry differs from constraints.")
            }
        } else {
            guard reviewed == rawPoints else { throw ScanFailure.invalid("Unconstrained review must preserve raw geometry.") }
        }
        func walls(_ measured: [Float]?) -> [Wall] {
            taps.indices.map { i in
                Wall(id: taps[i].wallID, startCornerId: taps[i].id.uuidString.lowercased(),
                     endCornerId: taps[(i + 1) % taps.count].id.uuidString.lowercased(),
                     measuredLength: measured.map { Double($0[i]) })
            }
        }
        return ScanCaptureExport(
            schemaVersion: 1, captureId: UUID().uuidString.lowercased(), sessionId: sessionId,
            generation: generation, sequence: sequence, timestamp: timestamp,
            sourceRevision: sourceRevision, units: "m", coordinateSystem: "arkit-gravity-right-handed",
            boundaryKind: "clear-interior", scaleStatus: "unverified",
            origin: Position(x: Double(first.point.x), y: Double(first.point.y), z: Double(first.point.z)),
            raw: Outline(height: Double(rawHeight), corners: taps.map {
                Corner(id: $0.id.uuidString.lowercased(), x: Double($0.point.x), y: Double($0.point.y), z: Double($0.point.z))
            }, walls: walls(nil)),
            reviewed: Review(accepted: true, method: "capture-review", height: Double(height), corners: reviewed.map {
                Corner(id: $0.id.uuidString.lowercased(), x: Double($0.x), y: Double(first.point.y), z: Double($0.z))
            }, walls: walls(constraints))
        )
    }

    func encoded() throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        let data = try encoder.encode(self)
        guard data.count <= 1024 * 1024 else { throw ScanFailure.invalid("Capture exceeds 1 [MiB].") }
        return data
    }
}

enum ScanFailure: LocalizedError {
    case invalid(String)
    var errorDescription: String? {
        switch self { case .invalid(let message): return message }
    }
}

// Pause invalidates work without changing room/session topology. Reset also advances generation.
struct CaptureEpoch {
    private(set) var generation = 0
    private(set) var revision: UInt64 = 0
    mutating func invalidate() { revision &+= 1 }
    mutating func reset() {
        generation += 1
        invalidate()
    }
    func accepts(generation: Int, revision: UInt64) -> Bool {
        self.generation == generation && self.revision == revision
    }
}

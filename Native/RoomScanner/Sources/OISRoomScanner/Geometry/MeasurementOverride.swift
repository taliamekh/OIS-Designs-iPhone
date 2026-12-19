//
//  MeasurementOverride.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, MeasurementOverride.swift, d73c8abf. See provenance.json.
import Foundation

enum MeasurementOverride {
    struct Result {
        let points: [RoomPoint2D]
        let rawClosureGapMeters: Double
        let error: String?
    }

    // Preserve measured headings. Reject incompatible constraints without spreading error.
    static func apply(to p: [RoomPoint2D], lengths: [Float], height: Float = 2.44) -> Result {
        func failed(_ message: String, gap: Double = 0) -> Result {
            Result(points: p, rawClosureGapMeters: gap, error: message)
        }
        if let error = PolygonCleaner.validationError(p, height: height) { return failed(error) }
        guard lengths.count == p.count, lengths.allSatisfy({ $0.isFinite && $0 >= 0.15 && $0 <= 43 })
        else { return failed("Wall lengths are invalid.") }
        var x = Double(p[0].x), z = Double(p[0].z)
        var walked: [RoomPoint2D] = []
        for i in p.indices {
            walked.append(RoomPoint2D(x: Float(x), z: Float(z), id: p[i].id))
            let b = p[(i + 1) % p.count]
            let dx = Double(b.x) - Double(p[i].x), dz = Double(b.z) - Double(p[i].z)
            let distance = hypot(dx, dz)
            x += dx / distance * Double(lengths[i])
            z += dz / distance * Double(lengths[i])
        }
        let gap = hypot(x - Double(p[0].x), z - Double(p[0].z))
        guard gap <= 0.00001 else { return failed("Lengths do not close. Correct the lengths or rescan.", gap: gap) }
        if let error = PolygonCleaner.validationError(walked, height: height) { return failed(error, gap: gap) }
        for i in walked.indices {
            let b = walked[(i + 1) % walked.count]
            let actual = hypot(Double(b.x) - Double(walked[i].x), Double(b.z) - Double(walked[i].z))
            guard abs(actual - Double(lengths[i])) <= 0.00001
            else { return failed("Coordinates cannot preserve these lengths. Rescan nearer the session origin.", gap: gap) }
        }
        return Result(points: walked, rawClosureGapMeters: gap, error: nil)
    }
}

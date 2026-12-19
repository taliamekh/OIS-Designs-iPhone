//
//  PloygonCleaner.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, PolygonCleaner.swift, d73c8abf. See provenance.json.
import Foundation

enum PolygonCleaner {
    struct CleanedPolygon {
        let points: [RoomPoint2D]
        let angleSumDegrees: Double
        var expectedAngleSumDegrees: Double { Double(points.count - 2) * 180 }
        var isLikelyValid: Bool { PolygonCleaner.validationError(points) == nil }
    }

    // V1 never deletes or snaps a source corner. C# owns canonical normalization.
    static func clean(points: [RoomPoint2D]) -> CleanedPolygon {
        CleanedPolygon(points: points, angleSumDegrees: interiorAngleSumDegrees(points))
    }

    static func signedArea(_ p: [RoomPoint2D]) -> Double {
        guard p.count >= 3 else { return 0 }
        let x = Double(p[0].x), z = Double(p[0].z)
        return p.indices.reduce(0) { sum, i in
            let a = p[i], b = p[(i + 1) % p.count]
            return sum + (Double(a.x) - x) * (Double(b.z) - z)
                - (Double(b.x) - x) * (Double(a.z) - z)
        } / 2
    }

    static func interiorAngleSumDegrees(_ p: [RoomPoint2D]) -> Double {
        guard p.count >= 3 else { return 0 }
        let winding = signedArea(p) >= 0 ? 1.0 : -1.0
        return p.indices.reduce(0) { sum, i in
            let a = p[(i + p.count - 1) % p.count], b = p[i], c = p[(i + 1) % p.count]
            let ux = Double(b.x - a.x), uz = Double(b.z - a.z)
            let vx = Double(c.x - b.x), vz = Double(c.z - b.z)
            return sum + 180 - winding * atan2(ux * vz - uz * vx, ux * vx + uz * vz) * 180 / .pi
        }
    }

    static func validationError(_ p: [RoomPoint2D], height: Float = 2.44) -> String? {
        guard (3...32).contains(p.count) else { return "Use 3 to 32 corners." }
        guard height.isFinite, (2.2...5).contains(height) else { return "Height must be 2.2 to 5 [m]." }
        guard p.allSatisfy({ $0.x.isFinite && $0.z.isFinite && abs($0.x) <= 10000 && abs($0.z) <= 10000 })
        else { return "Corner coordinates are invalid." }
        guard Set(p.map(\.id)).count == p.count else { return "Corner identities must be distinct." }
        let xs = p.map(\.x), zs = p.map(\.z)
        guard (0.5...30).contains(xs.max()! - xs.min()!), (0.5...30).contains(zs.max()! - zs.min()!)
        else { return "Room spans must be 0.5 to 30 [m]." }
        for i in p.indices {
            let a = p[i], b = p[(i + 1) % p.count]
            guard hypot(Double(b.x - a.x), Double(b.z - a.z)) >= 0.15 else { return "Wall is shorter than 0.15 [m]." }
            for j in p.indices where j > i {
                guard hypot(Double(p[j].x - a.x), Double(p[j].z - a.z)) > 0.00001
                else { return "Corners must be distinct." }
            }
            let c = p[(i + 2) % p.count]
            if abs(cross(a, b, c)) <= 1e-8 &&
                (Double(b.x - a.x) * Double(c.x - b.x) + Double(b.z - a.z) * Double(c.z - b.z)) <= 0 {
                return "Walls cannot backtrack."
            }
            for j in p.indices where j > i && j != (i + 1) % p.count && (j + 1) % p.count != i {
                if intersects(a, b, p[j], p[(j + 1) % p.count]) { return "Walls cannot cross or touch." }
            }
        }
        guard abs(signedArea(p)) >= 0.25 else { return "Floor area is smaller than 0.25 [mÂ²]." }
        return nil
    }

    static func cross(_ a: RoomPoint2D, _ b: RoomPoint2D, _ c: RoomPoint2D) -> Double {
        Double(b.x - a.x) * Double(c.z - a.z) - Double(b.z - a.z) * Double(c.x - a.x)
    }

    static func intersects(_ a: RoomPoint2D, _ b: RoomPoint2D, _ c: RoomPoint2D, _ d: RoomPoint2D) -> Bool {
        func on(_ a: RoomPoint2D, _ b: RoomPoint2D, _ c: RoomPoint2D) -> Bool {
            abs(cross(a, b, c)) <= 1e-8 && c.x >= min(a.x, b.x) - 1e-6 && c.x <= max(a.x, b.x) + 1e-6 &&
                c.z >= min(a.z, b.z) - 1e-6 && c.z <= max(a.z, b.z) + 1e-6
        }
        let abC = cross(a, b, c), abD = cross(a, b, d), cdA = cross(c, d, a), cdB = cross(c, d, b)
        return (abC * abD < 0 && cdA * cdB < 0) || on(a, b, c) || on(a, b, d) || on(c, d, a) || on(c, d, b)
    }
}

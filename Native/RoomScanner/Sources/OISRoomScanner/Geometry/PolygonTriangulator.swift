import Foundation

enum PolygonTriangulator {
    // Ear clipping of the actual simple boundary. No bounding rectangle fallback.
    static func indices(_ points: [RoomPoint2D]) -> [UInt32]? {
        guard PolygonCleaner.validationError(points) == nil else { return nil }
        var remaining = Array(points.indices)
        if PolygonCleaner.signedArea(points) < 0 { remaining.reverse() }
        var triangles: [UInt32] = []
        while remaining.count > 3 {
            var clipped = false
            for i in remaining.indices {
                let a = remaining[(i + remaining.count - 1) % remaining.count]
                let b = remaining[i], c = remaining[(i + 1) % remaining.count]
                guard PolygonCleaner.cross(points[a], points[b], points[c]) > 1e-8 else { continue }
                let occupied = remaining.contains { j in
                    guard j != a && j != b && j != c else { return false }
                    return PolygonCleaner.cross(points[a], points[b], points[j]) >= -1e-8 &&
                        PolygonCleaner.cross(points[b], points[c], points[j]) >= -1e-8 &&
                        PolygonCleaner.cross(points[c], points[a], points[j]) >= -1e-8
                }
                if occupied { continue }
                // X/Z CCW is -Y. Reverse triangles for an upward native floor.
                triangles += [UInt32(a), UInt32(c), UInt32(b)]
                remaining.remove(at: i)
                clipped = true
                break
            }
            guard clipped else { return nil }
        }
        triangles += [UInt32(remaining[0]), UInt32(remaining[2]), UInt32(remaining[1])]
        return triangles
    }
}

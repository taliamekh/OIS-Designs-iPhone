//
//  FloorPlanProjector.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
import Foundation

// Projection preserves all original identities and ordered interior corners.
enum FloorPlanProjector {
    static func project(taps: [RoomTap]) -> [RoomPoint2D] {
        taps.filter { $0.kind == .floorCorner }
            .sorted { $0.sequenceIndex < $1.sequenceIndex }
            .map { RoomPoint2D(x: $0.point.x, z: $0.point.z, id: $0.id) }
    }

    static func buildSegments(from points: [RoomPoint2D], wallHeight: Float) -> [WallSegment] {
        guard points.count >= 3 else { return [] }
        return points.indices.map { i in
            WallSegment(start: points[i], end: points[(i + 1) % points.count],
                        wallHeight: wallHeight, measuredLength: nil)
        }
    }
}
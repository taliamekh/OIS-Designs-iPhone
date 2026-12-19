//
//  WallSegment.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, WallSegment.swift, d73c8abf. See provenance.json.
import Foundation
import simd

struct WallSegment: Identifiable {
    var start: RoomPoint2D
    var end: RoomPoint2D
    var wallHeight: Float
    var measuredLength: Float?
    var id: String { "wall-" + start.id.uuidString.lowercased() }
    var arEstimatedLength: Float { simd_distance(start.simd, end.simd) }
    // Constraints are review inputs. Endpoints are authoritative for every output.
    var effectiveLength: Float { arEstimatedLength }
}

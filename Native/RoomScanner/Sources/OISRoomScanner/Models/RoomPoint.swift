//
//  RoomPoint.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, RoomPoint.swift, d73c8abf. See provenance.json.
import Foundation
import simd

struct RoomPoint3D: Identifiable, Equatable {
    let id: UUID
    let x: Float
    let y: Float
    let z: Float
    var simd: SIMD3<Float> { SIMD3(x, y, z) }
    init(_ v: SIMD3<Float>, id: UUID = UUID()) {
        self.id = id
        x = v.x
        y = v.y
        z = v.z
    }
}

struct RoomPoint2D: Identifiable, Equatable {
    let x: Float
    let z: Float
    let id: UUID
    var simd: SIMD2<Float> { SIMD2(x, z) }
    init(x: Float, z: Float, id: UUID = UUID()) {
        self.x = x
        self.z = z
        self.id = id
    }
}

enum TapKind { case floorCorner, ceilingCorner }

struct RoomTap: Identifiable {
    let point: RoomPoint3D
    let kind: TapKind
    let sequenceIndex: Int
    var id: UUID { point.id }
    var wallID: String { "wall-" + id.uuidString.lowercased() }
}

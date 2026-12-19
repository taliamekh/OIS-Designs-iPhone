//
//  RoomMeshBuilder.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, RoomMeshBuilder.swift, d73c8abf. See provenance.json.
#if canImport(RealityKit) && canImport(UIKit)
import RealityKit
import UIKit
import simd

enum RoomMeshBuilder {
    struct BuiltRoom {
        let floor: ModelEntity
        let walls: [Entity]
    }
    static func build(segments: [WallSegment]) -> BuiltRoom? {
        let points = segments.map(\.start)
        guard let first = segments.first,
              PolygonCleaner.validationError(points, height: first.wallHeight) == nil,
              segments.indices.allSatisfy({ segments[$0].end == segments[($0 + 1) % segments.count].start &&
                  segments[$0].wallHeight == first.wallHeight }),
              let indices = PolygonTriangulator.indices(points) else { return nil }
        var descriptor = MeshDescriptor(name: "OIS captured boundary")
        descriptor.positions = MeshBuffers.Positions(points.map { SIMD3<Float>($0.x, 0, $0.z) })
        descriptor.normals = MeshBuffers.Normals(points.map { _ in SIMD3<Float>(0, 1, 0) })
        descriptor.primitives = .triangles(indices)
        guard let mesh = try? MeshResource.generate(from: [descriptor]) else { return nil }
        let floor = ModelEntity(mesh: mesh, materials: [SimpleMaterial(color: ScenePalette.floor, isMetallic: false)])
        let walls: [Entity] = segments.map { segment in
            // One endpoint-derived length for panels, labels and export.
            let panel = ModelEntity(mesh: .generateBox(width: segment.effectiveLength, height: segment.wallHeight, depth: 0.12),
                materials: [SimpleMaterial(color: ScenePalette.wall, isMetallic: false)])
            panel.position = SIMD3<Float>((segment.start.x + segment.end.x) / 2, segment.wallHeight / 2,
                                         (segment.start.z + segment.end.z) / 2)
            let angle = atan2(segment.end.z - segment.start.z, segment.end.x - segment.start.x)
            panel.orientation = simd_quatf(angle: -angle, axis: [0, 1, 0])
            return panel
        }
        return BuiltRoom(floor: floor, walls: walls)
    }
}
#endif

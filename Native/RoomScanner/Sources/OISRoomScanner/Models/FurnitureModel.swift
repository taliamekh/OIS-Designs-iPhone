//
//  FurnitureModel.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-10-28.
//
import Foundation
import simd

/// The default furniture you can drop into a room. Dimensions are in
/// meters and kept to half-meter steps on purpose, it's an MVP, so
/// "about the size of a sofa" is good enough for now.
enum FurnitureType: String, CaseIterable, Identifiable {
    case table
    case sofa
    case tv
    case bookshelf
    case roundTable

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .table: return "Rectangle Table"
        case .sofa: return "Simple Sofa"
        case .tv: return "TV"
        case .bookshelf: return "Bookshelf"
        case .roundTable: return "Round Table"

        }
    }

    /// Short label drawn on top of the piece in the 2D plan.
    var shortName: String {
        switch self {
        case .table: return "Table"
        case .sofa: return "Sofa"
        case .tv: return "TV"
        case .bookshelf: return "Shelf"
        case .roundTable: return "Round"

        }
    }

    /// How the piece is named mid-sentence in guidance text ("That's the sofa…").
    var spokenName: String {
        switch self {
        case .table: return "table"
        case .sofa: return "sofa"
        case .tv: return "TV"
        case .bookshelf: return "bookshelf"
        case .roundTable: return "round table"
        }
    }

    var systemImage: String {
        switch self {
        case .table: return "table.furniture"
        case .sofa: return "sofa.fill"
        case .tv: return "tv"
        case .bookshelf: return "books.vertical.fill"
        case .roundTable: return "circle"
        }
    }

    /// L: the long side.
    var length: Float {
        switch self {
        case .table: return 1.5
        case .sofa: return 2.0
        case .tv: return 1.5
        case .bookshelf: return 1.0
        case .roundTable: return 1.0
        }
    }

    /// W: how deep it is front to back.
    var width: Float {
        switch self {
        case .table: return 1.0
        case .sofa: return 1.0
        case .tv: return 0.5
        case .bookshelf: return 0.5
        case .roundTable: return 1.0
        }
    }

    /// H: how tall it stands, only matters for the 3D render.
    var height: Float {
        switch self {
        case .table: return 1.0
        case .sofa: return 1.0
        case .tv: return 1.0
        case .bookshelf: return 2.0
        case .roundTable: return 1.0
        }
    }
    /// Round pieces draw as circles. Their fit check still
    /// uses the square around the circle.
    var isRound: Bool {
        self == .roundTable
    }

    var dimensionsText: String {
        isRound
            ? String(format: "Ø %.1f × %.1f m", length, height)
            : String(format: "%.1f × %.1f × %.1f m", length, width, height)

    }
}

/// One piece of furniture sitting in the room, in the same floor-plan
/// coordinates (meters, x/z) as the walls, so it's to scale automatically.
struct PlacedFurniture: Identifiable {
    let id: UUID
    let type: FurnitureType
    var center: RoomPoint2D
    /// Direction the long side points, in radians, same convention as the
    /// wall headings (atan2 of z over x). Always the room's heading or 90° off it.
    var heading: Float

    init(type: FurnitureType, center: RoomPoint2D, heading: Float, id: UUID = UUID()) {
        self.id = id
        self.type = type
        self.center = center
        self.heading = heading
    }

    var halfLength: Float { type.length / 2 }
    var halfWidth: Float { type.width / 2 }

    /// Unit vector along the long side.
    var lengthAxis: SIMD2<Float> { SIMD2(cos(heading), sin(heading)) }
    /// Unit vector along the short side.
    var widthAxis: SIMD2<Float> { SIMD2(-sin(heading), cos(heading)) }

    /// The 4 footprint corners, in order around the piece.
    var corners: [RoomPoint2D] {
        footprint(inset: 0)
    }

    /// Footprint corners pulled in by `inset` meters on every side.
    func footprint(inset: Float) -> [RoomPoint2D] {
        let c = center.simd
        let l = lengthAxis * (halfLength - inset)
        let w = widthAxis * (halfWidth - inset)
        return [c - l - w, c + l - w, c + l + w, c - l + w].map { RoomPoint2D(x: $0.x, z: $0.y) }
    }

    /// Same piece turned 90°. Keeps the id so a moved piece is still "the same" sofa.
    func rotated() -> PlacedFurniture {
        PlacedFurniture(type: type, center: center, heading: heading + .pi / 2, id: id)
    }
}

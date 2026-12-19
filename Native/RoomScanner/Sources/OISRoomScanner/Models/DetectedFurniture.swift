//
//  DetectedFurniture.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-10-29.
//
import Foundation

/// A piece of furniture the model spotted during the scan. One of these is
/// many single-frame detections merged together, so a sofa seen in 20
/// frames is still just one sofa.
struct DetectedFurniture: Identifiable {
    let id: UUID
    let type: FurnitureType
    /// Estimated center on the floor, in raw AR world x/z (same space as the corner taps).
    let position: RoomPoint2D
    /// How many detections got merged into this one, more = more trustworthy.
    let sightings: Int
    /// Best confidence the model gave it across all those sightings.
    let confidence: Float

    init(type: FurnitureType, position: RoomPoint2D, sightings: Int, confidence: Float, id: UUID = UUID()) {
        self.type = type
        self.position = position
        self.sightings = sightings
        self.confidence = confidence
        self.id = id
    }
}

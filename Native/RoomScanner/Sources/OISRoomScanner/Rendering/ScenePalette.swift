#if canImport(UIKit)
//
//  ScenePalette.swift
//  Room Scanner OIS Designs
//
//  Created by Ausaf Munawar on 2026-11-04.
//

import UIKit

/// Every colour the 3D view uses, in one place.
/// We can adjust the room's appearance here instead of
/// changing colours throughout the mesh builders.
enum ScenePalette {

    // MARK: - Room

    /// Warm light wood flooring.
    static let floor = UIColor(
        red: 0.78, green: 0.66, blue: 0.52, alpha: 1
    )

    /// Soft off-white walls with some transparency.
    static let wall = UIColor(
        red: 0.95, green: 0.94, blue: 0.91, alpha: 0.55
    )

    /// Subtle trim that makes wall edges easier to see.
    static let wallTrim = UIColor(
        red: 0.62, green: 0.60, blue: 0.56, alpha: 1
    )

    // MARK: - Scene

    /// Soft blue-grey background.
    static let background = UIColor(
        red: 0.90, green: 0.92, blue: 0.95, alpha: 1
    )

    // MARK: - Furniture

    /// Each furniture type gets its own 3D colour.
    static func furniture(_ type: FurnitureType) -> UIColor {
        switch type {
        case .table, .roundTable:
            return UIColor(
                red: 0.55, green: 0.38, blue: 0.25, alpha: 1
            )

        case .sofa:
            return UIColor(
                red: 0.36, green: 0.47, blue: 0.58, alpha: 1
            )

        case .tv:
            return UIColor(
                red: 0.13, green: 0.14, blue: 0.16, alpha: 1
            )

        case .bookshelf:
            return UIColor(
                red: 0.85, green: 0.80, blue: 0.70, alpha: 1
            )
        }
    }
}

#endif

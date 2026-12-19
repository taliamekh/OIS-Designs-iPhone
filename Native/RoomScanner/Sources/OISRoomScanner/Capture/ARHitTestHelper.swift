//
//  ARHitTestHelper.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-07-30.
//
// Adapted from OIS Designs, ARHitTestHelper.swift, d73c8abf. See provenance.json.
#if canImport(ARKit) && canImport(UIKit)
import ARKit
import UIKit
import simd

enum ARHitTestHelper {
    struct Hit {
        let point: SIMD3<Float>
        let source: String
    }
    // The ray is derived from this ARFrame, never from a later ARView camera pose.
    static func hit(frame: ARFrame, sensorPoint: CGPoint, session: ARSession) -> Hit? {
        for (target, source) in [(ARRaycastQuery.Target.existingPlaneGeometry, "existingPlane"),
                                 (.estimatedPlane, "estimatedPlane")] {
            let query = frame.raycastQuery(from: sensorPoint, allowing: target, alignment: .horizontal)
            if let result = session.raycast(query).first {
                let v = result.worldTransform.columns.3
                let point = SIMD3<Float>(v.x, v.y, v.z)
                if point.x.isFinite && point.y.isFinite && point.z.isFinite {
                    return Hit(point: point, source: source)
                }
            }
        }
        return nil
    }
}
#endif

import Foundation
import simd

enum CaptureOrientation: String, CaseIterable {
    case portrait, portraitUpsideDown, landscapeLeft, landscapeRight

    func sensorPoint(_ p: SIMD2<Float>) -> SIMD2<Float> {
        switch self {
        case .portrait: return SIMD2(p.y, 1 - p.x)
        case .portraitUpsideDown: return SIMD2(1 - p.y, p.x)
        case .landscapeRight: return SIMD2(1 - p.x, 1 - p.y)
        case .landscapeLeft: return p
        }
    }
}

enum FrameProjection {
    static func floorPoint(sensor: SIMD2<Float>, imageSize: SIMD2<Float>,
                           intrinsics: simd_float3x3, cameraToWorld: simd_float4x4, floorY: Float) -> SIMD3<Float>? {
        let k = intrinsics
        guard imageSize.x > 0, imageSize.y > 0, k.columns.0.x > 0, k.columns.1.y > 0 else { return nil }
        let cameraRay = SIMD3<Float>((sensor.x * imageSize.x - k.columns.2.x) / k.columns.0.x,
                                    -(sensor.y * imageSize.y - k.columns.2.y) / k.columns.1.y, -1)
        let world = cameraToWorld * SIMD4<Float>(cameraRay.x, cameraRay.y, cameraRay.z, 0)
        let v = cameraToWorld.columns.3
        let origin = SIMD3<Float>(v.x, v.y, v.z)
        let ray = SIMD3<Float>(world.x, world.y, world.z)
        guard abs(ray.y) > 0.00001 else { return nil }
        let t = (floorY - origin.y) / ray.y
        guard t.isFinite, t > 0, t * simd_length(ray) <= 30 else { return nil }
        let hit = origin + ray * t
        return hit.x.isFinite && hit.y.isFinite && hit.z.isFinite ? hit : nil
    }
}

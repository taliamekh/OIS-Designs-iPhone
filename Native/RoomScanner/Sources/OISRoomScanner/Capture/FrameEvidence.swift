#if canImport(ARKit) && canImport(UIKit)
import ARKit
import UIKit
import CoreImage
import ImageIO
import simd

struct FrameEvidence {
    let frame: ARFrame
    let orientation: UIInterfaceOrientation
    let viewport: CGSize
    let generation: Int
    let epoch: UInt64
    let display: CGAffineTransform

    init(frame: ARFrame, orientation: UIInterfaceOrientation, viewport: CGSize, generation: Int, epoch: UInt64) {
        self.frame = frame
        self.orientation = orientation
        self.viewport = viewport
        self.generation = generation
        self.epoch = epoch
        display = frame.displayTransform(for: orientation, viewportSize: viewport)
    }

    var visionOrientation: CGImagePropertyOrientation {
        switch orientation {
        case .portrait: return .right
        case .portraitUpsideDown: return .left
        case .landscapeLeft: return .up
        case .landscapeRight: return .down
        default: return .right
        }
    }

    var orientationName: String {
        switch orientation {
        case .portraitUpsideDown: return "portraitUpsideDown"
        case .landscapeLeft: return "landscapeLeft"
        case .landscapeRight: return "landscapeRight"
        default: return "portrait"
        }
    }

    var tracking: String {
        switch frame.camera.trackingState {
        case .normal: return "normal"
        case .limited: return "limited"
        case .notAvailable: return "unavailable"
        }
    }

    // Vision boxes are top-left normalized coordinates in the oriented image.
    // Undo that orientation before applying ARKit's captured-frame display transform.
    func sensorPoint(_ p: CGPoint) -> CGPoint {
        let basis = CaptureOrientation(rawValue: orientationName) ?? .portrait
        let mapped = basis.sensorPoint(SIMD2(Float(p.x), Float(p.y)))
        return CGPoint(x: CGFloat(mapped.x), y: CGFloat(mapped.y))
    }

    func viewRect(_ box: CGRect) -> CGRect {
        let corners = [CGPoint(x: box.minX, y: box.minY), CGPoint(x: box.maxX, y: box.minY),
                       CGPoint(x: box.maxX, y: box.maxY), CGPoint(x: box.minX, y: box.maxY)]
            .map { sensorPoint($0).applying(display) }
        let xs = corners.map(\.x), ys = corners.map(\.y)
        return CGRect(x: xs.min()! * viewport.width, y: ys.min()! * viewport.height,
                      width: (xs.max()! - xs.min()!) * viewport.width,
                      height: (ys.max()! - ys.min()!) * viewport.height)
    }

    // Image-space ray in the capture camera basis. Never use the current camera pose for old inference.
    func floorPoint(sensor p: CGPoint, floorY: Float) -> SIMD3<Float>? {
        let image = frame.camera.imageResolution
        return FrameProjection.floorPoint(sensor: SIMD2(Float(p.x), Float(p.y)),
            imageSize: SIMD2(Float(image.width), Float(image.height)), intrinsics: frame.camera.intrinsics,
            cameraToWorld: frame.camera.transform, floorY: floorY)
    }

    func payload(jpeg: Data? = nil) -> [String: Any] {
        func matrix(_ m: simd_float4x4) -> [Float] {
            [m.columns.0, m.columns.1, m.columns.2, m.columns.3].flatMap { [$0.x, $0.y, $0.z, $0.w] }
        }
        let k = frame.camera.intrinsics
        var result: [String: Any] = [
            "cameraTransform": matrix(frame.camera.transform),
            "intrinsics": [k.columns.0, k.columns.1, k.columns.2].flatMap { [$0.x, $0.y, $0.z] },
            "displayTransform": [display.a, display.b, 0, display.c, display.d, 0, display.tx, display.ty, 1],
            "tracking": tracking, "orientation": orientationName,
            "imageWidth": Int(frame.camera.imageResolution.width), "imageHeight": Int(frame.camera.imageResolution.height),
            "viewportWidth": max(1, Int(viewport.width.rounded())), "viewportHeight": max(1, Int(viewport.height.rounded()))
        ]
        if let jpeg {
            result["jpegBase64"] = jpeg.base64EncodedString()
            result["previewOrientation"] = "upright"
        }
        return result
    }

    func previewJPEG(context: CIContext) -> Data? {
        let upright = CIImage(cvPixelBuffer: frame.capturedImage).oriented(visionOrientation)
        let scale = min(1, 640 / max(upright.extent.width, upright.extent.height))
        let scaled = upright.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        guard let cg = context.createCGImage(scaled, from: scaled.extent),
              let bytes = UIImage(cgImage: cg).jpegData(compressionQuality: 0.55),
              bytes.count <= 512 * 1024 else { return nil }
        return bytes
    }
}
#endif

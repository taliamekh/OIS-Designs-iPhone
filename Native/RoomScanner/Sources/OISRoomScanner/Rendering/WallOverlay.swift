#if canImport(ARKit) && canImport(RealityKit) && canImport(UIKit)
import ARKit
import RealityKit
import UIKit
import simd

/// Geometry stays in trace space. Only the shared parent follows the room reference.
/// The camera and any subsequently refined plane anchors never parent the trace.
@MainActor
final class WallOverlay {
    private weak var view: ARView?
    private let root = AnchorEntity(world: matrix_identity_float4x4)
    private let origin = Entity()
    private let unitBox = MeshResource.generateBox(size: 1)
    private lazy var floorGuide = makeFloorGuide()
    private lazy var topGuide: ModelEntity? = {
        guard let floorGuide else { return nil }
        let copy = floorGuide.clone(recursive: false)
        copy.orientation = simd_quatf(angle: .pi, axis: SIMD3<Float>(1, 0, 0))
        origin.addChild(copy)
        return copy
    }()
    private var floorGuideLight: Bool?
    private var floorTexture: TextureResource?
    private var lightInk = false

    private enum Ink {
        case edge, active, snap, wall, stretching, closing

        func material(light: Bool) -> UnlitMaterial {
            var result = UnlitMaterial()
            let color: UIColor
            switch self {
            case .edge:
                color = light ? .white : UIColor(red: 0.04, green: 0.21, blue: 0.34, alpha: 1)
            case .active:
                color = light ? .cyan : UIColor(red: 0, green: 0.40, blue: 0.87, alpha: 1)
            case .snap:
                color = light ? .green : UIColor(red: 0, green: 0.58, blue: 0.29, alpha: 1)
            case .wall:
                color = UIColor(red: 0.35, green: 0.80, blue: 1, alpha: 1)
                result.blending = .transparent(opacity: 0.17)
            case .stretching:
                color = UIColor(red: 0.12, green: 0.67, blue: 1, alpha: 1)
                result.blending = .transparent(opacity: 0.26)
            case .closing:
                color = UIColor(red: 0.18, green: 1, blue: 0.62, alpha: 1)
                result.blending = .transparent(opacity: 0.28)
            }
            result.color = .init(tint: color)
            return result
        }
    }

    private struct Part {
        let entity: ModelEntity
        var ink: Ink
        var pose: Transform
    }
    private var parts: [Part] = []
    private var used = 0
    private var refreshInk = false
    private let up = SIMD3<Float>(0, 1, 0)

    init(view: ARView) {
        self.view = view
        root.addChild(origin)
    }

    func setVisible(_ visible: Bool) {
        origin.isEnabled = visible
    }

    func clear() {
        root.scene?.removeAnchor(root)
        topGuide?.isEnabled = false
        floorGuide?.isEnabled = false
        for part in parts { part.entity.removeFromParent() }
        parts.removeAll()
        used = 0
    }

    func update(worldFromTrace: simd_float4x4, points: [SIMD3<Float>], height: Float?, preview: SIMD3<Float>?,
                snapped: Bool, closed: Bool, moving: Int?, editingHeight: Bool = false) {
        precondition(Thread.isMainThread)
        guard let view else { return }
        if root.scene == nil { view.scene.addAnchor(root) }
        origin.setTransformMatrix(worldFromTrace, relativeTo: nil)
        topGuide?.isEnabled = false
        let previous = used
        used = 0
        defer {
            if used < previous {
                for index in used..<previous { parts[index].entity.isEnabled = false }
            }
        }

        // Hysteresis avoids flashing between light and dark guides as the phone turns.
        let intensity = view.session.currentFrame?.lightEstimate?.ambientIntensity ?? 1000
        let light = intensity < (lightInk ? 850 : 600)
        refreshInk = light != lightInk
        lightInk = light

        guard let first = points.first else {
            if let preview { grid(at: preview) }
            else { floorGuide?.isEnabled = false }
            return
        }
        guard let height else {
            grid(at: first)
            // Leave the aiming axis visible even when the base leaves the screen
            // or the user strays sideways while looking up. Never export this line.
            box(first + up * 2.5, [0.008, 5, 0.008], .edge)
            if let top = preview, top.y > first.y {
                post(at: first, height: top.y - first.y, ink: .active)
                ceilingGrid(at: SIMD3(first.x, top.y, first.z))
            }
            return
        }
        floorGuide?.isEnabled = false
        guard height.isFinite, height > 0 else { return }

        // During a drag, replace just one base for this frame. Its neighbours
        // share that exact position, and committed points stay untouched.
        var bases = points
        if let moving, bases.indices.contains(moving), let preview {
            bases[moving] = preview
        }
        let closing = snapped && !closed && moving == nil && !editingHeight && bases.count >= 3
        for i in bases.indices {
            let ink: Ink = i == moving ? .active : (closing && i == 0 ? .snap : .edge)
            post(at: bases[i], height: height, ink: ink)
            let next = (i + 1) % bases.count
            if next != 0 || closed {
                let active = i == moving || next == moving
                wall(from: bases[i], to: bases[next], height: height, ink: active ? .active : .edge)
            }
        }
        if let focus = editingHeight ? first : preview {
            grid(at: focus)
            ceilingGrid(at: focus + up * height)
        }
        if !editingHeight, !closed, moving == nil, let last = bases.last {
            if closing {
                wall(from: last, to: first, height: height, ink: .snap)
            } else if let preview {
                post(at: preview, height: height, ink: .active)
                wall(from: last, to: preview, height: height, ink: .active)
            }
        }
    }

    // One transparent plane for the entire floor grid. Bake the radial mask
    // once, leaving open cells, a clear reticle centre and no square border.
    private func makeFloorGuide() -> ModelEntity? {
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        format.opaque = false
        let renderer = UIGraphicsImageRenderer(size: CGSize(width: 512, height: 512), format: format)
        let image = renderer.image { context in
            let cg = context.cgContext
            let center = CGPoint(x: 256, y: 256)
            cg.setStrokeColor(UIColor.white.cgColor)
            cg.setLineWidth(3)
            for i in -4...4 {
                let offset = CGFloat(256 + i * 52)
                cg.move(to: CGPoint(x: offset, y: 0))
                cg.addLine(to: CGPoint(x: offset, y: 512))
                cg.move(to: CGPoint(x: 0, y: offset))
                cg.addLine(to: CGPoint(x: 512, y: offset))
            }
            cg.strokePath()
            let colors = [UIColor.white.cgColor, UIColor.white.withAlphaComponent(0.8).cgColor,
                          UIColor.white.withAlphaComponent(0).cgColor] as CFArray
            if let fade = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(),
                                     colors: colors, locations: [0, 0.45, 1]) {
                cg.setBlendMode(.destinationIn)
                cg.drawRadialGradient(fade, startCenter: center, startRadius: 0,
                                      endCenter: center, endRadius: 250, options: .drawsAfterEndLocation)
            }
            let ring = CGRect(x: 225, y: 225, width: 62, height: 62)
            cg.setBlendMode(.clear)
            cg.fillEllipse(in: ring)
            cg.setBlendMode(.normal)
            cg.setLineWidth(5)
            cg.strokeEllipse(in: ring)
        }
        guard let pixels = image.cgImage,
              let texture = try? TextureResource.generate(from: pixels, options: .init(semantic: .color))
        else { return nil }
        floorTexture = texture
        let entity = ModelEntity(mesh: .generatePlane(width: 0.6, depth: 0.6), materials: [])
        origin.addChild(entity)
        return entity
    }

    private func grid(at point: SIMD3<Float>) {
        guard let floorGuide, let floorTexture else {
            box(point, [0.02, 0.02, 0.02], .active)
            return
        }
        if floorGuideLight != lightInk {
            var material = Ink.active.material(light: lightInk)
            material.color.texture = .init(floorTexture)
            if #available(iOS 18.0, *) {
                material.faceCulling = .none
            }
            material.blending = .transparent(opacity: 0.76)
            floorGuide.model?.materials = [material]
            topGuide?.model?.materials = [material]
            floorGuideLight = lightInk
        }
        floorGuide.position = point
        floorGuide.isEnabled = true
    }

    private func ceilingGrid(at point: SIMD3<Float>) {
        topGuide?.position = point
        topGuide?.isEnabled = true
    }

    private func post(at base: SIMD3<Float>, height: Float, ink: Ink) {
        let width: Float = ink == .edge ? 0.014 : (ink == .snap ? 0.034 : 0.021)
        box(base + up * (height * 0.5), [width, height, width], ink)
    }

    private func wall(from a: SIMD3<Float>, to b: SIMD3<Float>, height: Float, ink: Ink) {
        let length = hypot(b.x - a.x, b.z - a.z)
        guard length > 0.001 else { return }
        let center = (a + b) * 0.5
        let yaw = simd_quatf(angle: -atan2(b.z - a.z, b.x - a.x), axis: up)
        let fill: Ink = ink == .edge ? .wall : (ink == .snap ? .closing : .stretching)
        // A thin box shows a front face from either side, including on iOS 17.
        box(center + up * (height * 0.5), [length, height, 0.002], fill, yaw)
        let width: Float = ink == .edge ? 0.009 : 0.015
        box(center, [length, width, width], ink, yaw)
        box(center + up * height, [length, width, width], ink, yaw)
    }

    // Reuse one mesh and a bounded pool. An unchanged placed wall needs no
    // scene writes when only the phone or the next preview moves.
    private func box(_ center: SIMD3<Float>, _ size: SIMD3<Float>, _ ink: Ink,
                     _ rotation: simd_quatf = simd_quatf(real: 1, imag: .zero)) {
        let pose = Transform(scale: size, rotation: rotation, translation: center)
        defer { used += 1 }
        if used == parts.count {
            let entity = ModelEntity(mesh: unitBox, materials: [ink.material(light: lightInk)])
            entity.transform = pose
            origin.addChild(entity)
            parts.append(Part(entity: entity, ink: ink, pose: pose))
            return
        }
        let entity = parts[used].entity
        if parts[used].ink != ink || refreshInk || !entity.isEnabled {
            entity.model?.materials = [ink.material(light: lightInk)]
            parts[used].ink = ink
        }
        if parts[used].pose != pose {
            entity.transform = pose
            parts[used].pose = pose
        }
        if !entity.isEnabled { entity.isEnabled = true }
    }
}
#endif

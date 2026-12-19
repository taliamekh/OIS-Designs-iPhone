#if canImport(ARKit) && canImport(UIKit)
import SwiftUI
import Combine
import UIKit
import RealityKit
import ARKit

// ObjC surface consumed by OISScanBridge.mm. Presenting is the explicit camera action.
@objc(OISScanHostFactory)
@MainActor
public final class OISScanHostFactory: NSObject {
    @objc(makeControllerWithResult:error:)
    public static func makeController(result: @escaping (String) -> Void,
                                      error: @escaping (String) -> Void) -> UIViewController {
        make(pair: nil, result: result, error: error)
    }

    public static func makeDevelopmentController(host: String, port: UInt16, token: String,
        result: @escaping (String) -> Void, error: @escaping (String) -> Void) -> UIViewController {
        make(pair: (host, port, token), result: result, error: error)
    }

    private static func make(pair: (String, UInt16, String)?, result: @escaping (String) -> Void,
                             error: @escaping (String) -> Void) -> UIViewController {
        let coordinator = RoomCaptureCoordinator(pair: pair)
        coordinator.onResult = result
        coordinator.onError = error
        return ScanHostingController(rootView: ScanCaptureScreen(coordinator: coordinator), coordinator: coordinator)
    }

    @objc public static func isSupported() -> Bool { RoomCaptureCoordinator.supported }
    @objc(stopController:)
    public static func stopController(_ controller: UIViewController) {
        (controller as? ScanHostingController)?.coordinator.stop()
    }
}

private final class ScanHostingController: UIHostingController<ScanCaptureScreen> {
    let coordinator: RoomCaptureCoordinator
    init(rootView: ScanCaptureScreen, coordinator: RoomCaptureCoordinator) {
        self.coordinator = coordinator
        super.init(rootView: rootView)
        modalPresentationStyle = .fullScreen
        isModalInPresentation = true
    }
    @MainActor required dynamic init?(coder aDecoder: NSCoder) { fatalError("Use factory.") }
    override func viewDidDisappear(_ animated: Bool) {
        super.viewDidDisappear(animated)
        coordinator.stop()
    }
}

private struct CameraSurface: UIViewRepresentable {
    let coordinator: RoomCaptureCoordinator
    let ready: Bool
    var snapped = false
    var showReticle = true
    final class ReticleState {
        let image = UIImageView(image: UIImage(systemName: "plus",
            withConfiguration: UIImage.SymbolConfiguration(pointSize: 32)))
    }
    func makeCoordinator() -> ReticleState { ReticleState() }
    func makeUIView(context: Context) -> ARView {
        let view = ARView(frame: .zero, cameraMode: .ar, automaticallyConfigureSession: false)
        let reticle = context.coordinator.image
        reticle.isHidden = !showReticle
        reticle.translatesAutoresizingMaskIntoConstraints = false
        reticle.isUserInteractionEnabled = false
        reticle.tintColor = .white
        view.addSubview(reticle)
        NSLayoutConstraint.activate([
            reticle.centerXAnchor.constraint(equalTo: view.centerXAnchor),
            reticle.centerYAnchor.constraint(equalTo: view.centerYAnchor)
        ])
        coordinator.attach(view)
        return view
    }
    func updateUIView(_ view: ARView, context: Context) {
        context.coordinator.image.isHidden = !showReticle
        context.coordinator.image.tintColor = snapped ? .systemYellow : (ready ? .systemGreen : .white)
    }
}

private struct ScanCaptureScreen: View {
    @ObservedObject var coordinator: RoomCaptureCoordinator
    @Environment(\.dismiss) private var dismiss
    @State private var reviewing = false

    var body: some View {
        NavigationStack {
            Group {
                if let walls = coordinator.walls {
                    WallCaptureScreen(coordinator: coordinator, walls: walls)
                } else {
                    pairedCapture
                }
            }
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") {
                        coordinator.cancel()
                        dismiss()
                    }
                }
            }
            .onReceive(NotificationCenter.default.publisher(for: UIApplication.didEnterBackgroundNotification)) { _ in
                coordinator.pause()
            }
        }
    }

    private var pairedCapture: some View {
        ZStack {
            CameraSurface(coordinator: coordinator, ready: coordinator.isReticleReady).ignoresSafeArea()
            VStack {
                Text(coordinator.guidance)
                    .padding(10)
                    .background(.regularMaterial, in: Capsule())
                Spacer()
                HStack(spacing: 20) {
                    Button("Reset") { coordinator.reset() }.disabled(coordinator.paused)
                    Button {
                        coordinator.placeCorner()
                    } label: {
                        Image(systemName: "plus.circle.fill").font(.largeTitle)
                    }
                    .disabled(!coordinator.isReticleReady || coordinator.paused)
                    Button("Review") {
                        coordinator.pause()
                        reviewing = true
                    }.disabled(coordinator.taps.count < 3 || coordinator.paused)
                    if coordinator.paused { Button("Resume") { coordinator.resume() } }
                }
                .padding()
                .background(.regularMaterial, in: Capsule())
            }
            .padding()
            if reviewing {
                ScanReviewScreen(coordinator: coordinator, onBack: {
                    reviewing = false
                    coordinator.resume()
                })
                .background(.background)
            }
        }
    }
}

private struct ElevationSlider: View {
    @ObservedObject var walls: WallCaptureSession
    @State private var travel: CGFloat = 0
    @GestureState private var touching = false
    @State private var tick = Timer.publish(every: 1.0 / 30, on: .main, in: .common).autoconnect()

    var body: some View {
        ZStack {
            Capsule().fill(Color.secondary.opacity(0.45)).frame(width: 4, height: 144)
            Circle().fill(.white).frame(width: 28, height: 28).shadow(radius: 2).offset(y: travel)
        }
        .frame(width: 44, height: 160).contentShape(Rectangle())
        .gesture(DragGesture(minimumDistance: 0)
            .updating($touching) { _, active, _ in active = true }
            .onChanged { value in
                // A press directly on either end also starts continuous travel.
                let start = value.startLocation.y - 80
                let bias: CGFloat = abs(start) >= 65 ? (start < 0 ? -66 : 66) : 0
                let y = max(-66, min(66, bias + value.translation.height))
                let previous = walls.levelingFloor ? travel : bias
                walls.levelingFloor = true
                walls.adjustFloor(walls.floorOffset + Float(previous - y) / 200)
                travel = y
            }.onEnded { _ in release() })
        .onChange(of: touching) { _, active in if !active { release() } }
        .onReceive(tick) { _ in
            if touching && walls.levelingFloor && abs(travel) >= 65 {
                walls.adjustFloor(walls.floorOffset + (travel < 0 ? 0.012 : -0.012))
            }
        }
        .onDisappear { release() }
        .accessibilityElement().accessibilityLabel("Floor elevation")
        .accessibilityValue(String(format: "%.0f cm", walls.floorOffset * 100))
        .accessibilityAdjustableAction { direction in
            walls.adjustFloor(walls.floorOffset + (direction == .increment ? 0.01 : -0.01))
        }
    }

    private func release() {
        travel = 0
        walls.levelingFloor = false
    }
}

private struct WallCaptureScreen: View {
    @ObservedObject var coordinator: RoomCaptureCoordinator
    @ObservedObject var walls: WallCaptureSession
    @State private var replayRequested = false
    @State private var incomplete = false
    @State private var resetRequested = false
    @State private var exportError: String?

    var body: some View {
        ZStack {
            CameraSurface(coordinator: coordinator, ready: walls.ready, snapped: walls.snapped,
                          showReticle: walls.showReticle)
                .ignoresSafeArea()
            if walls.trace.taps.isEmpty && !coordinator.paused {
                VStack(spacing: 6) {
                    Image(systemName: "chevron.up")
                    ElevationSlider(walls: walls)
                    Image(systemName: "chevron.down")
                }
                .padding(.vertical, 12)
                .background(.regularMaterial, in: Capsule())
                .frame(maxWidth: .infinity, alignment: .trailing)
                .padding(.trailing, 12)
            }
            VStack {
                if let warning = coordinator.paused ? "Capture paused." : walls.warning {
                    Text(warning)
                        .font(.subheadline.weight(.medium))
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16).padding(.vertical, 10)
                        .foregroundStyle(.white)
                        .background(Color.black.opacity(0.62), in: RoundedRectangle(cornerRadius: 18))
                        .allowsHitTesting(false)
                } else if let instruction = walls.instruction {
                    Text(instruction)
                        .font(.subheadline.weight(.medium))
                        .foregroundStyle(.white)
                        .multilineTextAlignment(.center)
                        .padding(.horizontal, 16).padding(.vertical, 10)
                        .background(Color.black.opacity(0.62), in: RoundedRectangle(cornerRadius: 18))
                        .allowsHitTesting(false)
                        .onAppear { walls.guideAppeared() }
                }
                Spacer()
                if coordinator.paused {
                    Button("Resume") { coordinator.resume() }
                        .buttonStyle(.borderedProminent)
                } else {
                    controls
                }
            }
            .padding(.horizontal, 12).padding(.vertical, 10)
        }
        .toolbar {
            ToolbarItemGroup(placement: .topBarTrailing) {
                Button { replayRequested = true } label: {
                    Image(systemName: "info.circle")
                }
                .accessibilityLabel("Replay scan guide")
                Button("Done") {
                    guard walls.canFinish else { incomplete = true; return }
                    do { try coordinator.finishRoom() }
                    catch { exportError = error.localizedDescription }
                }
                .disabled(coordinator.paused || walls.isEditing)
            }
        }
        .alert("Watch the guide again?", isPresented: $replayRequested) {
            Button("No", role: .cancel) {}
            Button("Yes") { walls.replayGuide() }
        }
        .alert("Room incomplete", isPresented: $incomplete) {
            Button("OK", role: .cancel) {}
        } message: {
            Text("Please make sure you have designed a closed space.")
        }
        .alert("Unable to finish", isPresented: Binding(
            get: { exportError != nil }, set: { if !$0 { exportError = nil } }
        )) { Button("OK", role: .cancel) {} } message: {
            Text(exportError ?? "")
        }
        .confirmationDialog("Restart this scan?", isPresented: $resetRequested, titleVisibility: .visible) {
            Button("Restart", role: .destructive) { coordinator.reset() }
            Button("Cancel", role: .cancel) {}
        }
    }

    private var controls: some View {
        HStack(spacing: 4) {
            Button { walls.undo() } label: {
                Image(systemName: "arrow.uturn.backward").frame(width: 44, height: 44)
            }.disabled(!walls.trace.canUndo || walls.isEditing).accessibilityLabel("Undo")
            Button { walls.redo() } label: {
                Image(systemName: "arrow.uturn.forward").frame(width: 44, height: 44)
            }.disabled(!walls.trace.canRedo || walls.isEditing).accessibilityLabel("Redo")
            Button { walls.place() } label: {
                Image(systemName: walls.snapped || walls.isEditing || walls.trace.closed
                      ? "checkmark.circle.fill" : "plus.circle.fill")
                    .font(.system(size: 48))
                    .foregroundStyle(walls.snapped ? Color.yellow : (walls.ready ? Color.green : Color.secondary))
                    .frame(width: 60, height: 58)
            }
            .disabled(walls.trace.closed && !walls.isEditing)
            .accessibilityLabel(walls.snapped ? "Close room" : "Place point")
            if walls.isEditing {
                Button("Cancel") { walls.cancelEdit() }.frame(minWidth: 92, minHeight: 44)
            } else {
                if walls.trace.height != nil && !walls.trace.closed {
                    Button { walls.toggleAngle() } label: {
                        VStack(spacing: 1) {
                            Path { path in
                                path.move(to: CGPoint(x: 16, y: 1))
                                path.addLine(to: CGPoint(x: 2, y: 17))
                                path.addLine(to: CGPoint(x: 23, y: 17))
                                path.move(to: CGPoint(x: 11, y: 17))
                                path.addQuadCurve(to: CGPoint(x: 8, y: 10), control: CGPoint(x: 11, y: 13))
                            }
                            .stroke(style: StrokeStyle(lineWidth: 2, lineCap: .round, lineJoin: .round))
                            .frame(width: 25, height: 19)
                            Text(walls.square ? "90°" : "Free").font(.caption.weight(.medium))
                        }.frame(width: 44, height: 44)
                    }.accessibilityLabel(walls.square ? "90 degree corners" : "Free corners")
                }
                Button { walls.editHeight() } label: {
                    Image(systemName: "arrow.up.and.down").frame(width: 44, height: 44)
                }.disabled(walls.trace.height == nil).accessibilityLabel("Reposition ceiling guide")
                Button { resetRequested = true } label: {
                    Text("Restart").font(.body).lineLimit(1).minimumScaleFactor(0.8)
                        .frame(width: 64, height: 44)
                }.disabled(walls.trace.taps.isEmpty && walls.floorOffset == 0 && !walls.trace.canRedo)
            }
        }
        .font(.title3)
        .padding(.horizontal, 8).padding(.vertical, 4)
        .background(.regularMaterial, in: Capsule())
    }
}

private struct ScanReviewScreen: View {
    @ObservedObject var coordinator: RoomCaptureCoordinator
    let onBack: () -> Void
    @State private var heightText = "2.44"
    @State private var edits: [Int: String] = [:]
    @State private var error: String?
    @State private var submitting = false

    private var points: [RoomPoint2D] { FloorPlanProjector.project(taps: coordinator.taps) }
    private var lengths: [Float] {
        points.indices.map { i in
            let next = points[(i + 1) % points.count]
            return hypot(next.x - points[i].x, next.z - points[i].z)
        }
    }
    private var constraints: [Float]? {
        edits.isEmpty ? nil : lengths.indices.map { edits[$0].flatMap(Float.init) ?? (edits[$0] == nil ? lengths[$0] : .nan) }
    }
    private var height: Float { Float(heightText) ?? .nan }
    private var solution: MeasurementOverride.Result? {
        constraints.map { MeasurementOverride.apply(to: points, lengths: $0, height: height) }
    }
    private var validation: String? {
        PolygonCleaner.validationError(points, height: height) ?? solution?.error
    }

    var body: some View {
        VStack {
            BoundaryPreview(points: solution?.error == nil ? (solution?.points ?? points) : points)
                .frame(height: 240)
                .padding()
            Form {
                HStack {
                    Text("Height [m]")
                    TextField("2.44", text: $heightText)
                        .keyboardType(.decimalPad).multilineTextAlignment(.trailing)
                }
                ForEach(lengths.indices, id: \.self) { i in
                    HStack {
                        Text("Wall \(i + 1) [m]")
                        TextField(String(format: "%.6f", lengths[i]), text: Binding(
                            get: { edits[i] ?? String(format: "%.6f", lengths[i]) },
                            set: { edits[i] = $0 }))
                            .keyboardType(.decimalPad).multilineTextAlignment(.trailing)
                    }
                }
                if let message = error ?? validation { Text(message).foregroundStyle(.red) }
            }
            HStack {
                Button("Back") { onBack() }.disabled(submitting)
                Spacer()
                Button("Confirm") {
                    submitting = true
                    do { try coordinator.accept(height: height, constraints: constraints) }
                    catch let failure {
                        error = failure.localizedDescription
                        submitting = false
                    }
                }
                .buttonStyle(.borderedProminent)
                .disabled(validation != nil || submitting)
            }
            .padding()
        }
    }
}

private struct BoundaryPreview: View {
    let points: [RoomPoint2D]
    var body: some View {
        Canvas { context, size in
            guard points.count >= 3, points.allSatisfy({ $0.x.isFinite && $0.z.isFinite }) else { return }
            let minX = points.map(\.x).min()!, maxX = points.map(\.x).max()!
            let minZ = points.map(\.z).min()!, maxZ = points.map(\.z).max()!
            let scale = min((size.width - 60) / CGFloat(max(maxX - minX, 0.1)),
                            (size.height - 60) / CGFloat(max(maxZ - minZ, 0.1)))
            func position(_ p: RoomPoint2D) -> CGPoint {
                CGPoint(x: size.width / 2 + CGFloat(p.x - (minX + maxX) / 2) * scale,
                        y: size.height / 2 + CGFloat(p.z - (minZ + maxZ) / 2) * scale)
            }
            var path = Path()
            path.move(to: position(points[0]))
            for p in points.dropFirst() { path.addLine(to: position(p)) }
            path.closeSubpath()
            context.fill(path, with: .color(.blue.opacity(0.12)))
            context.stroke(path, with: .color(.primary), lineWidth: 2)
            for i in points.indices {
                let a = points[i], b = points[(i + 1) % points.count]
                let mid = RoomPoint2D(x: (a.x + b.x) / 2, z: (a.z + b.z) / 2)
                let length = hypot(b.x - a.x, b.z - a.z)
                context.draw(Text(String(format: "%.2f", length)).font(.caption), at: position(mid))
            }
        }
    }
}
#endif

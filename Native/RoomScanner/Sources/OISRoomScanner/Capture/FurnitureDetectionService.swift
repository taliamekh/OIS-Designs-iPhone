//
//  FurnitureDetectionService.swift
//  Room Scanner OIS Designs
//
//  Created by Martin Tejada on 2026-10-29.
//
// Adapted from OIS Designs, FurnitureDetectionService.swift, d73c8abf. See provenance.json.
#if canImport(Vision) && canImport(UIKit)
import Foundation
import CoreML
import Vision
import CoreVideo
import ImageIO

struct FrameDetection {
    let type: FurnitureType
    let confidence: Float
    // Top-left normalized coordinates in the declared oriented inference image.
    let box: CGRect
}

final class FurnitureDetectionService {
    private let model: VNCoreMLModel?
    private let queue = DispatchQueue(label: "ois.scan.detector", qos: .userInitiated)
    private var isBusy = false
    private var lastRun: TimeInterval = -.infinity
    var isAvailable: Bool { model != nil }

    init() {
        if let url = Bundle.main.url(forResource: "FurnitureDetector", withExtension: "mlmodelc"),
           let loaded = try? MLModel(contentsOf: url),
           let vision = try? VNCoreMLModel(for: loaded) {
            model = vision
        } else { model = nil }
    }

    func detect(_ pixelBuffer: CVPixelBuffer, timestamp: TimeInterval,
                orientation: CGImagePropertyOrientation, completion: @escaping ([FrameDetection]) -> Void) {
        precondition(Thread.isMainThread)
        guard let model, !isBusy, timestamp - lastRun >= 0.3 else { return }
        isBusy = true
        lastRun = timestamp
        queue.async { [weak self] in
            let request = VNCoreMLRequest(model: model)
            request.imageCropAndScaleOption = .scaleFill
            var detections: [FrameDetection] = []
            do {
                let handler = VNImageRequestHandler(cvPixelBuffer: pixelBuffer, orientation: orientation)
                try handler.perform([request])
                for case let observation as VNRecognizedObjectObservation in request.results ?? [] {
                    guard let label = observation.labels.first, label.confidence >= 0.5,
                          let type = FurnitureType(rawValue: label.identifier) else { continue }
                    let b = observation.boundingBox
                    detections.append(FrameDetection(type: type, confidence: label.confidence,
                        box: CGRect(x: b.minX, y: 1 - b.maxY, width: b.width, height: b.height)))
                }
            } catch { detections = [] }
            DispatchQueue.main.async {
                self?.isBusy = false
                completion(detections)
            }
        }
    }
}
#endif

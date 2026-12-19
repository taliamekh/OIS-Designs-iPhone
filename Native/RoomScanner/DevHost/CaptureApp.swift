import SwiftUI
import UIKit
import OISRoomScanner
import UniformTypeIdentifiers

@main
struct CaptureApp: App {
    var body: some Scene { WindowGroup { DevelopmentHome() } }
}

private struct CaptureDocument: FileDocument {
    static var readableContentTypes: [UTType] { [.json] }
    var bytes: Data
    init(bytes: Data) { self.bytes = bytes }
    init(configuration: ReadConfiguration) throws { bytes = configuration.file.regularFileContents ?? Data() }
    func fileWrapper(configuration: WriteConfiguration) throws -> FileWrapper { FileWrapper(regularFileWithContents: bytes) }
}

private struct DevelopmentHome: View {
    @State private var host = "127.0.0.1"
    @State private var port = "18743"
    @State private var token = ""
    @State private var presented = false
    @State private var paired = false
    @State private var json: String?
    @State private var message: String?
    @State private var exporting = false

    var body: some View {
        NavigationStack {
            Form {
                Button("Scan offline") {
                    paired = false
                    presented = true
                }
                Section("Local receiver") {
                    TextField("Numeric host", text: $host).textInputAutocapitalization(.never).autocorrectionDisabled()
                    TextField("Port", text: $port).keyboardType(.numberPad)
                    SecureField("Pairing token", text: $token).textInputAutocapitalization(.never)
                    Button("Start paired scan") {
                        paired = true
                        presented = true
                    }
                    .disabled(UInt16(port) == nil || token.count != 32)
                }
                if json != nil {
                    Button("Export result") { exporting = true }
                }
                if let message { Text(message) }
            }
            .navigationTitle("OIS Capture")
            .fullScreenCover(isPresented: $presented) {
                CaptureHost(host: paired ? host : nil, port: UInt16(port) ?? 18743, token: token,
                    result: {
                        json = $0
                        token = ""
                        presented = false
                    },
                    error: {
                        message = $0
                        token = ""
                        presented = false
                    })
            }
            .fileExporter(isPresented: $exporting,
                document: CaptureDocument(bytes: Data((json ?? "").utf8)), contentType: .json,
                defaultFilename: "room-capture") { result in
                    if case .failure(let error) = result { message = error.localizedDescription }
                }
        }
    }
}

private struct CaptureHost: UIViewControllerRepresentable {
    let host: String?
    let port: UInt16
    let token: String
    let result: (String) -> Void
    let error: (String) -> Void
    func makeUIViewController(context: Context) -> UIViewController {
        if let host {
            return OISScanHostFactory.makeDevelopmentController(host: host, port: port, token: token, result: result, error: error)
        }
        return OISScanHostFactory.makeController(result: result, error: error)
    }
    func updateUIViewController(_ controller: UIViewController, context: Context) {}
    static func dismantleUIViewController(_ controller: UIViewController, coordinator: ()) {
        OISScanHostFactory.stopController(controller)
    }
}

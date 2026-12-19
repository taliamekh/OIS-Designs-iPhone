#if canImport(Network) && canImport(UIKit)
import Foundation
import Network
import Darwin

// Main-thread state and at most eight outstanding NWConnection sends.
// A new sender is required for each connection, so hello always starts at generation zero.
final class LocalScanSender {
    private var connection: NWConnection?
    private var pending = 0
    private var ending = false
    private var resultSent = false
    private var completion: (() -> Void)?
    private var connectTimeout: DispatchWorkItem?
    private(set) var nextSequence = 0
    private(set) var generation = 0
    private(set) var ready = false
    let sessionId: String
    var onError: ((String) -> Void)?

    init(sessionId: String) { self.sessionId = sessionId }

    func connect(host: String, port: UInt16, token: String, onReady: @escaping () -> Void) throws {
        precondition(Thread.isMainThread)
        var ipv4 = in_addr(), ipv6 = in6_addr()
        let numeric = host.withCString { inet_pton(AF_INET, $0, &ipv4) == 1 || inet_pton(AF_INET6, $0, &ipv6) == 1 }
        guard connection == nil, nextSequence == 0, generation == 0, pending == 0,
              numeric, host != "0.0.0.0", host != "::",
              token.count == 32, token.allSatisfy({ $0.isHexDigit }), port > 0,
              let endpointPort = NWEndpoint.Port(rawValue: port)
        else { throw ScanFailure.invalid("Use a numeric host, port and 32-character pairing token.") }
        let c = NWConnection(host: NWEndpoint.Host(host), port: endpointPort, using: .tcp)
        connection = c
        c.stateUpdateHandler = { [weak self] state in
            guard let self else { return }
            switch state {
            case .ready:
                self.connectTimeout?.cancel()
                self.ready = true
                if self.send(type: "hello", timestamp: 0, payload: ["token": token]) != nil { onReady() }
            case .failed:
                self.fail("Connection failed. Reconnect and start a new scan.")
            case .waiting:
                self.fail("Receiver is unreachable. Check the chosen address and pairing.")
            default: break
            }
        }
        c.start(queue: .main)
        let timeout = DispatchWorkItem { [weak self] in
            guard let self, !self.ready else { return }
            self.fail("Pairing timed out. Reconnect and start a new scan.")
        }
        connectTimeout = timeout
        DispatchQueue.main.asyncAfter(deadline: .now() + 10, execute: timeout)
    }

    @discardableResult
    func send(type: String, timestamp: Double, payload: [String: Any]) -> Int? {
        precondition(Thread.isMainThread)
        guard !resultSent || ["end", "reset", "error"].contains(type) else {
            fail("Only end, reset or error may follow a result.")
            return nil
        }
        guard ready, let connection, !ending, pending < 8, nextSequence < 10000, timestamp.isFinite, timestamp >= 0 else {
            fail("Stream stopped before an event could be delivered.")
            return nil
        }
        let sequence = nextSequence
        let packet: [String: Any] = [
            "protocol": "ois.scan.stream", "version": 1, "type": type, "sessionId": sessionId,
            "generation": generation, "sequence": sequence, "timestamp": timestamp, "payload": payload
        ]
        guard JSONSerialization.isValidJSONObject(packet),
              var data = try? JSONSerialization.data(withJSONObject: packet, options: [.sortedKeys, .withoutEscapingSlashes]),
              data.count < 4 * 1024 * 1024 else {
            fail("Stream event is invalid or exceeds 4 [MiB].")
            return nil
        }
        data.append(10)
        if type == "result" { resultSent = true }
        if type == "reset" { resultSent = false }
        nextSequence += 1
        pending += 1
        connection.send(content: data, completion: .contentProcessed { [weak self] error in
            guard let self else { return }
            self.pending -= 1
            if error != nil { self.fail("Stream disconnected. Review was invalidated.") }
            else if self.ending && self.pending == 0 { self.completed() }
        })
        return sequence
    }

    func reset(timestamp: Double) -> Bool {
        generation += 1
        return send(type: "reset", timestamp: timestamp, payload: [:]) != nil
    }

    func finish(timestamp: Double, completion: @escaping () -> Void) {
        guard send(type: "end", timestamp: timestamp, payload: [:]) != nil else { return }
        self.completion = completion
        ending = true
        if pending == 0 { completed() }
    }

    func close() {
        connectTimeout?.cancel()
        completion = nil
        ready = false
        connection?.stateUpdateHandler = nil
        connection?.cancel()
        connection = nil
    }

    private func completed() {
        let callback = completion
        close()
        callback?()
    }

    private func fail(_ message: String) {
        close()
        onError?(message)
    }

    deinit { connection?.cancel() }
}
#endif

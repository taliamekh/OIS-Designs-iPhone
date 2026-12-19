using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Ois.RoomPreview.Scanning
{
    /// <summary>Explicit, single-client development receiver. No network activity occurs in the constructor.</summary>
    public sealed class ScanStreamReceiver : IDisposable
    {
        readonly object gate = new();
        readonly Queue<ScanPacket> pending = new();
        TcpListener listener;
        TcpClient client;
        volatile bool disposed;
        string error;
        public string PairingToken { get; private set; }
        public int Port { get; private set; }
        public Task Completion { get; private set; }
        public string Error { get { lock (gate) return error; } }

        public void Start(IPAddress address, int port = ScanStreamProtocol.DefaultPort)
        {
            if (listener != null || disposed) throw new InvalidOperationException("Use a new receiver for each scan session.");
            if (address == null || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.Broadcast) || (!IPAddress.IsLoopback(address) &&
                !NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(address))))
                throw new ArgumentException("Choose loopback or a single local interface address.");
            if (port is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            using var rng = RandomNumberGenerator.Create();
            var bytes = new byte[16];
            rng.GetBytes(bytes);
            PairingToken = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            listener = new TcpListener(address, port);
            listener.Start(1);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Completion = Receive();
        }

        async Task Receive()
        {
            try
            {
                client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                listener.Stop();
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 4096);
                var protocol = new ScanStreamProtocol(PairingToken);
                var line = new StringBuilder();
                var buffer = new char[4096];
                while (!disposed)
                {
                    int count = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                    if (count == 0) throw new InvalidDataException("Scan disconnected before completion.");
                    for (int i = 0; i < count; i++)
                    {
                        if (buffer[i] != '\n')
                        {
                            if (line.Length >= ScanStreamProtocol.MaxLineBytes) throw new InvalidDataException("Scan packet exceeds its size limit.");
                            line.Append(buffer[i]);
                            continue;
                        }
                        var packet = protocol.Accept(line.ToString());
                        line.Clear();
                        lock (gate)
                        {
                            if (disposed) return;
                            if (pending.Count >= 8) throw new InvalidDataException("Scan receiver is full. Reconnect and retry.");
                            pending.Enqueue(packet);
                        }
                        if (packet.Type is "end" or "error") return;
                    }
                }
            }
            catch (Exception problem)
            {
                lock (gate)
                {
                    if (!disposed)
                    {
                        pending.Clear();
                        error = problem is InvalidDataException ? problem.Message : "Scan connection ended. Reconnect and retry.";
                    }
                }
            }
            finally { client?.Close(); }
        }

        public bool TryTake(out ScanPacket packet)
        {
            lock (gate)
            {
                packet = pending.Count == 0 ? null : pending.Dequeue();
                return packet != null;
            }
        }

        public static IReadOnlyList<ScanPacket> Replay(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > ScanStreamProtocol.MaxReplayBytes) throw new InvalidDataException("Replay exceeds its size limit.");
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 4096);
            var protocol = new ScanStreamProtocol("replay");
            var packets = new List<ScanPacket>();
            var line = new StringBuilder();
            int value;
            bool ended = false;
            while ((value = reader.Read()) >= 0)
            {
                if (value != '\n')
                {
                    if (line.Length >= ScanStreamProtocol.MaxLineBytes) throw new InvalidDataException("Replay packet exceeds its size limit.");
                    line.Append((char)value);
                    continue;
                }
                var packet = protocol.Accept(line.ToString());
                line.Clear();
                packets.Add(packet);
                ended = packet.Type == "end";
                if (packet.Type == "error") throw new InvalidDataException("Capture reported an error. Use a complete recording.");
            }
            if (line.Length != 0 || !ended) throw new InvalidDataException("Replay is incomplete. A final end packet is required.");
            return packets;
        }

        public void Dispose()
        {
            lock (gate) { disposed = true; pending.Clear(); }
            listener?.Stop();
            client?.Close();
            PairingToken = null;
        }
    }
}

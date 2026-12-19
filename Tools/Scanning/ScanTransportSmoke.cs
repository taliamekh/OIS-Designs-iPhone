using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Ois.RoomPreview.Scanning;

static class ScanTransportSmoke
{
    static int checks;
    static void Require(bool valid, string name)
    { if (!valid) throw new Exception(name); checks++; }
    static void Reject(Action action, string name)
    {
        try { action(); }
        catch (InvalidDataException) { checks++; return; }
        throw new Exception(name);
    }

    static async Task Main(string[] args)
    {
        string[] lines = File.ReadAllLines(args[0]);
        Require(ScanStreamReceiver.Replay(args[0]).Count == 11, "Replay packet count");
        Reject(() => new ScanStreamProtocol("wrong").Accept(lines[0]), "Pairing must reject");
        var protocol = new ScanStreamProtocol("replay");
        protocol.Accept(lines[0]);
        Reject(() => protocol.Accept(lines[2]), "Future frame reference must reject");
        var reset = JObject.Parse(lines[10]);
        reset["type"] = "reset"; reset["generation"] = 1;
        protocol.Accept(reset.ToString(Formatting.None));
        var stale = JObject.Parse(lines[1]); stale["sequence"] = 11; stale["timestamp"] = 15;
        Reject(() => protocol.Accept(stale.ToString(Formatting.None)), "Stale generation must reject");
        Reject(() => new ScanStreamProtocol("replay").Accept(lines[0] + " {}"), "Trailing JSON must reject");
        Reject(() => new ScanStreamProtocol("replay").Accept(lines[0].Replace("\"version\":1", "\"version\":1,\"version\":1")), "Duplicate key must reject");
        Reject(() => new ScanStreamProtocol("replay").Accept(new string('x', ScanStreamProtocol.MaxLineBytes + 1)), "Oversize line must reject");
        using (var wildcard = new ScanStreamReceiver())
        {
            bool blocked = false;
            try { wildcard.Start(IPAddress.Any); } catch (ArgumentException) { blocked = true; }
            Require(blocked, "Wildcard listener must reject");
        }
        using (var receiver = new ScanStreamReceiver())
        {
            receiver.Start(IPAddress.Loopback, 0);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, receiver.Port);
            var hello = JObject.Parse(lines[0]); hello["payload"]["token"] = receiver.PairingToken;
            byte[] bytes = Encoding.UTF8.GetBytes(hello.ToString(Formatting.None) + "\n" + lines[9] + "\n" + lines[10] + "\n");
            // Split the wire data across arbitrary boundaries, including inside a JSON token.
            await client.GetStream().WriteAsync(bytes, 0, 13);
            await client.GetStream().WriteAsync(bytes, 13, bytes.Length - 13);
            await receiver.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Require(receiver.Error == null, "Paired TCP completion");
            int count = 0;
            while (receiver.TryTake(out _)) count++;
            Require(count == 3, "TCP preserved all packets");
        }
        using (var receiver = new ScanStreamReceiver())
        {
            receiver.Start(IPAddress.Loopback, 0);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, receiver.Port);
            byte[] bytes = Encoding.UTF8.GetBytes(lines[0] + "\n");
            await client.GetStream().WriteAsync(bytes);
            await receiver.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Require(receiver.Error != null && !receiver.TryTake(out _), "Unpaired TCP rejected without retained events");
        }
        Console.WriteLine(new JObject { ["passed"] = true, ["checks"] = checks, ["nativeIosTested"] = false }.ToString());
    }
}

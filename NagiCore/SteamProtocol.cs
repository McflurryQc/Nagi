using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nagi.Core
{
    // Ported from Keven's Selene fork (SteamProtocol.cs), see NOTICE.md: Steam's client protocol over a WebSocket,
    // with a minimal protobuf writer and reader instead of SteamKit2 and a protobuf library.
    public sealed class SteamProtoWriter
    {
        private readonly MemoryStream stream = new MemoryStream();

        private void Raw(ulong value)
        {
            while (value >= 0x80)
            {
                stream.WriteByte((byte)(value | 0x80));
                value >>= 7;
            }
            stream.WriteByte((byte)value);
        }

        private void Tag(int field, int wire) => Raw((ulong)((field << 3) | wire));

        public SteamProtoWriter Varint(int field, ulong value) { Tag(field, 0); Raw(value); return this; }
        public SteamProtoWriter Int(int field, int value) => Varint(field, (ulong)(long)value);
        public SteamProtoWriter Bool(int field, bool value) => Varint(field, value ? 1UL : 0UL);
        public SteamProtoWriter Fixed32(int field, uint value) { Tag(field, 5); stream.Write(BitConverter.GetBytes(value), 0, 4); return this; }
        public SteamProtoWriter Fixed64(int field, ulong value) { Tag(field, 1); stream.Write(BitConverter.GetBytes(value), 0, 8); return this; }
        public SteamProtoWriter Bytes(int field, byte[] bytes) { Tag(field, 2); Raw((ulong)bytes.Length); stream.Write(bytes, 0, bytes.Length); return this; }
        public SteamProtoWriter String(int field, string value) => value == null ? this : Bytes(field, Encoding.UTF8.GetBytes(value));
        public byte[] ToArray() => stream.ToArray();
    }

    // Unknown fields are kept and ignored; a field read twice gives its last value, as protobuf does.
    public sealed class SteamProto
    {
        private sealed class Field
        {
            public int Number, Wire;
            public ulong Value;
            public byte[] Data;
        }

        private readonly List<Field> fields = new List<Field>();

        public static SteamProto Parse(byte[] bytes) => Parse(bytes, 0, bytes?.Length ?? 0);

        public static SteamProto Parse(byte[] bytes, int start, int count)
        {
            var proto = new SteamProto();
            int i = start, end = start + count;
            while (i < end)
            {
                var key = Raw(bytes, ref i, end);
                var field = new Field { Number = (int)(key >> 3), Wire = (int)(key & 7) };
                switch (field.Wire)
                {
                    case 0:
                        field.Value = Raw(bytes, ref i, end);
                        break;
                    case 1:
                        Need(i + 8, end);
                        field.Value = BitConverter.ToUInt64(bytes, i);
                        i += 8;
                        break;
                    case 5:
                        Need(i + 4, end);
                        field.Value = BitConverter.ToUInt32(bytes, i);
                        i += 4;
                        break;
                    case 2:
                        var length = Raw(bytes, ref i, end);
                        if (length > (ulong)(end - i)) throw new InvalidDataException("protobuf length past the end");
                        field.Data = new byte[(int)length];
                        Buffer.BlockCopy(bytes, i, field.Data, 0, (int)length);
                        i += (int)length;
                        break;
                    default:
                        throw new InvalidDataException("protobuf wire type " + field.Wire);
                }
                proto.fields.Add(field);
            }
            return proto;
        }

        private static void Need(int upTo, int end)
        {
            if (upTo > end) throw new InvalidDataException("protobuf field past the end");
        }

        private static ulong Raw(byte[] bytes, ref int i, int end)
        {
            ulong value = 0;
            for (var shift = 0; shift < 64; shift += 7)
            {
                if (i >= end) throw new InvalidDataException("protobuf varint past the end");
                var b = bytes[i++];
                value |= (ulong)(b & 0x7F) << shift;
                if (b < 0x80) return value;
            }
            throw new InvalidDataException("protobuf varint too long");
        }

        private Field Last(int number)
        {
            for (var i = fields.Count - 1; i >= 0; i--)
                if (fields[i].Number == number) return fields[i];
            return null;
        }

        public bool Has(int number) => Last(number) != null;
        public ulong U64(int number, ulong fallback = 0) => Last(number)?.Value ?? fallback;
        public uint U32(int number, uint fallback = 0) => (uint)U64(number, fallback);
        public int I32(int number, int fallback = 0) => (int)(long)U64(number, (ulong)(long)fallback);
        public bool Bool(int number) => U64(number) != 0;
        public byte[] Bytes(int number) => Last(number)?.Data;
        public string Str(int number) { var b = Bytes(number); return b == null ? null : Encoding.UTF8.GetString(b); }
        public SteamProto Message(int number) => Parse(Bytes(number));
        public List<byte[]> All(int number) => fields.Where(f => f.Number == number && f.Data != null).Select(f => f.Data).ToList();

        // A repeated number field may come packed in one length-delimited block or one value at a time.
        public List<ulong> Numbers(int number, bool fixed64 = false)
        {
            var list = new List<ulong>();
            foreach (var field in fields.Where(x => x.Number == number))
            {
                if (field.Data == null)
                {
                    list.Add(field.Value);
                    continue;
                }
                var i = 0;
                while (i < field.Data.Length)
                {
                    if (fixed64)
                    {
                        Need(i + 8, field.Data.Length);
                        list.Add(BitConverter.ToUInt64(field.Data, i));
                        i += 8;
                    }
                    else list.Add(Raw(field.Data, ref i, field.Data.Length));
                }
            }
            return list;
        }
    }

    // One message: its type with the protobuf flag, the header length, the protobuf header, then the body.
    public sealed class SteamPacket
    {
        public const ulong NoJob = ulong.MaxValue;

        public uint EMsg;
        public bool IsProto = true;
        public ulong SteamId;
        public ulong JobSource = NoJob;
        public ulong JobTarget = NoJob;
        public int SessionId;
        public int EResult = 2;
        public string JobName;
        public byte[] Body = new byte[0];

        public static SteamPacket Parse(byte[] data)
        {
            if (data.Length < 8) throw new InvalidDataException("message too short");
            var raw = BitConverter.ToUInt32(data, 0);
            var packet = new SteamPacket { EMsg = raw & 0x7FFFFFFF, IsProto = (raw & 0x80000000) != 0 };
            int bodyAt;
            if (packet.IsProto)
            {
                var headerLength = BitConverter.ToInt32(data, 4);
                if (headerLength < 0 || 8 + headerLength > data.Length) throw new InvalidDataException("bad header length");
                var header = SteamProto.Parse(data, 8, headerLength);
                packet.SteamId = header.U64(1);
                packet.SessionId = header.I32(2);
                packet.JobSource = header.U64(10, NoJob);
                packet.JobTarget = header.U64(11, NoJob);
                packet.JobName = header.Str(12);
                packet.EResult = header.I32(13, 2);
                bodyAt = 8 + headerLength;
            }
            else bodyAt = Math.Min(36, data.Length);
            packet.Body = new byte[data.Length - bodyAt];
            Buffer.BlockCopy(data, bodyAt, packet.Body, 0, packet.Body.Length);
            return packet;
        }

        public byte[] ToBytes()
        {
            var writer = new SteamProtoWriter();
            if (SteamId != 0) writer.Fixed64(1, SteamId);
            writer.Int(2, SessionId);
            if (JobSource != NoJob) writer.Fixed64(10, JobSource);
            if (JobTarget != NoJob) writer.Fixed64(11, JobTarget);
            if (JobName != null) writer.String(12, JobName);
            var header = writer.ToArray();
            var output = new MemoryStream();
            output.Write(BitConverter.GetBytes(EMsg | 0x80000000), 0, 4);
            output.Write(BitConverter.GetBytes(header.Length), 0, 4);
            output.Write(header, 0, header.Length);
            output.Write(Body, 0, Body.Length);
            return output.ToArray();
        }
    }

    // The WebSocket to one Steam server. Closing it is a plain disconnect: the login stays valid.
    public sealed class SteamSocket
    {
        public const uint Multi = 1, ServiceMethodResponse = 147, ServiceMethodCallFromClient = 151;

        private readonly ClientWebSocket socket = new ClientWebSocket();
        private readonly SemaphoreSlim sendGate = new SemaphoreSlim(1, 1);
        private readonly Dictionary<ulong, TaskCompletionSource<SteamPacket>> jobs = new Dictionary<ulong, TaskCompletionSource<SteamPacket>>();
        private ulong lastJob;

        public ulong SteamId;
        public int SessionId;
        public string Endpoint;
        public DateTime LastReceived = DateTime.UtcNow;

        // Every message that isn't an answer to a call, on the receive loop's thread.
        public Action<SteamPacket> OnPacket;

        public bool Open => socket.State == WebSocketState.Open;

        public async Task ConnectAsync(string endpoint, int timeoutMs, CancellationToken stop)
        {
            Endpoint = endpoint;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                cts.CancelAfter(timeoutMs);
                await socket.ConnectAsync(new Uri("wss://" + endpoint + "/cmsocket/"), cts.Token).ConfigureAwait(false);
            }
        }

        // A send that hangs means a dead connection: the timeout aborts the socket.
        public async Task SendAsync(SteamPacket packet, int timeoutMs = 20000)
        {
            if (packet.SteamId == 0) packet.SteamId = SteamId;
            if (packet.SessionId == 0) packet.SessionId = SessionId;
            var bytes = packet.ToBytes();
            await sendGate.WaitAsync().ConfigureAwait(false);
            try
            {
                using (var cts = new CancellationTokenSource(timeoutMs))
                    await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Binary, true, cts.Token).ConfigureAwait(false);
            }
            finally
            {
                sendGate.Release();
            }
        }

        public async Task<SteamPacket> CallAsync(string method, byte[] body, int timeoutMs)
        {
            var answer = new TaskCompletionSource<SteamPacket>();
            ulong job;
            lock (jobs)
            {
                job = ++lastJob;
                jobs[job] = answer;
            }
            try
            {
                await SendAsync(new SteamPacket { EMsg = ServiceMethodCallFromClient, JobSource = job, JobName = method, Body = body }).ConfigureAwait(false);
                if (await Task.WhenAny(answer.Task, Task.Delay(timeoutMs)).ConfigureAwait(false) != answer.Task) throw new TimeoutException(method + " got no answer");
                return answer.Task.Result;
            }
            finally
            {
                lock (jobs) jobs.Remove(job);
            }
        }

        public Task NotifyAsync(string method, byte[] body) =>
            SendAsync(new SteamPacket { EMsg = ServiceMethodCallFromClient, JobName = method, Body = body });

        // Runs until the socket closes or fails and returns why, for the log.
        public async Task<string> ReceiveLoopAsync()
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    var message = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                            return "closed by Steam" + (socket.CloseStatus.HasValue ? " (" + socket.CloseStatus + ")" : "");
                        message.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);
                    LastReceived = DateTime.UtcNow;
                    Dispatch(message.ToArray());
                }
                return "socket " + socket.State;
            }
            catch (Exception e)
            {
                return e.GetType().Name;
            }
        }

        private void Dispatch(byte[] data)
        {
            var packet = SteamPacket.Parse(data);
            if (packet.EMsg == Multi)
            {
                foreach (var part in Unpack(packet.Body)) Dispatch(part);
                return;
            }
            if (packet.EMsg == ServiceMethodResponse)
            {
                TaskCompletionSource<SteamPacket> answer;
                lock (jobs) jobs.TryGetValue(packet.JobTarget, out answer);
                if (answer != null)
                {
                    Task.Run(() => answer.TrySetResult(packet));
                    return;
                }
            }
            OnPacket?.Invoke(packet);
        }

        public static List<byte[]> Unpack(byte[] body)
        {
            var multi = SteamProto.Parse(body);
            var payload = multi.Bytes(2) ?? new byte[0];
            if (multi.U32(1) > 0)
            {
                using (var gzip = new GZipStream(new MemoryStream(payload), CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    gzip.CopyTo(output);
                    payload = output.ToArray();
                }
            }
            var parts = new List<byte[]>();
            for (var i = 0; i + 4 <= payload.Length;)
            {
                var length = BitConverter.ToInt32(payload, i);
                i += 4;
                if (length < 0 || length > payload.Length - i) throw new InvalidDataException("bad Multi part length");
                var part = new byte[length];
                Buffer.BlockCopy(payload, i, part, 0, length);
                i += length;
                parts.Add(part);
            }
            return parts;
        }

        public async Task CloseAsync(int timeoutMs = 3000)
        {
            try
            {
                if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
                    using (var cts = new CancellationTokenSource(timeoutMs))
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", cts.Token).ConfigureAwait(false);
            }
            catch (WebSocketException) { }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            socket.Abort();
        }
    }
}

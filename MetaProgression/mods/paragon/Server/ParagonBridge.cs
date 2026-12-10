using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ParagonShared;

/// <summary>
/// The LECE client half's transport: LECE's v1 <c>NMOD</c> envelope on the host ruleset channel (<c>0xA0</c>, S→C 0x02C9 /
/// C→S 0x02CA), as the official deathrecap and prestige mods use it, written by hand (Utf8JsonWriter, JsonDocument) so no
/// reflection-based serializer caches this mod's types. The envelope: "NMOD", u16 protocol version, u16-length channel,
/// u16-length message type, u32-length UTF-8 JSON, i64 sequence; all big-endian.
/// </summary>
public sealed class ParagonBridge
{
    public const byte HostRulesetId = 0xA0;
    const uint EnvelopeMagic = 0x4E4D4F44; // "NMOD"
    const ushort ProtocolVersion = 1;
    const string SystemChannel = "__host";
    const string ClientHandshakeType = "ClientHandshake";
    const string ServerHandshakeType = "ServerHandshake";
    const string GatewayBusDomainKey = "LocalExile.NativeMods.GatewayBus.v1";

    // Connections (one per area) whose client half has spoken: only those are sent state they did not ask for.
    readonly ConditionalWeakTable<Player, object> _clients = new();
    long _sequence;

    public bool HasClient(Player player) => _clients.TryGetValue(player, out _);

    /// <summary>Handles one C→S envelope: true when it was this mod's.</summary>
    public async Task<bool> Receive(IClientChannel channel, ReadOnlyMemory<byte> payload,
        Func<Player, string, JsonElement, Task> handle)
    {
        if (!TryDecode(payload.Span, out string channelName, out string type, out string json)) return false;

        if (channelName == SystemChannel && type == ClientHandshakeType)
        {
            // Answer the handshake only when no LECE server bridge (another mod's) does; leave the message to the others.
            if (!HasExternalGatewayBus())
                await Send(channel.Player, SystemChannel, ServerHandshakeType, ServerHandshakeJson(), "paragon: LECE ServerHandshake");
            return false;
        }
        if (channelName != ParagonProtocol.Channel) return false;

        _clients.AddOrUpdate(channel.Player, new object());
        try
        {
            using var doc = JsonDocument.Parse(json);
            await handle(channel.Player, type, doc.RootElement.Clone());
        }
        catch (JsonException) { }
        return true;
    }

    public Task Send(Player player, string type, string json, string log) =>
        Send(player, ParagonProtocol.Channel, type, json, log);

    Task Send(Player player, string channelName, string type, string json, string log)
    {
        if (player.Closed || player.LeavingArea) return Task.CompletedTask;
        byte[] envelope = Encode(channelName, type, json, Interlocked.Increment(ref _sequence));
        return Client.For(player).SendRuleset(HostRulesetId, envelope, log);
    }

    static string ServerHandshakeJson() => Json(w =>
    {
        w.WriteStartObject();
        w.WriteString("serverVersion", "LocalExile-3.29.3d");
        w.WriteString("bridgeVersion", "1.2.3");
        w.WriteNumber("protocolVersion", ProtocolVersion);
        w.WriteNumber("hostRulesetId", HostRulesetId);
        w.WriteNumber("preferredTransport", 1); // NetTransportKind.HostRuleset
        w.WriteStartArray("requiredMods");
        w.WriteEndArray();
        w.WriteStartArray("serverCapabilities");
        w.WriteStringValue(ParagonProtocol.Channel);
        w.WriteEndArray();
        w.WriteNull("expectedContentRowMapDigest");
        w.WriteEndObject();
    });

    public static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(1024);
        using (var writer = new Utf8JsonWriter(buffer)) write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    static bool HasExternalGatewayBus() =>
        AppDomain.CurrentDomain.GetData(GatewayBusDomainKey) is ConcurrentDictionary<string, object> state
        && state.TryGetValue("participants", out object? registered)
        && registered is ConcurrentDictionary<string, object[]> participants
        && !participants.IsEmpty;

    public static byte[] Encode(string channel, string type, string json, long sequence)
    {
        byte[] c = Encoding.UTF8.GetBytes(channel), t = Encoding.UTF8.GetBytes(type), p = Encoding.UTF8.GetBytes(json);
        byte[] buffer = new byte[4 + 2 + 2 + c.Length + 2 + t.Length + 4 + p.Length + 8];
        Span<byte> span = buffer;
        int at = 0;
        BinaryPrimitives.WriteUInt32BigEndian(span[at..], EnvelopeMagic); at += 4;
        BinaryPrimitives.WriteUInt16BigEndian(span[at..], ProtocolVersion); at += 2;
        BinaryPrimitives.WriteUInt16BigEndian(span[at..], (ushort)c.Length); at += 2;
        c.CopyTo(span[at..]); at += c.Length;
        BinaryPrimitives.WriteUInt16BigEndian(span[at..], (ushort)t.Length); at += 2;
        t.CopyTo(span[at..]); at += t.Length;
        BinaryPrimitives.WriteUInt32BigEndian(span[at..], (uint)p.Length); at += 4;
        p.CopyTo(span[at..]); at += p.Length;
        BinaryPrimitives.WriteInt64BigEndian(span[at..], sequence);
        return buffer;
    }

    public static bool TryDecode(ReadOnlySpan<byte> frame, out string channel, out string type, out string json)
    {
        channel = type = json = string.Empty;
        if (frame.Length < 22 || BinaryPrimitives.ReadUInt32BigEndian(frame) != EnvelopeMagic) return false;
        int at = 6;
        int channelLength = BinaryPrimitives.ReadUInt16BigEndian(frame[at..]); at += 2;
        if (at + channelLength + 2 > frame.Length) return false;
        channel = Encoding.UTF8.GetString(frame.Slice(at, channelLength)); at += channelLength;
        int typeLength = BinaryPrimitives.ReadUInt16BigEndian(frame[at..]); at += 2;
        if (at + typeLength + 4 > frame.Length) return false;
        type = Encoding.UTF8.GetString(frame.Slice(at, typeLength)); at += typeLength;
        long jsonLength = BinaryPrimitives.ReadUInt32BigEndian(frame[at..]); at += 4;
        if (at + jsonLength + 8 > frame.Length) return false;
        json = Encoding.UTF8.GetString(frame.Slice(at, (int)jsonLength));
        return true;
    }
}

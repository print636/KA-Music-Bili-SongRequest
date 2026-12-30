// KA Music 5.2.11 bridge v2. Keep this file identical in both builds.
using System;
using System.Diagnostics;
using System.IO;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace KaBridge;

internal sealed record Request(string Action, string? Query = null, Guid Token = default,
    Guid Expected = default, Guid Order = default, Guid After = default, int Version = 2);

internal sealed record TrackInfo(string Title, string Artist, string Album, int Seconds,
    long SongId, Guid Token = default, bool Available = true);

internal sealed record Receipt(Guid Order, Guid Entry, long SongId, string Title = "", string Artist = "", int Seconds = 0);

internal sealed record Snapshot(Guid Entry, bool Playing, double Position, double Total,
    TrackInfo? Song, string Problem = "", Receipt[]? Pending = null, Receipt? Current = null, Receipt? Removed = null);

internal sealed record Reply(string Code, TrackInfo[]? Items = null, Snapshot? State = null, int Version = 2,
    Guid Inserted = default, long SongId = 0, Receipt? Removed = null);

[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(Reply))]
internal partial class WireJson : JsonSerializerContext { }

internal static class Wire
{
    // Per-logon-session name, plus CurrentUserOnly on BOTH ends. No TCP listener.
    public static string Name
    {
        get
        {
            using var self = Process.GetCurrentProcess();
            return "KA.Bili.Request.v2." + self.SessionId;
        }
    }

    public static async Task<T> Read<T>(Stream stream, JsonTypeInfo<T> type, int max, CancellationToken ct)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size < 2 || size > max) throw new InvalidDataException();
        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(data, type) ?? throw new InvalidDataException();
    }

    public static async Task Write<T>(Stream stream, T message, JsonTypeInfo<T> type, int max, CancellationToken ct)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(message, type);
        if (data.Length > max) throw new InvalidDataException();
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(data, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}

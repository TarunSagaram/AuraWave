using System.Buffers.Binary;

namespace AuraWave.Core;

/// <summary>
/// The two messages AuraWave may send to a Kreo Hive keyboard: "show these live colors" and "take your lights back".
/// Live colors stay in the keyboard's working memory and are gone when it is unplugged. The keyboard knows other commands
/// that change its saved settings; none of them exists here, and <see cref="IsAllowed"/> refuses them.
/// </summary>
/// <remarks>
/// 64 bytes: report number 4, a checksum (the sum of bytes 3 to 63, low byte first), the command, the number of
/// data bytes, the place in the color table (low byte first), 0, then up to 56 data bytes. The keyboard answers with
/// the same first bytes and a status in byte 7, where 0 means it worked.
/// </remarks>
public static class KreoPacket
{
    public const int Size = 64, MaxData = Size - Head, Slots = 128, TableSize = Slots * 3;
    public const byte Report = 4, LiveColors = 0x12, EndLiveColors = 0x13;
    private const int Head = 8;

    public static byte[] Live(int offset, ReadOnlySpan<byte> data)
    {
        ArgumentOutOfRangeException.ThrowIfZero(data.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(data.Length, MaxData);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + data.Length, TableSize);
        return Make(LiveColors, offset, data);
    }

    public static byte[] End() => Make(EndLiveColors, 0, []);

    /// <summary>True only for a complete, correct packet with one of the two commands.</summary>
    public static bool IsAllowed(ReadOnlySpan<byte> packet)
    {
        if (packet.Length != Size || packet[0] != Report || packet[7] != 0) return false;
        if (BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]) != Checksum(packet)) return false;
        int length = packet[4], offset = BinaryPrimitives.ReadUInt16LittleEndian(packet[5..]);
        if (packet[(Head + Math.Min(length, MaxData))..].ContainsAnyExcept((byte)0)) return false;
        return packet[3] switch
        {
            LiveColors => length is > 0 and <= MaxData && offset + length <= TableSize,
            EndLiveColors => length == 0 && offset == 0,
            _ => false,
        };
    }

    /// <summary>Whether this is the keyboard's answer to that packet, and not something else it sent.</summary>
    public static bool IsAnswer(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> reply) =>
        reply.Length == Size && reply[..4].SequenceEqual(packet[..4]) && reply[5..7].SequenceEqual(packet[5..7]);

    private static ushort Checksum(ReadOnlySpan<byte> packet)
    {
        int sum = 0;
        foreach (byte b in packet[3..]) sum += b;
        return (ushort)sum;
    }

    private static byte[] Make(byte command, int offset, ReadOnlySpan<byte> data)
    {
        var packet = new byte[Size];
        (packet[0], packet[3], packet[4]) = (Report, command, (byte)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(5), (ushort)offset);
        data.CopyTo(packet.AsSpan(Head));
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(1), Checksum(packet));
        return packet;
    }
}

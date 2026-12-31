namespace AuraWave.Core;

/// <summary>
/// The way to a keyboard. <see cref="Send"/> is the only place where anything is written, for the real keyboard and the
/// pretend one alike, and it refuses every packet that <see cref="KreoPacket.IsAllowed"/> does not know.
/// </summary>
public abstract class KeyboardPort : IDisposable
{
    public void Send(byte[] packet)
    {
        var own = (byte[])packet.Clone(); // so it can't change between the check and the write
        if (!KreoPacket.IsAllowed(own)) throw new InvalidOperationException("This command is not allowed.");
        Write(own);
    }

    /// <summary>Throws <see cref="IOException"/> if the keyboard is gone.</summary>
    protected abstract void Write(byte[] packet);

    /// <summary>Waits for the next message from the keyboard. Returns null if none came in time.</summary>
    public abstract byte[]? Receive(TimeSpan timeout);

    public abstract void Dispose();
}

/// <summary>A port over an open stream, such as a USB device.</summary>
public sealed class StreamPort(Stream stream) : KeyboardPort
{
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromMilliseconds(500);

    protected override void Write(byte[] packet)
    {
        using var limit = new CancellationTokenSource(WriteTimeout);
        try { stream.WriteAsync(packet, limit.Token).AsTask().GetAwaiter().GetResult(); }
        catch (OperationCanceledException e) { throw new IOException("The keyboard did not take the message.", e); }
    }

    public override byte[]? Receive(TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        var buffer = new byte[KreoPacket.Size];
        try
        {
            int read = stream.ReadAsync(buffer, limit.Token).AsTask().GetAwaiter().GetResult();
            return read == 0 ? throw new IOException("The keyboard is gone.") : buffer[..read];
        }
        catch (OperationCanceledException) { return null; }
    }

    public override void Dispose() => stream.Dispose();
}

/// <summary>A pretend keyboard that answers like the real one is expected to. For tests and for trying the screen.</summary>
public sealed class FakeKreoPort : KeyboardPort
{
    private readonly Lock _lock = new();
    private readonly Queue<byte[]> _answers = new();
    private readonly byte[] _table = new byte[KreoPacket.TableSize];
    private readonly List<(long At, byte[] Packet)> _sent = [];

    /// <summary>How long each answer takes.</summary>
    public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(1);
    /// <summary>Changes an answer before it is given; null means no answer.</summary>
    public Func<byte[], byte[]?>? Answer { get; set; }
    public bool Unplugged { get; set; }
    /// <summary>Tests look at every packet; a long-running app should not collect them.</summary>
    public bool KeepSent { get; init; } = true;
    public bool Closed { get; private set; }
    public bool ShowsLiveColors { get; private set; }

    public IReadOnlyList<(long At, byte[] Packet)> Sent { get { lock (_lock) return _sent.ToArray(); } }

    public RgbColor Slot(int slot)
    {
        lock (_lock) return new(_table[slot * 3], _table[slot * 3 + 1], _table[slot * 3 + 2]);
    }

    protected override void Write(byte[] packet)
    {
        if (Unplugged) throw new IOException("Unplugged.");
        lock (_lock)
        {
            if (KeepSent) _sent.Add((TimeProvider.System.GetTimestamp(), packet));
            ShowsLiveColors = packet[3] == KreoPacket.LiveColors;
            if (ShowsLiveColors) packet.AsSpan(8, packet[4]).CopyTo(_table.AsSpan(packet[5] | packet[6] << 8));
            else Array.Clear(_table);
            var reply = (byte[])packet.Clone();
            if ((Answer is null ? reply : Answer(reply)) is { } answer) _answers.Enqueue(answer);
        }
    }

    public override byte[]? Receive(TimeSpan timeout)
    {
        if (Unplugged) throw new IOException("Unplugged.");
        Thread.Sleep(Delay);
        lock (_lock) if (_answers.TryDequeue(out var answer)) return answer;
        Thread.Sleep(timeout);
        return null;
    }

    public override void Dispose() => Closed = true;
}

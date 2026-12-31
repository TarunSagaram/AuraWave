using System.Runtime.InteropServices;
using AuraWave.Core;

namespace AuraWave.Windows;

public enum SoundState { Off, Starting, Listening, NoOutput, Unavailable }

/// <summary>
/// Listens to what the laptop is playing (WASAPI loopback on the default output), never to the microphone.
/// Sound goes straight from Windows' buffer into the analyzer; nothing is saved or passed on.
/// </summary>
public sealed unsafe class SoundCapture : IDisposable
{
    private const int Rate = 48000, NotFound = unchecked((int)0x80070490);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1), CheckOutputEvery = TimeSpan.FromSeconds(1);

    private Session? _session;

    public SoundState State => _session?.State ?? SoundState.Off;
    public SoundFrame Latest => _session?.Analyzer.Latest ?? SoundFrame.Silence;

    public void Start()
    {
        if (_session is not null) return;
        var session = _session = new Session();
        new Thread(() => Run(session)) { IsBackground = true, Name = "Sound capture" }.Start();
    }

    /// <summary>Capture ends within a few hundredths of a second.</summary>
    public void Stop()
    {
        _session?.Stop.Set();
        _session = null;
    }

    public void Dispose() => Stop();

    private static void Run(Session session)
    {
        while (!session.Stop.IsSet)
        {
            try { Listen(session); }
            catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException or NotImplementedException)
            {
                // No speakers, unplugged, or an app has the output to itself. Fall silent and keep trying.
                session.State = e.HResult == NotFound ? SoundState.NoOutput : SoundState.Unavailable;
                session.Analyzer.PushSilence(Rate * 2);
                session.Stop.Wait(RetryAfter);
            }
        }
    }

    /// <summary>Returns when asked to stop or when the default output changes.</summary>
    private static void Listen(Session session)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDevice? device = null;
        object? client = null, capture = null;
        try
        {
            device = DefaultOutput(devices);
            device.GetId(out string id);
            var iid = typeof(IAudioClient).GUID;
            device.Activate(ref iid, 23, 0, out client);
            var audio = (IAudioClient)client;
            // Windows converts whatever the output uses to stereo 32-bit float.
            var format = new WaveFormat { Tag = 3, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 8, BlockAlign = 8, Bits = 32 };
            const uint loopback = 0x00020000, convert = 0x80000000, goodConversion = 0x08000000;
            audio.Initialize(0, loopback | convert | goodConversion, 2_000_000, 0, &format, null);
            iid = typeof(IAudioCaptureClient).GUID;
            audio.GetService(ref iid, out capture);
            var packets = (IAudioCaptureClient)capture;
            audio.Start();
            session.State = SoundState.Listening;

            long lastSound = TimeProvider.System.GetTimestamp(), lastCheck = lastSound;
            while (!session.Stop.Wait(15))
            {
                bool any = false;
                for (packets.GetNextPacketSize(out uint size); size > 0; packets.GetNextPacketSize(out size))
                {
                    packets.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _);
                    if ((flags & 2) != 0) session.Analyzer.PushSilence((int)frames);
                    else session.Analyzer.Push(new ReadOnlySpan<float>((void*)data, (int)frames * 2));
                    packets.ReleaseBuffer(frames);
                    any = true;
                }
                var quiet = TimeProvider.System.GetElapsedTime(lastSound);
                if (!any && quiet > TimeSpan.FromMilliseconds(80)) session.Analyzer.PushSilence((int)(Math.Min(quiet.TotalSeconds, 2) * Rate));
                if (any || quiet > TimeSpan.FromMilliseconds(80)) lastSound = TimeProvider.System.GetTimestamp();

                if (TimeProvider.System.GetElapsedTime(lastCheck) < CheckOutputEvery) continue;
                lastCheck = TimeProvider.System.GetTimestamp();
                var now = DefaultOutput(devices);
                now.GetId(out string nowId);
                Marshal.ReleaseComObject(now);
                if (nowId != id) return;
            }
            audio.Stop();
        }
        finally
        {
            foreach (object? o in new[] { capture, client, device, devices })
                if (o is not null) Marshal.ReleaseComObject(o);
        }
    }

    private static IMMDevice DefaultOutput(IMMDeviceEnumerator devices)
    {
        devices.GetDefaultAudioEndpoint(0, 1, out var device); // 0: playback, so never a microphone
        return device;
    }

    private sealed class Session
    {
        public readonly ManualResetEventSlim Stop = new();
        public readonly SoundAnalyzer Analyzer = new(Rate);
        public volatile SoundState State = SoundState.Starting;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort BlockAlign, Bits, ExtraSize;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // Methods must stay in Windows' order. The ones not used here are only placeholders.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void OpenPropertyStore();
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long duration, long period, WaveFormat* format, Guid* session);
        void GetBufferSize();
        void GetStreamLatency();
        void GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat();
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle();
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong time);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}

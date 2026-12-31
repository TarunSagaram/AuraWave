using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using AuraWave.Core;
using global::Windows.Graphics.Imaging;
using global::Windows.Media.Control;

namespace AuraWave.Windows;

/// <summary>
/// Reads the current song's cover from Windows' media controls and turns it into a few colors. The picture is
/// looked at in memory only: nothing is saved, and nothing leaves the PC.
/// </summary>
public sealed class SongCover
{
    private const ulong MaxBytes = 16 * 1024 * 1024;
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string _song = "";
    private long _checkedAt;
    private bool _busy;
    private int _tries;

    /// <summary>Null if there is no cover, or no color in it.</summary>
    public Palette? Colors { get; private set; }

    /// <summary>Call often, from one thread, while the colors are wanted.</summary>
    public async void Check()
    {
        if (_busy || (_checkedAt != 0 && TimeProvider.System.GetElapsedTime(_checkedAt) < CheckEvery)) return;
        _busy = true;
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager.GetSessions().FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                ?? _manager.GetCurrentSession();
            if (session is null) { (_song, Colors) = ("", null); return; }
            var about = await session.TryGetMediaPropertiesAsync();
            string song = $"{session.SourceAppUserModelId}|{about.Title}|{about.Artist}|{about.AlbumTitle}";
            if (song != _song) (_song, _tries) = (song, 0);
            else if (_tries == 0) return;
            // Players often announce a song a moment before its cover, so look a few times.
            var found = about.Thumbnail is null ? null : await Read(about.Thumbnail);
            _tries = found is null && _tries < 4 ? _tries + 1 : 0;
            if (found is not null || _tries == 0) Colors = found;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or IOException or ArgumentException or NullReferenceException)
        {
            // The player closed or gave a broken picture. Try again next time.
            _manager = null;
        }
        finally
        {
            _checkedAt = TimeProvider.System.GetTimestamp();
            _busy = false;
        }
    }

    private static async Task<Palette?> Read(global::Windows.Storage.Streams.IRandomAccessStreamReference picture)
    {
        using var stream = await picture.OpenReadAsync();
        if (stream.Size is 0 or > MaxBytes) return null;
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var small = new BitmapTransform { ScaledWidth = 48, ScaledHeight = 48, InterpolationMode = BitmapInterpolationMode.Fant };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, small, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return CoverColors.Pick(pixels.DetachPixelData());
    }
}

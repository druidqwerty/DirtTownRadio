using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Windows.Foundation;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace DirtRadio;

internal sealed record Track(string Title, string Artist, string Album, long DurationMs, long PositionMs, bool Playing);

// SMTC identifies the app, not the source of the audio. The user selects the offline queue in the player.
internal sealed class Yandex
{
    private const string AppId = "ru.yandex.desktop.music";
    private readonly Session session;

    private Yandex(Session session) => this.session = session;

    public static async Task<Yandex?> ConnectAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()
                .AsTask().ConfigureAwait(false);
            Session? match = null;
            foreach (var candidate in manager.GetSessions())
            {
                // Never use the system's current session, a substring or a bare executable name.
                if (!string.Equals(candidate.SourceAppUserModelId, AppId, StringComparison.Ordinal)) continue;
                if (match != null) return null;
                match = candidate;
            }
            return match == null ? null : new Yandex(match);
        }
        catch (Exception) { return null; } // SMTC denied, unavailable, or disconnected.
    }

    public async Task<Track?> ReadAsync()
    {
        try
        {
            var media = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            if (media == null || string.IsNullOrWhiteSpace(media.Title)) return null;
            var playback = session.GetPlaybackInfo();
            if (playback == null || playback.PlaybackStatus == Status.Closed) return null;

            bool playing = playback.PlaybackStatus == Status.Playing;
            var timeline = session.GetTimelineProperties();
            long duration = 0, position = 0;
            if (timeline != null)
            {
                var start = timeline.StartTime;
                duration = Math.Max(0, (timeline.EndTime - start).Ticks / TimeSpan.TicksPerMillisecond);
                position = Math.Max(0, (timeline.Position - start).Ticks / TimeSpan.TicksPerMillisecond);
                if (duration > 0) position = Math.Min(position, duration);

                // Chromium can publish the anchor only on a state change. Ignore future/default
                // timestamps, stale anchors from a previous track and implausible playback rates.
                if (playing && duration > position && timeline.Position >= start)
                {
                    double age = (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalMilliseconds;
                    double rate = playback.PlaybackRate ?? 1;
                    double advance = age * rate;
                    if (age is > 0 and <= 3_600_000 && rate is > 0 and <= 4 && advance <= duration - position + 1000)
                        position = Math.Min(duration, position + (long)advance);
                }
            }
            return new Track(media.Title, media.Artist ?? "", media.AlbumTitle ?? "", duration, position, playing);
        }
        catch (Exception) { return null; }
    }

    public Task<bool> PauseAsync() => TryAsync(session.TryPauseAsync);
    public Task<bool> PlayAsync() => TryAsync(session.TryPlayAsync);
    public Task<bool> NextAsync() => TryAsync(session.TrySkipNextAsync);
    public Task<bool> PreviousAsync() => TryAsync(session.TrySkipPreviousAsync);

    public Task<bool> SeekAsync(long ms) => TryAsync(() =>
    {
        if (ms < 0) return null;
        var timeline = session.GetTimelineProperties();
        if (timeline == null) return null;
        long ticks = checked(timeline.StartTime.Ticks + ms * TimeSpan.TicksPerMillisecond);
        if (timeline.EndTime > timeline.StartTime && ticks > timeline.EndTime.Ticks) return null;
        if (timeline.MaxSeekTime > timeline.MinSeekTime &&
            (ticks < timeline.MinSeekTime.Ticks || ticks > timeline.MaxSeekTime.Ticks)) return null;
        return session.TryChangePlaybackPositionAsync(ticks);
    });

    private static async Task<bool> TryAsync(Func<IAsyncOperation<bool>?> command)
    {
        try
        {
            var operation = command();
            return operation != null && await operation.AsTask().ConfigureAwait(false);
        }
        catch (Exception) { return false; } // Do not retry a possibly delivered command.
    }
}

// UI Automation and WASAPI expose PIDs instead of the SMTC app ID. Check the image on every pass.
internal static class YandexProcess
{
    internal const string Name = "Яндекс Музыка";
    private static readonly string Image = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "YandexMusic", Name + ".exe");

    internal static bool IsOfficial(int pid)
    {
        if (pid <= 0) return false;
        using var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process.IsInvalid) return false;
        int length = Image.Length + 1;
        var path = new char[length];
        return QueryFullProcessImageNameW(process, 0, path, ref length) && length == Image.Length &&
               Image.AsSpan().Equals(path.AsSpan(0, length), StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, int flags, [Out] char[] image, ref int length);
}

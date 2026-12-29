using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace DirtRadio;

internal sealed record HistoryEntry(DateTimeOffset At, ulong Id, ulong Album, string Title, string Artist);

internal sealed partial class Radio
{
    internal const uint ExpectedAdapterVersion = 0x00050000u;
    private const int MaxHistoryEntries = 50;
    private const int LevelGraceMs = 1200;
    private const int FadeInDurationMs = 350;
    private const int SilenceWarningDelayMs = 5000;

    private readonly Bridge bridge;
    private readonly Mixer mixer = new();
    private readonly DiagnosticLog log;
    private readonly List<HistoryEntry> history = new(MaxHistoryEntries);
    private Tuner tuner = new();
    private Yandex? player;

    private long heartbeat, nextRead, nextAttempt;
    private readonly HostStation station = new();
    private (ulong Id, ulong Album) guestTarget;
    private TuneIssue reportedIssue;
    private bool wasRelaying;
    private long nextNavigationRetry;
    private int navigationRetries;
    private long levelMismatchSince, fadeStartAt, inVehicleSilentSince;
    private int boundPid, volume, serial;
    private int duckPercent = 15;
    private bool softFadeIn = true, muteWhenUnfocused, gameFocused = true;
    private bool sampling, authRequired, wasSeated, pendingFadeIn, silenceWarned, loggedOutdated, lastTrackPlaying;
    private (ulong Id, ulong Album)? pendingLike;
    private ulong currentTrackId, currentTrackAlbum, lastOsdTrackId, lastOsdTrackAlbum;
    private (ulong Id, ulong Album, long Deadline)? pendingHistoryTrack;
    private Role role = Role.Waiting;

    public Radio(int preferredPid = 0, RadioSettings? settings = null, string? logFolder = null)
    {
        bridge = new Bridge(preferredPid);
        if (logFolder == null && string.Equals(Path.GetFileName(Environment.ProcessPath), "DirtRadio.exe", StringComparison.OrdinalIgnoreCase)) {
            logFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DirtTownRadio");
        }
        log = new DiagnosticLog(logFolder);
        if (settings != null) {
            volume = Math.Clamp(settings.Volume, 0, 100);
            Muted = settings.Muted;
            ApplySettings(settings);
        }
    }

    private static long Now => Environment.TickCount64;

    public string Status { get; private set; } = "Откройте плеер, чтобы подключить радио.";
    public string Title { get; private set; } = "Яндекс Музыка";
    public string Artist { get; private set; } = "";
    public string DisplayTitle { get; private set; } = "Яндекс Музыка";
    public string Info { get; private set; } = "";
    public bool Enabled { get; private set; }
    public bool IsHost => role is Role.Host or Role.Solo;
    public bool IsGuest => role == Role.Guest;
    public Role CurrentRole => role;
    public bool Muted { get; private set; }
    public bool Ducked { get; private set; }
    public bool Paused => tuner.Paused;
    public int Volume
    {
        get => volume;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (clamped == volume) return;
            volume = clamped;
            UpdateVolumeSeamless();
            if (Enabled && gameFocused) {
                EmitOsd(Muted ? "Звук выключен" : $"Громкость {EffectiveVolume}%", DisplayTitle, EffectiveVolume, muted: Muted);
            }
        }
    }
    public int EffectiveVolume => ComputeEffectiveVolume(Now);
    public int GamePid => boundPid;
    public Yandex? Player => player;
    public bool Ready => player?.Active == true;
    public bool AuthRequired => authRequired || player?.AuthPage == true;
    public bool AuthChecked { get; private set; }
    public bool DesktopBar { get; private set; } = true;
    public bool TrackLiked { get; private set; }
    public SyncState SyncHealth => !Enabled || NeedsGuestConfirmation ? SyncState.Idle :
        IsGuest && HasHostProgram && player?.MusicPageFailed == true ? SyncState.Missing : tuner.Health;
    public int DriftMs => Enabled ? tuner.DriftMs : 0;
    public int RttMs { get; private set; }
    public int SeatedListeners { get; private set; }
    public int ConnectedPeers { get; private set; }
    public uint AdapterVersion { get; private set; }
    public bool AdapterOutdated => HasFreshFrame && AdapterVersion < ExpectedAdapterVersion;
    public bool HasFreshFrame { get; private set; }
    public bool InVehicle { get; private set; }
    public bool HasHostProgram { get; private set; }
    public bool Broadcasting => Enabled && HasFreshFrame && role == Role.Host && !Paused && station.Live(Now);
    public int TrackPositionMs { get; private set; }
    public int TrackDurationMs { get; private set; }
    public bool NeedsGuestConfirmation => Enabled && IsGuest && !guestConfirmed;
    private bool guestConfirmed;
    public bool GameFocused
    {
        get => gameFocused;
        set
        {
            if (gameFocused == value) return;
            gameFocused = value;
            if (!value && HoldingDuck) SetHoldDuck(false);
            else if (muteWhenUnfocused) UpdateVolumeSeamless();
        }
    }
    public IReadOnlyList<HistoryEntry> History => history;
    public DiagnosticLog Log => log;

    public event Action<OsdEvent>? NotifyOsd;

    private bool EffectiveMuted => Muted || (muteWhenUnfocused && !gameFocused);

    private int BaseEffectiveVolume =>
        EffectiveMuted ? 0
        : Attenuated ? Math.Min(volume, duckPercent)
        : volume;

    private int ComputeEffectiveVolume(long now)
    {
        int target = BaseEffectiveVolume;
        if (target <= 0) return 0;
        if (softFadeIn && pendingFadeIn && (player?.Muted != false)) {
            return Math.Max(1, (int)Math.Round(target * 0.25));
        }
        if (softFadeIn && fadeStartAt > 0) {
            long elapsed = now - fadeStartAt;
            if (elapsed >= FadeInDurationMs) {
                fadeStartAt = 0;
                return target;
            }
            if (elapsed < 0) return Math.Max(1, (int)Math.Round(target * 0.50));
            double factor = elapsed < 175 ? 0.50 : 0.75;
            return Math.Max(1, (int)Math.Round(target * factor));
        }
        return target;
    }

    private void UpdateVolumeSeamless()
    {
        int eff = EffectiveVolume;
        if (eff <= 0) Silence();
        else mixer.UpdateVolume(eff);
    }

    private void EmitOsd(string title, string subtitle, int? volumePercent = null, bool muted = false, bool warning = false,
        OsdText kind = OsdText.Action, AirTime? progress = null)
    {
        try { NotifyOsd?.Invoke(new OsdEvent(title, subtitle, volumePercent, muted, warning, kind, progress)); }
        catch (Exception) { }
    }

    public void ApplySettings(RadioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        duckPercent = Math.Clamp(settings.DuckPercent, 5, 50);
        softFadeIn = settings.SoftFadeIn;
        if (!softFadeIn) {
            pendingFadeIn = false;
            fadeStartAt = 0;
        }
        muteWhenUnfocused = settings.MuteWhenUnfocused;
        if (guestConfirmed != settings.GuestSubscriptionConfirmed) {
            guestConfirmed = settings.GuestSubscriptionConfirmed;
            if (Enabled && IsGuest) {
                ++serial; // Discard in-flight work, including a delayed Play response.
                ResetStation();
                tuner = new Tuner();
                Silence();
                bridge.Write(0);
                Status = guestConfirmed ? "Подключаюсь к станции хоста…" : ConfirmationHint;
            }
        }
        UpdateVolumeSeamless();
    }

    public async Task ShowPlayer(bool minimizedNoActivate = false)
    {
        if (player != null) {
            if (minimizedNoActivate) {
                if (!player.Visible) player.ShowBackground();
            } else {
                player.ShowForeground();
            }
            return;
        }
        var next = new Yandex();
        player = next;
        AuthChecked = false;
        nextRead = 0;
        next.InvalidatedPlayer += () => {
            if (player == next) {
                mixer.Revoke();
                dial.Clear();
                station.Clear();
                pendingLike = null;
                currentTrackId = currentTrackAlbum = 0;
                levelMismatchSince = 0;
                AuthChecked = false;
                nextRead = 0;
            }
        };
        next.FormClosed += (_, _) => {
            if (player == next) {
                player = null;
                Disconnect("Плеер закрыт");
            }
        };
        try {
            if (minimizedNoActivate) next.ShowBackground();
            else next.Show();
            Status = "Загружаю Яндекс Музыку…";
            log.Write("player", minimizedNoActivate ? "Opening Yandex Music (background)" : "Opening Yandex Music");
            await next.InitializeAsync();
        } catch (Exception ex) {
            log.Write("error", $"Failed to initialize WebView2: {ex.GetType().Name}");
            if (player == next) Disconnect("Не удалось открыть Яндекс Музыку. Проверьте WebView2.");
        }
    }

    private const string ConfirmationHint = "Для приёма эфира подтвердите подписку на этом ПК.";

    private void ResetStation()
    {
        station.Reset();
        dial.Clear();
        hasListeners = false;
        currentTrackId = currentTrackAlbum = 0;
        wasRelaying = false;
        guestTarget = default;
        reportedIssue = TuneIssue.None;
        TrackPositionMs = TrackDurationMs = navigationRetries = 0;
        nextRead = nextAttempt = nextNavigationRetry = 0;
        pendingHistoryTrack = null;
        pendingLike = null;
        HasHostProgram = false;
    }

    private void PublishStation(Frame frame, long now)
    {
        var (stamp, song) = station.Output(frame, now, Ready && !AuthRequired, Paused);
        bridge.Write(stamp, role, song);
        bool relay = song != null && !frame.Seated;
        if (wasRelaying == relay) return;
        wasRelaying = relay;
        log.Write("station", $"Silent relay={relay}; seatedGuests={frame.SeatedListeners}; peers={frame.ConnectedPeers}; handover={frame.RelayGrace}");
    }

    public void Arm()
    {
        if (Enabled || !Ready) return;
        ++serial;
        Enabled = true;
        tuner = new Tuner();
        Status = "Жду Dirt Town с установленным радио";
        ResetStation();
        heartbeat = 0;
        levelMismatchSince = 0;
        wasSeated = false;
        pendingFadeIn = false;
        fadeStartAt = 0;
        silenceWarned = false;
        inVehicleSilentSince = 0;
        loggedOutdated = false;
        pendingLike = null;
        pendingHistoryTrack = null;
        log.Write("radio", "Radio armed");
    }

    public void Disconnect(string reason = "Радио отключено")
    {
        log.Write("radio", $"Disconnect: {reason}");
        ++serial;
        Enabled = false;
        HoldingDuck = false;
        mixer.Revoke();
        ResetStation();
        var current = player;
        player = null;
        try { current?.Silence(); } catch (Exception) { /* Destroy the entire view even if mute failed. */ }
        finally { current?.Dispose(); }
        bridge.Dispose();
        boundPid = 0;
        role = Role.Waiting;
        tuner = new Tuner();
        Title = "Яндекс Музыка";
        Artist = "";
        DisplayTitle = "Яндекс Музыка";
        Info = "";
        Status = reason;
        TrackLiked = false;
        authRequired = false;
        AuthChecked = false;
        DesktopBar = true;
        HasFreshFrame = false;
        InVehicle = false;
        HasHostProgram = false;
        RttMs = 0;
        SeatedListeners = 0;
        ConnectedPeers = 0;
        AdapterVersion = 0;
        currentTrackId = 0;
        currentTrackAlbum = 0;
        lastOsdTrackId = 0;
        lastOsdTrackAlbum = 0;
        wasSeated = false;
        pendingFadeIn = false;
        fadeStartAt = 0;
        levelMismatchSince = 0;
        silenceWarned = false;
        inVehicleSilentSince = 0;
        loggedOutdated = false;
        lastTrackPlaying = false;
        pendingLike = null;
        pendingHistoryTrack = null;
    }

    private void Silence()
    {
        mixer.Revoke();
        player?.Silence();
        levelMismatchSince = 0;
        fadeStartAt = 0;
    }

    public void Mute()
    {
        Muted = !Muted;
        if (Muted) Silence();
        else UpdateVolumeSeamless();
        log.Write("audio", Muted ? "Muted" : $"Unmuted ({EffectiveVolume}%)");
        EmitOsd(Muted ? "Звук выключен" : "Звук включён", DisplayTitle, EffectiveVolume, muted: Muted);
    }

    public void ToggleDuck()
    {
        Ducked = !Ducked;
        UpdateVolumeSeamless();
        log.Write("audio", Ducked ? $"Duck enabled ({EffectiveVolume}%)" : $"Duck disabled ({EffectiveVolume}%)");
        EmitOsd(Ducked ? $"Приглушено ({EffectiveVolume}%)" : $"Громкость {EffectiveVolume}%", DisplayTitle, EffectiveVolume, muted: Muted);
    }

    private void ReplaceHostIntent()
    {
        ++serial;
        dial.Clear();
        pendingHistoryTrack = null;
        pendingLike = null;
        nextAttempt = nextRead = 0;
        Silence();
        station.Clear();
        bridge.Write(Now, role);
    }

    public void Toggle()
    {
        if (Enabled && IsHost) {
            ReplaceHostIntent();
            tuner.Toggle();
            log.Write("host", Paused ? "Paused broadcast" : "Resumed broadcast");
            EmitOsd(Paused ? "Эфир на паузе" : "Эфир продолжен", DisplayTitle);
        }
    }

    public void Next()
    {
        if (Enabled && IsHost) {
            ReplaceHostIntent();
            tuner.Next();
            log.Write("host", "Next track requested");
            EmitOsd("Следующий трек", DisplayTitle);
        }
    }

    public void Previous()
    {
        if (Enabled && IsHost) {
            ReplaceHostIntent();
            tuner.Previous();
            log.Write("host", "Previous track requested");
            EmitOsd("Предыдущий трек", DisplayTitle);
        }
    }

    internal static bool CanLike((ulong Id, ulong Album) requested, Track current) =>
        Track.Ids(requested.Id, requested.Album) && !current.AuthRequired &&
        requested == (current.Id, current.Album);

    public void Like()
    {
        if (!Enabled || !Ready || NeedsGuestConfirmation || AuthRequired || (IsGuest && !HasHostProgram)) return;
        if (!Track.Ids(currentTrackId, currentTrackAlbum) || !HasFreshFrame || (!IsHost && !IsGuest)) return;
        pendingLike = (currentTrackId, currentTrackAlbum);
        log.Write("player", "Like toggle requested");
    }

    public void ResyncNow()
    {
        if (Enabled && IsGuest && guestConfirmed && !AuthRequired && HasHostProgram) {
            ++serial;
            tuner.RequestResync();
            navigationRetries = 0;
            nextAttempt = nextRead = nextNavigationRetry = 0;
            silenceWarned = false;
            log.Write("sync", "Manual resync requested");
            EmitOsd("Ресинхронизация", "Сверяю время с хостом…", kind: OsdText.Plain);
        }
    }

    public bool PlayHistoryEntry(HistoryEntry entry)
    {
        if (entry == null || !CanReplayHistory || player == null || !Track.Ids(entry.Id, entry.Album)) return false;
        var frame = bridge.Read();
        if (!frame.Fresh(Now) || frame.Role != role || !frame.NeedsHost) return false;
        ReplaceHostIntent();
        tuner.PrepareHostNavigation();
        pendingHistoryTrack = (entry.Id, entry.Album, Now + 15000);
        nextAttempt = 0;
        log.Write("host", "Replaying from history");
        try { player.OpenTrack(entry.Id, entry.Album); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) {
            pendingHistoryTrack = null;
            Status = "Плеер не открыл запись. Проверьте окно Яндекс Музыки.";
            return false;
        }
        string display = string.IsNullOrWhiteSpace(entry.Artist) ? entry.Title : $"{entry.Artist} — {entry.Title}";
        EmitOsd("Включаю из истории", string.IsNullOrWhiteSpace(display) ? "Яндекс Музыка" : display);
        return true;
    }

    // Pulse always runs on the UI thread, even when the previous browser operation is pending.
    public void Pulse()
    {
        if (player == null) {
            authRequired = false;
            AuthChecked = false;
            return;
        }
        if (!Enabled) {
            if (player.AuthPage) {
                if (!authRequired) log.Write("auth", "Yandex passport auth page detected");
                authRequired = true;
                AuthChecked = false;
                Status = "Требуется вход в Яндекс Музыку";
                return;
            }
            if (!player.Active) {
                if (!authRequired) Status = "Загружаю Яндекс Музыку…";
                return;
            }
            long nowIdle = Now;
            if (!sampling && nowIdle >= nextRead) {
                nextRead = nowIdle + 400;
                _ = ProbeAuth(player, serial, player.Generation);
            }
            return;
        }
        try {
            long now = Now;
            bridge.Locate(now);
            if (bridge.Exited || (boundPid != 0 && bridge.Pid != boundPid)) {
                Disconnect("Игра закрыта. Подключите радио заново.");
                return;
            }
            var f = bridge.Read(out bool busy);
            now = Now;
            if (busy && heartbeat != 0 && now - heartbeat < 600) {
                // No permission to hear on a torn read. Leave the previous, time-limited
                // media lane alone rather than tearing down Steam and losing all seats.
                Silence();
                return;
            }
            bool fresh = f.Fresh(now);
            if (!fresh && HasFreshFrame) ++serial;
            HasFreshFrame = fresh;
            if (!fresh) {
                InVehicle = false;
                HasHostProgram = false;
                wasSeated = false;
                pendingFadeIn = false;
                fadeStartAt = 0;
                inVehicleSilentSince = 0;
                Silence();
                ResetStation();
                bridge.Write(0);
                if (boundPid != 0 && now - heartbeat > 30000) {
                    Disconnect("Потеряна связь с игрой. Подключите радио заново.");
                    return;
                }
                Status = boundPid != 0
                    ? "Идёт загрузка Dirt Town… Жду кадр игры."
                    : "Нет кадра игры. Проверьте WINMM.dll из этого выпуска.";
                return;
            }

            if (boundPid != bridge.Pid) {
                boundPid = bridge.Pid;
                log.Write("bridge", $"Attached to dirttown.exe (PID {boundPid})");
            }
            heartbeat = now;
            RttMs = f.Rtt;
            SeatedListeners = f.SeatedListeners;
            ConnectedPeers = f.ConnectedPeers;
            AdapterVersion = f.AdapterVersion;
            InVehicle = f.Seated;

            if (AdapterOutdated && !loggedOutdated) {
                loggedOutdated = true;
                log.Write("warn", $"Outdated WINMM.dll adapter version 0x{AdapterVersion:X8}");
            }

            if (role != f.Role) {
                var prevRole = role;
                Silence();
                ResetStation();
                role = f.Role;
                if (prevRole == Role.Guest || role == Role.Guest) tuner = new Tuner();
                else tuner.ResetTarget();
                ++serial;
                inVehicleSilentSince = 0;
                silenceWarned = false;
                log.Write("bridge", $"Role changed: {prevRole} -> {role}");
            }

            hasListeners = f.Listeners;
            f = station.Observe(f, now);
            HasHostProgram = guestConfirmed && f.HasProgram(now);
            if (NeedsGuestConfirmation) {
                Silence();
                bridge.Write(0);
                Info = "Гость";
                Title = DisplayTitle = "Станция хоста";
                Artist = "";
                Status = ConfirmationHint;
                return;
            }
            if (IsGuest) {
                var desired = HasHostProgram ? (f.Song, f.Album) : default;
                if (desired != guestTarget) {
                    guestTarget = desired;
                    dial.Clear();
                    currentTrackId = currentTrackAlbum = 0;
                    ++serial;
                    Silence();
                    tuner.ResetTarget();
                    TrackPositionMs = TrackDurationMs = navigationRetries = 0;
                    reportedIssue = TuneIssue.None;
                    pendingLike = null;
                    silenceWarned = false;
                    inVehicleSilentSince = nextNavigationRetry = 0;
                    // Coalesce fast host skips before navigating. Never let a late
                    // response for A take over when B or C is already on air.
                    nextAttempt = HasHostProgram ? now + 420 : 0;
                    nextRead = 0;
                    log.Write("station", HasHostProgram ? "New host selection" : "Waiting for host or seat");
                }
            }

            // Track vehicle seat transitions: two-phase soft fade-in on enter, instant silence on exit.
            if (!wasSeated && f.Seated) {
                wasSeated = true;
                pendingFadeIn = softFadeIn;
                fadeStartAt = 0;
                inVehicleSilentSince = 0;
                silenceWarned = false;
                log.Write("bridge", "Entered vehicle");
            } else if (wasSeated && !f.Seated) {
                wasSeated = false;
                pendingFadeIn = false;
                fadeStartAt = 0;
                inVehicleSilentSince = 0;
                silenceWarned = false;
                Silence();
                log.Write("bridge", "Exited vehicle");
            }

            bool fading = fadeStartAt > 0;
            int eff = ComputeEffectiveVolume(now);
            if (fading && eff > 0) mixer.UpdateVolume(eff);

            var where = f.Seated ? "В машине" : "Вне машины";
            Info = role switch { Role.Host => "Хост", Role.Guest => "Гость", Role.Solo => "Один игрок", _ => "Ожидание" };
            Info += "   /   " + where;
            if (role == Role.Host && SeatedListeners > 0) Info += $" • Слушают: {SeatedListeners}";
            else if (role == Role.Guest && f.Song != 0) Info += $"   /   RTT {f.Rtt} мс";

            if (player.AuthPage) {
                dial.Clear();
                if (!authRequired) log.Write("auth", "Redirected to Yandex auth page");
                authRequired = true;
                Silence();
                Status = "Требуется вход в Яндекс Музыку";
            }

            if (!Ready || eff <= 0 || !mixer.CanHear(boundPid, player.Generation, f, now, eff, Enabled, EffectiveMuted, Paused))
                Silence();
            PublishStation(f, now);

            CheckSilenceWarning(now, eff);

            if (!Ready) {
                if (IsGuest && HasHostProgram && player.MusicPageFailed && !AuthRequired) {
                    Status = "Страница не загрузилась. Нажмите «К эфиру».";
                    if (navigationRetries < 2 && now >= nextNavigationRetry && now >= nextAttempt) {
                        navigationRetries++;
                        nextNavigationRetry = now + 6000;
                        log.Write("station", $"Retrying failed page ({navigationRetries}/2)");
                        player.OpenTrack(f);
                    }
                } else if (!AuthRequired) Status = "Жду официальный плеер Яндекса…";
                return;
            }
            if (!sampling && now >= nextRead) {
                nextRead = now + 95;
                _ = Sample(player, serial, player.Generation);
            }
        } catch (Exception ex) {
            log.Write("error", $"Pulse exception: {ex.GetType().Name}");
            Disconnect("Связь с радио потеряна. Подключитесь заново.");
        }
    }

    private void CheckSilenceWarning(long now, int eff)
    {
        bool shouldHaveAudio = Enabled && HasFreshFrame && InVehicle &&
            ((IsGuest && HasHostProgram) || (IsHost && !Paused && (AuthRequired || lastTrackPlaying)));
        bool audible = player != null && !player.Muted && eff > 0;

        // Background notifications are hidden. Start a fresh grace period on returning to
        // the game, and never count an intentional local mute as a playback failure.
        if (!shouldHaveAudio || audible || !gameFocused || Muted || volume == 0) {
            inVehicleSilentSince = 0;
            silenceWarned = false;
            return;
        }

        if (inVehicleSilentSince == 0) {
            inVehicleSilentSince = now;
            return;
        }

        if (!silenceWarned && now - inVehicleSilentSince >= SilenceWarningDelayMs) {
            silenceWarned = true;
            (string warnTitle, string warnSub) =
                AuthRequired ? ("Нет звука: требуется вход", "Откройте окно Яндекс Музыки и войдите в аккаунт")
                : SyncHealth == SyncState.Missing ? ("Эфир пока не подключён", TuningHint(tuner.Issue))
                : (IsGuest && !lastTrackPlaying) ? ("Жду запуск песни", "Проверьте плеер или нажмите «К эфиру»")
                : ("Нет звука в радио", "Проверьте окно Яндекс Музыки и диагностику");
            log.Write("warn", $"Silence warning: {warnTitle}");
            EmitOsd(warnTitle, warnSub, warning: true, kind: OsdText.Plain);
        }
    }

    private bool Same(Yandex p, int run, int epoch) =>
        Enabled && player == p && run == serial && !p.IsDisposed && epoch == p.Generation && p.Active;

    private async Task ProbeAuth(Yandex p, int run, int epoch)
    {
        sampling = true;
        try {
            var t = await p.Probe();
            if (Enabled || player != p || run != serial || p.IsDisposed || epoch != p.Generation || !p.Active || t == null) return;
            bool needAuth = t.AuthRequired || p.AuthPage;
            if (needAuth && !authRequired) log.Write("auth", "Yandex Music requires login");
            else if (!needAuth && t.Ready && (authRequired || !AuthChecked)) log.Write("auth", "Yandex Music session authenticated");
            authRequired = needAuth;
            DesktopBar = t.DesktopBar || !p.IsNarrowViewport;
            if (needAuth) {
                AuthChecked = false;
                Status = "Требуется вход в Яндекс Музыку";
            } else if (t.Ready) {
                AuthChecked = true;
                if (!string.IsNullOrWhiteSpace(t.Title)) {
                    Title = t.Title.Trim();
                    Artist = t.Artist?.Trim() ?? string.Empty;
                    DisplayTitle = t.DisplayTitle;
                    TrackLiked = t.Liked;
                }
                Status = DesktopBar
                    ? "Вход выполнен. Подтвердите согласие и нажмите «Подключить радио»."
                    : "Окно Яндекс Музыки слишком узкое — расширьте его до десктопного плеера.";
            }
        } catch (Exception) {
            // Non-fatal while idle before Arm().
        } finally {
            sampling = false;
        }
    }

    private void RecordHistory(Track t)
    {
        if (t.Id == 0) return;
        string title = string.IsNullOrWhiteSpace(t.Title) ? "Яндекс Музыка" : t.Title.Trim();
        string artist = t.Artist?.Trim() ?? string.Empty;
        if (history.Count > 0 && history[^1].Id == t.Id && history[^1].Album == t.Album) {
            if ((history[^1].Title == "Яндекс Музыка" && title != "Яндекс Музыка") ||
                (history[^1].Artist.Length == 0 && artist.Length > 0)) {
                history[^1] = history[^1] with { Title = title, Artist = artist };
            }
            return;
        }
        history.Add(new HistoryEntry(DateTimeOffset.Now, t.Id, t.Album, title, artist));
        if (history.Count > MaxHistoryEntries) history.RemoveAt(0);
    }

    private async Task Sample(Yandex p, int run, int epoch)
    {
        sampling = true;
        try {
            long started = Now;
            int requested = ComputeEffectiveVolume(started);
            var t = await p.Read(requested);
            if (!Same(p, run, epoch)) return;
            var f = bridge.Read(out bool busy);
            long now = Now;
            if (busy) { Silence(); return; }
            f = station.Observe(f, now);
            if (!f.Fresh(now) || f.Role != role || now - started > 300 || t == null || NeedsGuestConfirmation) {
                dial.Clear();
                if (f.Role == role && !NeedsGuestConfirmation) station.LateSample(f, t, now);
                else station.Clear();
                Silence();
                Status = "Нет свежих данных игры или плеера";
                return;
            }
            if (IsGuest && guestTarget != (f.HasProgram(now) ? (f.Song, f.Album) : default)) {
                Silence();
                return; // Pulse will start a fresh transaction for the newest selection.
            }
            bool prevAuth = authRequired;
            authRequired = t.AuthRequired || p.AuthPage;
            DesktopBar = t.DesktopBar || !p.IsNarrowViewport;
            if (authRequired) AuthChecked = false;
            else if (t.Ready) AuthChecked = true;
            if (authRequired && !prevAuth) log.Write("auth", "Yandex Music requires login");

            if (AuthRequired) {
                dial.Clear();
                Silence();
                station.Clear();
                bridge.Write(now, role);
                tuner.ResetTarget();
                pendingLike = null;
                Status = "Войдите в Яндекс Музыку в окне плеера.";
                return;
            }
            bool sameSong = !IsGuest || (f.HasProgram(now) && t.Matches(f));
            Title = !sameSong ? "Станция хоста" : string.IsNullOrWhiteSpace(t.Title) ? "Яндекс Музыка" : t.Title.Trim();
            Artist = sameSong ? t.Artist?.Trim() ?? string.Empty : "";
            DisplayTitle = sameSong ? t.DisplayTitle : Title;
            TrackLiked = sameSong && t.Liked;
            currentTrackId = sameSong ? t.Id : 0;
            currentTrackAlbum = sameSong ? t.Album : 0;
            lastTrackPlaying = sameSong && t.Playing;

            Command? historyCommand = null;
            ulong historyId = 0, historyAlbum = 0;
            if (pendingHistoryTrack is var (hid, halbum, deadline)) {
                if (!IsHost || now > deadline) {
                    pendingHistoryTrack = null;
                } else if (t.Id == hid && (halbum == 0 || t.Album == halbum)) {
                    if (t.Playing) {
                        pendingHistoryTrack = null;
                    } else {
                        tuner.PrepareHostNavigation();
                        if (f.NeedsHost && now >= nextAttempt) {
                            historyCommand = Command.Start;
                            historyId = t.Id;
                            historyAlbum = t.Album;
                        }
                    }
                } else {
                    tuner.PrepareHostNavigation();
                    if (f.NeedsHost && t.Page == hid && (halbum == 0 || t.PageAlbum == halbum) && now >= nextAttempt) {
                        historyCommand = Command.Select;
                        historyId = hid;
                        historyAlbum = halbum;
                    }
                }
            }

            // Never leak the previous song while a history request is loading.
            var d = pendingHistoryTrack != null ? new Decision(Command.Quiet) : tuner.Decide(f, t, now);
            bool live = d.Command is Command.Listen or Command.Relay;
            long sampledAt = started + (now - started) / 2;
            dial.Observe(f, t, d.Command, sampledAt);
            station.Sample(f, t, d.Command, sampledAt);
            PublishStation(f, now);
            TrackPositionMs = t.Valid && sameSong ? t.Position : 0;
            TrackDurationMs = t.Valid && sameSong ? t.Duration : 0;
            var issue = d.Command == Command.Missing ? tuner.Issue : TuneIssue.None;
            if (reportedIssue != issue) {
                reportedIssue = issue;
                log.Write("station", $"Tuning issue: {issue}; sameTrack={t.Matches(f)}; samePage={t.PageMatches(f)}; ready={t.Ready}; playing={t.Playing}");
            }

            if (live && t.Valid) {
                RecordHistory(t);
                if (t.Id != lastOsdTrackId || t.Album != lastOsdTrackAlbum) {
                    lastOsdTrackId = t.Id;
                    lastOsdTrackAlbum = t.Album;
                    log.Write("track", "Playback started");
                    if (f.Seated) {
                        string sub = Artist.Length > 0 ? Artist : (IsHost ? "Хост • В эфире" : "Гость • В эфире");
                        EmitOsd(Title, sub, kind: OsdText.Track);
                    }
                }
            }

            int currentEff = ComputeEffectiveVolume(now);
            bool levelConfirmed = t.Level && requested == currentEff;
            if (d.Command == Command.Listen && !EffectiveMuted && currentEff > 0 && !Paused) {
                if (levelConfirmed) {
                    levelMismatchSince = 0;
                    mixer.Grant(boundPid, epoch, f, t, currentEff, now);
                    if (mixer.CanHear(boundPid, epoch, bridge.Read(), Now, currentEff, Enabled, EffectiveMuted, Paused)) {
                        p.AllowSound(epoch);
                        if (pendingFadeIn && !p.Muted) {
                            pendingFadeIn = false;
                            fadeStartAt = softFadeIn ? now : 0;
                        }
                    } else {
                        Silence();
                    }
                } else if (!p.Muted && mixer.Extend(boundPid, epoch, f, t, currentEff, now)) {
                    // Seamless volume/fade-in transition: keep audio uninterrupted during brief read-back window.
                    if (levelMismatchSince == 0) levelMismatchSince = now;
                    if (now - levelMismatchSince > LevelGraceMs) {
                        log.Write("warn", $"Volume level read-back timed out (>{LevelGraceMs}ms), silencing");
                        Silence();
                    }
                } else {
                    Silence();
                }
            } else if (d.Command == Command.Seek && !EffectiveMuted && currentEff > 0 && !Paused && !p.Muted &&
                       t.Matches(f) && t.Valid && t.Playing && f.HasProgram(now) && f.Seated) {
                // Keep audio uninterrupted during smooth in-track resync seek while safety invariants hold.
                if (levelConfirmed) {
                    levelMismatchSince = 0;
                    mixer.Grant(boundPid, epoch, f, t, currentEff, now);
                    if (!mixer.CanHear(boundPid, epoch, bridge.Read(), Now, currentEff, Enabled, EffectiveMuted, Paused)) {
                        Silence();
                    }
                } else if (mixer.Extend(boundPid, epoch, f, t, currentEff, now) &&
                           mixer.CanHear(boundPid, epoch, bridge.Read(), Now, currentEff, Enabled, EffectiveMuted, Paused)) {
                    if (levelMismatchSince == 0) levelMismatchSince = now;
                    if (now - levelMismatchSince > LevelGraceMs) {
                        log.Write("warn", $"Volume level read-back timed out (>{LevelGraceMs}ms), silencing");
                        Silence();
                    }
                } else {
                    Silence();
                }
            } else {
                Silence();
            }

            Status = d.Command switch
            {
                _ when AuthRequired => "Требуется вход в Яндекс Музыку",
                Command.Listen when EffectiveMuted || currentEff == 0 => "Звук выключен",
                Command.Listen when !t.DesktopBar && p.IsNarrowViewport && p.Muted => "Окно Яндекс Музыки слишком узкое — расширьте его для управления громкостью.",
                Command.Listen when !levelConfirmed && p.Muted => "Не удалось подтвердить громкость. Звук закрыт.",
                Command.Listen when HoldingDuck => $"Рация • {currentEff}% до отпускания клавиши",
                Command.Listen when Ducked => $"Приглушено до {currentEff}% • только у вас",
                Command.Listen => IsGuest ? "Слушаете станцию хоста" : "В эфире",
                Command.Relay => f.RelayGrace ? "Жду отклик гостей • у вас без звука" : "Эфир для других машин • у вас без звука",
                Command.Open or Command.Select => "Открываю трек хоста в Яндекс Музыке…",
                Command.Next => "Переключаю трек…",
                Command.Previous => "Предыдущий трек…",
                Command.Seek => "Сверяю время с хостом…",
                Command.Missing => TuningHint(tuner.Issue),
                _ when pendingHistoryTrack != null => "Открываю песню из истории…",
                _ when role == Role.Waiting => "Жду игровой сеанс",
                _ when Paused => "Эфир на паузе",
                _ when !f.Seated && !f.Listeners => "Звук включится в машине",
                _ when role == Role.Guest && !f.HasProgram(now) => "Жду эфир хоста",
                _ when role == Role.Guest && !t.Matches(f) => "Подключаюсь к текущей песне хоста…",
                _ when role == Role.Guest && !t.Playing => "Жду запуск песни в плеере…",
                _ when role == Role.Guest && tuner.Issue == TuneIssue.Duration => "Сверяю длительность записи…",
                _ when t.Id == 0 || !t.Playing => "Выберите трек в окне Яндекс Музыки",
                _ when !t.Reliable => "Жду подтверждения позиции плеера",
                _ => "Настраиваюсь…"
            };

            // Seek only on a freshly verified host sample. Do not project a requested position
            // into the station: other cars follow the real browser clock on the next sample.
            if (live && IsHost && dial.HasRequest && dial.Take(bridge.Read(), Now, Paused) is { } seek) {
                bool accepted = await p.SeekHost(seek);
                if (!Same(p, run, epoch)) return;
                nextRead = 0;
                if (!accepted) {
                    Status = "Плеер не принял перемотку. Попробуйте ещё раз.";
                    EmitOsd("Перемотка недоступна", "Проверьте плеер", warning: true, kind: OsdText.Plain);
                }
                return;
            }

            // Process queued Like toggle without interrupting active playback.
            if (pendingLike is { } requestedLike) {
                pendingLike = null;
                if (sameSong && CanLike(requestedLike, t)) {
                    bool wasLiked = t.Liked;
                    bool likedOk = await p.Act(Command.Like, t.Id, t.Album, 0);
                    if (!Same(p, run, epoch)) return;
                    if (likedOk) {
                        TrackLiked = !wasLiked;
                        log.Write("player", TrackLiked ? "Liked" : "Unliked");
                        EmitOsd(TrackLiked ? "♥ Нравится" : "Лайк снят", DisplayTitle);
                    }
                }
            }

            // Finish host history replay if navigating to a track page or starting the selected track.
            if (historyCommand is Command hcmd) {
                var lastHistory = bridge.Read();
                if (!Same(p, run, epoch) || !lastHistory.Fresh(Now) || lastHistory.Role != role || !lastHistory.NeedsHost) return;
                tuner.PrepareHostNavigation();
                bool actedOk = await p.Act(hcmd, historyId, historyAlbum, 0);
                if (!Same(p, run, epoch)) return;
                if (actedOk) {
                    tuner.Sent(hcmd, now);
                    nextAttempt = now + (hcmd == Command.Select ? 1500 : 700);
                    log.Write("host", $"History replay sent {hcmd}");
                } else {
                    nextAttempt = now + 900;
                }
                return;
            }

            if (live || d.Command is Command.Quiet or Command.Missing || now < nextAttempt) return;
            // No await between the last authoritative sample and dispatching one whitelisted control.
            var last = bridge.Read(out bool writing);
            if (writing || !Same(p, run, epoch)) return;
            long dispatchAt = Now;
            last = station.Observe(last, dispatchAt);
            if (!StationControl.CanSend(d.Command, f, last, dispatchAt, Paused, guestConfirmed)) return;
            if (d.Command == Command.Open) {
                tuner.Sent(d.Command, now);
                log.Write("sync", "Opening host track");
                p.OpenTrack(last);
                return;
            }
            ulong id = d.Command == Command.Select ? last.Song : t.Id;
            ulong album = d.Command == Command.Select ? last.Album : t.Album;
            bool sent;
            try { sent = await p.Act(d.Command, id, album, d.Target); }
            catch (TimeoutException) {
                // Next/Previous may already have succeeded in the page. Never replay an unknown outcome.
                if (Same(p, run, epoch) && d.Command is Command.Next or Command.Previous) tuner.CancelSkip();
                throw;
            }
            if (!Same(p, run, epoch)) return;
            if (sent) {
                tuner.Sent(d.Command, now);
                if (d.Command is Command.Seek or Command.Select or Command.Next or Command.Previous)
                    log.Write("sync", $"Sent {d.Command} (target={d.Target})");
            } else {
                tuner.Rejected(d.Command, now);
                nextAttempt = now + 900;
                log.Write("warn", $"Player did not confirm {d.Command}; sameTrack={t.Matches(f)}; samePage={t.PageMatches(f)}");
                Status = IsGuest ? "Плеер пока не подтвердил команду…" : "Проверьте воспроизведение в плеере.";
            }
        } catch (TimeoutException) {
            if (!Same(p, run, epoch)) return;
            Silence();
            station.Clear();
            nextRead = Now + 800;
            Status = "Плеер не ответил вовремя. Повторяю подключение…";
            dial.Clear();
            log.Write("warn", "Player timeout, keeping station attached");
        } catch (Exception ex) {
            log.Write("error", $"Sample exception: {ex.GetType().Name}");
            if (Enabled && player == p && serial == run && p.Generation == epoch)
                Disconnect("Плеер не отвечает. Подключите радио заново.");
        } finally {
            sampling = false;
        }
    }

    public DiagSnapshot GetDiagnostics()
    {
        var checks = new List<DiagCheck>(6);

        // 1. WebView2 Runtime
        string wv2 = DiagnosticLog.GetWebView2Version();
        bool hasWv2 = wv2 != "Не найден";
        checks.Add(new DiagCheck(
            "WebView2 Runtime",
            hasWv2 ? DiagLevel.Ok : DiagLevel.Error,
            hasWv2 ? $"Установлен ({wv2})" : "Не найден Microsoft Edge WebView2 Runtime"));

        // 2. Yandex Music player & auth
        if (player == null) {
            checks.Add(new DiagCheck("Плеер Яндекс Музыки", DiagLevel.Info, "Окно плеера не открыто"));
        } else if (AuthRequired) {
            checks.Add(new DiagCheck("Плеер Яндекс Музыки", DiagLevel.Warn, "Требуется вход в аккаунт Яндекс Музыки"));
        } else if (Ready && !DesktopBar) {
            checks.Add(new DiagCheck("Плеер Яндекс Музыки", DiagLevel.Warn, "Узкое (мобильное) окно плеера — расширьте окно Яндекс Музыки"));
        } else if (Ready) {
            checks.Add(new DiagCheck("Плеер Яндекс Музыки", DiagLevel.Ok, "Готов"));
        } else {
            checks.Add(new DiagCheck("Плеер Яндекс Музыки", DiagLevel.Warn, "Загружается или открыта не страница music.yandex.ru"));
        }

        // 3. Game process & bridge
        if (boundPid > 0 && !bridge.Exited) {
            checks.Add(new DiagCheck("Игра Dirt Town", DiagLevel.Ok, $"Подключено к dirttown.exe (PID {boundPid})"));
        } else if (Enabled) {
            checks.Add(new DiagCheck("Игра Dirt Town", DiagLevel.Warn, "Процесс dirttown.exe или shared memory не найден"));
        } else {
            checks.Add(new DiagCheck("Игра Dirt Town", DiagLevel.Info, "Радио ещё не подключено"));
        }

        // 4. Native WINMM.dll adapter
        if (!HasFreshFrame) {
            checks.Add(new DiagCheck(
                "Адаптер WINMM.dll",
                Enabled ? DiagLevel.Error : DiagLevel.Info,
                Enabled ? "Нет свежего кадра от WINMM.dll" : "Ожидание подключения"));
        } else if (AdapterOutdated) {
            checks.Add(new DiagCheck(
                "Адаптер WINMM.dll",
                DiagLevel.Warn,
                $"Устаревший адаптер (0x{AdapterVersion:X8}), установите адаптер из текущего выпуска"));
        } else {
            uint maj = (AdapterVersion >> 24) & 0xFFu;
            uint min = (AdapterVersion >> 16) & 0xFFu;
            uint pat = (AdapterVersion >> 8) & 0xFFu;
            string roleName = role switch { Role.Host => "Хост", Role.Guest => "Гость", Role.Solo => "Один игрок", _ => "Ожидание" };
            checks.Add(new DiagCheck(
                "Адаптер WINMM.dll",
                DiagLevel.Ok,
                FormattableString.Invariant($"Активен v{maj}.{min}.{pat} • {roleName} • {(InVehicle ? "в машине" : "пешком")}")));
        }

        // 5. Sync & co-op network
        if (!Enabled || !HasFreshFrame) {
            checks.Add(new DiagCheck("Синхронизация и сеть", DiagLevel.Info, "Нет активного эфира"));
        } else if (IsGuest) {
            var syncLevel = SyncHealth switch
            {
                SyncState.Synced => DiagLevel.Ok,
                SyncState.Missing or SyncState.Desynced => DiagLevel.Error,
                SyncState.Waiting or SyncState.Idle => DiagLevel.Info,
                _ => DiagLevel.Warn
            };
            string sign = DriftMs > 0 ? "+" : "";
            checks.Add(new DiagCheck(
                "Синхронизация и сеть",
                syncLevel,
                $"Гость • {SyncLabel(SyncHealth)} • Δ {sign}{DriftMs} мс • RTT {RttMs} мс • пиров: {ConnectedPeers}"));
        } else if (IsHost) {
            checks.Add(new DiagCheck(
                "Синхронизация и сеть",
                SyncHealth == SyncState.Synced ? DiagLevel.Ok : DiagLevel.Info,
                $"Хост • слушателей в машинах: {SeatedListeners} • пиров: {ConnectedPeers}"));
        } else {
            checks.Add(new DiagCheck("Синхронизация и сеть", DiagLevel.Info, $"Ожидание игровой сессии • пиров: {ConnectedPeers}"));
        }

        // 6. Audio & volume
        int eff = EffectiveVolume;
        if (Muted || volume == 0) {
            checks.Add(new DiagCheck("Звук и громкость", DiagLevel.Warn, $"Звук выключен (громкость {volume}%, mute={(Muted ? "да" : "нет")})"));
        } else if (muteWhenUnfocused && !gameFocused) {
            checks.Add(new DiagCheck("Звук и громкость", DiagLevel.Info, "Приглушено: окно игры не в фокусе"));
        } else if (Attenuated) {
            checks.Add(new DiagCheck("Звук и громкость", DiagLevel.Info, $"Приглушение активно ({eff}% из {volume}%)"));
        } else if (Enabled && InVehicle && player != null && !player.Muted) {
            checks.Add(new DiagCheck("Звук и громкость", DiagLevel.Ok, $"Звук открыт ({eff}%)"));
        } else if (Enabled && !InVehicle) {
            checks.Add(new DiagCheck("Звук и громкость", DiagLevel.Info, $"Готов ({volume}%), включится при посадке в машину"));
        } else {
            checks.Add(new DiagCheck("Звук и громкость", DiagLevel.Info, $"Громкость {volume}%"));
        }

        string hint =
            !hasWv2 ? "Установите Microsoft Edge WebView2 Runtime и перезапустите пульт."
            : AuthRequired ? "Откройте окно Яндекс Музыки и войдите в свой аккаунт."
            : player == null ? "Нажмите «Открыть Яндекс Музыку» и войдите в аккаунт."
            : !Enabled ? "Подтвердите согласие и нажмите «Подключить радио»."
            : !HasFreshFrame ? "Запустите Dirt Town и убедитесь, что WINMM.dll установлен в папке игры."
            : AdapterOutdated ? "Закройте игру и замените WINMM.dll и DirtRadio.exe парой из одного выпуска."
            : NeedsGuestConfirmation ? ConfirmationHint
            : SyncHealth == SyncState.Missing ? TuningHint(tuner.Issue)
            : Broadcasting && !InVehicle ? "Эфир продолжается для других машин. У вас звук выключен до посадки."
            : (Muted || volume == 0) ? "Увеличьте громкость или снимите «Без звука»."
            : !InVehicle ? "Сядьте в автомобиль в Dirt Town — звук включится автоматически."
            : (IsGuest && !HasHostProgram) ? "Ожидание эфира хоста — хост должен включить трек в своём пульте."
            : "Все системы работают штатно.";

        int errors = 0, warns = 0;
        foreach (var c in checks) {
            if (c.Level == DiagLevel.Error) errors++;
            else if (c.Level == DiagLevel.Warn) warns++;
        }
        string summary = errors > 0 ? $"Проблемы: {errors} ош., {warns} пред."
            : warns > 0 ? $"Предупреждения: {warns}"
            : "Всё в порядке";

        return new DiagSnapshot(checks, hint, summary);
    }

    internal static string TuningHint(TuneIssue issue) => issue switch
    {
        TuneIssue.SignIn => "Войдите в Яндекс Музыку в окне плеера.",
        TuneIssue.Duration => "Длительность записи отличается. Нажмите «К эфиру».",
        TuneIssue.Start => "Плеер на паузе. Нажмите ▶ в плеере или «К эфиру».",
        TuneIssue.Selection => "Плеер не выбрал песню хоста. Нажмите «К эфиру».",
        TuneIssue.Timeline => "Нет позиции песни. Нажмите «К эфиру».",
        _ => "Не загрузилась карточка песни. Нажмите «К эфиру»."
    };

    private static string SyncLabel(SyncState s) => s switch
    {
        SyncState.Synced => "синхронно",
        SyncState.Adjusting => "подстройка",
        SyncState.Buffering => "буферизация",
        SyncState.Desynced => "рассинхрон",
        SyncState.Missing => "не удалось подключиться",
        SyncState.Waiting => "ожидание",
        _ => "неактивно"
    };
}

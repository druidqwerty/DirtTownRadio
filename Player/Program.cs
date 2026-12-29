using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DirtRadio;

internal static class Program
{
    internal static string AppVersion
    {
        get {
            var info = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info)) {
                int plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }
            return typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.5.0-preview.1";
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        using var singleton = new Mutex(true, @"Local\DirtTownRadio.Player.v1", out bool first);
        if (!first) return;
        try { RadioSettings.SavePlayerPath(ConsoleWindow.DefaultFolder, Environment.ProcessPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var launch = LaunchOptions.Parse(args);
        ApplicationConfiguration.Initialize();
        Application.Run(new ConsoleWindow(launch));
    }
}

internal sealed partial class ConsoleWindow : Form
{
    private enum AutoConnectPhase { Idle, OpeningPlayer, WaitingReady, Done, Stopped }

    internal static readonly string DefaultFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DirtTownRadio");

    private readonly LaunchOptions launch;
    private readonly string folder;
    private readonly RadioSettings settings;
    private readonly Radio radio;
    private readonly System.Windows.Forms.Timer pulse = new() { Interval = 40 };
    private readonly ToolTip toolTip = new();
    private readonly OverlayHud overlay = new();
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip trayMenu;
    private readonly ToolStripMenuItem trayMuteItem, trayDuckItem, trayPauseItem, trayNextItem, trayPrevItem;
    private readonly Icon trayIcon, windowIcon;

    private readonly StationBrand brand = new();
    private readonly ReceiverFace face = new();
    private readonly TrackTimeScale timeline = new();
    private readonly CheckBox consent, autoLaunch, autoConnect, guestSubscription;
    private readonly Label terms, autoLabel, autoConnectLabel, guestLabel, guestNote;
    private readonly Label mode, syncBadge, track, artist, state, level, quality;
    private readonly RadioButtonKey arm, mute, duck, like, prev, pause, next, resync, apply, library;
    private readonly RadioButtonKey historyBtn, diagBtn, settingsBtn, bookmark;
    private readonly TrackBar slider;
    private bool saveFailed;

    private Process? watchedGame;
    private IntPtr lastGameHwnd;
    private bool closing, qualityBusy, wasOn, shownOnce, exitImmediately, userDisconnected, updatingChecks;
    private AutoConnectPhase autoPhase = AutoConnectPhase.Idle;
    private string? autoStatusOverride;
    private long saveAfter, nextGameCheck, nextAutoScan, autoStartedAt;
    private readonly HotkeyReader hotkeyReader = new();

    protected override bool ShowWithoutActivation => launch.AutoStart && !shownOnce;

    public ConsoleWindow(LaunchOptions launch = default, string? settingsFolder = null)
    {
        this.launch = launch;
        folder = string.IsNullOrWhiteSpace(settingsFolder) ? DefaultFolder : settingsFolder;
        settings = RadioSettings.Load(folder);
        radio = new Radio(launch.GamePid, settings, settingsFolder);
        radio.NotifyOsd += OnRadioOsd;

        if (launch.AutoStart && launch.GamePid > 0) {
            watchedGame = AttachWatchedGame(launch.GamePid);
            if (watchedGame == null) exitImmediately = true;
        }

        trayIcon = CreateAmberIcon();
        windowIcon = (Icon)trayIcon.Clone();

        trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Показать пульт", null, (_, _) => RestoreWindow());
        trayMenu.Items.Add("Показать Яндекс Музыку", null, (_, _) => OpenPlayer());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMuteItem = new ToolStripMenuItem("Без звука", null, (_, _) => {
            radio.Mute();
            settings.Muted = radio.Muted;
            ScheduleSave();
            RefreshPanel();
        });
        trayDuckItem = new ToolStripMenuItem("Приглушить", null, (_, _) => {
            radio.ToggleDuck();
            RefreshPanel();
        });
        trayPauseItem = new ToolStripMenuItem("Пауза", null, (_, _) => {
            radio.Toggle();
            RefreshPanel();
        });
        trayNextItem = new ToolStripMenuItem("Следующий", null, (_, _) => radio.Next());
        trayPrevItem = new ToolStripMenuItem("Предыдущий", null, (_, _) => radio.Previous());
        trayMenu.Items.AddRange([trayMuteItem, trayDuckItem, trayPauseItem, trayNextItem, trayPrevItem, new ToolStripSeparator()]);
        trayMenu.Items.Add("Выход", null, (_, _) => Close());
        trayMenu.Opening += (_, _) => UpdateTrayMenu();

        tray = new NotifyIcon {
            Icon = trayIcon,
            Text = "Dirt Town Radio",
            ContextMenuStrip = trayMenu,
            Visible = false
        };
        tray.DoubleClick += (_, _) => RestoreWindow();

        Text = "Dirt Town Radio  /  Яндекс Музыка";
        Icon = windowIcon;
        SuspendLayout();
        // All coordinates, including those changed at runtime, use the same logical grid.
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        BackColor = Coal;
        ForeColor = Paper;
        Font = new Font("Segoe UI", 10);

        Controls.Add(brand);
        historyBtn = AddDeckKey("История", OpenHistory, utility: true);
        diagBtn = AddDeckKey("Диагностика", OpenDiagnostics, utility: true);
        settingsBtn = AddDeckKey("Настройки", OpenSettings, utility: true);

        Controls.Add(face);
        mode = Caption("", 8.5f, Accent, bold: true, parent: face);
        syncBadge = Caption("", 8.5f, Dim, true, ContentAlignment.MiddleRight, face);
        syncBadge.MouseEnter += ShowSyncDetails;
        track = Caption("", 17f, Paper, bold: true, parent: face);
        artist = Caption("", 10f, Dim, parent: face);
        face.Controls.Add(timeline);
        timeline.SeekRequested += radio.RequestSeek;
        toolTip.SetToolTip(timeline, "Ведущий: нажмите на шкалу или используйте ← / → для перемотки на 10 секунд");
        state = Caption("", 9.5f, Paper, parent: face);
        state.AccessibleName = "Статус радио";

        level = Caption("", 10f, Accent, true, ContentAlignment.MiddleRight);
        slider = new VolumeDial {
            Minimum = 0, Maximum = 100, Value = Math.Clamp(settings.Volume, 0, 100),
            SmallChange = 5, LargeChange = 10, TickStyle = TickStyle.None,
            AutoSize = false, AccessibleName = "Громкость радио"
        };
        slider.ValueChanged += (_, _) => {
            radio.Volume = slider.Value;
            settings.Volume = slider.Value;
            UpdateVolumeLabel();
            ScheduleSave();
        };
        Controls.Add(slider);

        mute = AddDeckKey("Без звука", () => {
            radio.Mute();
            settings.Muted = radio.Muted;
            ScheduleSave();
            RefreshPanel();
        });
        duck = AddDeckKey("Приглушить", () => { radio.ToggleDuck(); RefreshPanel(); });
        like = AddDeckKey("♥ Лайк", () => { radio.Like(); RefreshPanel(); });
        bookmark = AddDeckKey("☆", () => { radio.ToggleBookmark(); RefreshPanel(); });
        bookmark.AccessibleName = "Закладка на трек";
        bookmark.Font = new Font("Segoe UI Symbol", 15f);
        prev = AddDeckKey("◄", radio.Previous, symbol: Symbol.Previous);
        prev.AccessibleName = "Предыдущий трек";
        pause = AddDeckKey("Пауза эфира", () => { radio.Toggle(); RefreshPanel(); }, symbol: Symbol.Pause);
        next = AddDeckKey("►", radio.Next, symbol: Symbol.Next);
        next.AccessibleName = "Следующий трек";
        resync = AddDeckKey("К эфиру", () => { radio.ResyncNow(); RefreshPanel(); }, symbol: Symbol.Sync);
        resync.AccessibleDescription = "Синхронизировать трек и позицию с хостом";
        pause.Primary = resync.Primary = true;
        UpdateHotkeyHint();

        apply = AddDeckKey("Превосходное", SetQuality);
        toolTip.SetToolTip(apply, "Выбрать качество «Превосходное» только в окне радио");
        quality = Caption("", 8.75f, Dim, align: ContentAlignment.MiddleCenter);
        library = AddDeckKey("Открыть Яндекс Музыку", OpenPlayer);
        toolTip.SetToolTip(library, "Открыть плеер Яндекс Музыки для входа или выбора трека");

        (consent, terms) = Choice("Я вошёл и разрешаю радио управлять моей библиотекой:\n" +
            "включать трек хоста, менять позицию и громкость,\nвыбирать качество «Превосходное».", false);
        (autoLaunch, autoLabel) = Choice("Запускать пульт вместе с игрой", settings.AutoStart);
        autoLaunch.CheckedChanged += (_, _) => {
            if (updatingChecks) return;
            settings.AutoStart = autoLaunch.Checked;
            SaveSettingsSafe();
        };

        (autoConnect, autoConnectLabel) = Choice("Подключаться автоматически после входа", settings.AutoConnect);
        autoConnect.CheckedChanged += (_, _) => {
            if (updatingChecks) return;
            if (autoConnect.Checked && !consent.Checked && !radio.Enabled) {
                updatingChecks = true;
                autoConnect.Checked = false;
                updatingChecks = false;
                return;
            }
            settings.AutoConnect = autoConnect.Checked;
            if (!settings.AutoConnect) {
                autoPhase = AutoConnectPhase.Stopped;
                autoStatusOverride = null;
            } else if (!radio.Enabled) {
                autoPhase = AutoConnectPhase.Idle;
                userDisconnected = false;
            }
            SaveSettingsSafe();
            RefreshPanel();
        };
        toolTip.SetToolTip(autoConnectLabel, "Включается после согласия на управление библиотекой. Если вход сохранён, радио подключится само.");

        // This local declaration is independent of login, library consent and auto-connect.
        (guestSubscription, guestLabel) = Choice("Подтверждаю, что у меня есть подписка на Яндекс Музыку",
            settings.GuestSubscriptionConfirmed);
        guestNote = Caption("Сохраняется один раз. Вход в свой аккаунт Яндекса обязателен.", 8.75f, Dim);
        toolTip.SetToolTip(guestLabel, "Радио не проверяет подписку. Снимите отметку, чтобы отключить приём станции.");
        guestSubscription.CheckedChanged += (_, _) => {
            settings.GuestSubscriptionConfirmed = guestSubscription.Checked;
            radio.ApplySettings(settings);
            SaveSettingsSafe();
            RefreshPanel();
        };

        arm = AddDeckKey("Подключить радио", () => {
            if (radio.Enabled) {
                userDisconnected = true;
                autoPhase = AutoConnectPhase.Stopped;
                autoStatusOverride = null;
                radio.Disconnect();
                consent.Checked = false;
            } else if (consent.Checked && radio.Ready && !radio.AuthRequired) {
                userDisconnected = false;
                autoPhase = AutoConnectPhase.Done;
                autoStatusOverride = null;
                radio.Arm();
                SetQuality();
            }
            RefreshPanel();
        });

        consent.CheckedChanged += (_, _) => { if (!updatingChecks) RefreshPanel(); };
        RefreshPanel();
        if (settings.WindowX is int wx && settings.WindowY is int wy && IsPositionVisible(wx, wy, Width)) {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(wx, wy);
            FitToScreen();
        } else {
            StartPosition = FormStartPosition.CenterScreen;
        }
        HandleCreated += (_, _) => ArrangePanel(force: true);
        DpiChanged += (_, _) => BeginInvoke(new Action(() => ArrangePanel(force: true)));
        Move += (_, _) => {
            if (shownOnce && !closing && WindowState == FormWindowState.Normal) {
                settings.WindowX = Location.X;
                settings.WindowY = Location.Y;
                ScheduleSave();
            }
        };

        pulse.Tick += OnPulseTick;
        Shown += (_, _) => {
            if (exitImmediately) { Close(); return; }
            shownOnce = true;
            tray.Visible = true;
            pulse.Start();
        };
        FormClosing += Shutdown;
        ResumeLayout(true);
    }

    private async void OpenPlayer()
    {
        if (closing) return;
        autoStatusOverride = null;
        await radio.ShowPlayer(false);
        if (!closing && !IsDisposed) RefreshPanel();
    }

    private void OnPulseTick(object? sender, EventArgs e)
    {
        if (closing) return;
        long now = Environment.TickCount64;
        if (watchedGame != null && now >= nextGameCheck) {
            nextGameCheck = now + 400;
            if (GameExited(watchedGame)) { Close(); return; }
        }

        bool focused = UpdateGameFocus();
        radio.Pulse();
        StepAutoConnect(now);
        Hotkeys(focused);
        RefreshPanel();
        if (saveAfter > 0 && now >= saveAfter) SaveSettingsSafe();
    }

    private bool UpdateGameFocus()
    {
        IntPtr fg = GetForegroundWindow();
        bool focused = false;
        if (fg != IntPtr.Zero && GetWindowThreadProcessId(fg, out int fgPid) != 0 && fgPid != 0) {
            int expectedPid = radio.GamePid != 0 ? radio.GamePid : launch.GamePid;
            if (expectedPid != 0 && fgPid == expectedPid) {
                focused = true;
                lastGameHwnd = fg;
            }
        }
        if (!focused && radio.GameFocused) overlay.Dismiss();
        radio.GameFocused = focused;
        return focused;
    }

    private void StepAutoConnect(long now)
    {
        if (!settings.AutoConnect || radio.Enabled || userDisconnected) return;
        if (autoPhase == AutoConnectPhase.Idle) {
            if (!RadioSettings.HasLibraryProfile(folder)) return;
            bool shouldTrigger = launch.AutoStart || (watchedGame != null && !GameExited(watchedGame));
            if (!shouldTrigger && now >= nextAutoScan) {
                nextAutoScan = now + 1500;
                shouldTrigger = HasSingleRunningGame();
            }
            if (!shouldTrigger) return;

            autoPhase = AutoConnectPhase.OpeningPlayer;
            autoStartedAt = now;
            autoStatusOverride = "Автоподключение: открываю Яндекс Музыку…";
            radio.Log.Write("autoconnect", "Starting background auto-connect");
            _ = BeginAutoConnectAsync();
            return;
        }

        if (autoPhase is AutoConnectPhase.OpeningPlayer or AutoConnectPhase.WaitingReady &&
            (radio.AuthRequired || radio.Player?.AuthPage == true)) {
            autoPhase = AutoConnectPhase.Stopped;
            autoStatusOverride = "Требуется вход в Яндекс Музыку";
            radio.Log.Write("autoconnect", "Stopped: authentication required");
            return;
        }

        if (autoPhase == AutoConnectPhase.WaitingReady) {
            if (radio.Ready && radio.AuthChecked && !radio.AuthRequired) {
                autoPhase = AutoConnectPhase.Done;
                autoStatusOverride = null;
                updatingChecks = true;
                consent.Checked = true;
                updatingChecks = false;
                radio.Arm();
                SetQuality();
                radio.Log.Write("autoconnect", "Armed automatically");
                return;
            }
            if (radio.Player == null) {
                autoPhase = AutoConnectPhase.Stopped;
                autoStatusOverride = null;
                return;
            }
            if (now - autoStartedAt > 25000) {
                autoPhase = AutoConnectPhase.Stopped;
                autoStatusOverride = "Автоподключение: не удалось дождаться плеера";
                radio.Log.Write("autoconnect", "Timed out waiting for ready player");
            }
        }
    }

    private async System.Threading.Tasks.Task BeginAutoConnectAsync()
    {
        try {
            await radio.ShowPlayer(minimizedNoActivate: true);
            if (!closing && autoPhase == AutoConnectPhase.OpeningPlayer) {
                autoPhase = AutoConnectPhase.WaitingReady;
            }
        } catch (Exception) {
            if (!closing && autoPhase == AutoConnectPhase.OpeningPlayer) {
                autoPhase = AutoConnectPhase.Stopped;
                autoStatusOverride = "Автоподключение не удалось";
            }
        }
    }

    private static bool HasSingleRunningGame()
    {
        Process[] list = Process.GetProcessesByName("dirttown");
        try { return list.Length == 1; }
        finally { foreach (var p in list) p.Dispose(); }
    }

    private IntPtr ResolveGameWindowHandle()
    {
        if (lastGameHwnd != IntPtr.Zero && IsWindow(lastGameHwnd)) {
            if (GetWindowThreadProcessId(lastGameHwnd, out int pid) != 0 && (radio.GamePid == 0 || pid == radio.GamePid)) {
                return lastGameHwnd;
            }
        }
        int targetPid = radio.GamePid != 0 ? radio.GamePid : launch.GamePid;
        if (targetPid > 0) {
            try {
                using var proc = Process.GetProcessById(targetPid);
                if (!proc.HasExited && proc.MainWindowHandle != IntPtr.Zero) {
                    lastGameHwnd = proc.MainWindowHandle;
                    return lastGameHwnd;
                }
            } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        return IntPtr.Zero;
    }

    private void OnRadioOsd(OsdEvent ev)
    {
        if (closing || IsDisposed) return;
        if (InvokeRequired) {
            try { BeginInvoke(new Action<OsdEvent>(OnRadioOsd), ev); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            return;
        }
        if (!settings.OsdEnabled || !radio.GameFocused) return;
        IntPtr hwnd = ResolveGameWindowHandle();
        if (hwnd == IntPtr.Zero || hwnd != GetForegroundWindow() || IsIconic(hwnd)) return;
        overlay.ShowNotification(ev, settings, hwnd, forceShow: false);
    }

    private void OpenSettings()
    {
        using var dialog = new SettingsDialog(settings, previewSettings => {
            bool hasTrack = radio.TrackDurationMs > 0;
            var sample = new OsdEvent(hasTrack ? radio.Title : "Дорога на север",
                hasTrack ? radio.Artist : "Пример карточки в игре",
                Progress: new AirTime(hasTrack ? radio.TrackPositionMs : 64000,
                    hasTrack ? radio.TrackDurationMs : 182000, $"ПРЕДПРОСМОТР   ·   {radio.EffectiveVolume} %"));
            overlay.ShowNotification(sample, previewSettings, IntPtr.Zero, forceShow: true);
        });
        var result = dialog.ShowDialog(this);
        overlay.Dismiss();
        if (result != DialogResult.OK) return;

        var updated = dialog.Result;
        settings.OsdEnabled = updated.OsdEnabled;
        settings.OsdHideTitles = updated.OsdHideTitles;
        settings.OsdCorner = updated.OsdCorner;
        settings.OsdDurationSec = updated.OsdDurationSec;
        settings.OsdOpacityPercent = updated.OsdOpacityPercent;
        settings.DuckPercent = updated.DuckPercent;
        settings.SoftFadeIn = updated.SoftFadeIn;
        settings.MuteWhenUnfocused = updated.MuteWhenUnfocused;
        settings.Hotkeys = new Dictionary<HotkeyAction, HotkeyBinding>(updated.Hotkeys);

        hotkeyReader.Reset();
        radio.SetHoldDuck(false);
        radio.ApplySettings(settings);
        UpdateHotkeyHint();
        SaveSettingsSafe();
        RefreshPanel();
    }

    private void OpenDiagnostics()
    {
        using var dialog = new DiagnosticsDialog(radio, folder, Program.AppVersion);
        dialog.ShowDialog(this);
    }

    private void OpenHistory()
    {
        using var dialog = new HistoryDialog(radio);
        dialog.ShowDialog(this);
        RefreshPanel();
    }

    private void RestoreWindow()
    {
        if (closing || IsDisposed) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void UpdateTrayMenu()
    {
        trayMuteItem.Text = radio.Muted ? "Вернуть звук" : "Без звука";
        trayMuteItem.Checked = radio.Muted;
        trayDuckItem.Text = radio.Ducked ? "Обычная громкость" : "Приглушить";
        trayDuckItem.Checked = radio.Ducked;
        bool hostActive = radio.Enabled && radio.IsHost;
        trayPauseItem.Available = trayNextItem.Available = trayPrevItem.Available = hostActive;
        trayPauseItem.Text = radio.Paused ? "Продолжить" : "Пауза";
    }

    private static bool IsPositionVisible(int x, int y, int width)
    {
        var probe = new Rectangle(x, y, Math.Max(120, width), 40);
        return Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(probe));
    }

    private static Process? AttachWatchedGame(int pid)
    {
        Process? proc = null;
        try {
            proc = Process.GetProcessById(pid);
            if (!proc.HasExited && string.Equals(proc.ProcessName, "dirttown", StringComparison.OrdinalIgnoreCase)) return proc;
        } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        proc?.Dispose();
        return null;
    }

    private static bool GameExited(Process proc)
    {
        try { return proc.HasExited; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return true; }
    }

    private string qualityResult = "";

    private async void SetQuality()
    {
        if (qualityBusy || radio.AuthRequired || radio.Player is not { Active: true } current) return;
        qualityBusy = true;
        qualityResult = "";
        RefreshPanel();
        var result = await Quality.SelectSuperb(current);
        if (closing || IsDisposed) return;
        qualityBusy = false;
        if (radio.Player == current) {
            qualityResult = result;
            toolTip.SetToolTip(apply, result);
        }
        RefreshPanel();
    }

    private void ScheduleSave() => saveAfter = Environment.TickCount64 + 400;

    private void SaveSettingsSafe()
    {
        saveAfter = 0;
        try {
            RadioSettings.Save(folder, settings);
            saveFailed = false;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            saveFailed = true;
        }
    }

    private void Shutdown(object? sender, FormClosingEventArgs e)
    {
        closing = true;
        pulse.Stop();
        radio.NotifyOsd -= OnRadioOsd;
        if (!exitImmediately) {
            if (WindowState == FormWindowState.Normal && shownOnce) {
                settings.WindowX = Location.X;
                settings.WindowY = Location.Y;
            }
            SaveSettingsSafe();
        }
        radio.Disconnect();
        try { tray.Visible = false; } catch (Exception) { }
        try {
            if (!overlay.IsDisposed) {
                overlay.Hide();
                overlay.Close();
            }
        } catch (Exception) { }
        watchedGame?.Dispose();
        watchedGame = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            radio.NotifyOsd -= OnRadioOsd;
            pulse.Dispose();
            try { tray.Visible = false; } catch (Exception) { }
            tray.Dispose();
            trayMenu.Dispose();
            trayIcon.Dispose();
            windowIcon.Dispose();
            if (!overlay.IsDisposed) overlay.Dispose();
            toolTip.Dispose();
            watchedGame?.Dispose();
            watchedGame = null;
        }
        base.Dispose(disposing);
    }

    private void UpdateVolumeLabel()
    {
        level.Text = radio.Volume + " %";
        level.ForeColor = radio.Muted ? Dim : Accent;
    }

    private void UpdateHotkeyHint()
    {
        string Binding(HotkeyAction action) => settings.GetHotkey(action).Format();
        void Hint(Control control, string text, HotkeyAction action) =>
            toolTip.SetToolTip(control, $"{text}   ·   {Binding(action)}");

        toolTip.SetToolTip(slider, $"Громкость в игре: {Binding(HotkeyAction.VolumeUp)} / {Binding(HotkeyAction.VolumeDown)}");
        Hint(mute, "Выключить или вернуть звук", HotkeyAction.Mute);
        Hint(duck, $"Рация: держите {Binding(HotkeyAction.HoldDuck)}. Переключить приглушение:", HotkeyAction.Duck);
        Hint(bookmark, "Закладка до закрытия пульта • не ставит лайк", HotkeyAction.Bookmark);
        Hint(historyBtn, "История и закладки. Карточка в игре:", HotkeyAction.NowPlaying);
        Hint(like, "Добавить трек в любимые или убрать из любимых", HotkeyAction.Like);
        Hint(prev, "Предыдущий трек", HotkeyAction.Previous);
        Hint(pause, "Приостановить или продолжить эфир", HotkeyAction.Pause);
        Hint(next, "Следующий трек", HotkeyAction.Next);
        Hint(resync, "Сверить трек и позицию с хостом", HotkeyAction.Resync);
    }

    private void RefreshPanel()
    {
        bool on = radio.Enabled;
        bool reset = wasOn && !on;
        wasOn = on;
        bool playerReady = radio.Ready && !radio.AuthRequired;
        if (reset || radio.Player == null || radio.AuthRequired) {
            updatingChecks = true;
            consent.Checked = false;
            updatingChecks = false;
        }
        if (on || (playerReady && radio.AuthChecked)) autoStatusOverride = null;
        if ((radio.Player == null || radio.AuthRequired) && qualityResult.Length > 0) {
            qualityResult = "";
            toolTip.SetToolTip(apply, "Выбрать качество «Превосходное» только в окне радио");
        }
        apply.Enabled = !qualityBusy && playerReady;
        apply.Text = qualityBusy ? "Настраиваю…" : on ? "Превосходное" : "Качество: Превосходное";
        quality.Text = saveFailed ? "Не удалось сохранить настройки на этом ПК" : qualityResult;
        quality.ForeColor = saveFailed || qualityResult == Quality.Manual ? Accent : Dim;
        library.Text = on ? "Яндекс Музыка" : radio.Player == null ? "Открыть Яндекс Музыку" : "Показать Яндекс Музыку";
        library.Primary = radio.AuthRequired || (!on && !(playerReady && radio.AuthChecked));
        consent.Enabled = !on && playerReady;
        autoConnect.Enabled = settings.AutoConnect || consent.Checked || on;
        terms.ForeColor = consent.Enabled ? Paper : Dim;
        autoConnectLabel.ForeColor = autoConnect.Enabled ? Paper : Dim;
        arm.Enabled = on || (consent.Checked && playerReady);
        arm.Text = on ? "Отключить радио" : "Подключить радио";
        arm.Primary = !on;

        prev.Enabled = pause.Enabled = next.Enabled = on && radio.IsHost;
        resync.Enabled = on && radio.IsGuest && radio.HasHostProgram && radio.InVehicle &&
            !radio.AuthRequired && !radio.NeedsGuestConfirmation;
        guestSubscription.Enabled = on && radio.IsGuest;
        guestLabel.ForeColor = radio.NeedsGuestConfirmation ? Accent : Dim;
        guestLabel.Text = guestSubscription.Checked ? "Подписка • моя отметка на этом ПК" : guestSubscription.AccessibleName;
        like.Enabled = on && playerReady && !radio.NeedsGuestConfirmation && (!radio.IsGuest || radio.HasHostProgram);
        pause.Text = radio.Paused ? "Продолжить" : "Пауза эфира";
        pause.IconShape = radio.Paused ? Symbol.Play : Symbol.Pause;
        mute.Text = radio.Muted ? "Вернуть звук" : "Без звука";
        mute.ForeColor = radio.Muted ? Accent : Paper;
        duck.Text = radio.HoldingDuck ? $"Рация: {radio.EffectiveVolume} %" : radio.Ducked ? $"Тише: {radio.EffectiveVolume} %" : "Приглушить";
        duck.ForeColor = radio.Attenuated ? Accent : Paper;
        bookmark.Enabled = radio.CanBookmark;
        bool saved = radio.Bookmarked;
        bookmark.Text = saved ? "★" : "☆";
        bookmark.ForeColor = saved ? Accent : Paper;
        bookmark.AccessibleDescription = saved ? "Убрать из закладок" : "В закладки до закрытия пульта";
        like.Text = radio.TrackLiked ? "♥ В любимых" : "♥ Лайк";
        like.ForeColor = radio.TrackLiked ? HeartRed : Paper;
        UpdateVolumeLabel();

        string role = radio.CurrentRole switch {
            Role.Host => "ХОСТ", Role.Guest => "ГОСТЬ", Role.Solo => "ОДИН ИГРОК", _ => "ОЖИДАНИЕ"
        };
        string seat = radio.InVehicle ? "В машине" : "Вне машины";
        string listeners = radio.IsHost && radio.SeatedListeners > 0 ? $"   ·   Слушают: {radio.SeatedListeners}" : "";
        mode.Text = !on ? "ПОДКЛЮЧЕНИЕ" : !radio.HasFreshFrame ? "ОЖИДАНИЕ ИГРЫ" : $"{role}   /   {seat}{listeners}";
        UpdateSyncBadge();
        track.Text = string.IsNullOrWhiteSpace(radio.Title) ? "Яндекс Музыка" : radio.Title;
        artist.Text = autoStatusOverride != null && autoStatusOverride != radio.Status ? autoStatusOverride
            : !string.IsNullOrWhiteSpace(radio.Artist) ? radio.Artist
            : !on ? "Один эфир для всех машин"
            : radio.IsGuest ? "Песни выбирает ведущий" : "Яндекс Музыка";
        // Never substitute connection prompts, timing or quality messages for the live status.
        state.Text = radio.Status;
        timeline.SetTime(radio.TrackPositionMs, radio.TrackDurationMs, radio.SeekTarget);
        ArrangePanel();
    }

    private void UpdateSyncBadge()
    {
        (syncBadge.Text, syncBadge.ForeColor) = radio switch {
            { AuthRequired: true } => ("●  НУЖЕН ВХОД", Accent),
            { Enabled: false, Player: null } => ("●  ОТКЛЮЧЕНО", Dim),
            { Enabled: false, Ready: true, AuthChecked: true } => radio.DesktopBar
                ? ("●  ПЛЕЕР ГОТОВ", OkGreen) : ("●  УЗКОЕ ОКНО", Accent),
            { Enabled: false } => ("●  ЗАГРУЗКА…", Accent),
            { Broadcasting: true, InVehicle: false } => ("●  ЭФИР ДЛЯ ГОСТЕЙ", Accent),
            { NeedsGuestConfirmation: true } => ("●  ПОДТВЕРЖДЕНИЕ", Accent),
            { SyncHealth: SyncState.Missing } => ("●  Нужна помощь", Accent),
            { AdapterOutdated: true } => ("●  ОБНОВИТЕ WINMM.dll", ErrRed),
            { HasFreshFrame: false } => ("●  ОЖИДАНИЕ", Dim),
            { IsHost: true, Paused: true } => ("●  ПАУЗА", Accent),
            { Broadcasting: true } => ("●  В ЭФИРЕ", Accent),
            { SyncHealth: SyncState.Synced, IsGuest: true } => ("●  СИНХРОННО", OkGreen),
            { SyncHealth: SyncState.Synced } => ("●  В ЭФИРЕ", Accent),
            { SyncHealth: SyncState.Adjusting } => ("●  ПОДСТРОЙКА", Accent),
            { SyncHealth: SyncState.Buffering } => ("●  БУФЕРИЗАЦИЯ", Accent),
            { SyncHealth: SyncState.Desynced } => ("●  РАССИНХРОН", ErrRed),
            _ => ("●  ОЖИДАНИЕ", Dim)
        };
    }

    private void ShowSyncDetails(object? sender, EventArgs e)
    {
        toolTip.SetToolTip(syncBadge, radio.IsGuest && radio.HasFreshFrame
            ? $"Смещение: {radio.DriftMs:+0;-0;0} мс   ·   RTT: {radio.RttMs} мс"
            : radio.AdapterOutdated ? "Обновите WINMM.dll" : "");
    }

    private static Icon CreateAmberIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            DrawMark(g);
        }
        IntPtr hIcon = bmp.GetHicon();
        try {
            using var raw = Icon.FromHandle(hIcon);
            return (Icon)raw.Clone();
        } finally {
            DestroyIcon(hIcon);
        }
    }

    private void Hotkeys(bool gameFocused)
    {
        var (triggered, held) = hotkeyReader.Poll(radio.Enabled && gameFocused, settings.Hotkeys,
            static key => (GetAsyncKeyState(key) & 0x8000) != 0);
        radio.SetHoldDuck(held);

        if (triggered is not { } action) return;
        switch (action) {
            case HotkeyAction.VolumeUp:
                slider.Value = Math.Min(100, slider.Value + 5);
                break;
            case HotkeyAction.VolumeDown:
                slider.Value = Math.Max(0, slider.Value - 5);
                break;
            case HotkeyAction.Mute:
                radio.Mute();
                settings.Muted = radio.Muted;
                ScheduleSave();
                break;
            case HotkeyAction.Duck:
                radio.ToggleDuck();
                break;
            case HotkeyAction.NowPlaying:
                radio.ShowNowPlaying();
                break;
            case HotkeyAction.Bookmark:
                radio.ToggleBookmark();
                break;
            case HotkeyAction.Next:
                radio.Next();
                break;
            case HotkeyAction.Previous:
                radio.Previous();
                break;
            case HotkeyAction.Pause:
                radio.Toggle();
                break;
            case HotkeyAction.Like:
                radio.Like();
                break;
            case HotkeyAction.Resync:
                radio.ResyncNow();
                break;
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr hIcon);
}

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
            return typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.3.0-preview.1";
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

internal sealed class ConsoleWindow : Form
{
    private enum AutoConnectPhase { Idle, OpeningPlayer, WaitingReady, Done, Stopped }

    private static readonly Color Coal = Color.FromArgb(25, 29, 32);
    private static readonly Color PanelInk = Color.FromArgb(39, 45, 49);
    private static readonly Color Accent = Color.FromArgb(255, 192, 63);
    private static readonly Color Dim = Color.FromArgb(188, 199, 205);
    private static readonly Color Paper = Color.FromArgb(244, 246, 245);
    private static readonly Color OkGreen = Color.FromArgb(88, 214, 141);
    private static readonly Color ErrRed = Color.FromArgb(235, 96, 96);
    private static readonly Color InfoGray = Color.FromArgb(164, 176, 184);
    private static readonly Color HeartRed = Color.FromArgb(235, 92, 114);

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

    private readonly CheckBox consent, autoLaunch, autoConnect;
    private readonly Label mode, syncBadge, track, state, level, quality, hotkeyHint, guide;
    private readonly Button arm, mute, duck, like, prev, pause, next, resync, apply, library;
    private readonly Button historyBtn, diagBtn, settingsBtn;
    private readonly TrackBar slider;

    private Process? watchedGame;
    private IntPtr lastGameHwnd;
    private bool closing, qualityBusy, wasOn, shownOnce, exitImmediately, userDisconnected, updatingChecks;
    private AutoConnectPhase autoPhase = AutoConnectPhase.Idle;
    private string? autoStatusOverride;
    private long saveAfter, nextGameCheck, nextAutoScan, autoStartedAt;
    private readonly bool[] prevVkDown = new bool[256];

    protected override bool ShowWithoutActivation => launch.AutoStart && !shownOnce;

    public ConsoleWindow(LaunchOptions launch = default, string? settingsFolder = null)
    {
        this.launch = launch;
        folder = string.IsNullOrWhiteSpace(settingsFolder) ? DefaultFolder : settingsFolder;
        settings = RadioSettings.Load(folder);
        radio = new Radio(launch.GamePid, settings);
        radio.NotifyOsd += OnRadioOsd;

        if (launch.AutoStart && launch.GamePid > 0) {
            watchedGame = AttachWatchedGame(launch.GamePid);
            if (watchedGame == null) exitImmediately = true;
        }

        trayIcon = CreateAmberIcon();
        windowIcon = (Icon)trayIcon.Clone();

        trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Показать пульт", null, (_, _) => RestoreWindow());
        trayMenu.Items.Add("Показать Яндекс Музыку", null, async (_, _) => {
            if (!closing) await radio.ShowPlayer(false);
        });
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
        ClientSize = new Size(576, 654);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Coal;
        ForeColor = Paper;
        Font = new Font("Segoe UI", 10);

        if (settings.WindowX is int wx && settings.WindowY is int wy && IsPositionVisible(wx, wy, ClientSize.Width)) {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(wx, wy);
        } else {
            StartPosition = FormStartPosition.CenterScreen;
        }

        // Header + utility buttons
        Caption("DIRT TOWN  /  RADIO", 20, 14, 240, 26, 13.5f, Accent, true);
        historyBtn = CompactButton("История", 274, 13, 82, 28, OpenHistory);
        diagBtn = CompactButton("Диагностика", 362, 13, 102, 28, OpenDiagnostics);
        settingsBtn = CompactButton("Настройки", 470, 13, 86, 28, OpenSettings);

        // Broadcast card
        var face = new Panel { BackColor = PanelInk, Bounds = new Rectangle(20, 49, 536, 128) };
        Controls.Add(face);
        mode = Caption("ОЖИДАНИЕ ПОДКЛЮЧЕНИЯ", 14, 8, 244, 20, 8.5f, Accent, true, parent: face);
        syncBadge = Caption("● ОТКЛЮЧЕНО", 264, 8, 258, 20, 8.5f, InfoGray, true, ContentAlignment.MiddleRight, parent: face);
        track = Caption("Яндекс Музыка", 14, 32, 508, 34, 13.5f, Paper, true, parent: face);
        state = Caption("Радио отключено", 14, 70, 508, 50, 9f, Dim, parent: face);

        // Volume
        int initial = Math.Clamp(settings.Volume, 0, 100);
        Caption("Громкость", 20, 185, 180, 22, 10.5f, Paper, true);
        level = Caption(initial + " %", 210, 185, 346, 22, 10.5f, Accent, true, ContentAlignment.MiddleRight);
        slider = new TrackBar {
            Minimum = 0,
            Maximum = 100,
            Value = initial,
            SmallChange = 5,
            LargeChange = 10,
            TickFrequency = 5,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Bounds = new Rectangle(16, 211, 544, 32),
            AccessibleName = "Громкость радио"
        };
        slider.ValueChanged += (_, _) => {
            radio.Volume = slider.Value;
            settings.Volume = slider.Value;
            UpdateVolumeLabel();
            ScheduleSave();
        };
        Controls.Add(slider);

        // Audio + transport rows
        mute = ActionButton("Без звука", 20, 250, 174, 34, () => {
            radio.Mute();
            settings.Muted = radio.Muted;
            ScheduleSave();
            RefreshPanel();
        });
        duck = ActionButton("Приглушить", 201, 250, 174, 34, () => {
            radio.ToggleDuck();
            RefreshPanel();
        });
        like = ActionButton("♥ Лайк", 382, 250, 174, 34, () => {
            radio.Like();
            RefreshPanel();
        });

        prev = ActionButton("◄", 20, 290, 74, 34, () => radio.Previous());
        prev.AccessibleName = "Предыдущий трек";
        pause = ActionButton("Пауза эфира", 101, 290, 204, 34, () => {
            radio.Toggle();
            RefreshPanel();
        });
        next = ActionButton("►", 312, 290, 74, 34, () => radio.Next());
        next.AccessibleName = "Следующий трек";
        resync = ActionButton("Ресинк", 393, 290, 163, 34, () => {
            radio.ResyncNow();
            RefreshPanel();
        });
        resync.AccessibleName = "Ресинхронизация гостя";

        toolTip.SetToolTip(prev, "Предыдущий трек (только хост)");
        toolTip.SetToolTip(next, "Следующий трек (только хост)");
        toolTip.SetToolTip(resync, "Принудительная синхронизация с хостом (только гость)");
        toolTip.SetToolTip(duck, "Временно приглушить музыку (уровень задаётся в Настройках)");
        toolTip.SetToolTip(like, "Отметить текущий трек как понравившийся");

        // Dynamic hotkeys hint
        hotkeyHint = Caption("", 20, 330, 536, 20, 8.25f, Dim);
        UpdateHotkeyHint();

        // Quality & Yandex Music
        apply = ActionButton("Превосходное", 20, 358, 154, 34, () => SetQuality());
        quality = Caption("Настройка качества в окне радио.\nОбычное приложение не затрагивается.", 184, 354, 372, 42, 8.5f, Dim);
        library = ActionButton("Открыть Яндекс Музыку", 20, 402, 536, 36, async () => {
            autoStatusOverride = null;
            await radio.ShowPlayer(false);
        });

        guide = Caption("Войдите в Яндекс Музыку. Хост выбирает трек в этом окне.\nГостям не нужен общий плейлист или скачанные песни.", 20, 444, 536, 34, 9f, Paper);

        // Consent + AutoStart + AutoConnect checkboxes
        const string promise = "Я вошёл и разрешаю радио управлять моей библиотекой:\nвключать трек хоста, менять позицию и громкость,\nвыбирать качество «Превосходное».";
        consent = new CheckBox { Bounds = new Rectangle(22, 486, 20, 50), AccessibleName = promise };
        Controls.Add(consent);
        var terms = Caption(promise, 46, 484, 510, 54, 9f, Dim);
        terms.Click += (_, _) => { if (consent.Enabled) consent.Checked = !consent.Checked; };

        const string autoText = "Запускать пульт вместе с игрой";
        autoLaunch = new CheckBox {
            Bounds = new Rectangle(22, 544, 20, 20),
            Checked = settings.AutoStart,
            AccessibleName = autoText
        };
        Controls.Add(autoLaunch);
        var autoLabel = Caption(autoText, 46, 542, 510, 24, 9f, Dim);
        autoLabel.Click += (_, _) => autoLaunch.Checked = !autoLaunch.Checked;
        autoLaunch.CheckedChanged += (_, _) => {
            if (updatingChecks) return;
            settings.AutoStart = autoLaunch.Checked;
            SaveSettingsSafe();
        };

        const string autoConnectText = "Подключаться автоматически после входа";
        autoConnect = new CheckBox {
            Bounds = new Rectangle(22, 572, 20, 20),
            Checked = settings.AutoConnect,
            AccessibleName = autoConnectText
        };
        Controls.Add(autoConnect);
        var autoConnectLabel = Caption(autoConnectText, 46, 570, 510, 24, 9f, Dim);
        autoConnectLabel.Click += (_, _) => { if (autoConnect.Enabled) autoConnect.Checked = !autoConnect.Checked; };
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
        toolTip.SetToolTip(autoConnect, "Включается после согласия на управление библиотекой. Если вход сохранён, радио подключится само.");

        arm = ActionButton("Подключить радио", 20, 602, 536, 38, () => {
            if (radio.Enabled) {
                userDisconnected = true;
                autoPhase = AutoConnectPhase.Stopped;
                autoStatusOverride = null;
                radio.Disconnect();
                consent.Checked = false;
            } else if (consent.Checked && radio.Ready) {
                userDisconnected = false;
                autoPhase = AutoConnectPhase.Done;
                autoStatusOverride = null;
                radio.Arm();
                SetQuality();
            }
            RefreshPanel();
        }, main: true);

        consent.CheckedChanged += (_, _) => RefreshPanel();

        Move += (_, _) => {
            if (shownOnce && !closing && WindowState == FormWindowState.Normal) {
                settings.WindowX = Location.X;
                settings.WindowY = Location.Y;
                ScheduleSave();
            }
        };

        pulse.Tick += OnPulseTick;

        RefreshPanel();
        Shown += (_, _) => {
            if (exitImmediately) { Close(); return; }
            shownOnce = true;
            tray.Visible = true;
            pulse.Start();
        };
        FormClosing += Shutdown;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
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
            if (radio.Ready && radio.AuthChecked) {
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
            if (!closing) {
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
        if (!settings.OsdEnabled) return;
        IntPtr hwnd = ResolveGameWindowHandle();
        if (!radio.GameFocused && hwnd == IntPtr.Zero) return;
        if (hwnd != IntPtr.Zero && IsIconic(hwnd)) return;
        overlay.ShowNotification(ev, settings, hwnd, forceShow: false);
    }

    private void OpenSettings()
    {
        using var dialog = new SettingsDialog(settings, previewSettings => {
            var sample = new OsdEvent(
                radio.DisplayTitle,
                "Предпросмотр уведомления поверх игры",
                VolumePercent: radio.EffectiveVolume,
                Muted: radio.Muted);
            overlay.ShowNotification(sample, previewSettings, IntPtr.Zero, forceShow: true);
        });
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var updated = dialog.Result;
        settings.OsdEnabled = updated.OsdEnabled;
        settings.OsdCorner = updated.OsdCorner;
        settings.OsdDurationSec = updated.OsdDurationSec;
        settings.OsdOpacityPercent = updated.OsdOpacityPercent;
        settings.DuckPercent = updated.DuckPercent;
        settings.SoftFadeIn = updated.SoftFadeIn;
        settings.MuteWhenUnfocused = updated.MuteWhenUnfocused;
        settings.Hotkeys = new Dictionary<HotkeyAction, HotkeyBinding>(updated.Hotkeys);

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
        trayPauseItem.Enabled = hostActive;
        trayPauseItem.Text = radio.Paused ? "Продолжить" : "Пауза";
        trayNextItem.Enabled = hostActive;
        trayPrevItem.Enabled = hostActive;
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

    private async void SetQuality()
    {
        if (qualityBusy || radio.Player is not { Active: true } current) return;
        qualityBusy = true;
        apply.Enabled = false;
        quality.Text = "Проверяю выбор в плеере…";
        var result = await Quality.SelectSuperb(current);
        if (!closing) {
            quality.Text = radio.Player == current ? result : "Нет подключения к плееру";
            qualityBusy = false;
        }
    }

    private void ScheduleSave() => saveAfter = Environment.TickCount64 + 400;

    private void SaveSettingsSafe()
    {
        saveAfter = 0;
        try {
            RadioSettings.Save(folder, settings);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            level.Text = radio.Volume + " % • не сохранено";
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
        if (radio.Muted) {
            level.Text = $"{radio.Volume} % • без звука";
        } else if (radio.Ducked) {
            level.Text = $"{radio.Volume} % → {radio.EffectiveVolume} %";
        } else {
            level.Text = radio.Volume + " %";
        }
    }

    private void UpdateHotkeyHint()
    {
        string volUp = settings.GetHotkey(HotkeyAction.VolumeUp).Format();
        string volDn = settings.GetHotkey(HotkeyAction.VolumeDown).Format();
        string muteKey = settings.GetHotkey(HotkeyAction.Mute).Format();
        string duckKey = settings.GetHotkey(HotkeyAction.Duck).Format();
        string nextKey = settings.GetHotkey(HotkeyAction.Next).Format();
        hotkeyHint.Text = $"В игре: {volUp} / {volDn} громк.  •  {muteKey} звук  •  {duckKey} тише  •  {nextKey} след.";
    }

    private void RefreshPanel()
    {
        bool on = radio.Enabled;
        bool reset = wasOn && !on;
        wasOn = on;
        if (reset || radio.Player == null) {
            updatingChecks = true;
            consent.Checked = false;
            updatingChecks = false;
        }
        apply.Enabled = !qualityBusy && radio.Ready;
        library.Text = radio.Player == null ? "Открыть Яндекс Музыку" : "Показать плеер Яндекс Музыки";
        consent.Enabled = !on && radio.Ready;
        autoConnect.Enabled = settings.AutoConnect || consent.Checked || on;
        arm.Enabled = on || (consent.Checked && radio.Ready);
        arm.Text = on ? "Отключить радио" : "Подключить радио";

        bool hostOn = on && radio.IsHost;
        prev.Enabled = pause.Enabled = next.Enabled = hostOn;
        resync.Enabled = on && radio.IsGuest;
        like.Enabled = on && radio.Ready;

        pause.Text = radio.Paused ? "Продолжить" : "Пауза эфира";
        mute.Text = radio.Muted ? "Вернуть звук" : "Без звука";
        duck.Text = radio.Ducked ? "Приглушено" : "Приглушить";
        duck.ForeColor = radio.Ducked ? Accent : Paper;
        like.Text = radio.TrackLiked ? "♥ В любимых" : "♥ Лайк";
        like.ForeColor = radio.TrackLiked ? HeartRed : Paper;

        UpdateVolumeLabel();

        if (radio.HasFreshFrame) {
            string roleText = radio.CurrentRole switch {
                Role.Host => "ХОСТ",
                Role.Guest => "ГОСТЬ",
                Role.Solo => "ОДИН ИГРОК",
                _ => "ОЖИДАНИЕ"
            };
            string seatText = radio.InVehicle ? "В МАШИНЕ" : "ВНЕ МАШИНЫ";
            mode.Text = radio.IsHost && radio.SeatedListeners > 0
                ? $"{roleText} / {seatText} • СЛУШАЮТ: {radio.SeatedListeners}"
                : $"{roleText} / {seatText}";
        } else {
            mode.Text = radio.Info.Length == 0 ? "ОЖИДАНИЕ ПОДКЛЮЧЕНИЯ" : radio.Info.ToUpperInvariant();
        }

        bool signedIn = radio.Player != null && radio.Ready && !radio.AuthRequired && (radio.AuthChecked || radio.Enabled);
        guide.Text = signedIn
            ? "Вход в Яндекс Музыку выполнен. Хост выбирает трек в окне плеера.\nГостям не нужен общий плейлист или скачанные песни."
            : "Войдите в Яндекс Музыку. Хост выбирает трек в этом окне.\nГостям не нужен общий плейлист или скачанные песни.";

        UpdateSyncBadge();
        track.Text = string.IsNullOrWhiteSpace(radio.DisplayTitle) ? radio.Title : radio.DisplayTitle;
        if (autoStatusOverride != null) {
            state.Text = autoStatusOverride;
        } else if (!on && signedIn && radio.DesktopBar && consent.Checked) {
            state.Text = "Готово к подключению • нажмите «Подключить радио»";
        } else {
            state.Text = radio.Status;
        }
    }

    private void UpdateSyncBadge()
    {
        if (radio.AdapterOutdated) {
            syncBadge.Text = "● ОБНОВИТЕ WINMM.dll";
            syncBadge.ForeColor = ErrRed;
            return;
        }
        if (!radio.Enabled) {
            if (radio.Player != null && radio.AuthRequired) {
                syncBadge.Text = "● НУЖЕН ВХОД";
                syncBadge.ForeColor = Accent;
            } else if (radio.Player != null && radio.Ready && radio.AuthChecked) {
                syncBadge.Text = radio.DesktopBar ? "● ВХОД ВЫПОЛНЕН" : "● УЗКОЕ ОКНО";
                syncBadge.ForeColor = radio.DesktopBar ? OkGreen : Accent;
            } else if (radio.Player != null) {
                syncBadge.Text = "● ЗАГРУЗКА…";
                syncBadge.ForeColor = Accent;
            } else {
                syncBadge.Text = "● ОТКЛЮЧЕНО";
                syncBadge.ForeColor = InfoGray;
            }
            return;
        }
        string sign = radio.DriftMs >= 0 ? "+" : "";
        switch (radio.SyncHealth) {
            case SyncState.Synced:
                syncBadge.Text = radio.IsGuest
                    ? $"● СИНХРОННО Δ {sign}{radio.DriftMs} мс • RTT {radio.RttMs} мс"
                    : "● В ЭФИРЕ";
                syncBadge.ForeColor = OkGreen;
                break;
            case SyncState.Adjusting:
                syncBadge.Text = $"● ПОДСТРОЙКА Δ {sign}{radio.DriftMs} мс";
                syncBadge.ForeColor = Accent;
                break;
            case SyncState.Buffering:
                syncBadge.Text = "● БУФЕРИЗАЦИЯ";
                syncBadge.ForeColor = Accent;
                break;
            case SyncState.Desynced:
                syncBadge.Text = $"● РАССИНХРОН Δ {sign}{radio.DriftMs} мс";
                syncBadge.ForeColor = ErrRed;
                break;
            case SyncState.Missing:
                syncBadge.Text = "● НЕТ ДОСТУПА";
                syncBadge.ForeColor = ErrRed;
                break;
            default:
                syncBadge.Text = "● ОЖИДАНИЕ";
                syncBadge.ForeColor = InfoGray;
                break;
        }
    }

    private Label Caption(string text, int x, int y, int w, int h, float size, Color color, bool bold = false,
        ContentAlignment align = ContentAlignment.MiddleLeft, Control? parent = null)
    {
        var label = new Label {
            Text = text,
            Bounds = new Rectangle(x, y, w, h),
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = align,
            ForeColor = color,
            UseMnemonic = false,
            AutoEllipsis = true
        };
        (parent ?? this).Controls.Add(label);
        return label;
    }

    private Button CompactButton(string text, int x, int y, int width, int height, Action action)
    {
        var b = new Button {
            Bounds = new Rectangle(x, y, width, height),
            FlatStyle = FlatStyle.Flat,
            Text = text,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            BackColor = PanelInk,
            ForeColor = Dim,
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => action();
        Controls.Add(b);
        return b;
    }

    private Button ActionButton(string text, int x, int y, int width, int height, Action action, bool main = false)
    {
        var b = new Button {
            Bounds = new Rectangle(x, y, width, height),
            FlatStyle = FlatStyle.Flat,
            Text = text,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            BackColor = main ? Accent : PanelInk,
            ForeColor = main ? Coal : Paper,
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => action();
        b.Paint += (_, e) => {
            if (b.Enabled) return;
            e.Graphics.Clear(main ? Color.FromArgb(80, 70, 44) : PanelInk);
            TextRenderer.DrawText(e.Graphics, b.Text, b.Font, b.ClientRectangle, main ? Accent : Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        };
        Controls.Add(b);
        return b;
    }

    private static Icon CreateAmberIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Coal);
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var ring = new Pen(Accent, 2.5f);
            g.DrawEllipse(ring, 2, 2, 28, 28);
            using var wavePen = new Pen(Accent, 2.2f);
            g.DrawArc(wavePen, 7, 7, 18, 18, -45, 90);
            g.DrawArc(wavePen, 7, 7, 18, 18, 135, 90);
            using var dot = new SolidBrush(Accent);
            g.FillEllipse(dot, 12, 12, 8, 8);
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
        if (!radio.Enabled || !gameFocused) {
            Array.Clear(prevVkDown);
            return;
        }

        bool ctrlDown = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        bool altDown = (GetAsyncKeyState(0x12) & 0x8000) != 0;
        bool shiftDown = (GetAsyncKeyState(0x10) & 0x8000) != 0;

        HotkeyAction? triggered = null;
        foreach (var kv in settings.Hotkeys) {
            var bind = kv.Value;
            if (bind.IsEmpty || bind.VirtualKey is <= 0 or >= 256 || !bind.IsSafeForGame()) continue;
            bool vkDown = (GetAsyncKeyState(bind.VirtualKey) & 0x8000) != 0;
            bool rising = vkDown && !prevVkDown[bind.VirtualKey];
            if (rising && ctrlDown == bind.Ctrl && altDown == bind.Alt && shiftDown == bind.Shift) {
                triggered = kv.Key;
            }
        }

        foreach (var kv in settings.Hotkeys) {
            int vk = kv.Value.VirtualKey;
            if (vk is > 0 and < 256) {
                prevVkDown[vk] = (GetAsyncKeyState(vk) & 0x8000) != 0;
            }
        }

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

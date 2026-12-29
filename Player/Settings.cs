using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DirtRadio;

internal readonly record struct LaunchOptions(bool AutoStart, int GamePid)
{
    public static LaunchOptions Parse(string[] args)
    {
        bool autoStart = false;
        int gamePid = 0;
        if (args == null) return new LaunchOptions(false, 0);
        for (int i = 0; i < args.Length; ++i) {
            if (string.Equals(args[i], "--autostart", StringComparison.OrdinalIgnoreCase)) {
                autoStart = true;
            } else if (string.Equals(args[i], "--pid", StringComparison.OrdinalIgnoreCase) &&
                       i + 1 < args.Length &&
                       !args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                if (int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0)
                    gamePid = pid;
            }
        }
        return new LaunchOptions(autoStart, gamePid);
    }
}

internal enum OsdCorner { TopRight, TopLeft, BottomRight, BottomLeft }

internal enum HotkeyAction { VolumeUp, VolumeDown, Mute, Duck, Next, Previous, Pause, Like, Resync, HoldDuck, NowPlaying, Bookmark }

internal readonly record struct HotkeyBinding(bool Ctrl, bool Alt, bool Shift, int VirtualKey)
{
    public bool IsEmpty => VirtualKey <= 0;

    public bool IsSafeForGame()
    {
        if (IsEmpty) return true;
        if (Ctrl || Alt || Shift) {
            if (VirtualKey is < 0x08 or > 0xFE) return false;
            return VirtualKey is not (0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5));
        }
        return VirtualKey is (>= 0x70 and <= 0x7B)
            or (>= 0x60 and <= 0x6F)
            or (>= 0xB0 and <= 0xB3);
    }

    public string Format()
    {
        if (IsEmpty) return "Не назначено";
        var parts = new List<string>(4);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        parts.Add(FormatKey(VirtualKey));
        return string.Join(" + ", parts);
    }

    private static string FormatKey(int vk) => vk switch
    {
        0x26 => "↑",
        0x28 => "↓",
        0x27 => "→",
        0x25 => "←",
        0x20 => "Space",
        0x0D => "Enter",
        0x1B => "Esc",
        0x09 => "Tab",
        0x08 => "Backspace",
        0x2E => "Del",
        0x2D => "Ins",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PgUp",
        0x22 => "PgDn",
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1).ToString(CultureInfo.InvariantCulture),
        >= 0x60 and <= 0x69 => "Num" + (vk - 0x60).ToString(CultureInfo.InvariantCulture),
        0x6A => "Num*",
        0x6B => "Num+",
        0x6C => "NumSep",
        0x6D => "Num-",
        0x6E => "Num.",
        0x6F => "Num/",
        0xB0 => "MediaNext",
        0xB1 => "MediaPrev",
        0xB2 => "MediaStop",
        0xB3 => "MediaPlay",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => $"VK_0x{vk:X2}"
    };
}

internal sealed class RadioSettings
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public int Volume { get; set; } = 35;
    public bool Muted { get; set; } = false;
    public bool AutoStart { get; set; } = true;
    public bool AutoConnect { get; set; } = false;
    // A local acknowledgement only. Never a credential, a licence check or playback permission.
    public bool GuestSubscriptionConfirmed { get; set; }
    public bool OsdEnabled { get; set; } = true;
    public bool OsdHideTitles { get; set; } = false;
    public OsdCorner OsdCorner { get; set; } = OsdCorner.TopRight;
    public double OsdDurationSec { get; set; } = 3.5;
    public int OsdOpacityPercent { get; set; } = 88;
    public int DuckPercent { get; set; } = 15;
    public bool SoftFadeIn { get; set; } = true;
    public bool MuteWhenUnfocused { get; set; } = false;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public Dictionary<HotkeyAction, HotkeyBinding> Hotkeys { get; set; } = DefaultHotkeys();

    public static Dictionary<HotkeyAction, HotkeyBinding> DefaultHotkeys() => new()
    {
        [HotkeyAction.VolumeUp] = new(true, false, false, 38),
        [HotkeyAction.VolumeDown] = new(true, false, false, 40),
        [HotkeyAction.Mute] = new(true, false, false, 'M'),
        [HotkeyAction.Duck] = new(true, false, true, 'M'),
        [HotkeyAction.Next] = new(true, false, false, 39),
        [HotkeyAction.Previous] = new(true, false, false, 37),
        [HotkeyAction.Pause] = new(true, false, false, 'P'),
        [HotkeyAction.Like] = new(true, false, true, 'L'),
        [HotkeyAction.Resync] = new(true, false, true, 'R'),
        [HotkeyAction.HoldDuck] = new(true, false, true, 0x20),
        [HotkeyAction.NowPlaying] = new(true, false, true, 'I'),
        [HotkeyAction.Bookmark] = new(true, false, true, 'B'),
    };

    public RadioSettings Clone()
    {
        var copy = new RadioSettings
        {
            Volume = Volume,
            Muted = Muted,
            AutoStart = AutoStart,
            AutoConnect = AutoConnect,
            GuestSubscriptionConfirmed = GuestSubscriptionConfirmed,
            OsdEnabled = OsdEnabled,
            OsdHideTitles = OsdHideTitles,
            OsdCorner = OsdCorner,
            OsdDurationSec = OsdDurationSec,
            OsdOpacityPercent = OsdOpacityPercent,
            DuckPercent = DuckPercent,
            SoftFadeIn = SoftFadeIn,
            MuteWhenUnfocused = MuteWhenUnfocused,
            WindowX = WindowX,
            WindowY = WindowY,
            Hotkeys = Hotkeys != null
                ? new Dictionary<HotkeyAction, HotkeyBinding>(Hotkeys)
                : DefaultHotkeys()
        };
        copy.Normalize();
        return copy;
    }

    public HotkeyBinding GetHotkey(HotkeyAction action)
    {
        if (Hotkeys != null && Hotkeys.TryGetValue(action, out var binding)) return binding;
        // A missing action must not take a shortcut already assigned by the user.
        return DefaultHotkeys().TryGetValue(action, out var def) && Hotkeys?.ContainsValue(def) != true ? def : default;
    }

    private void Normalize()
    {
        Volume = Math.Clamp(Volume, 0, 100);
        if (!Enum.IsDefined(OsdCorner)) OsdCorner = OsdCorner.TopRight;
        OsdDurationSec = double.IsFinite(OsdDurationSec) ? Math.Clamp(OsdDurationSec, 1.5, 8.0) : 3.5;
        OsdOpacityPercent = Math.Clamp(OsdOpacityPercent, 30, 100);
        DuckPercent = Math.Clamp(DuckPercent, 5, 50);

        var defaults = DefaultHotkeys();
        Hotkeys ??= new Dictionary<HotkeyAction, HotkeyBinding>();
        foreach (var (action, def) in defaults) {
            if (!Hotkeys.TryGetValue(action, out var current)) {
                Hotkeys[action] = Hotkeys.ContainsValue(def) ? default : def;
            } else if (current.VirtualKey is < 0 or > 0xFE) {
                Hotkeys[action] = default;
            }
        }
    }

    public static RadioSettings Load(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return new RadioSettings();
        string settingsPath = Path.Combine(folder, "settings.json");
        try {
            if (File.Exists(settingsPath)) {
                string raw = File.ReadAllText(settingsPath, Utf8NoBom);
                var parsed = JsonSerializer.Deserialize<RadioSettings>(raw, JsonOptions);
                if (parsed != null) {
                    parsed.Normalize();
                    return parsed;
                }
                return new RadioSettings { AutoStart = LoadAutoStart(folder) };
            }

            // Legacy migration from volume.txt and autostart.txt
            var migrated = new RadioSettings
            {
                AutoStart = LoadAutoStart(folder)
            };
            string volumePath = Path.Combine(folder, "volume.txt");
            if (File.Exists(volumePath)) {
                string volText = File.ReadAllText(volumePath).Trim();
                if (int.TryParse(volText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                    migrated.Volume = Math.Clamp(v, 0, 100);
            }
            migrated.Normalize();
            return migrated;
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) {
            // Do not undo a launcher opt-out on the next save after malformed JSON.
            return new RadioSettings { AutoStart = LoadAutoStart(folder) };
        }
    }

    public static void Save(string folder, RadioSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var normalized = s.Clone();
        Directory.CreateDirectory(folder);

        string settingsPath = Path.Combine(folder, "settings.json");
        string settingsTmp = settingsPath + ".tmp";
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(settingsTmp, json, Utf8NoBom);
        File.Move(settingsTmp, settingsPath, true);

        SaveAutoStart(folder, normalized.AutoStart);

        string volumePath = Path.Combine(folder, "volume.txt");
        string volumeTmp = volumePath + ".tmp";
        File.WriteAllText(volumeTmp, normalized.Volume.ToString(CultureInfo.InvariantCulture), Utf8NoBom);
        File.Move(volumeTmp, volumePath, true);
    }

    public static bool LoadAutoStart(string folder)
    {
        try {
            string path = Path.Combine(folder, "autostart.txt");
            if (!File.Exists(path)) return true;
            return !File.ReadAllText(path).TrimStart().StartsWith('0');
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return true;
        }
    }

    public static void SaveAutoStart(string folder, bool enabled)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "autostart.txt");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, enabled ? "1" : "0", Utf8NoBom);
        File.Move(tmp, path, true);
    }

    public static void SavePlayerPath(string folder, string? processPath)
    {
        if (string.IsNullOrWhiteSpace(processPath) || !Path.IsPathFullyQualified(processPath)) return;
        if (!string.Equals(Path.GetFileName(processPath), "DirtRadio.exe", StringComparison.OrdinalIgnoreCase)) return;
        string path = Path.Combine(folder, "player_path.txt");
        byte[] target = Utf8NoBom.GetBytes(processPath);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(target)) return;
        Directory.CreateDirectory(folder);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, processPath, Utf8NoBom);
        File.Move(tmp, path, true);
    }

    public static bool HasLibraryProfile(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        try {
            string dir = Path.Combine(folder, "Library-v2");
            if (!Directory.Exists(dir)) return false;
            using var entries = Directory.EnumerateFileSystemEntries(dir).GetEnumerator();
            return entries.MoveNext();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace DirtRadio;

internal enum DiagLevel { Ok, Warn, Error, Info }

internal readonly record struct DiagCheck(string Name, DiagLevel Level, string Detail);

internal sealed record DiagSnapshot(IReadOnlyList<DiagCheck> Checks, string Hint, string Summary);

internal static class LogSanitizer
{
    private static readonly Regex SteamIdRegex = new(@"\b7656119\d{10}\b", RegexOptions.Compiled);
    private static readonly Regex UserPathRegex = new(@"(?i)\b[a-z]:[\\/]users[\\/][^\\/\s""'<>|;:]+", RegexOptions.Compiled);
    private static readonly Regex UrlQueryFragmentRegex = new(@"(?i)(https?://[^\s""'<>?#]+)[?#][^\s""'<>]*", RegexOptions.Compiled);
    private static readonly Regex AuthHeaderRegex = new(@"(?i)(\bauthorization\s*[:=]\s*)(?!\[REDACTED\])(?:(?:bearer|basic|oauth|token)\s+)?(?:""[^""]*""|'[^']*'|[^\s,;}\]]+)", RegexOptions.Compiled);
    private static readonly Regex CookieHeaderRegex = new(@"(?i)(\b(?:set-)?cookie\s*:\s*)(?!\[REDACTED\])[^\r\n]+", RegexOptions.Compiled);
    private static readonly Regex SecretPairRegex = new(@"(?i)(""?[a-z0-9_.-]*(?:token|cookie|sessionid|session_id|oauth|password|authorization)[a-z0-9_.-]*""?\s*[:=]\s*)(?!\[REDACTED\])(?:""[^""]*""|'[^']*'|[^\s,;}\]]+)", RegexOptions.Compiled);

    public static string Sanitize(string input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? string.Empty;

        string result = input;

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile)) {
            result = result.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            string fwd = userProfile.Replace('\\', '/');
            if (!string.Equals(fwd, userProfile, StringComparison.Ordinal))
                result = result.Replace(fwd, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }
        result = UserPathRegex.Replace(result, "%USERPROFILE%");

        result = UrlQueryFragmentRegex.Replace(result, "$1");
        result = SteamIdRegex.Replace(result, static m => "steam:***" + "_" + m.Value[^4..]);
        result = AuthHeaderRegex.Replace(result, "$1[REDACTED]");
        result = CookieHeaderRegex.Replace(result, "$1[REDACTED]");
        result = SecretPairRegex.Replace(result, "$1[REDACTED]");

        return result;
    }
}

internal sealed class DiagnosticLog
{
    private const int MaxEntries = 200;
    private const long MaxFileBytes = 65536;
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly object sync = new();
    private readonly Queue<string> entries = new(MaxEntries);
    private readonly string? logPath;
    private long bytesWritten;
    private bool fileDisabled;

    public DiagnosticLog(string? folder = null)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        logPath = Path.Combine(folder, "radio_player.log");
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllText(logPath, string.Empty, Utf8NoBom);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            fileDisabled = true;
        }
    }

    public void Write(string tag, string message)
    {
        string safeTag = string.IsNullOrWhiteSpace(tag) ? "info" : tag.Trim();
        string raw = $"[{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}] [{safeTag}] {message ?? string.Empty}";
        string line = LogSanitizer.Sanitize(raw).Replace('\r', ' ').Replace('\n', ' ');

        lock (sync) {
            if (entries.Count >= MaxEntries) entries.Dequeue();
            entries.Enqueue(line);

            if (logPath != null && !fileDisabled) {
                try {
                    string payload = line + "\n";
                    int byteCount = Utf8NoBom.GetByteCount(payload);
                    if (bytesWritten + byteCount <= MaxFileBytes) {
                        File.AppendAllText(logPath, payload, Utf8NoBom);
                        bytesWritten += byteCount;
                    } else {
                        fileDisabled = true;
                    }
                } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                    fileDisabled = true;
                }
            }
        }
    }

    public IReadOnlyList<string> Recent(int max = 150)
    {
        lock (sync) {
            if (max <= 0 || entries.Count == 0) return Array.Empty<string>();
            int take = Math.Min(max, entries.Count);
            int skip = entries.Count - take;
            var result = new List<string>(take);
            int index = 0;
            foreach (string entry in entries) {
                if (index++ >= skip) result.Add(entry);
            }
            return result;
        }
    }

    public string BuildSafeReport(DiagSnapshot snapshot, string appVersion, string folder)
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("=== Dirt Town Radio — Диагностический отчёт ===");
        sb.AppendLine("Без токенов, cookies, профиля Library-v2 и автоматической отправки.");
        sb.AppendLine(FormattableString.Invariant($"Время (UTC): {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC"));
        sb.AppendLine($"Версия пульта: {(string.IsNullOrWhiteSpace(appVersion) ? "unknown" : appVersion)}");
        sb.AppendLine($"ОС: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"WebView2: {GetWebView2Version()}");
        // A custom data folder may itself identify the user. Never export it.
        sb.AppendLine();

        if (snapshot != null) {
            sb.AppendLine($"Итог: {snapshot.Summary}");
            sb.AppendLine("--- Проверки ---");
            if (snapshot.Checks != null) {
                foreach (var check in snapshot.Checks) {
                    string badge = check.Level switch
                    {
                        DiagLevel.Ok => "OK",
                        DiagLevel.Warn => "WARN",
                        DiagLevel.Error => "ERR",
                        _ => "INFO"
                    };
                    sb.AppendLine($"[{badge}] {check.Name}: {check.Detail}");
                }
            }
            if (!string.IsNullOrWhiteSpace(snapshot.Hint)) {
                sb.AppendLine();
                sb.AppendLine($"Подсказка: {snapshot.Hint}");
            }
            sb.AppendLine();
        }

        sb.AppendLine("--- radio_native.log (последние 100 строк) ---");
        var nativeLines = ReadTailSafe(string.IsNullOrWhiteSpace(folder) ? null : Path.Combine(folder, "radio_native.log"), 100);
        if (nativeLines.Count == 0) {
            sb.AppendLine("(файл отсутствует или пуст)");
        } else {
            foreach (string line in nativeLines)
                sb.AppendLine(LogSanitizer.Sanitize(line));
        }
        sb.AppendLine();

        sb.AppendLine("--- radio_player.log (последние 100 строк) ---");
        var playerLines = Recent(100);
        // Never fall back to older player logs: they may include track identities.
        if (playerLines.Count == 0) {
            sb.AppendLine("(записей нет)");
        } else {
            foreach (string line in playerLines)
                sb.AppendLine(LogSanitizer.Sanitize(line));
        }

        return LogSanitizer.Sanitize(sb.ToString());
    }

    internal static string GetWebView2Version()
    {
        try {
            string ver = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return string.IsNullOrWhiteSpace(ver) ? "Не найден" : ver;
        } catch (Exception) {
            return "Не найден";
        }
    }

    private static IReadOnlyList<string> ReadTailSafe(string? path, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(path) || maxLines <= 0) return Array.Empty<string>();
        try {
            if (!File.Exists(path)) return Array.Empty<string>();
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // The adapter writes at most 64 KiB. Do not parse arbitrary oversized files
            // or start halfway through a potentially sensitive field.
            if (fs.Length > MaxFileBytes) return Array.Empty<string>();
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var ring = new Queue<string>(maxLines);
            string? line;
            while ((line = reader.ReadLine()) != null) {
                if (ring.Count >= maxLines) ring.Dequeue();
                ring.Enqueue(line);
            }
            return new List<string>(ring);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return Array.Empty<string>();
        }
    }
}

#pragma once

#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <cstdint>
#include <cwchar>
#include <cwctype>
#include <iterator>
#include <string>
#include <string_view>
#include "nativelog.hpp"

namespace radio {

inline constexpr wchar_t PlayerMutexName[] = L"Local\\DirtTownRadio.Player.v1";

namespace detail {

inline bool isAsciiAlpha(wchar_t ch) {
    return (ch >= L'A' && ch <= L'Z') || (ch >= L'a' && ch <= L'z');
}

inline bool isAsciiSpaceByte(unsigned char b) {
    return b == ' ' || b == '\t' || b == '\r' || b == '\n' || b == '\v' || b == '\f';
}

inline bool isWideSpace(wchar_t ch) {
    return ch == L' ' || ch == L'\t' || ch == L'\r' || ch == L'\n';
}

inline bool hasDotDotSegment(std::wstring_view path) {
    size_t i = 0;
    while (i < path.size()) {
        while (i < path.size() && (path[i] == L'\\' || path[i] == L'/')) ++i;
        const size_t start = i;
        while (i < path.size() && path[i] != L'\\' && path[i] != L'/') ++i;
        if (i - start == 2 && path[start] == L'.' && path[start + 1] == L'.') return true;
    }
    return false;
}

inline bool hasSafeCompanionSyntax(std::wstring_view path) {
    if (path.empty() || path.size() > 512) return false;
    for (wchar_t ch : path) {
        if (static_cast<unsigned>(ch) < 0x20u || ch == L'"') return false;
    }
    if (path.size() >= 2 && ((path[0] == L'\\' && path[1] == L'\\') || (path[0] == L'/' && path[1] == L'/'))) {
        return false;
    }
    if (path.size() < 3 || !isAsciiAlpha(path[0]) || !std::iswalpha(static_cast<wint_t>(path[0])) ||
        path[1] != L':' || path[2] != L'\\') {
        return false;
    }
    if (path.find(L':', 2) != std::wstring_view::npos) return false;
    if (hasDotDotSegment(path)) return false;
    const size_t sep = path.find_last_of(L'\\');
    if (sep == std::wstring_view::npos) return false;
    const std::wstring_view fileName = path.substr(sep + 1);
    constexpr size_t expectedLen = 13; // "DirtRadio.exe"
    if (fileName.size() != expectedLen) return false;
    wchar_t nameBuf[expectedLen + 1]{};
    std::wmemcpy(nameBuf, fileName.data(), expectedLen);
    return _wcsicmp(nameBuf, L"DirtRadio.exe") == 0;
}

inline std::wstring joinPath(std::wstring_view base, std::wstring_view suffix) {
    while (!base.empty() && (base.back() == L'\\' || base.back() == L'/')) {
        base.remove_suffix(1);
    }
    std::wstring out;
    out.reserve(base.size() + 1 + suffix.size());
    out.append(base);
    if (!base.empty()) out.push_back(L'\\');
    out.append(suffix);
    return out;
}

inline std::wstring dirName(std::wstring_view path) {
    const size_t slash = path.find_last_of(L"\\/");
    if (slash == std::wstring_view::npos) return {};
    if (slash == 2 && path.size() >= 3 && path[1] == L':') {
        return std::wstring(path.substr(0, 3));
    }
    return std::wstring(path.substr(0, slash));
}

inline std::wstring getLocalAppData() {
    wchar_t buf[1024]{};
    const DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", buf, static_cast<DWORD>(std::size(buf)));
    if (len == 0 || len >= std::size(buf)) return {};
    return std::wstring(buf, len);
}

inline bool readSmallUtf8File(const std::wstring& filePath, std::string& out, size_t maxBytes) {
    out.clear();
    HANDLE file = CreateFileW(filePath.c_str(), GENERIC_READ,
                              FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                              nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER fileSize{};
    if (!GetFileSizeEx(file, &fileSize) || fileSize.QuadPart < 0 ||
        static_cast<uint64_t>(fileSize.QuadPart) > maxBytes) {
        CloseHandle(file);
        return false;
    }
    std::string buf(maxBytes + 1, '\0');
    DWORD got = 0;
    const BOOL ok = ReadFile(file, buf.data(), static_cast<DWORD>(maxBytes + 1), &got, nullptr);
    CloseHandle(file);
    if (!ok || got > maxBytes) return false;
    out.assign(buf.data(), got);
    return true;
}

inline void stripUtf8Bom(std::string_view& text) {
    if (text.size() >= 3 &&
        static_cast<unsigned char>(text[0]) == 0xEF &&
        static_cast<unsigned char>(text[1]) == 0xBB &&
        static_cast<unsigned char>(text[2]) == 0xBF) {
        text.remove_prefix(3);
    }
}

} // namespace detail

inline bool companionRunning(const wchar_t* mutexName = PlayerMutexName) {
    if (!mutexName || !*mutexName) return false;
    HANDLE mutex = OpenMutexW(SYNCHRONIZE, FALSE, mutexName);
    if (!mutex) return false;
    CloseHandle(mutex);
    return true;
}

inline bool autoStartEnabled(std::wstring_view localAppData) {
    wchar_t envBuf[16]{};
    const DWORD envLen = GetEnvironmentVariableW(
        L"DIRTTOWN_RADIO_NO_AUTOSTART", envBuf, static_cast<DWORD>(std::size(envBuf)));
    if (envLen == 1 && envBuf[0] == L'1') return false;

    if (localAppData.empty()) return true;
    const std::wstring flagPath = detail::joinPath(localAppData, L"DirtTownRadio\\autostart.txt");
    HANDLE file = CreateFileW(flagPath.c_str(), GENERIC_READ,
                              FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                              nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return true;
    char buf[512]{};
    DWORD got = 0;
    const BOOL ok = ReadFile(file, buf, static_cast<DWORD>(sizeof(buf)), &got, nullptr);
    CloseHandle(file);
    if (!ok || got == 0) return true;

    std::string_view text(buf, got);
    detail::stripUtf8Bom(text);
    for (char ch : text) {
        const auto byte = static_cast<unsigned char>(ch);
        if (detail::isAsciiSpaceByte(byte)) continue;
        return byte != '0';
    }
    return true;
}

inline bool autoStartEnabled() {
    return autoStartEnabled(detail::getLocalAppData());
}

inline bool validCompanionPath(std::wstring_view raw, std::wstring& normalized) {
    normalized.clear();
    if (!detail::hasSafeCompanionSyntax(raw)) return false;
    std::wstring input(raw);
    wchar_t full[1024]{};
    const DWORD len = GetFullPathNameW(input.c_str(), static_cast<DWORD>(std::size(full)), full, nullptr);
    if (len == 0 || len >= std::size(full)) return false;
    const std::wstring_view resolved(full, len);
    if (!detail::hasSafeCompanionSyntax(resolved)) return false;
    const DWORD attrs = GetFileAttributesW(full);
    if (attrs == INVALID_FILE_ATTRIBUTES || (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0) return false;
    normalized.assign(full, len);
    return true;
}

inline std::wstring findCompanion(std::wstring_view gameDir, std::wstring_view localAppData) {
    std::wstring normalized;
    auto tryBuiltIn = [&](std::wstring_view candidate) -> bool {
        if (candidate.empty() || candidate.size() > 1000) return false;
        std::wstring input(candidate);
        wchar_t full[1024]{};
        const DWORD len = GetFullPathNameW(input.c_str(), static_cast<DWORD>(std::size(full)), full, nullptr);
        if (len == 0 || len >= std::size(full)) return false;
        return validCompanionPath(std::wstring_view(full, len), normalized);
    };

    if (!gameDir.empty()) {
        // Priority 1: <gameDir>\DirtRadio.exe
        if (tryBuiltIn(detail::joinPath(gameDir, L"DirtRadio.exe"))) return normalized;
        // Priority 2: Steam Workshop sibling folder (canonicalize before checking "..")
        if (tryBuiltIn(detail::joinPath(gameDir, L"..\\..\\workshop\\content\\5275590\\3862616563\\DirtRadio.exe"))) {
            return normalized;
        }
    }

    // Priority 3: %LOCALAPPDATA%\DirtTownRadio\player_path.txt (reject ".." before canonicalization)
    if (!localAppData.empty()) {
        std::string rawBytes;
        const std::wstring pointerFile = detail::joinPath(localAppData, L"DirtTownRadio\\player_path.txt");
        if (detail::readSmallUtf8File(pointerFile, rawBytes, 512)) {
            std::string_view utf8(rawBytes);
            detail::stripUtf8Bom(utf8);
            if (!utf8.empty()) {
                const int wideLen = MultiByteToWideChar(
                    CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
                if (wideLen > 0) {
                    std::wstring wide(static_cast<size_t>(wideLen), L'\0');
                    if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS,
                                            utf8.data(), static_cast<int>(utf8.size()),
                                            wide.data(), wideLen) == wideLen) {
                        size_t first = 0;
                        while (first < wide.size() && detail::isWideSpace(wide[first])) ++first;
                        size_t last = wide.size();
                        while (last > first && detail::isWideSpace(wide[last - 1])) --last;
                        const std::wstring_view trimmed(wide.data() + first, last - first);
                        if (validCompanionPath(trimmed, normalized)) return normalized;
                    }
                }
            }
        }
    }

    return {};
}

inline bool launchCompanion(HMODULE selfModule, DWORD gamePid) {
    const std::wstring localAppData = detail::getLocalAppData();
    if (!autoStartEnabled(localAppData)) {
        logLine("autostart disabled");
        return false;
    }
    if (companionRunning()) {
        logLine("companion already running");
        return false;
    }

    wchar_t modPath[1024]{};
    const DWORD modLen = GetModuleFileNameW(selfModule, modPath, static_cast<DWORD>(std::size(modPath)));
    if (modLen == 0 || modLen >= std::size(modPath)) {
        logLine("launcher: GetModuleFileNameW failed");
        return false;
    }
    const std::wstring gameDir = detail::dirName(std::wstring_view(modPath, modLen));

    const std::wstring exe = findCompanion(gameDir, localAppData);
    if (exe.empty()) {
        logLine("DirtRadio.exe not found");
        OutputDebugStringW(L"DirtTownRadio: DirtRadio.exe not found");
        return false;
    }

    std::wstring cmd = L"\"" + exe + L"\" --autostart --pid " + std::to_wstring(gamePid);
    const std::wstring workDir = detail::dirName(exe);

    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_SHOWNOACTIVATE;

    PROCESS_INFORMATION pi{};
    if (!CreateProcessW(exe.c_str(), cmd.data(), nullptr, nullptr, FALSE,
                        CREATE_NEW_PROCESS_GROUP | CREATE_DEFAULT_ERROR_MODE,
                        nullptr, workDir.empty() ? nullptr : workDir.c_str(), &si, &pi)) {
        const DWORD err = GetLastError();
        const std::string msg = "CreateProcessW failed: error " + std::to_string(err);
        logLine(msg.c_str());
        return false;
    }
    CloseHandle(pi.hProcess);
    CloseHandle(pi.hThread);
    logLine("launched companion");
    OutputDebugStringW(L"DirtTownRadio: launched companion");
    return true;
}

} // namespace radio

#pragma once

#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <charconv>
#include <cstdint>
#include <cstring>
#include <iterator>
#include <string>
#include <string_view>

namespace radio {

inline constexpr uint32_t NativeLogMaxBytes = 64u * 1024u;

namespace detail {

struct NativeLogState {
    SRWLOCK lock = SRWLOCK_INIT;
    HANDLE file = nullptr;
    uint64_t startTick = 0;
    uint32_t writtenBytes = 0;
    bool saturated = false;
};

inline NativeLogState g_nativeLogState{};

struct NativeLogLock {
    SRWLOCK* lock;
    explicit NativeLogLock(SRWLOCK& l) : lock(&l) { AcquireSRWLockExclusive(lock); }
    ~NativeLogLock() { ReleaseSRWLockExclusive(lock); }
    NativeLogLock(const NativeLogLock&) = delete;
    NativeLogLock& operator=(const NativeLogLock&) = delete;
};

} // namespace detail

inline std::string maskSteamId(uint64_t id) {
    if (id == 0) return "0";
    unsigned tail = static_cast<unsigned>(id % 10000ULL);
    std::string out = "steam:***_0000";
    out[13] = static_cast<char>('0' + (tail % 10u));
    tail /= 10u;
    out[12] = static_cast<char>('0' + (tail % 10u));
    tail /= 10u;
    out[11] = static_cast<char>('0' + (tail % 10u));
    tail /= 10u;
    out[10] = static_cast<char>('0' + (tail % 10u));
    return out;
}

inline void logClose() {
    detail::NativeLogLock guard(detail::g_nativeLogState.lock);
    auto& state = detail::g_nativeLogState;
    if (state.file != nullptr) {
        CloseHandle(state.file);
        state.file = nullptr;
    }
    state.startTick = 0;
    state.writtenBytes = 0;
    state.saturated = false;
}

inline void logInit(std::wstring_view localAppDataOverride = {}) {
    detail::NativeLogLock guard(detail::g_nativeLogState.lock);
    auto& state = detail::g_nativeLogState;
    if (state.file != nullptr) {
        CloseHandle(state.file);
        state.file = nullptr;
    }
    state.startTick = 0;
    state.writtenBytes = 0;
    state.saturated = false;

    std::wstring base;
    if (!localAppDataOverride.empty()) {
        base.assign(localAppDataOverride.data(), localAppDataOverride.size());
    } else {
        wchar_t buf[1024]{};
        const DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", buf, static_cast<DWORD>(std::size(buf)));
        if (len == 0 || len >= std::size(buf)) return;
        base.assign(buf, len);
    }
    while (!base.empty() && (base.back() == L'\\' || base.back() == L'/')) {
        base.pop_back();
    }
    if (base.empty()) return;

    const std::wstring dir = base + L"\\DirtTownRadio";
    CreateDirectoryW(dir.c_str(), nullptr);
    const std::wstring filePath = dir + L"\\radio_native.log";

    HANDLE h = CreateFileW(filePath.c_str(), GENERIC_WRITE,
                           FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                           nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (h == INVALID_HANDLE_VALUE || h == nullptr) return;

    state.file = h;
    state.startTick = GetTickCount64();
    state.writtenBytes = 0;
    state.saturated = false;
}

inline void logLine(const char* message) {
    if (!message) return;
    detail::NativeLogLock guard(detail::g_nativeLogState.lock);
    auto& state = detail::g_nativeLogState;
    if (state.file == nullptr || state.saturated || state.writtenBytes >= NativeLogMaxBytes) return;

    const uint64_t now = GetTickCount64();
    const uint64_t elapsed = now >= state.startTick ? (now - state.startTick) : 0ULL;
    char prefix[40]{};
    prefix[0] = '[';
    prefix[1] = '+';
    const auto res = std::to_chars(prefix + 2, prefix + 26, elapsed);
    if (res.ec != std::errc{}) return;
    char* p = res.ptr;
    *p++ = 'm';
    *p++ = 's';
    *p++ = ']';
    *p++ = ' ';

    const size_t prefixLen = static_cast<size_t>(p - prefix);
    const size_t msgLen = std::strlen(message);
    const uint32_t remaining = NativeLogMaxBytes - state.writtenBytes;
    if (prefixLen >= remaining || msgLen > static_cast<size_t>(remaining) - prefixLen - 1u) {
        state.saturated = true;
        return;
    }

    std::string line;
    line.reserve(prefixLen + msgLen + 1u);
    line.append(prefix, prefixLen);
    line.append(message, msgLen);
    line.push_back('\n');

    DWORD written = 0;
    if (WriteFile(state.file, line.data(), static_cast<DWORD>(line.size()), &written, nullptr)) {
        state.writtenBytes += written;
        if (state.writtenBytes >= NativeLogMaxBytes) {
            state.saturated = true;
        }
    }
}

} // namespace radio

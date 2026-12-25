// Standalone offline tests for companion path discovery, validation, settings, and mutex guard.
// Never launches DirtRadio.exe or the game.
#include "../native/launcher.hpp"
#include <cstdio>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <string>
#include <string_view>

namespace fs = std::filesystem;

namespace {

int checks = 0;
#define CHECK(c) do { if (!(c)) { std::fprintf(stderr, "launcher_test:%d: %s\n", __LINE__, #c); std::exit(1); } ++checks; } while (false)

struct TempTree {
    fs::path root;
    TempTree() {
        wchar_t tempBuf[MAX_PATH]{};
        const DWORD len = GetTempPathW(MAX_PATH, tempBuf);
        CHECK(len > 0 && len < MAX_PATH);
        root = fs::path(tempBuf) / (L"DirtTownRadioLauncherTest_" +
                                    std::to_wstring(GetCurrentProcessId()) + L"_" +
                                    std::to_wstring(GetTickCount64()));
        std::error_code ec;
        fs::remove_all(root, ec);
        CHECK(fs::create_directories(root));
    }
    ~TempTree() {
        std::error_code ec;
        fs::remove_all(root, ec);
    }
};

struct EnvRestore {
    std::wstring name;
    bool hadValue = false;
    std::wstring previous;
    explicit EnvRestore(std::wstring varName) : name(std::move(varName)) {
        wchar_t buf[1024]{};
        const DWORD len = GetEnvironmentVariableW(name.c_str(), buf, static_cast<DWORD>(std::size(buf)));
        if (len > 0 && len < std::size(buf)) {
            hadValue = true;
            previous.assign(buf, len);
        } else if (GetLastError() != ERROR_ENVVAR_NOT_FOUND) {
            hadValue = true;
        }
    }
    ~EnvRestore() {
        SetEnvironmentVariableW(name.c_str(), hadValue ? previous.c_str() : nullptr);
    }
};

void writeFileBytes(const fs::path& p, std::string_view data) {
    std::error_code ec;
    fs::create_directories(p.parent_path(), ec);
    std::ofstream out(p, std::ios::binary | std::ios::trunc);
    CHECK(out.good());
    out.write(data.data(), static_cast<std::streamsize>(data.size()));
    CHECK(out.good());
}

std::string readFileBytes(const fs::path& p) {
    std::ifstream in(p, std::ios::binary);
    CHECK(in.good());
    return std::string(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
}

std::string wideToUtf8(const std::wstring& w) {
    if (w.empty()) return {};
    const int n = WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
    CHECK(n > 0);
    std::string out(static_cast<size_t>(n), '\0');
    CHECK(WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), out.data(), n, nullptr, nullptr) == n);
    return out;
}

bool samePath(const std::wstring& a, const std::wstring& b) {
    return _wcsicmp(a.c_str(), b.c_str()) == 0;
}

void testValidation(const TempTree& tmp) {
    const fs::path goodDir = tmp.root / L"valid";
    const fs::path goodExe = goodDir / L"DirtRadio.exe";
    writeFileBytes(goodExe, "stub");

    std::wstring norm;
    CHECK(radio::validCompanionPath(goodExe.wstring(), norm));
    CHECK(samePath(norm, goodExe.wstring()));

    // Case-insensitive filename match
    const fs::path lowerExe = tmp.root / L"case_test" / L"dirtradio.exe";
    writeFileBytes(lowerExe, "stub");
    CHECK(radio::validCompanionPath(lowerExe.wstring(), norm));
    CHECK(samePath(norm, lowerExe.wstring()));

    // Non-traversal folder containing ".." inside name is allowed
    const fs::path dotsInName = tmp.root / L"release..v2" / L"DirtRadio.exe";
    writeFileBytes(dotsInName, "stub");
    CHECK(radio::validCompanionPath(dotsInName.wstring(), norm));
    CHECK(samePath(norm, dotsInName.wstring()));

    // Missing file
    const fs::path missingExe = goodDir / L"missing" / L"DirtRadio.exe";
    CHECK(!radio::validCompanionPath(missingExe.wstring(), norm) && norm.empty());

    // Directory named DirtRadio.exe instead of file
    const fs::path dirAsExe = tmp.root / L"dir_trap" / L"DirtRadio.exe";
    CHECK(fs::create_directories(dirAsExe));
    CHECK(!radio::validCompanionPath(dirAsExe.wstring(), norm) && norm.empty());

    // Wrong executable name (even if existing)
    const fs::path wrongName = goodDir / L"OtherApp.exe";
    writeFileBytes(wrongName, "stub");
    CHECK(!radio::validCompanionPath(wrongName.wstring(), norm));
    const fs::path suffixName = goodDir / L"DirtRadio.exe.bat";
    writeFileBytes(suffixName, "stub");
    CHECK(!radio::validCompanionPath(suffixName.wstring(), norm));

    // Traversal ".." segment (backslash and forward-slash)
    const std::wstring dotDotBack = (goodDir / L"sub" / L".." / L"DirtRadio.exe").wstring();
    CHECK(!radio::validCompanionPath(dotDotBack, norm));
    const std::wstring dotDotSlash = goodDir.wstring() + L"/sub/../DirtRadio.exe";
    CHECK(!radio::validCompanionPath(dotDotSlash, norm));

    // UNC paths
    CHECK(!radio::validCompanionPath(L"\\\\localhost\\c$\\DirtRadio.exe", norm));
    CHECK(!radio::validCompanionPath(L"\\\\server\\share\\DirtRadio.exe", norm));
    CHECK(!radio::validCompanionPath(L"\\\\?\\" + goodExe.wstring(), norm));

    // Quotes
    CHECK(!radio::validCompanionPath(L"\"" + goodExe.wstring() + L"\"", norm));
    CHECK(!radio::validCompanionPath(goodDir.wstring() + L"\\\"DirtRadio.exe", norm));

    // Control characters (< 0x20), including embedded NUL and newline
    CHECK(!radio::validCompanionPath(goodExe.wstring() + L"\n", norm));
    CHECK(!radio::validCompanionPath(goodDir.wstring() + L"\t\\DirtRadio.exe", norm));
    std::wstring withNul = goodExe.wstring();
    withNul.push_back(L'\0');
    CHECK(!radio::validCompanionPath(withNul, norm));

    // Relative / drive-less / empty / too-long paths
    CHECK(!radio::validCompanionPath(L"", norm));
    CHECK(!radio::validCompanionPath(L"DirtRadio.exe", norm));
    CHECK(!radio::validCompanionPath(L".\\DirtRadio.exe", norm));
    CHECK(!radio::validCompanionPath(L"\\DirtRadio.exe", norm));
    const std::wstring tooLong = L"C:\\" + std::wstring(500, L'a') + L"\\DirtRadio.exe";
    CHECK(tooLong.size() > 512);
    CHECK(!radio::validCompanionPath(tooLong, norm));
}

void testDiscoveryPriorities(const TempTree& tmp) {
    const fs::path gameDir = tmp.root / L"steamapps" / L"common" / L"Dirt Town";
    const fs::path workshopDir = tmp.root / L"steamapps" / L"workshop" / L"content" / L"5275590" / L"3862616563";
    const fs::path localAppData = tmp.root / L"localappdata";
    const fs::path customDir = tmp.root / L"custom_\u0420\u0430\u0434\u0438\u043E"; // UTF-8 Cyrillic folder
    const fs::path p1 = gameDir / L"DirtRadio.exe";
    const fs::path p2 = workshopDir / L"DirtRadio.exe";
    const fs::path p3 = customDir / L"DirtRadio.exe";
    const fs::path pointerFile = localAppData / L"DirtTownRadio" / L"player_path.txt";

    CHECK(fs::create_directories(gameDir));
    CHECK(fs::create_directories(workshopDir));
    CHECK(fs::create_directories(localAppData));
    writeFileBytes(p1, "p1");
    writeFileBytes(p2, "p2");
    writeFileBytes(p3, "p3");
    writeFileBytes(pointerFile, "  " + wideToUtf8(p3.wstring()) + "\r\n");

    // Priority 1 wins when all three exist (also check trailing slash on gameDir)
    std::wstring found = radio::findCompanion(gameDir.wstring(), localAppData.wstring());
    CHECK(samePath(found, p1.wstring()));
    found = radio::findCompanion(gameDir.wstring() + L"\\", localAppData.wstring() + L"\\");
    CHECK(samePath(found, p1.wstring()));

    // Remove Priority 1 -> Priority 2 (Workshop) wins and is canonicalized without ".."
    CHECK(fs::remove(p1));
    found = radio::findCompanion(gameDir.wstring(), localAppData.wstring());
    CHECK(samePath(found, p2.wstring()));
    CHECK(found.find(L"..") == std::wstring::npos);

    // Remove Priority 2 -> Priority 3 (player_path.txt UTF-8) wins
    CHECK(fs::remove(p2));
    found = radio::findCompanion(gameDir.wstring(), localAppData.wstring());
    CHECK(samePath(found, p3.wstring()));

    // Priority 3 with UTF-8 BOM succeeds
    writeFileBytes(pointerFile, std::string("\xEF\xBB\xBF", 3) + wideToUtf8(p3.wstring()) + "\n");
    found = radio::findCompanion(gameDir.wstring(), localAppData.wstring());
    CHECK(samePath(found, p3.wstring()));

    // Priority 3 rejects ".." before canonicalization even when target exists
    const std::wstring traversal = (customDir / L"sub" / L".." / L"DirtRadio.exe").wstring();
    writeFileBytes(pointerFile, wideToUtf8(traversal));
    CHECK(radio::findCompanion(gameDir.wstring(), localAppData.wstring()).empty());

    // Priority 3 rejects invalid UTF-8
    writeFileBytes(pointerFile, std::string("\xFF\xFE\x80", 3));
    CHECK(radio::findCompanion(gameDir.wstring(), localAppData.wstring()).empty());

    // Priority 3 rejects oversized (> 512 bytes) pointer file
    writeFileBytes(pointerFile, std::string(520, ' ') + wideToUtf8(p3.wstring()));
    CHECK(radio::findCompanion(gameDir.wstring(), localAppData.wstring()).empty());

    // Priority 3 rejects UNC path
    writeFileBytes(pointerFile, "\\\\server\\share\\DirtRadio.exe");
    CHECK(radio::findCompanion(gameDir.wstring(), localAppData.wstring()).empty());

    // Missing pointer file -> empty result
    CHECK(fs::remove(pointerFile));
    CHECK(radio::findCompanion(gameDir.wstring(), localAppData.wstring()).empty());
}

void testAutoStartConfig(const TempTree& tmp) {
    EnvRestore restore(L"DIRTTOWN_RADIO_NO_AUTOSTART");
    SetEnvironmentVariableW(L"DIRTTOWN_RADIO_NO_AUTOSTART", nullptr);

    const fs::path localAppData = tmp.root / L"config_app_data";
    const fs::path flagFile = localAppData / L"DirtTownRadio" / L"autostart.txt";
    CHECK(fs::create_directories(localAppData));

    // Absent file -> enabled by default
    CHECK(radio::autoStartEnabled(localAppData.wstring()));

    // "1" -> enabled
    writeFileBytes(flagFile, "1\r\n");
    CHECK(radio::autoStartEnabled(localAppData.wstring()));

    // "0" -> disabled
    writeFileBytes(flagFile, "0");
    CHECK(!radio::autoStartEnabled(localAppData.wstring()));

    // Leading whitespace before "0" -> disabled
    writeFileBytes(flagFile, " \t\r\n0\n");
    CHECK(!radio::autoStartEnabled(localAppData.wstring()));

    // UTF-8 BOM before "0" -> disabled
    writeFileBytes(flagFile, std::string("\xEF\xBB\xBF", 3) + "0");
    CHECK(!radio::autoStartEnabled(localAppData.wstring()));

    // Restore file to "1", then disable via env var DIRTTOWN_RADIO_NO_AUTOSTART=1
    writeFileBytes(flagFile, "1");
    CHECK(radio::autoStartEnabled(localAppData.wstring()));
    CHECK(SetEnvironmentVariableW(L"DIRTTOWN_RADIO_NO_AUTOSTART", L"1") != FALSE);
    CHECK(!radio::autoStartEnabled(localAppData.wstring()));

    // Env var != "1" does not disable
    CHECK(SetEnvironmentVariableW(L"DIRTTOWN_RADIO_NO_AUTOSTART", L"0") != FALSE);
    CHECK(radio::autoStartEnabled(localAppData.wstring()));
}

void testMutexDetection() {
    CHECK(std::wstring_view(radio::PlayerMutexName) == L"Local\\DirtTownRadio.Player.v1");
    const std::wstring uniqueName = L"Local\\DirtTownRadio.LauncherTest." +
                                    std::to_wstring(GetCurrentProcessId()) + L"." +
                                    std::to_wstring(GetTickCount64());
    CHECK(!radio::companionRunning(uniqueName.c_str()));

    HANDLE h = CreateMutexW(nullptr, FALSE, uniqueName.c_str());
    CHECK(h != nullptr);
    CHECK(radio::companionRunning(uniqueName.c_str()));
    CloseHandle(h);

    // companionRunning must have closed its own handle so the mutex is gone now.
    CHECK(!radio::companionRunning(uniqueName.c_str()));
}

void testNativeLog(const TempTree& tmp) {
    // SteamID64 masking: zero -> "0", non-zero -> "steam:***_XXXX" (only last 4 decimal digits).
    CHECK(radio::maskSteamId(0) == "0");
    CHECK(radio::maskSteamId(76561198000000001ULL) == "steam:***_0001");
    CHECK(radio::maskSteamId(76561198123456789ULL) == "steam:***_6789");
    CHECK(radio::maskSteamId(42ULL) == "steam:***_0042");
    CHECK(radio::maskSteamId(76561198000000001ULL).find("76561198") == std::string::npos);
    CHECK(radio::maskSteamId(76561198123456789ULL).find("7656119812345") == std::string::npos);

    // Safe no-op before initialization and on null message.
    radio::logClose();
    radio::logLine("no-op before init");
    radio::logLine(nullptr);

    const fs::path logAppData = tmp.root / L"nativelog_appdata";
    CHECK(fs::create_directories(logAppData));
    const fs::path logFile = logAppData / L"DirtTownRadio" / L"radio_native.log";

    radio::logInit(logAppData.wstring());
    radio::logLine("WINMM v0.3.0 boot");
    const std::string peerMsg = "peer=" + radio::maskSteamId(76561198987654321ULL);
    radio::logLine(peerMsg.c_str());
    radio::logClose();

    CHECK(fs::exists(logFile));
    const std::string initial = readFileBytes(logFile);
    CHECK(initial.rfind("[+", 0) == 0);
    CHECK(initial.find("ms] WINMM v0.3.0 boot\n") != std::string::npos);
    CHECK(initial.find("ms] peer=steam:***_4321\n") != std::string::npos);
    CHECK(initial.find("7656119898765") == std::string::npos);

    // Re-init overwrites (CREATE_ALWAYS) and enforces <= 64 KiB cap without crashing.
    radio::logInit(logAppData.wstring());
    const std::string payload(80, 'X');
    for (int i = 0; i < 1500; ++i) {
        radio::logLine(payload.c_str());
    }
    radio::logClose();

    const std::string capped = readFileBytes(logFile);
    CHECK(capped.size() > 60000 && capped.size() <= radio::NativeLogMaxBytes);
    CHECK(capped.size() <= 65536);
    CHECK(capped.find("WINMM v0.3.0 boot") == std::string::npos);

    // Safe no-op after logClose().
    radio::logLine("must not be written after close");
    CHECK(readFileBytes(logFile).size() == capped.size());
}

} // namespace

int main() {
    TempTree tmp;
    testValidation(tmp);
    testDiscoveryPriorities(tmp);
    testAutoStartConfig(tmp);
    testMutexDetection();
    testNativeLog(tmp);
    std::printf("PASS: %d launcher & nativelog checks (validation, 3-tier discovery, autostart flags, mutex, nativelog)\n", checks);
    return 0;
}

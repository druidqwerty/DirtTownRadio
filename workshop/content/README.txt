DIRT TOWN RADIO | v0.3.0-preview.1 | GUIDE-ONLY / ГАЙД И ССЫЛКИ (GITHUB)
Dirt Town 0.2.0 778e4f870e24 (Steam staging4) • Windows 10 2004+ or 11 x64
Microsoft .NET 8 Desktop Runtime x64 + Microsoft Edge WebView2 Runtime

EN: Per Dirt Town Steam Workshop rules, .dll and .exe files are NOT hosted in the Workshop.
This Workshop package is guide-only and contains no binaries, scripts, or archives.

Option 1 (recommended, 1 click):
Use the unified text installer DirtTownModInstaller.bat from GitHub Releases:
https://github.com/druidqwerty/DirtTownModInstaller/releases/latest
It automatically checks staging4, .NET 8 Desktop Runtime x64 and WebView2 Runtime,
backs up existing files, installs WINMM.dll + DirtRadio.exe, and verifies SHA-256.

Option 2 (manual):
1. Back up your profile and close Dirt Town.
2. Download v0.3.0-preview.1 from GitHub Releases:
   https://github.com/druidqwerty/DirtTownRadio/releases/tag/v0.3.0-preview.1
3. Verify SHA-256 and copy WINMM.dll and DirtRadio.exe next to dirttown.exe
   (when updating, remove only your old radio files first).
   Do NOT overwrite another loader or replace VERSION.dll / dxgi.dll.
4. Start Dirt Town on every PC — WINMM.dll opens DirtRadio.exe after the first frame
   without stealing focus (up to 300 s wait) and closes it on exit.
5. Open Yandex Music in the remote, sign in on the official site, authorize the radio
   and click Connect (optional auto-connect after sign-in). Only the host picks tracks.
   Minimize the window or send the remote to the system tray. Protocol v2 (v1 incompatible).

Default hotkeys (remappable in Settings):
Ctrl+Up/Down volume (click-free), Ctrl+M mute, Ctrl+Shift+M ducking,
Ctrl+Right/Left host next/prev, Ctrl+P host pause, Ctrl+Shift+L like, Ctrl+Shift+R resync.
Includes click-through OSD, Soft Fade-In, tray, session history, Diagnostics, radio_native.log.

Test status: v0.3.0-preview.1 is an experimental build. Automated tests and a local silent
Dirt Town smoke launch passed, but live signed-in Yandex Music playback and a real two-PC
co-op drive have NOT been live-verified yet.

Uninstall / Save-Guard: No save conversion or save writes. Close both programs, remove only
the WINMM.dll and DirtRadio.exe copies you installed, and unsubscribe. Sign out on shared PCs.

---

RU: По правилам Steam Workshop игры Dirt Town файлы .dll и .exe НЕ размещаются в Мастерской.
Этот пакет содержит только текстовую инструкцию и лицензии (без бинарников, скриптов и архивов).

Способ 1 (рекомендуемый, 1 клик):
Единый текстовый установщик DirtTownModInstaller.bat на GitHub Releases:
https://github.com/druidqwerty/DirtTownModInstaller/releases/latest
Он сам проверяет staging4, .NET 8 Desktop Runtime x64 и WebView2 Runtime,
делает резервную копию, ставит пару WINMM.dll + DirtRadio.exe и сверяет SHA-256.

Способ 2 (вручную):
1. Сделайте резервную копию профиля и закройте Dirt Town.
2. Скачайте выпуск v0.3.0-preview.1 с GitHub Releases:
   https://github.com/druidqwerty/DirtTownRadio/releases/tag/v0.3.0-preview.1
3. Сверьте SHA-256 и скопируйте WINMM.dll и DirtRadio.exe рядом с dirttown.exe
   (при обновлении сначала уберите старые файлы радио).
   Не заменяйте чужую DLL и не трогайте VERSION.dll / dxgi.dll.
4. Запустите Dirt Town на каждом ПК — WINMM.dll сам откроет DirtRadio.exe после первого
   кадра без перехвата фокуса (ожидание до 300 с) и закроет его при выходе из игры.
5. Нажмите «Открыть Яндекс Музыку», войдите на официальном сайте, разрешите управление
   библиотекой и нажмите «Подключить радио» (можно включить автоподключение). Музыку выбирает
   только хост. Окно можно свернуть, пульт — убрать в трей. Протокол v2 (v1 несовместим).

Клавиши по умолчанию (меняются в Настройках):
Ctrl+↑/↓ громкость без щелчков, Ctrl+M звук, Ctrl+Shift+M приглушение,
Ctrl+→/← след./пред. у хоста, Ctrl+P пауза у хоста, Ctrl+Shift+L лайк, Ctrl+Shift+R ресинк.
Есть click-through OSD, Soft Fade-In, трей, история сессии, Диагностика и radio_native.log.

Тестовый статус: v0.3.0-preview.1 — экспериментальная сборка. Автотесты и локальный фоновый
запуск Dirt Town пройдены, но работа с авторизованной Яндекс Музыкой и живая поездка на двух
ПК ещё НЕ проверялись.

Удаление / Save-Guard: сохранения не меняются. Закройте пульт и игру, уберите только
установленные вами WINMM.dll и DirtRadio.exe и отпишитесь. На чужом ПК выйдите из аккаунта.

---

Expected CI SHA-256 / Эталонные SHA-256 (v0.3.0-preview.1):
WINMM.dll     = B363ED37A3A020DD6556C70E5F9A91F6103F7AA1B17B62237CFAC6CE858F5E0A
DirtRadio.exe = 5E9777FDE3BBE7437346E5EA1E89BB7DD0070696D029BAB9053C200C54E6D226

VirusTotal (WINMM.dll):
https://www.virustotal.com/gui/file/b363ed37a3a020dd6556c70e5f9a91f6103f7aa1b17b62237cfac6ce858f5e0a

© 2026 druidqwerty. MIT License. MinHook and WebView2: see bundled licenses.

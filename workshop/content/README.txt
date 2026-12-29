DIRT TOWN RADIO | v0.5.0-preview.1 | GUIDE-ONLY / ГАЙД И ССЫЛКИ (GITHUB)
Dirt Town 0.2.0 d92831bb5c11 (build 27700264, Steam staging5) • Windows 10 2004+ or 11 x64
Microsoft .NET 8 Desktop Runtime x64 + Microsoft Edge WebView2 Runtime

EN: Per Dirt Town Steam Workshop rules, .dll and .exe files are NOT hosted in the Workshop.
This Workshop package is guide-only and contains no binaries, scripts, or archives.

Option 1 (check the Radio version first):
Use the unified text installer DirtTownModInstaller.bat from GitHub Releases:
https://github.com/druidqwerty/DirtTownModInstaller/releases/latest
It automatically checks staging5, .NET 8 Desktop Runtime x64 and WebView2 Runtime,
backs up existing files, installs WINMM.dll + DirtRadio.exe, and verifies SHA-256.

Option 2 (manual):
1. Back up your profile and close Dirt Town and the remote.
2. Download v0.5.0-preview.1 from GitHub Releases:
   https://github.com/druidqwerty/DirtTownRadio/releases/tag/v0.5.0-preview.1
3. Verify SHA-256 and copy WINMM.dll and DirtRadio.exe next to dirttown.exe
   (when updating, move your old Radio files to a backup folder first).
   Do NOT overwrite another loader or replace VERSION.dll / dxgi.dll.
4. Start Dirt Town on every PC — WINMM.dll opens DirtRadio.exe after the first frame
   without stealing focus (up to 300 s wait) and closes it on exit.
5. Open Yandex Music in the remote, sign in on the official site, authorize the radio
   and click Connect (optional auto-connect after sign-in). Only the host picks tracks.
   Minimize the window or send the remote to the system tray. Protocol v2 (v1 incompatible).

Default hotkeys (remappable in Settings):
Ctrl+Up/Down volume (click-free), Ctrl+M mute, Ctrl+Shift+M ducking,
Ctrl+Right/Left host next/prev, Ctrl+P host pause, Ctrl+Shift+L like, Ctrl+Shift+R resync.
Hold Ctrl+Shift+Space for talk mode. Ctrl+Shift+I: now playing. Ctrl+Shift+B: bookmark.
Search 50 recent plays or filter 20 local bookmarks, all in memory until you exit.
Host or solo: click or drag the timeline while playing. Guests have a read-only dial.
Settings can hide titles and artists in the overlay. No microphone access.

The host can step out and keep the station going for seated guests. Guests confirm their
subscription locally (revocable, not a licence check). Use К эфиру to rejoin the current track.
Track names and IDs are not logged by the remote. Game and remote startup on staging5 and offline
tests verified; signed-in playback and two-PC co-op not yet tested.

Uninstall / Save-Guard: No save conversion or save writes. Close both programs, remove only
the WINMM.dll and DirtRadio.exe copies you installed, and unsubscribe. Sign out on shared PCs.

---

RU: По правилам Steam Workshop игры Dirt Town файлы .dll и .exe НЕ размещаются в Мастерской.
Этот пакет содержит только текстовую инструкцию и лицензии (без бинарников, скриптов и архивов).

Способ 1 (сверьте версию радио):
Единый текстовый установщик DirtTownModInstaller.bat на GitHub Releases:
https://github.com/druidqwerty/DirtTownModInstaller/releases/latest
Он сам проверяет staging5, .NET 8 Desktop Runtime x64 и WebView2 Runtime,
делает резервную копию, ставит пару WINMM.dll + DirtRadio.exe и сверяет SHA-256.

Способ 2 (вручную):
1. Сделайте резервную копию профиля и закройте Dirt Town и пульт.
2. Скачайте выпуск v0.5.0-preview.1 с GitHub Releases:
   https://github.com/druidqwerty/DirtTownRadio/releases/tag/v0.5.0-preview.1
3. Сверьте SHA-256 и скопируйте WINMM.dll и DirtRadio.exe рядом с dirttown.exe
   (при обновлении перенесите старые файлы радио в резервную папку).
   Не заменяйте чужую DLL и не трогайте VERSION.dll / dxgi.dll.
4. Запустите Dirt Town на каждом ПК — WINMM.dll сам откроет DirtRadio.exe после первого
   кадра без перехвата фокуса (ожидание до 300 с) и закроет его при выходе из игры.
5. Нажмите «Открыть Яндекс Музыку», войдите на официальном сайте, разрешите управление
   библиотекой и нажмите «Подключить радио» (можно включить автоподключение). Музыку выбирает
   только хост. Окно можно свернуть, пульт — убрать в трей. Протокол v2 (v1 несовместим).

Клавиши по умолчанию (меняются в Настройках):
Ctrl+↑/↓ громкость без щелчков, Ctrl+M звук, Ctrl+Shift+M приглушение,
Ctrl+→/← след./пред. у хоста, Ctrl+P пауза у хоста, Ctrl+Shift+L лайк, Ctrl+Shift+R ресинк.
Удерживайте Ctrl+Shift+Пробел для разговора. Ctrl+Shift+I — что играет. Ctrl+Shift+B — закладка.
В истории есть поиск по 50 прослушиваниям и фильтр на 20 закладок. Списки живут до закрытия пульта.
Хост перематывает трек на шкале. У гостя на ней только время. Для «Рации» не нужен микрофон.
Название и исполнителя в уведомлениях можно скрыть.

Хост может выйти из машины, сохранив эфир для гостей в технике. Гость отмечает подписку
локально и может снять отметку. Это не проверка лицензии. «К эфиру» возвращает к треку хоста.
Пульт не пишет названия и ID песен в журнал. Проверены запуск игры и пульта на staging5 и
автономные тесты. Вход, воспроизведение и поездка на двух ПК не проверялись.

Удаление / Save-Guard: сохранения не меняются. Закройте пульт и игру, уберите только
установленные вами WINMM.dll и DirtRadio.exe и отпишитесь. На чужом ПК выйдите из аккаунта.

---

Verify both files with SHA256SUMS.txt from this release. Keep protection enabled.
Сверьте оба файла с SHA256SUMS.txt из этого выпуска. Не отключайте защиту.
VirusTotal: https://www.virustotal.com/gui/home/search

© 2026 druidqwerty. MIT License. MinHook and WebView2: see bundled licenses.
© 2026 druidqwerty. Код: MIT. MinHook и WebView2 — по приложенным лицензиям.

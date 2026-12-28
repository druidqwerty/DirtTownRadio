## Dirt Town Radio · 0.4.0 preview 2 — Dirt Town staging5 support

Compatibility update for **Dirt Town 0.2.0 `staging5` (`d92831bb5c11`, build `27700264`, internal build `20263610013`)**. Preserves the host station, DTR2 protocol, and all `0.4.0-preview.1` features:

- Updated PE timestamp/image-size check (`0x6b306143` / `0x20b0000`), unique 32-byte `ImGui::Render` signature, render call sites, `lea_game`/`mov_game` checks, Steam IAT/INT offsets, and vehicle/seat structure offsets in `native/radio.cpp`, `native/steam.cpp`, and `native/seat.hpp`.
- Updated `tools/Install.ps1` and `tests/verify_game.py` to require `staging5` (`dirttown.exe` SHA-256 `E657244CD510D797DBB0F9DCE853051FDBB509ECB1F228BE1060A4D8A7B14DCC`).
- Keeps compact host/guest panels, progress dial, local volume controls, revocable per-profile guest subscription confirmation, **К эфиру** recovery, compensated end-of-track cutoff, shared frame counter continuity, discarded stale Likes, safe settings recovery, and privacy-clean logs/reports.
- From `0.4.0-preview.1` or `0.3.1-preview.1`: exit the game and remote, back up both old Radio files outside the game folder, and install the matching `WINMM.dll` and `DirtRadio.exe` on each PC. For a clean install see the bundled README. Requires Dirt Town 0.2.0 `staging5` (`d92831bb5c11`, build `27700264`), .NET 8 Desktop x64 and WebView2. The native adapter can trigger heuristic warnings; compare hashes rather than disabling protection.

**Testing:** Offline native tests (`radio_test`, `launcher_test`, `steam_test`), `tests/verify_game.py` against the `staging5` executable, C# player checks, `node --check Player/controls.js`, package validation, and an isolated background `staging5` menu launch (`steam_install ok`, `adapter ready`, `firstFrame observed`, `DirtRadio.exe` companion auto-launched, Save-Guard 40/40 unchanged). Signed-in playback, in-cab seating, and two-PC sessions have **not** yet been tested on `preview.2`. [VirusTotal hash search](https://www.virustotal.com/gui/home/search).

© 2026 druidqwerty. MIT License.

---

## Dirt Town Radio · 0.4.0 preview 2 — Поддержка Dirt Town staging5

Обновление совместимости под **Dirt Town 0.2.0 `staging5` (`d92831bb5c11`, сборка Steam `27700264`, внутренняя сборка `20263610013`)**. Сохраняет станцию хоста, протокол DTR2 и все возможности `0.4.0-preview.1`:

- Обновлены проверка PE (`0x6b306143` / `0x20b0000`), уникальный 32-байтный шаблон `ImGui::Render`, точки вызова рендера, проверки `lea_game`/`mov_game`, смещения Steam IAT/INT и структуры посадки/техники в `native/radio.cpp`, `native/steam.cpp` и `native/seat.hpp`.
- Обновлены `tools/Install.ps1` и `tests/verify_game.py` с обязательной проверкой `staging5` (SHA-256 `dirttown.exe`: `E657244CD510D797DBB0F9DCE853051FDBB509ECB1F228BE1060A4D8A7B14DCC`).
- Сохранены компактные панели хоста и гостя со шкалой времени, независимая громкость, отзываемая локальная отметка подписки гостя, «К эфиру», отсечка окончания трека, непрерывный счётчик кадров, сброс устаревшего лайка, безопасное восстановление настроек и журналы/отчёты без названий и ID песен.
- При обновлении с `0.4.0-preview.1` или `0.3.1-preview.1` закройте игру и пульт, перенесите старые файлы радио в резервную папку вне игры и установите новую пару `WINMM.dll` и `DirtRadio.exe` на каждом ПК. Для первой установки см. README в архиве. Нужны Dirt Town 0.2.0 `staging5` (`d92831bb5c11`, сборка `27700264`), .NET 8 Desktop x64 и WebView2. На загрузчик возможны эвристические предупреждения: сравните хэши, не отключайте защиту.

**Проверено:** нативные тесты (`radio_test`, `launcher_test`, `steam_test`), `tests/verify_game.py` на бинарнике `staging5`, проверки C#-пульта, `node --check Player/controls.js`, проверка упаковки и изолированный фоновый запуск меню `staging5` (`steam_install ok`, `adapter ready`, `firstFrame observed`, автозапуск пульта `DirtRadio.exe`, Save-Guard 40/40 без изменений). Вход в аккаунт, воспроизведение в кабине и сессия на двух ПК для `preview.2` **не** проверялись. [Поиск по хэшу на VirusTotal](https://www.virustotal.com/gui/home/search).

© 2026 druidqwerty. Лицензия MIT.

**0.3.0 preview 1 — smooth audio, click-through OSD, custom hotkeys, sync hardening, tray, history and diagnostics.**

- **Native (`WINMM.dll`):** size-capped `radio_native.log` (`KERNEL32.dll`-only, <= 64 KiB, masked SteamIDs), live listener/peer counters in `Lane::reserved`, adapter version `0x00030000` (`v0.3.0`) in `Lane::tail[0]`, bounded 5 s `steam_install()` retry, and 300 s first-frame wait for heavy mod setups. Protocol v2 wire layout remains compatible.
- **Audio & sync (`DirtRadio.exe`):** click-free volume changes (no audio drop while moving the slider or using hotkeys), temporary Voice Ducking (`Ctrl+Shift+M`, 5–50%), two-phase Soft Fade-In on boarding a vehicle, optional mute when Dirt Town is unfocused, guest drift hysteresis (`±350 ms` deadband, confirmed `>550 ms` / immediate `>1200 ms` seek with backoff, `>4 s` stall auto-recovery, 3 `Select` retries, manual **Ресинк**), plus `Previous` (`Ctrl+←`), `Pause` (`Ctrl+P`) and `Like` (`♥`, `Ctrl+Shift+L`) controls with artist display.
- **UX & diagnostics:** click-through OSD toast overlay (corner, duration, opacity, hidden when game minimized), remappable foreground hotkeys & unified `settings.json`, opt-in **Подключаться автоматически после входа** (silent minimized open when signed in), system tray with quick controls, persisted window position, in-memory session track history (up to 50 entries), and a 6-point **Диагностика** window with one-click sanitized report copy.

Update both `WINMM.dll` and `DirtRadio.exe` on every PC (`Install.ps1` copies both). Requires Steam `staging4` (0.2.0, `778e4f870e24`), .NET 8 Desktop x64, WebView2 Runtime and authorized access to the song on each account. [Install & troubleshooting](https://github.com/druidqwerty/DirtTownRadio/blob/v0.3.0-preview.1/README.md) · [Source & builds](https://github.com/druidqwerty/DirtTownRadio/actions) · [VirusTotal hash search](https://www.virustotal.com/gui/home/search). The native loader may trigger heuristic warnings.

**Verification status:** Automated native (`3/3` CTest), PE (`KERNEL32.dll`-only, 181 forwarders), player (`2391` checks), offline WebView2 fixture, game import (`verify_game.py`) and local silent background `dirttown.exe` smoke checks are verified. **Live signed-in Yandex Music playback (`♥`, smooth volume, auto-connect) and a real two-PC co-op drive (disconnect/reconnect recovery) have NOT been live-verified in this environment.**

© 2026 druidqwerty. MIT License.

---

**0.3.0 preview 1 — плавный звук, click-through OSD, свои горячие клавиши, защита от рассинхрона, трей, история и диагностика.**

- **Нативный адаптер (`WINMM.dll`):** ограниченный нативный лог `radio_native.log` (только `KERNEL32.dll`, <= 64 КиБ, маскирование SteamID), счётчик активных слушателей и пиров в `Lane::reserved`, версия адаптера `0x00030000` (`v0.3.0`) в `Lane::tail[0]`, ограниченный ретрай `steam_install()` (5 с) и ожидание первого кадра до 300 с для тяжёлых сборок модов. Формат протокола v2 сохранён.
- **Звук и синхронизация (`DirtRadio.exe`):** регулировка громкости без пропадания звука, временное приглушение Voice Ducking (`Ctrl+Shift+M`, 5–50%), мягкий двухфазный Soft Fade-In при посадке, опция тишины при сворачивании игры, гистерезис гостя (`±350 мс` мёртвая зона, `>550 мс` с подтверждением / `>1200 мс` сразу с backoff, авто-разморозка буфера `>4 с`, 3 попытки `Select`, кнопка **Ресинк**), а также **Предыдущий** (`Ctrl+←`), **Пауза** (`Ctrl+P`), **Лайк ♥** (`Ctrl+Shift+L`) и отображение исполнителя.
- **Интерфейс и диагностика:** click-through OSD-оверлей поверх игры (угол, длительность, прозрачность, скрытие при свёрнутой игре), переназначаемые клавиши и единый `settings.json`, опциональное **Подключаться автоматически после входа** (тихий запуск при уже выполненном входе), системный трей с быстрыми действиями, сохранение позиции окна, история треков сессии в ОЗУ (до 50 записей) и окно **Диагностика** (6 проверок + безопасное копирование отчёта).

Обновите оба компонента на каждом ПК (`Install.ps1` копирует и `WINMM.dll`, и `DirtRadio.exe`). Нужны Steam `staging4` (0.2.0, `778e4f870e24`), .NET 8 Desktop x64, WebView2 Runtime и доступ к треку у каждого игрока. [Установка](https://github.com/druidqwerty/DirtTownRadio/blob/v0.3.0-preview.1/README.md) · [Сборки](https://github.com/druidqwerty/DirtTownRadio/actions) · [Проверка хэша в VirusTotal](https://www.virustotal.com/gui/home/search). На загрузчик возможны эвристические предупреждения.

**Статус проверок:** подтверждены все автоматические тесты (C++ CTest `3/3`, PE-проверка `KERNEL32.dll`-only + 181 экспорт, `2391` проверка C#, офлайн-фикстура WebView2, `verify_game.py`) и бесшумный локальный smoke-запуск `dirttown.exe` под Save-Guard. **Работа с авторизованной Яндекс Музыкой (лайк `♥`, плавная громкость, автоподключение) и живая кооп-сессия на двух ПК (обрывы и восстановление) в этом окружении НЕ проверялись.**

© 2026 druidqwerty. Лицензия MIT.

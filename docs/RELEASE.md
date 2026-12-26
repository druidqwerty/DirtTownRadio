**0.3.1 preview 1 — uninterrupted guest playback on unstable links, live Yandex Music desktop layout & auth status fixes.**

- **Smooth, uninterrupted guest sync on unstable connections (`WINMM.dll` + `DirtRadio.exe`):**
  - Native `Receiver` now filters asymmetric RTT spikes (`minRtt` baseline + EWMA blending, instant snap on real host seeks `>= 2.5 s`, pause or track change), uses an 8-slot echo ring, accepts delayed replies up to `3 s`, and holds playback across brief `5 s` packet drops without pausing the guest (`4.5 s` host listener liveness). Protocol v2 (`Wire` 40 B / `Lane` 64 B) remains compatible.
  - `controls.js` interpolates smoothly between 1-second DOM slider updates (eliminating `500–950 ms` sawtooth phase drift while keeping `Observed` raw for honest stall detection) and keeps `MediaSession` anchors alive while consistent with the slider.
  - Balanced guest sync thresholds (`±1.0 s` deadband, `1.8 s + RTT` sustained `2.5 s` soft adjustment, `3.5 s+` 2-tick fast scrub catch-up, `6–15 s` backoff, `2.5 s` post-seek grace, `2.4 s` motion window) and **no artificial mute during in-track adjustments or backoff waits** while preserving all safety mutes (leaving vehicle, track mismatch, host pause, manual mute).
- **Live Yandex Music fixes (`DirtRadio.exe`):**
  - Fixed DPI-aware desktop sizing of the Yandex Music window (`1160×720` DIPs, `>= 900 CSS px` minimum, preserved when minimized/restored from AutoConnect) so 150%+ Windows scaling never drops `music.yandex.ru` below its `768 px` desktop breakpoint into mobile layout.
  - Fixed post-login status updates (immediately shows green `● ВХОД ВЫПОЛНЕН` and clears the «Войдите…» prompt) and production `music.yandex.ru` auth selectors (`NavbarDesktopUnauthorizedBar_root__*`, without false positives on `passport.yandex.ru/profile`).
  - Increased game loading-screen tolerance while `dirttown.exe` is alive (`3.5 s → 30 s`) so loading a map/server does not auto-disconnect the radio; widened volume slider read-back grace (`600 → 1200 ms`).

Update **both** `WINMM.dll` and `DirtRadio.exe` on every PC (`Install.ps1` copies both). Requires Steam `staging4` (0.2.0, `778e4f870e24`), .NET 8 Desktop x64, WebView2 Runtime and authorized access to the song on each account. [Install & troubleshooting](https://github.com/druidqwerty/DirtTownRadio/blob/v0.3.1-preview.1/README.md) · [Source & builds](https://github.com/druidqwerty/DirtTownRadio/actions) · [VirusTotal hash search](https://www.virustotal.com/gui/home/search). The native loader may trigger heuristic warnings.

**Verification status:** Automated native (`3/3` CTest, `2287` radio checks), PE (`KERNEL32.dll`-only, `181` forwarders), player (`2744` checks), offline WebView2 fixture and `verify_game.py` all passed. **The updated smooth-sync build has NOT yet been re-verified in a live two-PC session.**

© 2026 druidqwerty. MIT License.

---

**0.3.1 preview 1 — плавное радио у гостя без обрывов на нестабильной связи, десктопная вёрстка Яндекс Музыки на 150%+ DPI и фикс статуса входа.**

- **Плавная синхронизация гостя без ~1-секундных обрывов (`WINMM.dll` + `DirtRadio.exe`):**
  - В нативном `Receiver` добавлена фильтрация асимметричных скачков RTT (`minRtt` + сглаживание; мгновенный snap при реальной перемотке хоста `>= 2.5 с`, паузе или смене трека), 8-слотовый буфер эхо, приём ответов до `3 с` и удержание эфира до `5 с` без ложной паузы при кратковременных потерях пакетов (`4.5 с` на стороне хоста). Бинарный протокол v2 совместим.
  - В `controls.js` добавлена плавная интерполяция между тиками 1-секундного DOM-слайдера (убирает пилообразный ложный дрейф `500–950 мс`, сохраняя честный `Observed` для детекции зависаний) и продлена жизнь `MediaSession` anchor.
  - Подобран баланс порогов под нестабильный интернет (`±1.0 с` мёртвая зона, мягкая подстройка при `>1.8 с + RTT` в течение `2.5 с`, быстрый догон перемотки хоста `>3.5 с` за 2 тика, backoff `6–15 с`, grace `2.5 с`, окно `Moving` `2.4 с`) и **убран искусственный мьют звука на время подстройки и ожидания backoff** при сохранении всех защитных мьютов (выход из машины, несовпадение трека, пауза хоста, ручной mute).
- **Исправления живой Яндекс Музыки (`DirtRadio.exe`):**
  - Исправлено DPI-масштабирование окна Яндекс Музыки (`1160×720` логических пикселей, минимум `>= 900 CSS px`, сохранение размера при сворачивании и разворачивании из автоподключения) — на масштабе 150%+ окно больше не падает в мобильную вёрстку (`< 768 px`).
  - Исправлено обновление статуса и подписи после входа (сразу зелёный бейдж `● ВХОД ВЫПОЛНЕН` вместо зависшего «Войдите…») и селекторы реальной вёрстки `music.yandex.ru` (`NavbarDesktopUnauthorizedBar_root__*`).
  - Таймаут ожидания кадра при живом `dirttown.exe` увеличен с `3.5 с` до `30 с` (загрузка карты больше не отключает радио), допуск чтения громкости увеличен `600 → 1200 мс`.

Обновите **оба** файла (`WINMM.dll` и `DirtRadio.exe`) на каждом ПК (`Install.ps1` копирует оба). Нужны Steam `staging4` (0.2.0, `778e4f870e24`), .NET 8 Desktop x64, WebView2 Runtime и доступ к треку у каждого игрока. [Установка](https://github.com/druidqwerty/DirtTownRadio/blob/v0.3.1-preview.1/README.md) · [Сборки](https://github.com/druidqwerty/DirtTownRadio/actions) · [Проверка хэша в VirusTotal](https://www.virustotal.com/gui/home/search). На загрузчик возможны эвристические предупреждения.

**Статус проверок:** подтверждены все автоматические тесты (C++ CTest `3/3`, `2287` проверок `radio`, PE `KERNEL32.dll`-only + `181` экспорт, `2744` проверки C#, офлайн-фикстура WebView2, `verify_game.py`). **Повторная живая проверка обновлённой плавной синхронизации в сессии на двух ПК ещё НЕ проводилась.**

© 2026 druidqwerty. Лицензия MIT.

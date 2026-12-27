## Dirt Town Radio · 0.4.0 preview 1 — Host station

The host picks the song and controls the shared timeline. Leaving a vehicle mutes that driver's speakers, not the whole station, while other occupied vehicles remain tuned in. Each listener plays the recording through their own authorized Yandex Music player. No audio, credentials or subscription details are relayed.

- New compact host and guest panels with a progress dial and local volume controls.
- The guest confirms their subscription once per Windows profile. This is a revocable preference, not a licence check. It does not replace sign-in or grant access to music.
- Faster recovery after manual skips, redirects and late page responses. **К эфиру** retries the host's current selection. A timeout no longer produces a false access-denied message.
- The receiver stops at the compensated end of a track. Restarting the remote continues the shared frame counter. A queued Like is discarded if the selection changes. Corrupt settings no longer turn the launcher back on after an opt-out. Track names and IDs are omitted from the remote log and diagnostic report.
- From 0.3.1 preview 1: exit the game and remote, back up both old Radio files outside the game folder and install the matching `WINMM.dll` and `DirtRadio.exe` on each PC. For a clean install see the bundled README. Requires Dirt Town 0.2.0 `staging4`, .NET 8 Desktop x64 and WebView2. The native adapter can trigger heuristic warnings; compare hashes rather than disabling protection.

**Testing:** 3 native tests, a two-car simulation, 5,088 player and UI checks, and a silent WebView2 test page. Dirt Town reached its menu with the other four mods; the adapter published game status and the remote started and closed with the game. No account, playback or live two-PC session was used. [VirusTotal hash search](https://www.virustotal.com/gui/home/search).

© 2026 druidqwerty. MIT License.

---

## Dirt Town Radio · 0.4.0 preview 1 — Станция хоста

Хост выбирает песню и управляет общей паузой. Если он вышел из машины, у него становится тихо, а эфир для сидящих в других машинах продолжается. Каждый слушает запись в своём официальном плеере Яндекс Музыки. Звук, данные входа и сведения о подписке другим игрокам не передаются.

- У хоста и гостя разные панели. На шкале видны позиция и длительность, у каждого своя громкость.
- Гость отмечает подписку один раз в профиле Windows. Отметку можно снять. Это не проверка подписки и не замена входу в Яндекс.
- Исправлено восстановление после ручных переключений, перенаправлений и запоздалых ответов плеера. «К эфиру» повторяет подключение к текущей песне хоста. Задержка выбора песни больше не выдаётся за запрет доступа.
- Гость больше не получает продление закончившегося трека при скачке задержки. Перезапуск пульта сохраняет счётчик кадров. Отложенный лайк не переходит на другую песню. При повреждении настроек сохраняется запрет автозапуска. Названия и ID записей убраны из журнала пульта и отчёта.
- При обновлении с 0.3.1 preview 1 закройте игру и пульт, перенесите старые файлы радио в резервную папку вне игры и установите новую пару `WINMM.dll` и `DirtRadio.exe` на каждом ПК. Для первой установки см. README в архиве. Нужны Dirt Town 0.2.0 `staging4`, .NET 8 Desktop x64 и WebView2. На загрузчик возможны эвристические предупреждения: сравните хэши, не отключайте защиту.

**Проверено:** 3 нативных теста, симуляция двух машин, 5 088 проверок пульта с интерфейсом и локальная страница WebView2 без звука. Игра с остальными четырьмя модами дошла до меню, адаптер передавал состояние игры, пульт запустился и закрылся вместе с игрой. Вход в аккаунт, воспроизведение и сессию на двух ПК не проверяли. [Поиск по хэшу на VirusTotal](https://www.virustotal.com/gui/home/search).

© 2026 druidqwerty. Лицензия MIT.

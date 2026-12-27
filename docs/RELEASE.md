## Dirt Town Radio · 0.4.0 preview 1 — Host station

The host picks the song and controls the shared timeline. Leaving a vehicle mutes that driver's speakers, not the whole station, while other occupied vehicles remain tuned in. Each listener plays the recording through their own authorized Yandex Music player. No audio, credentials or subscription details are relayed.

- New compact host and guest panels with a progress dial and local volume controls.
- The guest confirms their subscription once per Windows profile. This is a revocable preference, not a licence check. It does not replace sign-in or grant access to music.
- Faster recovery after manual skips, redirects and late page responses. **К эфиру** retries the host's current selection. A timeout no longer produces a false access-denied message.
- From 0.3.1 preview 1: exit the game and remote, back up and replace only `DirtRadio.exe` on each PC. For a clean install see the bundled README. Requires Dirt Town 0.2.0 `staging4`, .NET 8 Desktop x64 and WebView2. The native adapter can trigger heuristic warnings; compare hashes rather than disabling protection.

**Testing:** automated two-car simulation, native tests, offline WebView2 and panel renders. No live signed-in playback or two-PC verification of this build.

© 2026 druidqwerty. MIT License.

---

## Dirt Town Radio · 0.4.0 preview 1 — Станция хоста

Хост выбирает песню и управляет общей паузой. Если он вышел из машины, у него становится тихо, а эфир для сидящих в других машинах продолжается. Каждый слушает запись в своём официальном плеере Яндекс Музыки. Звук, данные входа и сведения о подписке другим игрокам не передаются.

- У хоста и гостя разные панели. На шкале видны позиция и длительность, у каждого своя громкость.
- Гость отмечает подписку один раз в профиле Windows. Отметку можно снять. Это не проверка подписки и не замена входу в Яндекс.
- Исправлено восстановление после ручных переключений, перенаправлений и запоздалых ответов плеера. «К эфиру» повторяет подключение к текущей песне хоста. Задержка выбора песни больше не выдаётся за запрет доступа.
- При обновлении с 0.3.1 preview 1 закройте игру и пульт, сделайте копию и замените только `DirtRadio.exe` на каждом ПК. Для первой установки см. README в архиве. Нужны Dirt Town 0.2.0 `staging4`, .NET 8 Desktop x64 и WebView2. На загрузчик возможны эвристические предупреждения: сравните хэши, не отключайте защиту.

**Проверено:** симуляция двух машин, нативные тесты, офлайн-стенд WebView2 и рендеры интерфейса. Воспроизведение с реальным аккаунтом и поездка на двух ПК на этой сборке не проверены.

© 2026 druidqwerty. Лицензия MIT.

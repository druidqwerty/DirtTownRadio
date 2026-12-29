[![Support on Boosty](https://raw.githubusercontent.com/druidqwerty/DirtTownRadio/4fe87ba0cbce11062e7bf7bcaa8ccb88f9c0417f/docs/banner.png)](https://boosty.to/lrgpp)

# Dirt Town Radio · 0.5.0 preview 1

**One station, even in different trucks.** The host picks a track. Seated players follow that recording in their own official Yandex Music players. No downloaded playlist, shared account or audio relay. Each driver and passenger has their own volume. Solo and private co-op only. [Русская инструкция ниже](#радио-dirt-town).

[Download the Windows x64 preview](https://github.com/druidqwerty/DirtTownRadio/releases/tag/v0.5.0-preview.1) · [Release notes](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/docs/RELEASE.md) · [Remote with simulated data](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/docs/cabin.png)

## New in the cab

| Control | What it does |
| --- | --- |
| Hold **Ctrl+Shift+Space** | **Talk mode** lowers only your music while held. Release to return to your previous mix. It doesn't open the microphone or override mute. |
| **Ctrl+Shift+I** | **Now playing** shows a snapshot of the track, position, personal level and guest count or guest latency. Turn on the overlay in **Настройки**. Optionally hide titles and artists in all overlay cards. |
| **Ctrl+Shift+B** or **☆** | Bookmark the current track locally. Unlike **♥**, this never changes your Yandex likes. |
| Click or drag the timeline | **Host or solo only:** seek within the playing track for the whole station. Release over the scale to commit; drag off it to cancel. With the scale focused, use **← / →** for 10 seconds or **Home** to restart. Guests see a read-only scale. |

**История** shows the last 50 plays. Search by title or artist with **Ctrl+F**, toggle a bookmark with **Ctrl+B**, filter with **Закладки**, or use **Ctrl+C** on the list to copy a title. The 20 bookmarks survive history rollover; adding a 21st replaces the oldest. Both lists live in memory only until the remote exits. A host with an active audience can replay an entry. Guests can bookmark or copy, not change the broadcast.

## Install and connect

1. **Every PC:** Steam → Dirt Town → Properties → Betas → **`staging5`**, Dirt Town 0.2.0 `d92831bb5c11` (Steam build `27700264`). Windows 10 2004+ / 11 x64 with Windows at `C:\Windows`, [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0), [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Everyone needs their own signed-in Yandex Music account with access to the track. No separate desktop app required. Remote UI: Russian.
2. Back up your profile and close the game and remote. **Updating?** Move only your previous Radio pair to a backup outside the game. Compare the downloaded ZIP with the release's `SHA256SUMS.txt`, then extract into a fresh directory. The Workshop item is only a text guide.
3. Copy **both `WINMM.dll` and `DirtRadio.exe`** next to `dirttown.exe`. Never replace another loader or touch `VERSION.dll`, `dxgi.dll` or `WinPixEventRuntime.dll`. Alternatively, in the extracted directory use `./Install.ps1 -VerifyOnly` to check both files, then `./Install.ps1 -GameDir "…\Dirt Town"` to install. If local policy disallows scripts, copy the verified pair manually. The bundled `RadioFiles.sha256` detects damage and mixed files, not the identity of the publisher.
4. Start the game. The companion opens after the first frame (up to 300 s). In the remote click **Открыть Яндекс Музыку**, sign in yourself on the official site, allow library control and click **Подключить радио**. Never share credentials or tokens. Auto-connect is separate and opt-in. Minimize the player instead of closing it. The remote can minimize to the tray.
5. **Host:** choose a song in the dedicated player. **Guests:** confirm your subscription locally in the remote after joining. This revocable checkbox is not a licence check, does not grant access and does not replace sign-in. If the player requests a gesture, click Listen on the displayed track. **К эфиру** retries the current host selection. A timeout is not proof that a recording is unavailable.

## While driving

- Defaults for the foreground game, remappable in **Настройки**: **Ctrl+↑/↓** personal volume ±5% (initial 35%), **Ctrl+M** mute, **Ctrl+Shift+M** latch ducking (5–50% ceiling, default 15%), **Ctrl+Shift+L** toggle Like, **Ctrl+Shift+R** rejoin the host. Host: **Ctrl+←/→** previous/next, **Ctrl+P** pause/resume the station. Shortcuts do not consume the game's own input.
- Step out and your radio goes quiet. If guests stay seated, the host's dedicated player keeps time silently. When nobody is listening, the remote requests pause. Soft entry fade and mute on loss of focus are configurable. To disable companion startup untick **Запускать пульт вместе с игрой** or set `DIRTTOWN_RADIO_NO_AUTOSTART=1`.
- The radio requests [Superb](https://yandex.ru/support/music/ru/listening-and-settings/player-functions#kachestvo-zvuka) quality. If unconfirmed, select it manually. This applies to subsequent playback and does not guarantee lossless audio for every track.
- **No sound?** Check **Диагностика**, game branch, both file versions, seat, account, volume and the player window size. Missing identity, stale data, blocked autoplay, unavailable tracks, changed site markup or unconfirmed volume can keep sound off. Drift correction favors continuity over sample accuracy. A late join can miss the start of a song.

## Privacy, safety and verification

DTR2 sends numeric track and album IDs, timing, transport and seat state over Steam, not media, titles, bookmarks, URLs or login data. The mod does not download songs, read the catalog API or control the Windows mixer or regular desktop player. The service may synchronize devices on the same account. Overlay privacy hides text on the overlay only, not the remote or browser.

Settings, the `Library-v2` browser profile, compatibility files and two capped logs (64 KiB each, Steam IDs masked) are in `%LOCALAPPDATA%\DirtTownRadio`. Diagnostic reports are copied only on request. Disconnect to close the player; sign out in the player first on a shared PC. **Save-Guard:** no save edits or conversion. Close both programs and remove only this release's pair to uninstall. Restore your backed-up pair together if rolling back.

**Preview:** tested with offline data and isolated game startup. Actual sign-in, in-cab playback and a two-PC drive remain unverified. The [native forwarder](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/native/forward.cpp) and [adapter](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/native/radio.cpp) can trigger heuristic warnings. Inspect [public builds](https://github.com/druidqwerty/DirtTownRadio/actions), compare hashes and [search VirusTotal by hash](https://www.virustotal.com/gui/home/search). Do not disable protection.

Build from the repository root with MSVC x64, CMake, .NET SDK 8, Node and PowerShell:

```powershell
cmake -B build -A x64
cmake --build build --config Release
ctest --test-dir build -C Release --output-on-failure
dotnet publish Player/DirtRadio.csproj -c Release -o build/player -warnaserror
dotnet run -c Release --project tests/PlayerChecks.csproj
node --check Player/controls.js
./tools/package.ps1
./tests/InstallChecks.ps1 -ZipPath dist/DirtTownRadio-v0.5.0-preview.1-win64.zip
```

Append `-- --headless` to the player check command for console-only checks. With WebView2 installed, run it separately with `-- --web-fixture` and `-- --radio-fixture` for synthetic offline checks without music. For optional local checks: `python tests/verify_game.py "…\Dirt Town"` (requires `pefile`), and pass `-GameExe "…\Dirt Town\dirttown.exe"` to the installation checks. They only install into temporary copies.

Independent project by druidqwerty, not affiliated with Skyturns or Yandex. AI-assisted code (DeepSeek Harness, GPT-6.3 Astra). Uses [MinHook](https://github.com/TsudaKageyu/minhook) and Microsoft WebView2; see bundled licences and notices.

© 2026 druidqwerty. MIT License.

---

[![Поддержать на Boosty](https://raw.githubusercontent.com/druidqwerty/DirtTownRadio/4fe87ba0cbce11062e7bf7bcaa8ccb88f9c0417f/docs/banner-ru.png)](https://boosty.to/lrgpp)

# Радио Dirt Town

**0.5.0, пробная сборка 1.** Хост выбирает песню в Яндекс Музыке, а водители и пассажиры слышат её в своих машинах. У каждого свой аккаунт и своя громкость. Скачивать песни и собирать одинаковые плейлисты не надо. Для одиночной игры и закрытого кооператива.

[Скачать архив для Windows x64](https://github.com/druidqwerty/DirtTownRadio/releases/tag/v0.5.0-preview.1) · [Что изменилось](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/docs/RELEASE.md) · [Пульт на тестовых данных](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/docs/cabin.png)

## Новое в кабине

| Управление | Что происходит |
| --- | --- |
| Удерживайте **Ctrl+Shift+Пробел** | **Рация** приглушает музыку только у вас. Отпустите — вернётся прежний уровень. Микрофон не включается, выключенный звук остаётся выключенным. |
| **Ctrl+Shift+I** | Карточка **«Что играет»**: трек, время, громкость и число гостей в машинах или задержка связи с хостом. В «Настройках» можно скрыть название и исполнителя во всех уведомлениях. Для карточки нужны включённые уведомления. |
| **Ctrl+Shift+B** или **☆** | Поставить или снять закладку, не меняя лайки в Яндекс Музыке. |
| Нажмите на шкалу времени или перетащите указатель | **Только у хоста и в одиночной игре:** перемотка текущего трека для всего эфира. Отпустите за пределами шкалы, чтобы отменить. Если шкала в фокусе пульта, **← / →** перематывают на 10 секунд, **Home** возвращает к началу. У гостя шкала только показывает время. |

В **«Истории»** хранятся последние 50 прослушиваний. **Ctrl+F** — поиск по названию или исполнителю, **Ctrl+B** — закладка на выбранный трек, **Ctrl+C** в списке — копировать название. Включите фильтр **«Закладки»**, чтобы увидеть отмеченные записи, даже если они уже ушли из истории. Лимит — 20, следующая закладка заменяет самую старую. Оба списка очищаются при закрытии пульта. Повторно запустить песню может ведущий, пока в машине есть слушатель.

## Как установить и подключить

1. **На каждом ПК:** Steam → Dirt Town → Свойства → Бета-версии → **`staging5`**, Dirt Town 0.2.0 `d92831bb5c11`, сборка `27700264`. Нужны Windows 10 версии 2004 или новее / 11 x64 в `C:\Windows`, [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0), [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) и свой аккаунт Яндекс Музыки с доступом к записи. Настольное приложение Яндекса не требуется.
2. Сделайте копию профиля. Закройте игру и пульт. При обновлении перенесите оба старых файла радио в резервную папку вне игры. Сверьте SHA-256 архива с `SHA256SUMS.txt` на странице выпуска и распакуйте архив в новую папку. В Мастерской — только инструкция.
3. Положите **`WINMM.dll` и `DirtRadio.exe` вместе** рядом с `dirttown.exe`. Не перезаписывайте чужой загрузчик, `VERSION.dll`, `dxgi.dll` и `WinPixEventRuntime.dll`. Альтернатива из папки распаковки: `./Install.ps1 -VerifyOnly` проверит пару без установки, `./Install.ps1 -GameDir "…\Dirt Town"` установит её. Если запуск скриптов запрещён, используйте ручное копирование. Внутренний `RadioFiles.sha256` выявляет повреждение или смешивание файлов, но не подтверждает их происхождение.
4. Запустите игру. Пульт откроется после первого кадра (ожидание до 300 секунд). Нажмите **«Открыть Яндекс Музыку»**, самостоятельно войдите на официальном сайте в окне радио, разрешите управление библиотекой и нажмите **«Подключить радио»**. Автоподключение включается отдельно. Не передавайте пароли или токены. Окно плеера можно свернуть, но не закрывать.
5. **Хост** выбирает песню в этом окне. **Гость** после подключения к игре отмечает у себя галочку о подписке. Её можно снять. Она не проверяет подписку, не заменяет вход и не даёт доступа к музыке. Если сайт требует ручного действия, нажмите «Слушать» на открытой записи. **«К эфиру»** возвращает к текущей песне хоста. Задержка запуска ещё не означает, что запись недоступна.

## В дороге

- Пока активно окно игры: **Ctrl+↑/↓** — громкость ±5% (по умолчанию 35%), **Ctrl+M** — выключить свой звук, **Ctrl+Shift+M** — постоянное приглушение (потолок 5–50%, изначально 15%), **Ctrl+Shift+L** — лайк, **Ctrl+Shift+R** — вернуться к эфиру хоста. Ведущий: **Ctrl+←/→** — предыдущая или следующая песня, **Ctrl+P** — пауза эфира. Клавиши меняются в «Настройках» и не блокируют управление самой игрой.
- Если хост вышел, а гости едут, музыка у них продолжается. У хоста — тишина до посадки. Если слушателей в машинах нет, пульт запрашивает паузу. Можно включить плавное нарастание звука и тишину при потере фокуса. Автозапуск отключается в пульте или через `DIRTTOWN_RADIO_NO_AUTOSTART=1`.
- Пульт запрашивает [«Превосходное» качество](https://yandex.ru/support/music/ru/listening-and-settings/player-functions#kachestvo-zvuka). Если запрос не подтверждён, выберите его в плеере вручную. Настройка действует на следующие записи и не гарантирует FLAC для всех песен.
- **Если тихо**, откройте «Диагностику». Проверьте ветку игры, версии обоих файлов, посадку, громкость, вход и доступ к треку. При несовпадении записи, старых данных, запрете автозапуска сайтом или неподтверждённой громкости радио может не дать звук. Попробуйте развернуть слишком узкое окно плеера. При нестабильной связи возможна задержка, при смене песни гость может пропустить начало.

## Приватность и удаление

По Steam передаются числовые ID записи и альбома, время, признаки посадки и состояние воспроизведения. Названия, закладки, звук, ссылки и данные входа другим игрокам не отправляются. Мод не скачивает музыку и не управляет системным микшером или отдельным приложением Яндекса. Сам сервис может синхронизировать устройства аккаунта. Скрытие названий действует только на уведомления поверх игры, не на пульт и браузер.

В `%LOCALAPPDATA%\DirtTownRadio` остаются настройки, профиль браузера `Library-v2`, файлы совместимости и два журнала до 64 КиБ каждый с маскированными SteamID. Отчёт диагностики копируется по запросу. На общем ПК выйдите из аккаунта до отключения плеера. **Save-Guard:** мод можно ставить и снимать на текущем сохранении без конвертации. Для удаления закройте игру и пульт, уберите только два файла этого выпуска. При откате верните оба файла из резервной копии.

**Пробная версия:** проверены автономный стенд и запуск копии игры. Настоящий вход, воспроизведение в кабине и поездка на двух ПК пока не подтверждены. На [загрузчик](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/native/forward.cpp) и [адаптер](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/native/radio.cpp) возможны эвристические предупреждения. Проверьте [сборку](https://github.com/druidqwerty/DirtTownRadio/actions), контрольные суммы и [хэш на VirusTotal](https://www.virustotal.com/gui/home/search). Не отключайте защиту.

Независимый проект druidqwerty, не продукт Skyturns или Яндекса. Код написан с помощью ИИ (DeepSeek Harness, GPT-6.3 Astra). MinHook и Microsoft WebView2 — по приложенным лицензиям.

© 2026 druidqwerty. Лицензия MIT.

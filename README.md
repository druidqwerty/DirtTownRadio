[![Support on Boosty](https://raw.githubusercontent.com/druidqwerty/DirtTownRadio/818587e5e8c8644a09066f96d69e5f2dd7f8bd3a/docs/banner.png)](https://boosty.to/lrgpp)

# Dirt Town Radio · 0.2.0 preview 1

**No common playlist and no downloads.** Connect your own Yandex Music library in a separate radio window. The host chooses the song. The radio follows the same recording and position in each car; passengers have their own volume. No one shares an account or audio stream. Experimental, private co-op or solo only. Not affiliated with Skyturns or Yandex.

## Install and connect

1. Use Steam `staging4`, Dirt Town 0.2.0 `778e4f870e24` (build 27634278), Windows 10 2004+ / 11 x64 at `C:\Windows`, [Microsoft .NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) and [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Everyone needs their own Yandex Music account with access to the song. No Yandex desktop app is needed.
2. Back up your profile and close the game. Extract the [ZIP](https://github.com/druidqwerty/DirtTownRadio/releases) on every PC. Run `Install.ps1` in PowerShell, optionally with `-GameDir "...\Dirt Town"`. It verifies the game hash and copies only `WINMM.dll`. Alternatively copy that DLL next to `dirttown.exe` manually if there is no existing file. When updating v1, first back up and remove only the previous **radio** DLL after verifying its hash. Never replace another loader. Leave Mod Economy's `VERSION.dll` in place. Update the remote and DLL together on every machine; v1 cannot communicate with v2.
3. Start Dirt Town and open `DirtRadio.exe` from the extracted folder. Click **Открыть Яндекс Музыку**, sign in on the official site in the radio window, authorize library control and click **Подключить радио**. Sign in yourself; never send credentials or tokens. The host chooses a track from their connected library in this window. Guests need not queue a song. If the web player requires a user gesture, click Listen once on the displayed song. Minimize, don't close, the window while playing.
4. The remote requests Superb through the sound settings on connection. If not confirmed, choose it in the player manually. [Superb](https://yandex.ru/support/music/ru/listening-and-settings/player-functions#kachestvo-zvuka) applies to subsequent playback and does not imply FLAC for every song.

**Controls:** Ctrl+↑/↓ adjusts your volume by 5%; Ctrl+M mutes only your radio; host Ctrl+→ skips. Host pause and volume slider are on the remote. Initial volume 35%. Hotkeys work when the game is in front. The radio silences on exit, in menus or if data goes stale. If the host leaves the vehicle but guests are seated, the host's dedicated player keeps time silently. With no listeners, pause is requested.

**Limits:** Steam messages carry numeric song and album IDs, seat/transport flags, position, duration and an echoed timestamp. No track URLs, audio or logins. Each client uses the official player's own controls and access checks. No catalog API or stream extraction. Browser sign-in and playback depend on the service, region and subscription. A missing ID, unavailable track, blocked autoplay, failed volume confirmation, changed site markup or an ambiguous game role can leave the guest silent. At a track change guests may join a few seconds in. A 220 ms seek threshold and half-RTT estimate do not guarantee sample-accurate sync. Live sign-in, music controls and driving on two PCs are unverified. The ordinary desktop player and Windows mixer are not controlled. Yandex account-level playback behavior may still apply.

**Privacy & removal:** Disconnect to close the dedicated player. Its persistent browser profile and saved radio volume are under `%LOCALAPPDATA%\DirtTownRadio`. Sign out through Yandex on shared computers. To remove, close the game and delete only this release's `WINMM.dll` (verify `SHA256SUMS.txt`) and extracted folder. No save conversion. [Native forwarder](native/forward.cpp) and [game adapter](native/radio.cpp) can trigger heuristic warnings: inspect [builds](https://github.com/druidqwerty/DirtTownRadio/actions) and [VirusTotal by hash](https://www.virustotal.com/gui/home/search); don't disable protection.

Build with MSVC x64, CMake, .NET SDK 8 and PowerShell 7: `cmake -B build -A x64`, `cmake --build build --config Release`, `ctest --test-dir build -C Release`, `dotnet publish Player/DirtRadio.csproj -c Release -o build/player`, `dotnet run -c Release --project tests/PlayerChecks.csproj`, `./tools/package.ps1`. Add `-- --web-fixture` to the test command to exercise an isolated simulated page without media. Uses [MinHook](third_party/minhook/LICENSE.txt) and [WebView2 SDK](third_party/WebView2.LICENSE.txt). AI-assisted code (OpenAI GPT-6.3 Astra in DSH), project by druidqwerty.

© 2026 druidqwerty. MIT License.

---

# Радио Dirt Town · 0.2.0, пробная сборка

**Скачивать песни и готовить одинаковые плейлисты не нужно.** Хост выбирает трек в окне радио, гости подключают свои библиотеки Яндекс Музыки. Радио сверяет ID песни, альбом и время. Водитель и пассажиры настраивают громкость независимо. Для одиночной игры и закрытого кооператива.

## Как запустить

1. У всех должна быть ветка **Steam → Свойства → Бета-версии → `staging4`**, Dirt Town 0.2.0 `778e4f870e24` (сборка 27634278), Windows 10 версии 2004 или новее / 11 x64 в `C:\Windows`, [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) и [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). У каждого игрока — свой аккаунт с доступом к нужной записи. Настольное приложение Яндекса не требуется.
2. Закройте игру и сделайте резервную копию профиля. Распакуйте [архив](https://github.com/druidqwerty/DirtTownRadio/releases) в отдельную папку и запустите `Install.ps1` через PowerShell. Скрипт проверит версию и скопирует `WINMM.dll` рядом с `dirttown.exe`. Это можно сделать вручную, если там нет одноимённого файла. При обновлении с v1 сначала сверьте хэш старой DLL радио с контрольной суммой её выпуска, сохраните копию и уберите только её. Чужие загрузчики и `VERSION.dll` от Mod Economy не заменяйте. Обновите DLL и пульт у всех: старый протокол несовместим с новым.
3. Запустите игру и `DirtRadio.exe` из распакованной папки. На каждом ПК нажмите **Открыть Яндекс Музыку**, войдите на официальном сайте в отдельном окне радио, разрешите управление своей библиотекой и нажмите **Подключить радио**. Никому не передавайте пароли и токены.
4. **Хост** выбирает песню в окне Яндекса, которое открыл пульт. **Гости** не настраивают очередь. Если сайт запрещает автозапуск, один раз нажмите «Слушать» на открытой карточке. Окно можно свернуть, но не закрывать. При подключении пульт пробует выбрать **«Превосходное»**. Если настройку не удалось подтвердить, выберите её в плеере вручную. [По справке Яндекса](https://yandex.ru/support/music/ru/listening-and-settings/player-functions#kachestvo-zvuka), изменение применяется к следующей записи; FLAC доступен не для всех песен.

**Клавиши в игре:** Ctrl+↑/↓ — громкость с шагом 5%, Ctrl+M — выключить звук только у себя, Ctrl+→ — следующий трек у хоста. Пауза эфира и ползунок громкости есть в пульте. Начальная громкость 35%. Когда хост вышел, а гости едут, его отдельный плеер ведёт эфир без звука. Если в машинах нет слушателей, пульт запрашивает паузу.

**Если тишина:** проверьте доступность песни на вашем аккаунте, вход именно в окне радио, одинаковые версии мода, строку состояния пульта и журнал игры. При несовпадении ID, недоступности позиции или ползунка, вне техники, в меню и при обрыве связи радио не даёт разрешение на звук. На смене песни возможна задержка: гость входит в уже идущий эфир. 220 мс — порог коррекции, не гарантия точности. Сайт может изменить разметку или потребовать ручное подтверждение. Вход, автоматическое управление на реальной записи и поездка на двух ПК ещё не проверены.

**Приватность и удаление:** по Steam передаются цифровые ID, позиция, длительность, признак посадки, флаги состояния и отметка времени, не звук, не ссылки и не данные входа. Мод не скачивает музыку и не обращается к файлам песен. Микшер Windows и обычный плеер не затрагиваются. Сам Яндекс может синхронизировать устройства аккаунта. При отключении окно радио закрывается; профиль браузера и личная громкость сохраняются в `%LOCALAPPDATA%\DirtTownRadio`. На чужом ПК выйдите из аккаунта через Яндекс. Для удаления закройте игру и удалите только `WINMM.dll` этого выпуска и распакованную папку. Сверьте хэш с `SHA256SUMS.txt`. На загрузчик возможны эвристические предупреждения: [исходники](native/forward.cpp), [публичная сборка](https://github.com/druidqwerty/DirtTownRadio/actions), [проверка хэша VirusTotal](https://www.virustotal.com/gui/home/search). Не отключайте защиту.

Независимый проект druidqwerty, не продукт Skyturns или Яндекса. Код написан с помощью ИИ (OpenAI GPT-6.3 Astra в DSH).

© 2026 druidqwerty. Лицензия MIT.

[![Support on Boosty](https://raw.githubusercontent.com/druidqwerty/DirtTownRadio/818587e5e8c8644a09066f96d69e5f2dd7f8bd3a/docs/banner.png)](https://boosty.to/lrgpp)

# Dirt Town Radio · 0.1.0 preview 1

**Experimental Windows build, not a verified multiplayer release.** One station for a private crew, with local volume. The driver and passengers hear the host's track in their own machines. Leaving the vehicle, opening the station or losing the host silences the local player. When only guests are seated the host's player advances muted; when nobody is listening the station pauses. The mod is not affiliated with Skyturns or Yandex.

### Install on every PC

1. Close the game. Use the Steam `staging4` branch, Dirt Town 0.2.0 `778e4f870e24` (Steam build 27634278), Windows 10 2004+ / 11 x64 with Windows at `C:\Windows`, [Microsoft .NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) and the official Yandex Music desktop app in its default per-user location. Back up your profile first. Use only solo or your own private co-op game.
2. Extract the entire [preview ZIP](https://github.com/druidqwerty/DirtTownRadio/releases). Run `Install.ps1` in PowerShell, optionally with `-GameDir "...\Dirt Town"`. It checks the game hash and copies only `WINMM.dll` next to `dirttown.exe`. Alternatively copy that file manually **only if no WINMM.dll is present**. Do not replace Mod Economy's `VERSION.dll`. Steam Workshop is not an installer for this preview.
3. Open Yandex Music on each PC. Select **Sound settings → Superb** before preparing the offline playlist. Use your own authorized library. Everyone must have the same downloaded tracks in the same order; enable offline mode, playlist repeat, no shuffle, no crossfade. Queue the first song and pause it so Windows sees a media session. No audio, credentials, URLs or playlists are distributed by this mod. It cannot access the catalog or make unavailable songs available.
4. Start the game, open `DirtRadio.exe` from the extracted folder and authorize control of the selected offline queue. Keep the remote open (minimizing is fine). Windows cannot verify offline status; do not switch queues or leave offline mode while connected. The remote tries to select Superb through the official app's visible controls. If not confirmed, use the app directly. This cannot upgrade existing downloads or guarantee FLAC.

**Controls:** Ctrl+↑/↓ changes your own volume by 5%; Ctrl+M mutes locally; Ctrl+→ advances the station (host only). The remote also has a volume slider, host pause and next buttons. Hotkeys are polled only while Dirt Town is in front. Volume starts at 35% and is saved under `%LOCALAPPDATA%\DirtTownRadio`. Disconnect before closing the player. The remote temporarily controls the entire Yandex Music audio session, not game/system volume. After an abnormal exit check that app's level in Windows Volume Mixer.

**Limits:** The guest follows an album/artist/title fingerprint and duration, not a catalog ID. Different metadata can prevent matching; identical metadata can be ambiguous. The remote searches forward up to 48 steps per requested song. If silent, cue the same playlist position, check the media keys, Windows mixer and current game's log, then reconnect. While seeking, waiting or out of sync the guest stays muted. The 220 ms correction threshold is not a guaranteed latency bound. There can be a short delay or silence at transitions. The Steam host is identified from its game connection and the current session log. A missing log or ambiguous role blocks co-op sync.

**Safety and removal:** Close the remote normally, then close the game. Remove only the `WINMM.dll` you installed (compare with `SHA256SUMS.txt`) and the extracted files. No save conversion, no game-asset changes. The [forwarder](native/forward.cpp) and [read-only frame observer](native/radio.cpp) use the same loading mechanisms as some tools that can trigger antivirus heuristics. Review the source, [GitHub build](https://github.com/druidqwerty/DirtTownRadio/actions) and [VirusTotal hash search](https://www.virustotal.com/gui/home/search); no scan verdict is claimed. Never disable security software for this mod.

**Build and test:** On Windows with VS C++ x64, CMake, .NET SDK 8.0.4xx and PowerShell 7, run `cmake -B build -A x64`, `cmake --build build --config Release`, `ctest --test-dir build -C Release`, `dotnet publish Player/DirtRadio.csproj -c Release -o build/player`, `dotnet run -c Release --project tests/PlayerChecks.csproj`, `./tools/package.ps1`. Synthetic seat tests, Steam lifecycle mocks and clock tests are not a real drive. Actual two-PC timing, player recognition, mixer and quality selection are unverified. Uses [MinHook](https://github.com/TsudaKageyu/minhook) under its [license](third_party/minhook/LICENSE.txt), Windows SMTC, WASAPI and SteamNetworkingMessages. Code written with AI (OpenAI GPT-6.3 Astra in DSH); direction and project by druidqwerty.

© 2026 druidqwerty. MIT License.

---

# Радио Dirt Town · пробная версия

**Это предварительная сборка. Поездка на двух ПК и работа с реальной медиатекой ещё не проверены.** Водитель и пассажиры слушают одну песню в разных машинах. Звук выключается пешком, на станции и при потере связи. Если хост вышел из машины, но гости едут, его плеер продолжает отсчёт без звука. Когда слушателей в машинах не осталось, эфир встаёт на паузу.

### Установка у хоста и каждого гостя

1. Закройте игру, сохраните резервную копию профиля. Нужны **Dirt Town 0.2.0 `778e4f870e24`, Steam → Свойства → Бета-версии → `staging4`** (сборка 27634278), Windows 10 версии 2004 или новее / 11 x64 в `C:\Windows`, [среда .NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) и официальная Яндекс Музыка в стандартной папке пользователя. Только для одиночной игры или своей закрытой сессии.
2. Распакуйте [архив](https://github.com/druidqwerty/DirtTownRadio/releases) в отдельную папку. Запустите `Install.ps1` через PowerShell. Если Steam хранит игру на другом диске, укажите путь к папке Dirt Town. Скрипт проверит версию и скопирует один файл. Вручную: скопируйте `WINMM.dll` рядом с `dirttown.exe`, только если там ещё нет такого файла. **Не заменяйте чужие DLL.** `VERSION.dll` от Mod Economy оставьте на месте.
3. В Яндекс Музыке выберите **Настройки звука → Превосходное** до подготовки плейлиста. У каждого должны быть одни и те же скачанные треки в одном порядке в собственной доступной библиотеке. Включите офлайн-режим и повтор плейлиста, отключите перемешивание и плавный переход. Выберите первый трек и поставьте на паузу, чтобы он появился в медиапанели Windows.
4. Запустите игру и `DirtRadio.exe` из распакованной папки. Разрешите управление выбранной офлайн-очередью и нажмите **Подключить радио**. Пульт можно свернуть. Он попытается выбрать «Превосходное» через интерфейс открытого плеера. Если выбора не видно, проверьте настройку вручную. [Яндекс](https://yandex.ru/support/music/ru/listening-and-settings/player-functions#kachestvo-zvuka) не меняет качество уже скачанных треков; «Превосходное» не гарантирует FLAC для каждой записи.

**Управление:** `Ctrl + ↑ / ↓` — личная громкость с шагом 5%, `Ctrl + M` — выключить или вернуть только свой звук. `Ctrl + →` — следующая песня у хоста. Громкость и пауза также доступны в пульте. Стартовая громкость 35%, сохраняется в `%LOCALAPPDATA%\DirtTownRadio`. Пульт временно меняет только громкость приложения Яндекс Музыки. Перед выходом отключите радио. При аварийном закрытии проверьте его уровень в микшере Windows.

**Если тишина:** проверьте тот же плейлист, позицию, доступность медиаклавиш, журнал текущей игры и микшер Windows. Гость сверяет исполнителя, название, альбом и длительность, а не ID каталога. При несовпадении ищет песню до 48 переключений вперёд. Если поиск не удался, перейдите к той же песне и переподключитесь. Одинаковые метаданные разных записей могут совпасть. При расхождении больше 220 мс запрашивается перемотка — это порог коррекции, а не гарантия точности. На переходах возможна краткая пауза. Недоступность журнала или неоднозначная роль блокирует синхронизацию. Windows не сообщает, включён ли офлайн-режим, поэтому не меняйте его и очередь во время работы. Мод не получает пароли, не скачивает и не передаёт музыку.

**Удаление:** отключите пульт, закройте игру и удалите только установленную этим модом `WINMM.dll` (сверьте с `SHA256SUMS.txt`) и распакованную папку. Сохранения не меняются. Загрузчик может вызвать эвристическое предупреждение антивируса. Проверьте [исходник](native/forward.cpp), [сборку GitHub](https://github.com/druidqwerty/DirtTownRadio/actions) и [хэш в VirusTotal](https://www.virustotal.com/gui/home/search). Отключать защиту не нужно.

Проект druidqwerty. Код написан с помощью ИИ (OpenAI GPT-6.3 Astra в DSH). Независимый мод, не продукт Яндекса или Skyturns.

© 2026 druidqwerty. Лицензия MIT.

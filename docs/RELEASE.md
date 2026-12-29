## Dirt Town Radio 0.5.0 preview 1 · Cab controls

**Find a track again without leaving the game or pressing Like.** Press **Ctrl+Shift+B** or the star in the remote. **История** lets you search 50 recent plays and filter 20 bookmarks. They're private to this run of the remote. The oldest bookmark drops off when you add a 21st.

- **Hold Ctrl+Shift+Space** for a conversation. Only your music dips. Releasing the keys restores your previous mix, including any mute or latched ducking. No microphone access.
- **Ctrl+Shift+I** shows a now-playing card with position, volume and seated guest count or guest RTT. You can hide titles and artists on the overlay. The overlay stays out of other windows when you switch away.
- **Host and solo:** click or drag the timeline during playback. With the scale focused, **← / →** skips 10 seconds and **Home** returns to the beginning. The guest scale is read-only. A seek is checked against the recording, album, length, current role, audience and a short deadline. Other cars follow the measured playhead, not a guessed position.
- Fixed held shortcuts firing on focus return, false silent-radio warnings when muted, and accidental clipboard writes when replay becomes unavailable. Existing bindings take priority over new defaults. Steam protocol DTR2 is unchanged.

**Install on each PC:** Windows x64, Dirt Town 0.2.0 **`staging5`** (`d92831bb5c11`, Steam build `27700264`), .NET 8 Desktop x64 and WebView2. Close game and remote, back up the old pair outside the game, verify the ZIP against `SHA256SUMS.txt`, extract to a new folder and copy **both `WINMM.dll` and `DirtRadio.exe`** next to the game. Do not overwrite another loader. Optional: `./Install.ps1 -VerifyOnly` checks the two extracted files against `RadioFiles.sha256` without installing. The installer stages both files and puts the loader in place last. No save conversion.

**Verification:** native seat, Steam and launcher suites, `staging5` executable checks, WinForms controls, offline WebView2 and end-to-end simulated host → silent relay → guest, installer tests on temporary copies, and isolated game startup alone and with Mod Economy, Character Skins and Fast Load. Game and companion exited normally; Save-Guard matched 40/40 files on each run. **Not verified:** signed-in playback, a drive in the cab or two physical PCs. This is an experimental release for solo and private co-op; each listener needs their own account and access to the track.

[Setup and controls](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/README.md) · [Public build](https://github.com/druidqwerty/DirtTownRadio/actions) · [Native forwarder](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/native/forward.cpp) · [VirusTotal hash search](https://www.virustotal.com/gui/home/search). Native loaders can trigger heuristic warnings. Check provenance and hashes; don't disable protection. AI-assisted code, MinHook and WebView2 notices included.

© 2026 druidqwerty. MIT License.

---

## Dirt Town Radio 0.5.0, пробная сборка 1 · Управление в кабине

**Отметьте песню, не выходя из игры и не ставя лайк.** Нажмите **Ctrl+Shift+B** или звезду в пульте. В «Истории» есть поиск по последним 50 прослушиваниям и отдельный фильтр на 20 закладок. Они хранятся только до закрытия пульта. При добавлении 21-й закладки удаляется самая старая.

- **Зажмите Ctrl+Shift+Пробел** для разговора. «Рация» приглушит музыку только у вас. Отпустите — вернётся прежний уровень с учётом отключённого звука и постоянного приглушения. Доступ к микрофону не нужен.
- **Ctrl+Shift+I** показывает трек, время, громкость и число гостей в машинах или задержку связи с хостом. Названия и исполнителей можно скрыть в уведомлениях. При переходе в другое окно карточка исчезает.
- **Хост и одиночная игра:** во время воспроизведения нажмите на шкалу времени или потяните указатель. Когда шкала в фокусе, **← / →** перематывают на 10 секунд, **Home** возвращает к началу. У гостей шкала только показывает время. Перед перемоткой проверяются трек, альбом, длительность, роль, слушатели и срок действия команды. Другим машинам передаётся фактическая позиция плеера.
- Исправлены ложные нажатия после Alt+Tab, предупреждения о тишине при намеренном отключении звука и неожиданное копирование названия, когда повтор трека недоступен. Свои сочетания клавиш сохраняют приоритет. Протокол Steam DTR2 не менялся.

**Установка на каждом ПК:** Windows x64, Dirt Town 0.2.0 **`staging5`** (`d92831bb5c11`, сборка Steam `27700264`), .NET 8 Desktop x64 и WebView2. Закройте игру и пульт. Уберите старую пару в резервную папку вне игры. Сверьте архив с `SHA256SUMS.txt`, распакуйте в новую папку и положите **оба файла `WINMM.dll` и `DirtRadio.exe`** рядом с игрой. Чужие загрузчики не заменяйте. Команда `./Install.ps1 -VerifyOnly` сверяет оба файла с `RadioFiles.sha256` без установки. Установщик сначала проверяет обе копии и ставит загрузчик последним. Конвертация сохранений не нужна.

**Проверки:** нативные тесты посадки, Steam и запуска, сверка EXE `staging5`, интерфейс пульта, автономный WebView2, сквозной стенд «хост → эфир без звука у хоста → гость», установщик на временных копиях. Игра запускалась отдельно с Radio и вместе с Mod Economy, Character Skins и Fast Load. Игра и пульт штатно закрылись; Save-Guard подтвердил 40/40 файлов в каждом прогоне. **Не проверялись** вход в аккаунт, реальное воспроизведение в кабине и поездка на двух ПК. Это пробная версия для одиночной игры и закрытого кооператива. Каждому слушателю нужен собственный аккаунт с доступом к записи.

[Установка и клавиши](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/README.md#радио-dirt-town) · [Публичная сборка](https://github.com/druidqwerty/DirtTownRadio/actions) · [Исходники загрузчика](https://github.com/druidqwerty/DirtTownRadio/blob/v0.5.0-preview.1/native/forward.cpp) · [Проверка хэша на VirusTotal](https://www.virustotal.com/gui/home/search). Возможны эвристические предупреждения. Сверяйте происхождение и хэши, не отключайте защиту. Код создан с помощью ИИ, лицензии MinHook и WebView2 в комплекте.

© 2026 druidqwerty. Лицензия MIT.

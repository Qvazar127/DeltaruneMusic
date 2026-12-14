# DELTARUNE Fight Music Player

[English](#english) · [Русский](#русский) · Windows 10/11 x64

## English

DeltaruneMusic plays your own music during boss fights in **DELTARUNE Fight** on Roblox. Pick a song for Sans, for example, and you’ll still hear the birds during his opening dialogue. Your track kicks in after his first attack. When he offers mercy, the music pauses.

This is a fan project. **You’ll need your own audio files.** The player supports MP3, WAV, M4A, WMA and OGG Vorbis.

### Try it with one boss

1. Pick the **standalone** ZIP from [Releases](https://github.com/Qvazar127/DeltaruneMusic/releases) if you’re unsure which one to use. The smaller **compact** build needs the [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Extract the whole archive and run `DeltaruneMusic.exe`.
3. Under **Music**, pick a boss and click **Choose track**. Click **Preview** to check the volume.
4. Click **Start autoplay** or press **F6**, switch to Roblox and start the fight.

The boss list is where you assign songs. Once you’ve set them up, you can leave the player alone and pick your next fight in Roblox. All 24 built-in profiles come with recognition samples.

![The Music panel, capture settings and menu tracks in the English interface](docs/en.png)

### When does the music change?

- **Boss Rush and Knight Rush** use the tracks you picked for each boss. You can give Kaizo Side A and Side B different songs. A stage with no assigned track stays quiet.
- **Menu music** keeps playing while you browse fights or edit modifiers. Leave **Party** and **Shop** empty to keep the same song going. Give them their own tracks for a short crossfade.
- **Papyrus** pauses your track after the last blue bone and resumes it on your turn. Turn on **Disable track interruption** to play straight through.
- **Spamton NEO and Titan** each have two music slots. If you only fill the first one, the second phase uses that song too. Weird Route Spamton can also use your regular Spamton track.
- **Asriel** has four slots. If you want *Save the World* during the Lost Souls and *His Theme* after the final flash, put them in **Phase 2.5** and **Phase 3**. Empty Phase 2 and 3 slots fall back to 2.5, then 1. **Disable track interruption** keeps Phase 1 playing for the whole fight.

### Share a setup

**Save config** puts your boss profiles, track choices and custom samples into a single `.deltacfg` file. Leave **Include audio files** checked if you’re moving your music to another PC. Uncheck it to share just the profiles and samples.

**Load config** also opens older `.deltaruneconfig` files. If the config has no audio, the player keeps your local songs for matching profiles. It backs up your previous settings before importing.

### Add a boss

Choose **Add a custom boss or enemy** in the music list. Name the boss, add any phases and pick the tracks. When you save, **Custom recognition samples** opens.

Select an event, then press **Ctrl+F7** in Roblox or use **Add sample** to open a screenshot. Select a small area you can easily recognize.

| Event | What to select |
| --- | --- |
| Boss selection | The full name on the fight card |
| Start of each phase | A distinctive sprite or line that appears when the song should start |
| End of the fight | The boss name on the results screen |

The standard DELTARUNE **GAME OVER** screen is already covered. If a fight looks different, you can add more samples for the same event. Use **My samples** to review or remove them.

### If something sounds off

**No music?** Open **Tools** to see which boss and phase the player detected. Check **Storage** for missing files, especially if you’ve moved a song. If F6 is busy, check the shortcut shown in **Settings**. Click it to change it.

**Yellow border around Roblox?** Choose **Settings → Capture → Monitor (DXGI)**. Keep the game on one monitor and move any windows covering it. If you prefer to capture only the game window, choose **Roblox only (WGC)**.

**Missed a quick transition?** Start with **Balanced**. Try **Fast** for more frequent checks, or **Economy** to reduce CPU use. **Checks/s** counts frames the player analyzed. Roblox has its own FPS counter.

<details>
<summary>How capture works, what gets saved and how to check for updates</summary>

**Auto** uses DXGI on Windows 10 and WGC on Windows 11. If WGC can’t start, Auto can switch to DXGI. Choosing WGC explicitly keeps capture limited to the Roblox window. Windows 11 may ask for permission to hide the border. If permission is denied, capture still works with the border visible.

DXGI captures the monitor containing Roblox. The player reads small regions inside the game window to identify the fight. On supported systems it asks Windows to exclude **Tools** from capture, so the panel may also disappear from recordings. If exclusion fails, move the panel away from the game.

**Tools → Mini** and **Always on top** let you follow a fight. **Polls/s** counts requests for frames. **P95** shows how long 95% of frame checks took, excluding the wait for a frame and audio startup. [Check rates by event](docs/trigger-rates.md) and the [searchable table](docs/trigger-rates.html) are in Russian.

Settings, imported music, the OGG cache and error logs live in `%LOCALAPPDATA%\DeltaruneMusic`. The player reads the local Roblox log to detect when you leave the game. It doesn’t upload frames or diagnostic reports. If you share a report, check it for filenames and custom boss names first.

The player caches the first eight seconds of assigned OGG tracks. Above 256 MiB it removes the oldest unused entries first. Songs still assigned to a profile keep their cache. A config can contain up to 4 GiB of unpacked audio and 32 MiB of settings. Leave enough free space to unpack the tracks.

**Tools → Updates → Check now** looks for the latest public release on GitHub. You can turn off **Check at startup**. If a newer version is available, you’ll see up to four changes and a link to the release. You choose when to download it.

</details>

<details>
<summary>Build from source</summary>

Install the .NET 8 SDK on Windows. Open PowerShell in the folder containing `DeltaruneMusic.csproj` and run the command for the build you want. The first build downloads dependencies from NuGet.

```powershell
# Compact
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained false -o artifacts/compact

# Standalone
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained true -o artifacts/standalone
```

Include the [NAudio](NAudio-LICENSE.txt) and [NVorbis](NVorbis-LICENSE.txt) licenses when distributing a build. The updater reads the GitHub **tag** (for example, `v1.1`). The release title can be anything. [Release guide and changelog template in Russian](RELEASING.md).

</details>

---

## Русский

DeltaruneMusic включает твою музыку в боях в **DELTARUNE Fight** на Roblox. Например, если назначить Сансу «Мегалованию», в начале боя по-прежнему будет слышно птиц. Трек заиграет после первой атаки, а когда Санс предложит пощаду, плеер поставит музыку на паузу.

Это фанатский проект. **Музыки в архиве нет.** Подойдут твои файлы в форматах MP3, WAV, M4A, WMA и OGG Vorbis.

### Попробуй на одном боссе

1. Если сомневаешься, какой архив скачать из [Releases](https://github.com/Qvazar127/DeltaruneMusic/releases), бери **standalone**. В нём уже есть всё для запуска. Архив **compact** меньше, но для него понадобится [.NET 8 Desktop Runtime для Windows x64](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Распакуй архив целиком и запусти `DeltaruneMusic.exe`.
3. В разделе **Музыка** выбери босса и нажми **Выбрать трек**. Чтобы проверить громкость, нажми **Прослушать**.
4. Нажми **Включить автоплеер** или **F6**, переключись в Roblox и начни бой.

Список боссов в плеере нужен для настройки музыки. Когда назначишь треки, можешь выбирать бои прямо в игре. Для всех 24 встроенных профилей кадры уже подобраны.

![Главное окно плеера с выбором босса, трека и музыки меню](docs/ru.png)

### Когда меняется музыка

- **Boss Rush и Knight Rush** используют те же треки, что и отдельные бои. Для Кайзо A и B можно выбрать разные песни. Если у босса нет трека, его этап пройдёт в тишине.
- **Музыка меню** продолжает играть, пока ты выбираешь бой или меняешь модификаторы. Если хочешь слышать ту же песню в парти и магазине, оставь их пустыми. Если назначишь разные треки, плеер плавно переключится между ними.
- **Папирус** ставит музыку на паузу после последней синей кости. В начале твоего хода трек продолжается с того же места. Если хочешь слушать без паузы, отметь **Отключить прерывание трека**.
- У **Спамтона NEO и Титана** по два слота для музыки. Если заполнить только первый, во второй фазе заиграет тот же трек. Если у Спамтона на Weird Route нет своей музыки, плеер возьмёт трек обычного Спамтона.
- Для **Азриэля** поставь *Save the World* на **фазу 2.5**, а *His Theme* на **фазу 3**. Тогда во время спасения душ будет играть первая песня, а после финальной вспышки начнётся вторая. Если для фазы 2 или 3 трек не выбран, плеер возьмёт его из фазы 2.5, а если и там пусто, из фазы 1. Опция **Отключить прерывание трека** оставит музыку первой фазы до конца боя.

### Как поделиться настройками

Нажми **Сохранить конфиг**, чтобы собрать профили, кадры и музыку в один файл `.deltacfg`. Если переносишь всё на другой компьютер, оставь галочку **Сохранять аудиофайлы**. Если хочешь отправить другу только профили и кадры, сними её.

Кнопка **Загрузить конфиг** открывает и старые файлы `.deltaruneconfig`. Если в конфиге нет музыки, у совпадающих профилей останутся твои треки. Перед загрузкой плеер сохранит резервную копию прежних настроек.

### Как добавить своего босса

В списке боссов выбери **Добавить своего босса/врага**. Введи имя, добавь фазы и назначь музыку. После сохранения откроется **Ручная настройка кадров**.

Выбери событие и нажми **Ctrl+F7** в Roblox в нужный момент. Если у тебя уже есть скриншот, нажми **Добавить кадр**. На снимке выдели небольшой фрагмент, по которому плеер узнает событие.

| Событие | Что выделить |
| --- | --- |
| Выбор босса | Полное имя на карточке боя |
| Начало каждой фазы | Самого босса или характерную реплику в тот момент, когда должна заиграть музыка |
| Конец боя | Имя босса на экране результатов |

Обычный экран **GAME OVER** из DELTARUNE уже добавлен. Если у босса он другой, добавь свой вариант. У одного события может быть несколько образцов. Посмотреть и удалить их можно в разделе **Мои кадры**.

### Если что-то пошло не так

**Музыки нет?** Открой **Диагностику** и посмотри, какого босса и какую фазу видит плеер. Если переносил музыку в другую папку, загляни в **Хранилище**. Там видно, какие файлы плеер не нашёл. Если F6 не срабатывает, проверь клавишу в **Настройках**. Нажми на неё, чтобы назначить другую.

**Вокруг Roblox жёлтая рамка?** Выбери **Настройки → Захват → Монитор (DXGI)**. Держи игру на одном мониторе и не перекрывай её другими окнами. Если хочешь захватывать только окно игры, выбери **Только Roblox (WGC)**.

**Плеер пропустил смену фазы?** Начни с режима **Баланс**. В режиме **Быстрый** плеер чаще проверяет кадры, а в режиме **Эконом** меньше нагружает процессор. Показатель **Кадров/с** в диагностике относится к работе плеера. У Roblox свой счётчик FPS.

<details>
<summary>Захват, диагностика, хранение файлов и обновления</summary>

В режиме **Авто** плеер использует DXGI на Windows 10 и WGC на Windows 11. Если WGC не удаётся запустить, плеер может перейти на DXGI. Если вручную выбрать WGC, захват останется в пределах окна Roblox. Windows 11 может спросить разрешение скрыть рамку. При отказе захват продолжит работать с рамкой.

DXGI получает изображение монитора, на котором открыт Roblox. Для распознавания плеер считывает небольшие участки в пределах игры. Если Windows поддерживает исключение окон из захвата, плеер просит её скрыть **Диагностику**. Поэтому панель иногда не видна и на видеозаписях. Если исключить её не удалось, сдвинь панель за пределы игры.

Чтобы следить за распознаванием во время боя, включи **Поверх окон** и нажми **Мини**. **Опрос/с** показывает, сколько раз плеер запросил кадр. **P95** показывает время, за которое успели завершиться 95% проверок. Ожидание кадра и запуск звука сюда не входят. Подробнее в [таблице частот](docs/trigger-rates.md) и [таблице с поиском](docs/trigger-rates.html).

![Окно диагностики с показателями распознавания и настройками хранилища](docs/tools.png)

Настройки, импортированная музыка, кэш OGG и журнал ошибок хранятся в `%LOCALAPPDATA%\DeltaruneMusic`. По локальному журналу Roblox плеер узнаёт, когда ты выходишь из игры. Кадры и отчёты он никуда не отправляет. Если собираешься поделиться отчётом, сначала проверь, какие имена файлов и названия профилей в нём видны.

Чтобы музыка быстрее начиналась, плеер сохраняет в кэш первые восемь секунд назначенных OGG. Когда кэш превышает 256 МиБ, плеер удаляет самые старые записи из тех, которыми ты уже не пользуешься. Кэш назначенных треков остаётся. В одном конфиге может быть до 4 ГиБ распакованной музыки и до 32 МиБ настроек. Перед импортом проверь, хватит ли места для распаковки.

Чтобы проверить обновления вручную, открой **Диагностика → Обновления → Проверить сейчас**. Там же можно отключить проверку при запуске. Если на GitHub вышла новая публичная версия, плеер покажет до четырёх изменений и ссылку на релиз. Ты сам решаешь, когда его скачать.

</details>

<details>
<summary>Сборка из исходников</summary>

Установи .NET 8 SDK для Windows. Открой PowerShell в папке с `DeltaruneMusic.csproj` и выполни одну из команд. При первой сборке понадобится доступ к NuGet.

```powershell
# Компактная версия
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained false -o artifacts/compact

# Автономная версия
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained true -o artifacts/standalone
```

К сборке для распространения приложи лицензии [NAudio](NAudio-LICENSE.txt) и [NVorbis](NVorbis-LICENSE.txt). Плеер берёт номер версии из **тега** на GitHub, например `v1.1`. Заголовок релиза можно написать как угодно. [Как выпустить обновление и заполнить список изменений](RELEASING.md).

</details>

[↑ English](#english)

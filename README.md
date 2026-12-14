# DELTARUNE Fight Music Player

[English](#english) · [Русский](#русский) · Windows 10/11 x64

## English

DeltaruneMusic plays your own music during fights in **DELTARUNE Fight** on Roblox. The player keeps your music in sync with what's happening in the fight. For example, if you assign MEGALOVANIA to Sans, you'll still hear the birds at the start of the fight. The track kicks in after his first attack and pauses when he offers you mercy.

This is a fan project. **No music is included in the download.** You can use your own MP3, WAV, M4A, WMA and OGG Vorbis files.

### Installation

1. If you're unsure which ZIP to download from [Releases](https://github.com/Qvazar127/DeltaruneMusic/releases), go with **standalone**. It comes with everything you need to run the app. The **compact** version is smaller but requires the [.NET 8 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Extract the entire archive and run `DeltaruneMusic.exe`.
3. Under **Music**, pick a boss and click **Choose track**. Click **Preview** to check the volume.
4. Click **Start autoplay** or press **F6**, switch to Roblox and start a fight.

The boss list in the player is just for setting up your music. Once you've assigned your tracks, you can pick fights directly in the game. All 24 built-in profiles already have their recognition samples set up.

![Main window with boss selection, track settings and menu music](docs/en.png)

### Verify a download

For releases built by [Build & Release](.github/workflows/release.yml), download the ZIP and `SHA256-v1.0.txt` from the same release. In PowerShell, run the first command and compare the hash with the line for your ZIP. The second command uses [GitHub CLI](https://cli.github.com/) to verify the signed build provenance. Change the filename for Compact or a different version.

```powershell
Get-FileHash .\DeltaruneMusic-v1.0-standalone.zip -Algorithm SHA256
gh attestation verify .\DeltaruneMusic-v1.0-standalone.zip --repo Qvazar127/DeltaruneMusic --signer-workflow Qvazar127/DeltaruneMusic/.github/workflows/release.yml
```

To check a specific commit, append `--source-digest` followed by its full commit SHA. These checks cover the downloadable player ZIPs. GitHub generates the source archives separately.

### Sharing your setup

Click **Save config** to pack your profiles, recognition samples and music into a single `.deltacfg` file. If you're moving everything to another PC, leave **Include audio files** checked. If you just want to share your profiles and samples with a friend, uncheck it.

Click **Load config** to import a config file. If it doesn't contain any music, profiles with matching names will keep their existing tracks. The player automatically backs up your current settings before importing.

### Adding a custom boss

Select **Add a custom boss or enemy** from the boss list. Enter a name, add any phases and assign your music. Once you save, **Custom recognition samples** will open automatically.

Select an event and press **Ctrl+F7** in Roblox at the right moment. If you already have a screenshot, click **Add sample**. Select a small area of the screenshot that the player can use to recognize the event.

| Event | What to select |
| --- | --- |
| Boss selection | The full name on the fight card |
| Start of each phase | The boss itself or a distinctive line of dialogue that appears when the music should start |
| End of the fight | The boss name on the results screen |

The standard DELTARUNE **GAME OVER** screen is already included. If your boss has a different one, add your own. You can have multiple samples for the same event. Head over to **My samples** to view or delete them.

### Troubleshooting

**No music?** First, try turning autoplay off and back on or restarting the fight. Sometimes the player can miss a scene. If that doesn't help, open **Tools** and check which boss and phase the player has detected. If you've moved your music to another folder, check **Tools → Storage** to see which files the player couldn't find. If F6 doesn't work, check your hotkey in **Settings**. Click it to assign a different one.

**Annoying yellow border around Roblox?** Go to **Settings → Capture → Monitor (DXGI)**.

<details>
<summary>Screen capture, diagnostics, file storage and updates</summary>

In **Auto** mode, the player uses DXGI on Windows 10 and WGC on Windows 11. DXGI captures the entire monitor, while WGC only captures the Roblox window. On Windows 10, WGC shows a yellow border around the game, which is why DXGI is the default. If WGC fails to start, the player can fall back to DXGI. Windows 11 may ask for permission to hide the border. If you decline, capture will still work with the border visible.

DXGI captures the monitor Roblox is running on. The player only reads small areas within the game window for recognition. If your version of Windows supports excluding windows from capture, the player asks Windows to hide **Tools** from the capture. This also means the panel might not show up in screen recordings. If Windows can't exclude it, move the panel outside the game window.

To keep an eye on recognition during a fight, enable **Always on top** and click **Mini**. **Polls/s** shows how many times per second the player requested a frame. **P95** shows how long it took to complete 95% of frame checks. This excludes time spent waiting for a frame or starting audio playback. For more details, see the [trigger frequency table](docs/trigger-rates.md) (in Russian).

![Tools window showing recognition stats and storage settings](docs/tools.png)

Settings, imported music, the OGG cache and error logs are stored in `%LOCALAPPDATA%\DeltaruneMusic`. The player reads your local Roblox logs to detect when you leave the game. It doesn't upload screenshots or diagnostic reports. If you're planning to share a report, check which filenames and profile names are visible in it first.

To make music start faster, the player caches the first eight seconds of your assigned OGG tracks. Once the cache exceeds 256 MiB, the player removes the oldest unused entries first. Tracks that are still assigned to a profile keep their cache. A single config can contain up to 4 GiB of uncompressed audio and 32 MiB of settings. Make sure you have enough free space before importing.

To check for updates manually, go to **Tools → Updates → Check now**. You can also disable automatic update checks at startup from there.

</details>

<details>
<summary>Building from source</summary>

Install the .NET 8 SDK for Windows. Open PowerShell in the folder containing `DeltaruneMusic.csproj` and run one of the following commands. You'll need access to NuGet for the first build.

```powershell
# Compact
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained false -o artifacts/compact

# Standalone
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained true -o artifacts/standalone
```

Include the [NAudio](NAudio-LICENSE.txt) and [NVorbis](NVorbis-LICENSE.txt) licenses when distributing a build. The player reads the version number from the GitHub **tag**, for example `v1.1`. You can name the release whatever you want. [How to publish an update and write a changelog](RELEASING.md) (in Russian).

</details>

---

## Русский

DeltaruneMusic включает твою музыку в боях в **DELTARUNE Fight** на Roblox. Плеер синхронизируется с состоянием боя. Например, если назначить Сансу «Мегалованию», в начале боя по-прежнему будет слышно птиц. Трек заиграет после первой атаки, а когда Санс предложит пощаду, плеер поставит музыку на паузу.

Это фанатский проект. **Музыки в архиве нет.** Подойдут твои файлы в форматах MP3, WAV, M4A, WMA и OGG Vorbis.

### Как установить

1. Если сомневаешься, какой архив скачать из [Releases](https://github.com/Qvazar127/DeltaruneMusic/releases), бери **standalone**. В нём уже есть всё для запуска. Архив **compact** меньше, но для него понадобится [.NET 8 Desktop Runtime для Windows x64](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Распакуй архив целиком и запусти `DeltaruneMusic.exe`.
3. В разделе **Музыка** выбери босса и нажми **Выбрать трек**. Чтобы проверить громкость, нажми **Прослушать**.
4. Нажми **Включить автоплеер** или **F6**, переключись в Roblox и начни бой.

Список боссов в плеере нужен для настройки музыки. Когда назначишь треки, можешь выбирать бои прямо в игре. Для всех 24 встроенных профилей кадры уже подобраны.

![Главное окно плеера с выбором босса, трека и музыки меню](docs/ru.png)

### Как проверить скачанный архив

Для версий, собранных через [Build & Release](.github/workflows/release.yml), скачай ZIP и `SHA256-v1.0.txt` из одного релиза. Выполни первую команду в PowerShell и сравни результат со строкой для своего архива. Вторая команда проверит подписанное подтверждение происхождения сборки через [GitHub CLI](https://cli.github.com/). Для Compact или другой версии подставь нужное имя файла.

```powershell
Get-FileHash .\DeltaruneMusic-v1.0-standalone.zip -Algorithm SHA256
gh attestation verify .\DeltaruneMusic-v1.0-standalone.zip --repo Qvazar127/DeltaruneMusic --signer-workflow Qvazar127/DeltaruneMusic/.github/workflows/release.yml
```

Для проверки конкретного коммита добавь в конец второй команды `--source-digest` и полный SHA коммита. Проверка относится к архивам плеера. Архивы исходников GitHub создаёт отдельно.

### Как поделиться настройками

Нажми **Сохранить конфиг**, чтобы упаковать профили, кадры и музыку в один файл .deltacfg. Если переносишь всё на другой компьютер, не снимай галочку Сохранять аудиофайлы. Если хочешь отправить другу только профили и кадры — сними её.

Кнопка Загрузить конфиг импортирует выбранный файл. Если в конфиге нет музыки, у твоих профилей с тем же названием останутся прежние треки. Перед загрузкой плеер автоматически сделает резервную копию текущих настроек.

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

**Музыки нет?** Сначала попробуй просто выключить и снова включить плеер или перезайти в бой — иногда он может не подхватить сцену с первого раза. Если не помогло, открой Диагностику и посмотри, какого босса и какую фазу видит программа. Если переносил музыку в другую папку, загляни в **Диагностика → Хранилище**. Там видно, какие файлы плеер не нашёл. Если F6 не срабатывает, проверь клавишу в **Настройках**. Нажми на неё, чтобы назначить другую.

**Вокруг Roblox бесячая жёлтая рамка?** Выбери **Настройки → Захват → Монитор (DXGI)** 


<details>
<summary>Захват, диагностика, хранение файлов и обновления</summary>

В режиме **Авто** плеер использует DXGI на Windows 10 и WGC на Windows 11. DXGI захватывает весь монитор а WGC только роблокс, на виндовс 10 WGC работает с желтой рамкой , поэтому по умолчанию стоит DXGI. Если WGC не удаётся запустить, плеер может перейти на DXGI. Windows 11 может спросить разрешение скрыть рамку. При отказе захват продолжит работать с рамкой.

DXGI получает изображение монитора, на котором открыт Roblox. Для распознавания плеер считывает небольшие участки в пределах игры. Если Windows поддерживает исключение окон из захвата, плеер просит её скрыть **Диагностику**. Поэтому панель иногда не видна и на видеозаписях. Если исключить её не удалось, сдвинь панель за пределы игры.

Чтобы следить за распознаванием во время боя, включи **Поверх окон** и нажми **Мини**. **Опрос/с** показывает, сколько раз плеер запросил кадр. **P95** показывает время, за которое успели завершиться 95% проверок. Ожидание кадра и запуск звука сюда не входят. Подробнее в [таблице частот](docs/trigger-rates.md)

![Окно диагностики с показателями распознавания и настройками хранилища](docs/tools.png)

Настройки, импортированная музыка, кэш OGG и журнал ошибок хранятся в `%LOCALAPPDATA%\DeltaruneMusic`. По локальному журналу Roblox плеер узнаёт, когда ты выходишь из игры. Кадры и отчёты он никуда не отправляет. Если собираешься поделиться отчётом, сначала проверь, какие имена файлов и названия профилей в нём видны.

Чтобы музыка быстрее начиналась, плеер сохраняет в кэш первые восемь секунд назначенных OGG. Когда кэш превышает 256 МиБ, плеер удаляет самые старые записи из тех, которыми ты уже не пользуешься. Кэш назначенных треков остаётся. В одном конфиге может быть до 4 ГиБ распакованной музыки и до 32 МиБ настроек. Перед импортом проверь, хватит ли места для распаковки.

Чтобы проверить обновления вручную, открой **Диагностика → Обновления → Проверить сейчас**. Там же можно отключить проверку при запуске. 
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

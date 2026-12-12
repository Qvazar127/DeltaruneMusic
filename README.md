# DELTARUNE Fight Music Player

Automatic music player for DELTARUNE Fight on Roblox. Windows x64 · C# / WPF · English and Russian.

DeltaruneMusic 1.0 распознаёт босса и фазу боя по фрагментам экрана Roblox и воспроизводит локальные треки. Музыка в поставку не входит. Это независимый фанатский проект.

## Запуск

1. Выбери архив для Windows x64. Автономная версия включает среду выполнения. Для компактной версии нужна [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Распакуй архив полностью и запусти `DeltaruneMusic.exe`. Выбери босса и назначь трек либо загрузи свой конфиг.
3. Включи автоплеер и переключись в Roblox. По умолчанию F6 переключает автоплеер, Ctrl+F7 сохраняет образец в режиме настройки.

![Главное окно на русском языке](docs/ru.png)

## Сервис

Открой **Сервис**, чтобы включить сворачивание в трей, проверить доступность файлов, посмотреть размеры кэша и импортированной музыки или удалить неиспользуемый OGG-кэш. Вручную назначенные треки сохраняются. Повторный запуск возвращает уже открытое окно.

Диагностика обновляется только при открытой панели. Перед отправкой отчёта проверь название трека и пользовательских профилей. Во время импорта редактирование блокируется. Кнопка отмены показывает объём обработанной музыки в МиБ. Для временных файлов оставь место под все распакованные треки.

## Данные и сеть

Настройки, импортированная музыка, кэш и локальный журнал ошибок находятся в `%LOCALAPPDATA%\DeltaruneMusic`. Программа читает участки экрана и локальный журнал Roblox для определения выхода из игры. Кадры и диагностические отчёты автоматически не отправляются.

Проверка обновлений при запуске обращается к GitHub Releases по адресу `Qvazar127/DeltaruneMusic`. В **Сервисе** можно отключить её или проверить вручную. Для приватного репозитория и до первого публичного релиза анонимной проверки нет. Метки стабильных релизов должны выглядеть как `v1.0` или `v1.1.0`. Открытие страницы новой версии требует подтверждения. Программа не устанавливает обновления сама.

## Сборка из исходников

На Windows установи .NET 8 SDK и выполни в папке проекта одну из команд. Для первого восстановления зависимостей нужен доступ к NuGet.

```powershell
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained false -o artifacts/compact
dotnet publish DeltaruneMusic.csproj -c Release -r win-x64 --self-contained true -o artifacts/standalone
```

При распространении приложи [лицензию NAudio](NAudio-LICENSE.txt) и [лицензию NVorbis](NVorbis-LICENSE.txt). Эти документы относятся к зависимостям. Лицензия на сам проект пока не выбрана.

## Boss Rush, Knight Rush и OGG

В обоих рашах автоплеер использует треки обычных профилей боссов. Звук следующего этапа загружается заранее. Этап без назначенной музыки проходит в тишине.

В списке аудиофайлов можно выбрать моно- или стереотрек OGG Vorbis. Первые 8 секунд назначенных OGG готовятся в фоновом режиме и сохраняются в локальный кэш. Воспроизведение продолжается из исходного файла. При превышении 256 МиБ программа удаляет старые записи кэша от треков, которые больше не назначены. Кэш назначенных треков сохраняется.

## Производительность

Программа сравнивает пиксели группами и ускоряет сглаживание на процессорах с SSE4.1. На остальных процессорах автоматически используется совместимый алгоритм. При поиске арены и карточек программа заранее исключает боссов без назначенных треков. Преобразование кадров на процессорах с AVX2 обрабатывает больше пикселей за один шаг.

Захват быстрее переводит кадры в оттенки серого. Распознавание готовит образцы по мере использования и повторно использует результат уже проверенных участков. Подготовленные OGG начинают декодировать продолжение при воспроизведении кэша. Карточку Тенны автоплеер распознаёт и в уменьшенном окне, чтобы открыть трек к началу боя.

## Горячие клавиши и музыка меню

- F6 включает и выключает автоплеер. Чтобы назначить другое сочетание, нажми на текущую клавишу в блоке «Настройки».
- Ctrl+F7 снимает кадр Roblox для выбранного события, пока открыта ручная настройка. Сочетание для снимка можно изменить кнопкой рядом с «Мои кадры». Кадр с диска загружается через «Добавить кадр».
- В блоке «Музыка меню» выбери треки отдельно для главного меню и выбора боя, парти и магазина. При смене трека между меню, парти и магазином громкость старого трека плавно уменьшается, а нового увеличивается за 0,25 секунды. Если отдельный трек не выбран, трек меню продолжает играть с того же места. После выхода из боя карточка остаётся без музыки. При входе на карточку с экрана выбора музыка меню продолжает играть, в том числе в редакторе модификаторов. При входе в бой она затихает за полсекунды. Назначения сохраняются в конфиге.
- У Азриэля опция «Отключить прерывание трека» оставляет трек первой фазы до окончания боя.
- Для своего босса «Мои кадры» показывает сохранённые образцы выбранного события и позволяет удалить один кадр. Кнопка «Удалить» рядом с названием раздела удаляет профиль.

## Свой босс

1. В списке музыки выбери «Добавить своего босса/врага». Введи название и добавь столько фаз, сколько нужно. У каждой фазы может быть своё название и аудиофайл. Пустой слот использует трек первой фазы.
2. Сохрани профиль. Ручная настройка откроется автоматически. Выбирай события в списке, а подсказка под ним покажет, какой фрагмент нужно выделить.
3. Обязательные образцы — название на карточке выбора, первый кадр для старта каждой фазы и заголовок экрана результатов. Для каждого события можно добавить несколько вариантов.
4. Кадр GAME OVER из Deltarune уже встроен. Если экран поражения отличается, добавь свой кадр. Для каждой фазы можно настроить затухание на полсекунды.

Чтобы добавить образец, выбери событие и открой снимок Roblox с диска. Также можно нажать Ctrl+F7 в Roblox на нужном кадре. Для настройки уже созданного профиля выбери его и нажми «Изменить».

## Конфиги

Лимит музыки в распакованном виде составляет 4 ГиБ на конфиг, а лимит profiles.json — 32 МиБ. При загрузке проверяются расширения и заголовки MP3, WAV, WMA, M4A и OGG. Повторный импорт использует уже сохранённый файл с тем же именем и SHA-256. Временной папке при импорте нужно место для всей распакованной музыки. Файлы, импортированные старыми версиями, сохраняются.

Новые файлы имеют расширение `.deltacfg`. Загрузка поддерживает и прежнее `.deltaruneconfig`. Чтобы сохранить настройки, профили и образцы без музыки, сними галочку «Сохранять аудиофайлы». При импорте такого конфига программа оставляет локальные треки для совпавших профилей. Перед импортом записывается резервная копия прежних настроек.

## Рыцарь · Weird Route

Музыка останавливается при переходе к результатам. Снаряды, на мгновение перекрывающие шкалу TP, больше не вызывают остановку.

## Азриэль

Музыка фазы 2.5 продолжает играть во время сцен с потерянными душами и на вспышке после спасения шестой души. Трек фазы 3 подготавливается во время последнего перехода и запускается, когда белая вспышка полностью уходит. Последняя фаза использует назначение «Фаза 3».

## Папирус

Затухание начинается после ухода последних синих костей из узкой рамки атаки. На ходе игрока трек продолжается с места паузы. Опция «Отключить прерывание трека» даёт непрерывное воспроизведение.

## English

Extract the full Windows x64 archive and run `DeltaruneMusic.exe`. The compact build requires .NET 8 Desktop Runtime x64. The standalone package includes the runtime. Assign your own local tracks, enable autoplay and switch to Roblox. No music is bundled.

**Tools** shows recognition diagnostics, missing tracks and storage usage. It also controls minimize-to-tray and optional startup checks for public releases on GitHub. Checks do not install anything. No game frames or reports are uploaded automatically.

![English light theme](docs/en.png)

Profiles support up to 4 GiB of unpacked audio and 32 MiB of settings. Reimporting the same profile reuses files with identical names and SHA-256 hashes. Allow temporary space for all unpacked tracks.

Boss Rush and Knight Rush use tracks assigned to the individual bosses. Playback starts from a local eight-second PCM cache and continues from the original Ogg file. Above 256 MiB, the app removes the oldest unused entries and keeps entries for assigned tracks. Asriel's phase 3 starts when the final flash clears. Menu music continues while editing modifiers and fades over half a second when a fight begins. When opening or leaving Party or Shop, different tracks crossfade over 250 ms. Sections using the same file keep playing without interruption. Custom bosses recognize the standard Deltarune GAME OVER screen by default.

Choose **Add a custom boss or enemy** in the music list. Name the profile, configure its phases, and assign tracks. After saving, add the required card, phase-start, and results samples. The recognition pane explains where to capture each sample.

The **Include audio files** option controls whether a `.deltacfg` embeds media. Frames-only imports keep the local tracks for matching profiles. Older `.deltaruneconfig` files can still be opened.


Autoplay defaults to **F6** and can be rebound in Settings. Use **Ctrl+F7** to capture recognition samples, or click the shortcut next to **My samples** to rebind it. If a default shortcut is busy, the app tries alternates. The **Menu music** card assigns separate audio to the main menu and fight selection, Party, and Shop. Party and Shop use the menu track when their own track is unspecified. Asriel's interruption option keeps the phase 1 track playing through the fight.


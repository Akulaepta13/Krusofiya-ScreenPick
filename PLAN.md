# Krusofiya ScreenPick · Roadmap / План

## Сейчас

- [x] Добавить звук компьютера и микрофон в «Настройки → Запись видео». Синхронизировать выбор с панелью записи и сохранять его вместе с частотой кадров, курсором и папкой.
- [x] Проверить реальные записи с микрофоном, системным звуком и обоими источниками. Сравнить время кадров с записью без звука и проверить синхронизацию в ролике 10:02. [Замеры 1.1.5](docs/MEASUREMENTS.md#115--запись-со-звуком--26122026)
- [ ] Проверить два физических монитора с разным масштабом, включая монитор слева от основного. Пройти выбор монитора для видео, выделение через стык, поиск и Esc после смены фокуса. Имитированные экраны эти проверки дополняют.

## Дальше

- **Поиск под нагрузкой.** При повторении секундной задержки после Enter отдельно измерить появление окна и первый видимый результат. Для сравнения захватить ввод, прокрутку и закрытие. Проверку 4K включить при наличии дисплея или воспроизводимого сбоя.
- **Совместимость Windows.** Следующая серия на доступном оборудовании включает полноэкранную игру, HDR, высокий контраст и чистый профиль с Win+V. Сценарии холодного входа, долгой работы и первой прокрутки Google проверять при изменениях в соответствующей части приложения.
- **Поиск проекта.** Проверить индексацию сайта и репозитория по названию. Это задача сопровождения сайта.

## Отложено

- **«Скопировать и остаться».** Вернуться при запросах на несколько действий с одним кадром. Привычное копирование и выход уже работают.
- **Дальнейшее разделение захвата и WebView2.** Привязывать изменения к конкретному сбою или замеру. Запуск WebView2 уже вынесен в отдельный поток.
- **Доверенная подпись Windows.** Вернуться при доступном способе подписания и согласованном бюджете.
- **Обновление с 1.0.8 на 1.1.0 на ноутбуке.** Этот разовый маршрут больше не приоритетен. При выпуске проверяем обновление с предыдущего стабильного релиза в GitHub Actions и загрузку актуального пакета.

## История

<details>
<summary>Выполненные задачи по версиям</summary>

## 1.1.8

- [x] Обработать быстрое выделение сразу после Win + Shift + S, сгладить затухание волны и отделить показ миниатюры от основного окна.
- [x] Дать повторить неудавшееся копирование и сохранение. Защитить экспорт во время поиска данных для маскировки.
- [x] Предупреждать о потере источника звука при записи, сохранять дорожку при ошибке объединения с видео NVENC.

## 1.1.7

- [x] Уточнять спорные слова и границы выделения локально, сохранять выделенный диапазон для поиска и копирования.
- [x] Переводить экран по блокам, сохранять адреса и числовые показатели, показывать оригинал и полный текст на одной панели.
- [x] Снизить пиковый расход памяти при передаче кадра между процессами. [Замеры на 4К](docs/MEASUREMENTS.md)

## 1.1.6

- [x] Выпустить NVIDIA NVENC P4 как экспериментальную опцию. WGC захватывает до 90 кадров/с, звук привязан к началу захвата. Настройка по умолчанию выключена.
- [x] Закрыть серию замеров. Проверены весь экран и область на дороге с обоими источниками звука, затем один игровой проход с записью всего экрана и один без неё. Однокадровый буфер остаётся в стенде. [Результаты](docs/MEASUREMENTS.md#116--экспериментальный-nvidia-nvenc--26122026)

## 1.1.4

- [x] Добавить на панель видеозаписи кнопку «Весь экран», выбор монитора при нескольких дисплеях и предпросмотр экрана при наведении.
- [x] Добавить независимые переключатели звука компьютера (WASAPI loopback) и микрофона с сохранением выбора (по умолчанию оба выключены) и выводом H.264 + AAC 48 кГц в MP4 средствами Windows.
- [x] Исправить захват ручного выделения до последних столбца и строки монитора (1920 × 1080 вместо 1919 × 1079) без изменения математики скриншотов, OCR и Lens.
- [x] Исправить перевёрнутую по вертикали ориентацию кадра во встроенной записи Windows (`RecordWindows` / bottom-up DIB) с проверкой декодированных углов и краёв на 1920 × 1080 и 319 × 181.

## 1.1.3

- [x] Добавить в «Снимки» отключённый по умолчанию захват интерфейса ScreenPick при повторном вызове. Оставлять одну активную панель и освобождать место для выделения предыдущей.

## 1.1.2

- [x] Сохранить миниатюру и сеанс до завершения перетаскивания. Проверить повторный вызов Win + Shift + S после долгого переноса.
- [x] Исправить обрыв подсветки при смене окон. Добавить проверку первого кадра на одном и двух виртуальных экранах в сборку релиза.
- [x] Сравнить открытие после простоя и повторное открытие на сцене с дорогой под нагрузкой. [Результаты](docs/MEASUREMENTS.md)

## 1.1.1

- [x] Восстановить продолжение световой волны при запуске до первой раскладки окна.
- [x] Исправить смещение рамки после Esc и преждевременное появление страницы при раскрытии поиска.
- [x] Сравнить запуск WebView2 под нагрузкой. [Результаты](docs/MEASUREMENTS.md)
- [x] Вынести WebView2 в отдельный поток и повторить сравнение под нагрузкой. Медиана максимальной паузы WPF при наборе снизилась с 63,7 до 33,5 мс.
- [x] Проверить поиск на двух имитированных экранах, исправить выделение слов у стыка и размещение действий, проверять координаты записи.
- [x] Измерить запуск с чистыми профилями WebView2 и .NET, проверить задержку 30 клавиш через очередь Windows.
- [x] Подготовить код открытия поиска во время загрузки главной страницы. В четырёх запусках с чистыми профилями максимальный интервал WPF после Enter составил 36,7 мс.

## 1.1.0

- [x] Compact Setup for first install and upgrade / Отдельные экраны установки и обновления с фирменной шапкой, короткими подписями и необязательной загрузкой FFmpeg
- [x] Select across the virtual desktop with one toolbar and a light rim per display / Общая рамка выделения, одна панель и подсветка каждого экрана. Проверка на имитации двух дисплеев
- [x] Dismiss capture after a focus change / Закрыть захват по Esc при смене фокуса
- [x] Slide thumbnails from the selected edge and color the first right drag / Выезд миниатюры от края и цветная рамка при быстром выделении ПКМ
- [x] Record without a separate download / Записывать через Windows, если FFmpeg не найден. При первой установке предложить его отдельно
- [x] Preserve short ambiguous words in Cyrillic headings / Пропустить сомнительное короткое слово между кириллическими строками при переводе на русский

- [x] Preserve sidebar colors while checking for updates / Сохранить цвет списка разделов во время проверки обновлений
- [x] Resume in Updates after an in-app upgrade / После успешного обновления из приложения открыть настройки с номером установленной версии и кнопкой «Что нового»
- [x] Show project links below update settings / Разместить ссылки на Krusofiya VPN и Day by Day для Android в настройках, без баннеров и фоновых запросов
- [x] Separate browser startup from the live backdrop / Запускать прогрев с первой буквы и включать живой фон при открытии поиска
- [x] Cache the dimmed capture for selection / Повторно использовать затемнённый снимок при выделении
- [x] Measure input, drag and search transitions under simulated game load / Проверить ввод, выделение и переходы поиска [под нагрузкой Direct3D и CPU](docs/MEASUREMENTS.md)

## Discoverability / Поиск проекта

- [x] Pin the repository and update its metadata / Закрепить проект в профиле и обновить описание и темы на GitHub
- [x] Publish RU and EN pages with demos, a sitemap and release downloads / Опубликовать сайт на двух языках с демонстрациями, картой сайта и загрузками
- [x] Enable HTTPS and verify the release links in [Russian](https://screenpick.krusofiya.fun/) and [English](https://screenpick.krusofiya.fun/en/) / Включить HTTPS и проверить ссылки на релиз в обеих версиях сайта
- [x] Check signed-out GitHub search for `screenpick` and `user:Akulaepta13 screenpick` / Проверить поиск GitHub без авторизации

## 1.0.8

- [x] Open the tutorial first on the first two Settings visits / Первые два раза открывать настройки на вкладке «Первый запуск» в начале списка
- [x] Show a gear in the toolbar, lessons and preview / Показывать шестерёнку на панели, в уроках и в предпросмотре
- [x] Redesign Updates with status, actions and reminders / Переработать раздел «Обновления», выделить статус, кнопки и управление напоминаниями
- [x] Fade Settings and the toolbar together in 330 ms / Синхронизировать закрытие настроек и панели за 330 мс
- [x] Test upgrading from the published 1.0.7 installer in CI / Добавить в сборку проверку обновления с опубликованной версии 1.0.7

## 1.0.7

- [x] Release the overlay before opening links or running Setup / Убирать оверлей перед открытием ссылок и запуском установщика
- [x] Wait for Setup after closing Settings / Дожидаться ответа установщика после закрытия настроек
- [x] Show the version in the sidebar and allow restoring reminders / Показывать номер версии в боковой панели и возвращать скрытые напоминания
- [x] Retire the tutorial after two visits / Убирать раздел обучения после двух открытий настроек
- [x] Hide section links until direct hover or keyboard focus / Показывать ссылки при наведении на сам знак или фокусе с клавиатуры

## 1.0.6

- [x] Capture the desktop directly on PrtSc / Снимать весь рабочий стол без панели по PrtSc
- [x] Link to sections and individual demos / Прямые ссылки на разделы сайта и отдельные уроки
- [x] Preserve paragraphs and check ambiguous glyphs locally / Объединять строки абзаца и сверять похожие буквы при копировании
- [x] Translate related lines together and protect technical labels / Переводить абзацы целиком и сохранять технические обозначения

## 1.0.5

- [x] Move the project to Krusofiya-ScreenPick and keep the legacy update channel / Перенос репозитория с сохранением канала обновлений для 1.0.4
- [x] Fetch releases by repository and asset ID / Проверка версии и загрузка установщика по числовым идентификаторам GitHub
- [x] Test the 1.0.4 download and upgrade to 1.0.5 / Проверить загрузку обновления из 1.0.4 и установку 1.0.5 поверх 1.0.4

## 1.0.4

- [x] Register the downloaded installer on an STA worker / Регистрация установщика в Windows в выделенном потоке STA
- [x] Exercise the real download from an MTA caller / Проверка загрузки из фонового потока через `UpdatesTest --download`

## 1.0.3

- [x] Focus search when opening from a text field / Фокус поиска при вызове Win+Shift+S из поля ввода
- [x] Test typing during startup and returning to the draft with Esc / Проверка ввода во время запуска и возврата в черновик по Esc (`SearchFocusTest`)

## 1.0.2

- [x] Daily release check with opt-out and a settings indicator / Ежедневная проверка GitHub, выключатель и индикатор в настройках
- [x] Manual check, skip a version and install on request / Ручная проверка, пропуск версии и установка по нажатию
- [x] Verify package and wait for Setup before exiting, with recording and editing guards / Проверка пакета, ожидание готовности установщика и защита текущей работы

## 1.0.1

- [x] Redesigned light and dark lessons, progress and keyboard replay / Обновлённые светлая и тёмная темы обучения, индикатор прогресса и повтор с клавиатуры
- [x] Animated walkthroughs in both READMEs and a separate 1080p60 video / Анимации в обоих README и отдельное видео 1080p60
- [x] Seven animated lessons with replay and offline practice / Семь уроков с анимациями, повтором и локальной тренировкой
- [x] One-click shortcuts and startup, optional Windows association / Клавиши и автозапуск одной кнопкой. Отдельное системное назначение MS-SCREENCLIP через параметры Windows
- [x] Keep the first frame through window activation / Сохранение первого кадра до отрисовки активного окна

## 1.0

- [x] Krusofiya ScreenPick with continued access to the CircleSnip profile / Новое имя и совместимость с профилем CircleSnip
- [x] Per-user installer, Start menu settings and removal / Установщик на текущего пользователя, настройки в «Пуске» и удаление
- [x] Offline practice scene, trial and login startup / Учебный кадр без сети, пробный режим и автозапуск
- [x] Persistent offline option and native video capture / Постоянный режим без Google и запись средствами Windows
- [x] Smaller bilingual README and separate demos / Короткие README на двух языках, демо на отдельной странице

## Alpha 7

- [x] Screen and region capture, thumbnail, editor and brush blur / Снимки, миниатюра, редактор и размытие кистью
- [x] Local Windows OCR, QR decoding and keyboard selection / Локальные OCR и QR, выделение с клавиатуры
- [x] Google Search, Lens and screen translation / Поиск, Google Объектив и перевод экрана
- [x] Local-only session and per-app exclusions / Локальный режим и исключения для приложений
- [x] Silent H.264 recording with external FFmpeg / Запись H.264 без звука через внешний FFmpeg
- [x] Animated toolbar and edge, configurable shortcuts and optional startup / Анимации панели и кромки, настраиваемые клавиши и автозапуск
- [x] [Measurements / Замеры](docs/ALPHA7.md) · [MIT](LICENSE) · [Brand / Бренд](BRAND.md)

</details>

## Проверка и обратная связь

Замеры Direct3D проводились на синтетической сцене с одним физическим экраном. Условия и результаты описаны в [замерах](docs/MEASUREMENTS.md). Доступность захвата и сообщение об ошибке при отказе тоже входят в проверку совместимости.

If you report an issue, include the Windows version, scaling, display refresh rate and steps to reproduce. Remove personal details from screenshots and recordings.

В сообщении об ошибке укажи версию Windows, масштаб, частоту экрана и шаги воспроизведения. Удали личные данные со скриншотов и записей.

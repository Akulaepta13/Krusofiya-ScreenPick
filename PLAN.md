# Krusofiya ScreenPick · Roadmap / План

## 1.1.4

- [x] Добавить на панель видеозаписи кнопку «Весь экран», выбор монитора при нескольких дисплеях и предпросмотр экрана при наведении.
- [x] Добавить независимые переключатели звука компьютера (WASAPI loopback) и микрофона с сохранением выбора (по умолчанию оба выключены) и выводом H.264 + AAC 48 кГц в MP4 средствами Windows.
- [x] Исправить захват ручного выделения до последних столбца и строки монитора (1920 × 1080 вместо 1919 × 1079) без изменения математики скриншотов, OCR и Lens.
- [x] Исправить перевёрнутую по вертикали ориентацию кадра во встроенной записи Windows (`RecordWindows` / bottom-up DIB) с проверкой декодированных углов и краёв на 1920 × 1080 и 319 × 181.
- [ ] Проверить запись с реального микрофона и переключатель мониторов на физической многомониторной системе.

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
- [ ] Выяснить, почему показ содержимого иногда начинается лишь через секунду после Enter, хотя анимация окна уже закончилась.
- [ ] Проверить на двух физических мониторах с разным масштабом захват, поиск и Esc после перехода на другой монитор.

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
- [ ] Verify the published upgrade on a real installation / После выпуска пройти весь путь обновления из 1.0.8 на установленной копии
- [x] Measure input, drag and search transitions under simulated game load / Проверить ввод, выделение и переходы поиска [под нагрузкой Direct3D и CPU](docs/MEASUREMENTS.md)

## Experiments to evaluate / Предложения для проверки

- [ ] Compare first input, search and return on 1080p and 4K / Проверить яркость и задержки при вводе, открытии и закрытии поиска, оценить память после 30 циклов на 1080p и 4K
- [ ] Try a second action on the same frame / Проверить команду «Скопировать и остаться» для субтитров и поиска предмета в том же кадре. Сохранить обычные Ctrl+C и Esc
- [ ] Isolate frame lifetime from browser lifetime / Отделить управление кадром и OCR от WebView2. Проверять, что отменённый поиск и результат OCR от старого снимка не меняют новый кадр

## Discoverability / Поиск проекта

- [x] Pin the repository and update its metadata / Закрепить проект в профиле и обновить описание и темы на GitHub
- [x] Publish RU and EN pages with demos, a sitemap and release downloads / Опубликовать сайт на двух языках с демонстрациями, картой сайта и загрузками
- [x] Enable HTTPS and verify the release links in [Russian](https://screenpick.krusofiya.fun/) and [English](https://screenpick.krusofiya.fun/en/) / Включить HTTPS и проверить ссылки на релиз в обеих версиях сайта
- [x] Check signed-out GitHub search for `screenpick` and `user:Akulaepta13 screenpick` / Проверить поиск GitHub без авторизации
- [ ] Confirm indexing in Google / Проверить появление сайта и репозитория в Google по запросу `"Krusofiya ScreenPick"`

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
- [ ] Trusted Windows code signing / Доверенная подпись Windows

## Alpha 7

- [x] Screen and region capture, thumbnail, editor and brush blur / Снимки, миниатюра, редактор и размытие кистью
- [x] Local Windows OCR, QR decoding and keyboard selection / Локальные OCR и QR, выделение с клавиатуры
- [x] Google Search, Lens and screen translation / Поиск, Google Объектив и перевод экрана
- [x] Local-only session and per-app exclusions / Локальный режим и исключения для приложений
- [x] Silent H.264 recording with external FFmpeg / Запись H.264 без звука через внешний FFmpeg
- [x] Animated toolbar and edge, configurable shortcuts and optional startup / Анимации панели и кромки, настраиваемые клавиши и автозапуск
- [x] [Measurements / Замеры](docs/ALPHA7.md) · [MIT](LICENSE) · [Brand / Бренд](BRAND.md)

## Still to test / Осталось проверить

These are open test cases. The Direct3D load tests used a synthetic scene on one display.

Тесты Direct3D проводились на синтетической сцене с одним монитором. Следующие сценарии пока остаются открытыми.

- [ ] Confirm on more hardware / Повторить проверку первого кадра на других ПК. 23.12.2026 на одном экране 1920×1080, 125% контрольные пиксели показали вспышку при первой попытке до отключения системного перехода окна. После изменения в пяти холодных вызовах без нагрузки и одном с Direct3D вспышек не обнаружено. Нагрузочная серия прервана при 87 °C. Проверка через `Startup.exe <label> <path-to-exe> handoff idle 5` в интерактивном сеансе с запущенной утилитой.
- [ ] Test separate physical displays, mixed DPI and a negative origin / Проверить на реальных мониторах кромку, стык, Esc, разные масштабы и отрицательные координаты
- [ ] HDR, multiple screens and clear errors on unavailable capture / HDR, несколько экранов и сообщение при недоступном захвате
- [ ] Clipboard history in a fresh profile / Поведение Win+V в чистом профиле
- [ ] Fullscreen gameplay including focus return after Esc / Полноэкранная игра и возврат фокуса после Esc
- [ ] Keyboard navigation with Windows high contrast enabled / Навигация с клавиатуры при высокой контрастности Windows
- [ ] First Google scroll across result types and refresh rates / Первая прокрутка разных выдач при разных частотах дисплея
- [ ] Cold sign-in and long sessions on real hardware / Холодный вход в Windows и длительная работа на разных ПК

If you report an issue, include the Windows version, scaling, display refresh rate and steps to reproduce. Remove personal details from screenshots and recordings.

В сообщении об ошибке укажи версию Windows, масштаб, частоту экрана и шаги воспроизведения. Удали личные данные со скриншотов и записей.

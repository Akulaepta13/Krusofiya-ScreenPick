# Krusofiya ScreenPick

Сними момент из игры, скопируй субтитры или найди предмет из видео прямо поверх плеера.

**[↓ Установить для Windows x64](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.0.6/Krusofiya-ScreenPick-1.0.6-x64-Setup.exe)**　·　[Без установки · ZIP](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.0.6/Krusofiya-ScreenPick-1.0.6-x64-Portable.zip)　·　[Сайт](https://screenpick.krusofiya.fun/)　·　[Что нового в 1.0.6](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/tag/v1.0.6)　·　[English](README.md)

[![Win + Shift + S открывает панель ScreenPick. По краям экрана пробегают цветные волны](docs/media/edge.webp)](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.0.6/ScreenPick.mp4)

**[Смотреть все семь уроков · 1080p60 · 39 с](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.0.6/ScreenPick.mp4)**　·　[Поиск, перевод и запись видео](docs/DEMO.md)

## Первый снимок

1. Запусти **Setup** и нажми **Установить**. Права администратора не нужны.
2. Попробуй жесты на учебном фото. Нажми **Использовать ScreenPick по умолчанию**, чтобы включить клавиши «Ножниц» и запуск при входе в Windows.
3. Нажми **PrtSc** для снимка всего рабочего стола или **Win + Shift + S** для выбора области. Вставь снимок через **Ctrl + V**.

| Снимок и миниатюра | Стрелка и размытие |
| --- | --- |
| ![Выделенная вершина превращается в миниатюру](docs/media/capture.webp) | ![Стрелка указывает на вершину, кисть размывает надпись](docs/media/edit.webp) |
| Щёлкни по миниатюре, чтобы открыть редактор. | Зажми **Shift** при выделении, чтобы сразу перейти к правкам. |
| **Текст из кадра** | **Поиск по картинке** |
| ![Выделение и копирование слов Northern lights](docs/media/copy.webp) | ![Учебный пример выделения горы для Lens](docs/media/lens.webp) |
| Начни правой кнопкой на слове. Для текста есть и **Win + Shift + T**. | Начни правой кнопкой на фоне. Когда отпустишь её, фрагмент уйдёт в **Google Lens**. |

В учебных примерах поиск имитируется. Чтобы и в работе отключить Google и перевод, отметь **Работать без Google** при первом запуске.

<details>
<summary>Обновление, системные ссылки и возврат к «Ножницам»</summary>

**В версиях до 1.0.4** заверши запись и сохрани правки, выбери **Пуск → Настройки ScreenPick → Выйти из ScreenPick**, затем запусти новый Setup.

**Если у тебя 1.0.4**, сначала установится 1.0.5. После перезапуска повтори проверку или закрой приложение и установи последнюю версию напрямую.

Установленная копия раз в сутки проверяет GitHub. Точка на значке настроек означает, что вышло обновление. Выбери **Обновить и перезапустить**, чтобы загрузить и установить его. Проверки можно отключить в разделе **Обновления**. Для переносной версии скачай новый ZIP.

Для запросов на снимок из других приложений после установки открой **Настройки ScreenPick → Клавиши → Выбрать в Windows** и укажи ScreenPick для `MS-SCREENCLIP`. Для работы горячих клавиш этот шаг можно пропустить.

Чтобы вернуть «Ножницы», отключи их сочетания в ScreenPick. Если менял обработчик `MS-SCREENCLIP`, верни «Ножницы» в параметрах Windows перед удалением.

</details>

Windows 10 (1809+) или 11 x64 · .NET Framework 4.8 · русский интерфейс. Для Google нужен WebView2, для записи MP4 без звука — [FFmpeg](GUIDE.ru.md#как-записать-сам-screenpick). Сборка без цифровой подписи. Windows может показать предупреждение. [SHA-256](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.0.6/SHA256SUMS.txt)

[Руководство](GUIDE.ru.md) · [Сборка](docs/BUILD.md) · [План](PLAN.md) · [Ошибки](https://github.com/Akulaepta13/Krusofiya-ScreenPick/issues) · [MIT](LICENSE) · [Бренд](BRAND.md)

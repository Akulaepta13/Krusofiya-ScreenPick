# Krusofiya ScreenPick

Capture a highlight, copy subtitles or look up an object without leaving the video.

**[↓ Install for Windows x64](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.3/Krusofiya-ScreenPick-1.2.3-x64-Setup.exe)**　·　[Portable ZIP](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.3/Krusofiya-ScreenPick-1.2.3-x64-Portable.zip)　·　[Website](https://screenpick.krusofiya.fun/en/)　·　[What’s new in 1.2.3](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/tag/v1.2.3)　·　[Русский](README.ru.md)

[![Win + Shift + S brings up ScreenPick as waves of light trace the screen edges](docs/media/edge.webp)](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.1.8/ScreenPick.mp4)

**[Seven lessons for 1.1.8 · 1080p60 · 39 s](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.1.8/ScreenPick.mp4)**　·　[Search, translation and screen recording](docs/DEMO.md)

## Your first screenshot

1. Run **Setup** and click **Install**. No admin rights needed. The app interface is in Russian.
2. Right-click the peak to try Google Lens or type a query and press Enter. Choose **Далее · Снимок** to continue or **К настройке** to review the settings. New profiles have shortcuts and startup at Windows sign-in preselected. Confirm with **Начать работу**.
3. Press **PrtSc** to capture the whole desktop or **Win + Shift + S** to select a region. Paste with **Ctrl + V**.

To select a region with **PrtSc**, open **Настройки → Клавиши**. Click the shortcut next to **Выделить область**, press **PrtSc** and choose **Поменять местами** to swap the two shortcuts.

Drag a new shape, arrow or caption to move it. Open **Слои** (Layers) to select an object or drag its six-dot handle to change the stacking order. Brush, highlighter and blur strokes stay fixed. Press **Ctrl + Z** to undo and **Ctrl + Shift + Z** to redo.

| Capture a region | Point and blur |
| --- | --- |
| ![A screenshot thumbnail slides in from the edge](docs/media/capture.webp) | ![An arrow points to the summit and a brush blurs the caption](docs/media/edit.webp) |
| Click the thumbnail to edit your screenshot. | Hold **Shift** as you drag to open the editor right away. |
| **Copy subtitles** | **Search by image** |
| ![Selecting and copying the words Northern lights](docs/media/copy.webp) | ![Practice selection of a mountain for Lens](docs/media/lens.webp) |
| Right-drag from a word or press **Win + Shift + T** to select text. | Right-drag from the background. Releasing the button sends the selection to **Google Lens**. |

The lessons simulate search results offline. To disable Google search and translation, check **Работать без Google** on first launch.

To translate between Russian and English offline, open **Настройки → Поиск и перевод → Русский ↔ Английский** and select **Скачать и включить**. The optional download is about 535 MB and takes about 600 MB on disk.

<details>
<summary>Updates, Windows defaults and restoring Snipping Tool</summary>

**On 1.0.4?** The old channel offers 1.0.5 as a bridge. To upgrade directly from any version before 1.0.7, save your edits, finish recording, open **ScreenPick Settings** from Start, select **Выйти из ScreenPick** and run the latest Setup.

Each time you open **Обновления** in Settings, ScreenPick checks GitHub for the latest stable version. Installed copies also support daily background checks. Choose **Обновить и перезапустить** to install. After the restart, Settings shows the installed version and **Что нового**. Turn off **Напоминать об этой версии** to mute just this release. From 1.0.7 onward, press **Ctrl + Q** in Settings to quit. Portable users can download the new ZIP.

To handle capture requests from other apps, open **ScreenPick Settings → Клавиши → Выбрать в Windows** after installation and choose ScreenPick for `MS-SCREENCLIP`. This is optional. The keyboard shortcuts work independently.

To go back to Snipping Tool, turn off **Использовать горячие клавиши** in **Клавиши** and clear any extra shortcut you set. If you changed the `MS-SCREENCLIP` handler, restore Snipping Tool in Windows Settings before uninstalling.

</details>

Windows 10 (1809+) or 11 x64 · .NET Framework 4.8 · Russian UI. Google needs WebView2. MP4 recording (with optional system audio or microphone, off by default) uses Windows, or [optional FFmpeg](GUIDE.ru.md#как-записать-сам-screenpick) for silent capture. The build is unsigned. Windows may show a warning. [SHA-256](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.3/SHA256SUMS.txt)

An experimental NVIDIA NVENC mode is available in Settings → Video recording. It is off by default and requires FFmpeg with WGC capture support.

[Guide in Russian](GUIDE.ru.md) · [Build & test](docs/BUILD.md) · [Roadmap](PLAN.md) · [Issues](https://github.com/Akulaepta13/Krusofiya-ScreenPick/issues) · [MIT](LICENSE) · [Brand terms](BRAND.md)

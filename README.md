# Krusofiya ScreenPick

Capture a highlight, copy subtitles or look up an object without leaving the video.

**[↓ Install for Windows x64](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.5/Krusofiya-ScreenPick-1.2.5-x64-Setup.exe)**　·　[Portable ZIP](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.5/Krusofiya-ScreenPick-1.2.5-x64-Portable.zip)　·　[Website](https://screenpick.krusofiya.fun/en/)　·　[What’s new in 1.2.5](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/tag/v1.2.5)　·　[Русский](README.ru.md)

[![Win + Shift + S brings up ScreenPick as waves of light trace the screen edges](https://screenpick.krusofiya.fun/media/en/edge.jpg)](https://screenpick.krusofiya.fun/media/en/ScreenPick.mp4)

**[Watch ScreenPick · 1080p60 · 14 s](https://screenpick.krusofiya.fun/media/en/ScreenPick.mp4)**　·　[Search, translation and screen recording](docs/DEMO.md)

## Your first screenshot

1. Run **Setup** and click **Install**. No admin rights needed. ScreenPick follows your Windows display language. It opens in Russian on Russian systems and in English elsewhere.
2. Right-click the peak to try Google Lens or type a query and press Enter. Choose **Next · Screenshot** to continue or **Set up** to review the settings. New profiles have shortcuts and startup at Windows sign-in preselected. Confirm with **Get started**.
3. Press **PrtSc** to capture the whole desktop or **Win + Shift + S** to select a region. Paste with **Ctrl + V**.

To select a region with **PrtSc**, open **Settings → Shortcuts**. Click the shortcut next to **Select an area**, press **PrtSc** and choose **Swap** to swap the two shortcuts.

Drag a new shape, arrow or caption to move it. Open **Layers** to select an object or drag its six-dot handle to change the stacking order. Brush, highlighter and blur strokes stay fixed. Press **Ctrl + Z** to undo and **Ctrl + Shift + Z** to redo.

| Capture a region | Annotate a screenshot |
| --- | --- |
| ![A screenshot thumbnail slides in from the edge](https://screenpick.krusofiya.fun/media/en/capture.jpg) | ![ScreenPick editor with an arrow over the mountain](https://screenpick.krusofiya.fun/media/en/edit.jpg) |
| Click the thumbnail to edit your screenshot. | Hold **Shift** as you drag to open the editor right away. |
| **Copy subtitles** | **Search by image** |
| ![Selecting and copying the words Northern lights](https://screenpick.krusofiya.fun/media/en/copy.jpg) | ![Search by image with Google Lens](https://screenpick.krusofiya.fun/media/en/lens.jpg) |
| Right-drag from a word or press **Win + Shift + T** to select text. | Right-drag from the background. Releasing the button sends the selection to **Google Lens**. |

The lessons simulate search results offline. To disable Google search and translation, check **Work without Google** on first launch.

**Translate screen** can translate several languages on the same screen into English or Russian. For online translation, ScreenPick sends Google all the text it recognizes on the display where you opened the toolbar. The image stays on your PC. Close sensitive windows first.

When you stop recording, drag the video thumbnail into a chat to attach the MP4, or click it to play the recording. The default folder is **Videos → ScreenPick**.

To translate between Russian and English offline, open **Settings → Search & translation → Russian ↔ English** and select **Download and enable**. The optional download is about 535 MB and takes about 600 MB on disk.

<details>
<summary>Updates, Windows defaults and restoring Snipping Tool</summary>

**On 1.0.4?** The old channel offers 1.0.5 as a bridge. To upgrade directly from any version before 1.0.7, save your edits, finish recording, open **ScreenPick Settings** from Start, select **Выйти из ScreenPick** and run the latest Setup.

Each time you open **Updates** in Settings, ScreenPick checks GitHub for the latest stable version. Installed copies also support daily background checks. Choose **Update and restart** to install. After the restart, Settings shows the installed version and **What's new**. Turn off **Remind me about this version** to mute just this release. From 1.0.7 onward, press **Ctrl + Q** in Settings to quit. Portable users can download the new ZIP.

To handle capture requests from other apps, open **ScreenPick Settings → Shortcuts → Choose in Windows** after installation and choose ScreenPick for `MS-SCREENCLIP`. This is optional. The keyboard shortcuts work independently.

To go back to Snipping Tool, turn off **Enable keyboard shortcuts** in **Shortcuts** and clear any extra shortcut you set. If you changed the `MS-SCREENCLIP` handler, restore Snipping Tool in Windows Settings before uninstalling.

</details>

Windows 10 (1809+) or 11 x64 · .NET Framework 4.8 · English or Russian UI. Google needs WebView2. MP4 recording (with optional system audio or microphone, off by default) uses Windows, or [optional FFmpeg](GUIDE.ru.md#как-записать-сам-screenpick) for silent capture. The build is unsigned. Windows may show a warning. [SHA-256](https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.5/SHA256SUMS.txt)

An experimental NVIDIA NVENC mode is available in Settings → Video recording. It is off by default and requires FFmpeg with WGC capture support.

[Guide in Russian](GUIDE.ru.md) · [Build & test](docs/BUILD.md) · [Roadmap](PLAN.md) · [Issues](https://github.com/Akulaepta13/Krusofiya-ScreenPick/issues) · [MIT](LICENSE) · [Brand terms](BRAND.md)

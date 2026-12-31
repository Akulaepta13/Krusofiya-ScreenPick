# Building Krusofiya ScreenPick

Use Windows PowerShell on Windows x64 with .NET Framework 4.8. Run from the repository root.

```powershell
.\build.ps1
.\bin\ScreenPick.exe
```

The build uses the system C# compiler and Windows metadata. It verifies the SHA-256 of Microsoft.Web.WebView2 1.0.4402.50, ZXing.Net 0.16.11, ONNX Runtime 1.31.1, its managed dependencies and the pinned [PaddleOCR models](PaddleOCR-NOTICE.txt). Keep the runtime DLLs, `OCR` folder and notices with the executable. The installer and portable package include these files. See [MIT](../LICENSE) and [brand terms](../BRAND.md).

Local model inference requires the [Visual C++ Redistributable x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). If the runtime or verified model assets cannot be loaded, ScreenPick continues with Windows OCR. Model inference itself runs offline. The build fetches missing packages and model assets before compilation.

## Portable English and Russian translation

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -LocalTranslation -Lab -PrintTest
.\out\ScreenTextFlowTest.exe --local-translation .\bin-local\Translation
.\out\ScreenTextFlowTest.exe --local-dense .\bin-local\Translation
```

The main installer and portable build offer an optional download in **Поиск и перевод**. The data lives under `%LOCALAPPDATA%\Krusofiya\CircleSnip\Translation\ru-en-v1`. Both the app and `translation-pack.ps1` use the pinned URLs, sizes and SHA-256 hashes in [the asset list](../src/TranslationAssets.tsv). Keep the list and the extraction rules in sync. The app checks both directions in a temporary directory before activating the package. A separate `bin-local` build includes its own Translation folder and takes precedence over a downloaded copy. Keep that build together. Both modes need the Visual C++ x64 runtime. No system Python or model server is required.

For a live installation test after `-Lab`, run `out\ScreenTextFlowTest.exe --install-translation` in a disposable test environment. It uses a fresh profile under TEMP, cancels a partial download, interrupts the second model at 56% of the total and resumes through settings. Allow about 550 MB of network traffic. It checks offline translation and verifies that a missing pack cannot silently enable Google. This test is opt-in.

The integration test uses a hidden WPF panel, a synthetic real Windows OCR image and isolated copy and navigation sinks. It requires English Windows OCR and exercises both directions, duplicate captions, early display of completed groups, a mixed-language page, privacy, cancellation, restart, a missing pack and the rendered overlay. The second test uses 240 numbered blocks and an initially unloaded local model. For model comparison, see [the measurements](MEASUREMENTS.md) and `tests/TranslationPairs.tsv`.

Click **Translate screen** once for a mixed-language page. In Google mode the app runs a local text detector on the display containing the toolbar. It supplements Windows OCR with PP-OCRv5 readers as needed, groups likely source languages separately and sends text to Google for translation into Russian or English. The page readers and detector add about 56 MiB on disk over the original eslav-only package. Their sessions are disposed after the page. The offline translation pack still covers Russian and English only.

## Local OCR startup

The build verifies the original Paddle exports in `packages`. [FoldOcr](../tools/FoldOcr.cs) then prepares the screen detector and five page readers, folding constant scales and offsets into FP32 convolutions. The regular eslav reader and all alphabets are unchanged. The build downloads three hash-pinned NuGet packages for this step (OnnxSharp, Google.Protobuf and its System.Memory version). These libraries stay in `out\ocr-build`. Building and running ScreenPick require no Python environment.

The application checks the prepared models against the lengths and SHA-256 values in [CjkOcr.cs](../src/CjkOcr.cs). The detector, main reader and Latin reader use depthwise 1×1 convolutions to preserve scale and offset before padded layers. The detector uses the extended optimization level. The main and Latin readers enable CPU-specific graph optimization on pages with at least 32 regions or enough long lines (sum of width/height ratios at least 96 for regions at least 6 px tall and 12 times as wide as tall). The package contains portable ONNX graphs. Rebuild the application and its OCR directory together whenever the folding rules change. An older detector will fail verification and leave screen translation with Windows OCR.

After a `-Lab` build, run `out\FoldOcrTest.exe` at the repository root to compare outputs against the original exports on seeded inputs, including the optimized main and Latin readers up to 2,808 columns. Run `out\BrowserTest.exe --translation-short` for 600 rendered labels with Windows OCR, `--translation-mixed` for multilingual paragraphs and `--translation-auto` for the end-to-end offline fixture. The short test logs each mismatch, including spaces. Compare individual results on the same system since font fallback and installed OCR languages affect them. Recheck timings, character positions and the prepared file hashes before accepting a model or runtime change.

For an optional network check, run `out\BrowserTest.exe --translation-screen-live` in a fresh process. It renders four fixed lines (Chinese, Japanese, English and Spanish) on one of two simulated displays, runs OCR and sends the recognized test text to Google. It never captures the desktop or opens a user image. The timer starts when translation is selected and stops once the overlay is ready in memory. It excludes screen capture and monitor refresh. Run `--translation-auto` instead for an offline check with fixed replies.

For the video card, run `out\BrowserTest.exe --video-preview sample.mp4` with a local synthetic landscape MP4 (640×360, H.264). The test displays a temporary thumbnail and requires the Windows video thumbnail provider. It checks the old save path, file drop formats, the poster, mixed video/screenshot cards and drag cancellation. It leaves the clipboard and the supplied video untouched.

The loader verifies the model and alphabet with streaming SHA-256 and holds both files open for reading until the path-based session is ready. Keep write and delete sharing disabled during this step. The capture process shares a read-only Bgr32 frame with WPF. If the mapping is unavailable, the pipe transfers the frame in 64 KiB chunks. Check fragmented input, odd frame widths, truncation and pixel equality in DisplayLayoutTest when changing the transfer.

On a cold Win+Shift+T launch, the UI child starts OCR initialization in the background before receiving the frozen frame. In the regular overlay, moving the pointer over a recognized word can start initialization before the drag. The UI child owns the model and releases it when the process exits on the idle timeout.

`./build.ps1 -Lab` builds `out\ColdOcrStartupTest.exe`. Run `./out/ColdOcrStartupTest.exe ordinary 175 pair` for a synthetic single right drag and `ordinary 0 pair` for an immediate drag. Pass the private replay PNG path in place of `ordinary` for the original selection. `pair` measures the first and repeated gestures and records memory after 6.2 seconds of idle. Launch a fresh process with `evicted` in place of `pair` to measure the first gesture after simulated UI process retirement. The benchmark uses a hidden panel, frozen pixels and an in-process copy sink. It excludes live capture and native window handoff.

## Recording

When system audio or microphone is enabled (`src\Sound.cs`, WASAPI capture), ScreenPick records H.264 + AAC (48 kHz stereo) through Windows Media Foundation. For silent recording without FFmpeg, ScreenPick also uses Windows Media Foundation. Windows N may need the Media Feature Pack. A fresh interactive installation can optionally fetch the [Gyan 9.1 Essentials ZIP](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) from GitHub, verify its SHA-256 and install ffmpeg.exe, LICENSE and README under the app folder. No additional downloads during upgrades. ScreenPick prefers this copy for silent recording, followed by Gyan.FFmpeg from WinGet and `%ProgramFiles%\FFmpeg\bin\ffmpeg.exe`. The default output is Videos → ScreenPick. Choose 30 or 60 fps. Actual frame rate varies with load.

## Setup and verification

Compile [installer.iss](../installer.iss) with Inno Setup 6.7.3 after building the app. The [release workflow](../.github/workflows/release.yml) verifies the compiler package, builds Setup, tests per-user installation and removal, creates a ZIP and checks the published assets.

Keep the versioned Setup name for installed clients. Each release also publishes byte-identical copies as `Krusofiya-ScreenPick-x64-Setup.exe` and `Krusofiya-ScreenPick-x64-Portable.zip` for permanent links under `releases/latest/download/`. All four files are listed in SHA256SUMS.txt. After publication, a fresh Windows runner opens the original 1.2.4 Settings window, chooses Updates and invokes Update and restart. It compares the app's download with the build artifact, checks the new app and preferences, then uninstalls the test copy.

To repeat the live upgrade check without publishing again, run [Verify the published ScreenPick update](../.github/workflows/verify-update.yml) on main. This check is pinned to the 1.2.4 → 1.2.5 transition while 1.2.5 is latest. Update the versions and previous installer hash for the next release. Only the disposable GitHub-hosted test can confirm Windows’ Open File dialog for the matching download after comparing its SHA-256. The application leaves confirmation to the user.

- `.\build.ps1 -PrintTest` checks shortcut routing, the dim curve, reverse drags, native toolbar cursor targets during entry at three scales, mixed alphabets and translation. GitHub Actions also checks the actual clipboard and PNG output, focus and a test text provider on an isolated Windows runner.
- For a manual upgrade from 1.1.10, check that **Открыть настройки** brings Settings to the foreground. Minimize Settings, click **Показать настройки** and verify the window is restored. Switching to a different app while Settings loads should stop Setup from requesting focus. After confirming exit, Setup should continue without a second launch.
- `.\build.ps1 -Test` runs component checks including `out\RecordingTest.exe`. Run `.\out\RecordingTest.exe --stall` to check a simulated Windows encoder pause and stopping with a full queue. Use `--long` for a 10-minute synthetic A/V sync run. Use an interactive non-sandboxed Windows account with FFmpeg and Russian and English OCR installed (sandboxed environments block `RegisterHotKey` in `HotkeysTest` and `PreferencesTest`).
- `.\build.ps1 -Lab` builds integration programs. `out\FirstRun.exe` uses isolated settings and activation events. Uncheck startup before confirming the first-run choices in a test build. `out\BrowserTest.exe` uses a separate browser profile and local responses to check startup, cancellation, preloading and repeated search. `out\SearchTransitionTest.exe`, `out\DisplayLayoutTest.exe` and `out\EdgeTest.exe` check window placement, simulated displays and animation startup. `out\PreferencesTest.exe` exercises preferences. `out\SoundProbe.exe` tests real WASAPI loopback (or `--mic`, `--none`, `--seconds=N`). Other lab programs can move the pointer, change the clipboard, capture the display or contact Google. Use a dedicated test session.
- With one idle instance running, Snipping Tool shortcuts enabled and an English or Russian keyboard, run `out\SearchFocusTest.exe "C:\path\to\ScreenPick.exe" 50 150 800`. It opens a scratch draft, presses Win+Shift+S and types at each delay in milliseconds. It checks the exact query, the unchanged draft and focus after Esc. Allow six seconds of idle time before the first trial for a cold start. The test never presses Enter.
- `.\tests\SetupTest.ps1` installs and uninstalls the application in a disposable Windows profile. The GitHub runner first installs the published 1.2.4. Supplying `-PreviousInstaller` uses a local copy with the same required SHA-256. The test simulates the old resident's mutex, checks the upgrade handshake, restart, settings, files, protocol registration and Start shortcuts, requests a graceful exit from the resumed app, then uninstalls.
- For an offline upgrade test, build the current installer and matching `bin`, then run `.\tests\PrepareUpgradeSandbox.ps1 -PreviousInstaller C:\Downloads\Krusofiya-ScreenPick-1.2.4-x64-Setup.exe`. Open the generated `Test-Upgrade.wsb` on a machine with Windows Sandbox enabled. It mounts the input read-only, disables networking and runs the test inside the guest. Check for the green PASS line before closing. Use a fresh `-OutputDir` for each new build.
- See the [Russian guide](../GUIDE.ru.md) for additional checks and [Alpha 7 results](ALPHA7.md) for historical timings.

### OCR, selection and screen translation

Build the local app and the test programs with `powershell.exe -NoProfile -File .\build.ps1 -Next -PrintTest -Lab`. Run these programs from the repository root.

```powershell
.\out\OcrTest.exe
.\out\SelectionTest.exe
.\out\SelectionTest.exe --ocr
.\out\DisplayLayoutTest.exe
.\out\ScreenTextFlowTest.exe
.\out\ScreenTextFlowTest.exe --single-ocr
.\out\ScreenTextFlowTest.exe --line-quality
.\out\ScreenTextFlowTest.exe --gesture-quality
.\out\ScreenTextFlowTest.exe --gesture-quality extra
.\out\ScreenTextFlowTest.exe --gesture-quality holdout
.\out\ScreenTextFlowTest.exe --raster-flow
.\out\GesturePriorityTest.exe
.\out\HybridOcrTest.exe --raster
.\out\HybridOcrTest.exe --tiny --edges
.\out\PaddleLineTest.exe
.\out\RasterTextTest.exe
.\out\RasterTextLayoutTest.exe --raster-only
.\out\BrowserTest.exe --translation-offline --translation-ocr
.\out\BrowserTest.exe --translation-auto
.\out\BrowserTest.exe --translation-mixed
.\out\TranslationPanelTest.exe
.\out\TranslationSemanticsTest.exe
```

`--translation-auto` needs fonts that render Chinese and Japanese. It runs the detector and recognizers on a synthetic PNG with four languages and an empty Windows result. It simulates two displays, intercepts both Google transports and checks automatic routing, placement, details and cancellation when privacy settings change.

`--translation-mixed` also requires Russian and English Windows OCR and fonts for Korean, Arabic, Devanagari and the Latin samples. It renders a multilingual page and six layouts with wrapped paragraphs. It stops before sending anything to Google.

The three gesture suites exercise 32, 32 and 48 synthetic labels. Each label appears in two themes with forward right drag and reverse text mode. The first two gestures test the search parameter before page OCR is ready. The last two copy after page OCR. Each miss prints the exact expected and observed strings. Check the count even when the process exits successfully. The exit code covers dispatch, cancellation, and highlight invariants. The holdout uses a different set of fonts. Do not use it to tune recognition.

These tests use synthetic images and simulated monitor layouts. The gesture test keeps its WPF window hidden and intercepts copy and navigation in the test executable. With `--translation-offline`, the translation checks intercept both transports before a network request and exercise the production masking and response handling. The OCR tests that use the Windows engine require the relevant OCR language packs. Test runs with missing packs report the unavailable cases separately. Pass a path to `ScreenTextFlowTest.exe` to save its synthetic selection PNG. Pass `--sample <path>` or `--sample-hold <path>` to replay the original 1197 × 1079 regression fixture locally, with or without a 175 ms hold before mouse-up. Keep private fixtures outside the repository. `BrowserTest.exe` accepts a path for the translation PNG and creates a second image of the full-text panel beside it.

For a separate opt-in network check, run `.\out\BrowserTest.exe --translation-live` by itself. It submits 65 fixed English captions with apostrophes and distinct chapter numbers to Google Translate over HTTPS and verifies that WebView2 has not started. Use `--translation-web` instead to exercise the browser path in an isolated profile. Both checks require Cyrillic text and the original chapter number in each result. They translate the same page again in memory and check all 65 captions against the first response. Neither test captures the screen or accesses the clipboard. Network latency and service availability affect the result.

To measure dense scenes, run `GesturePriorityTest.exe --measure 1080 region`, `--measure 1080 full`, `--measure 2160 region` and `--measure 2160 full` in separate processes. Each route measures the first action and eight repeats on the same synthetic scene. The timings start at the frozen frame and exclude desktop capture.

## Update checks

Installed copies from 1.0.5 check the latest stable release of [Akulaepta13/Krusofiya-ScreenPick](https://github.com/Akulaepta13/Krusofiya-ScreenPick) by GitHub repository ID `1508581719` and download the matching installer by asset ID. Only the HTTPS redirect to GitHub's release asset host is allowed.

Keep `Akulaepta13/CircleSnip-Windows` and its 1.0.5 installer available. The 1.0.4 client requests that exact name and rejects repository redirects. After installing 1.0.5 it uses the main channel. Preserve the original tag and installer bytes on both channels. Never rebuild the migration package for the old address.

Opening Updates checks the latest stable GitHub release even with a cached offer or daily checks disabled. Reopening during a pending check shares that request. Only the current page can apply its result. Portable builds link to the release and leave the installed copy’s cache untouched. Installation requires a click and a fresh metadata check.

For installed copies, the resident checks eligibility 2.5 seconds after startup and then hourly. The background success interval is 24 hours. Failed background checks retry at most hourly while running. The local cache stores a version, never a trusted download URL or digest.

Keep the assembly, Inno Setup and tag versions aligned. The installer must be named `Krusofiya-ScreenPick-X.Y.Z-x64-Setup.exe`. The client requires GitHub’s SHA-256 digest and file size and checks the executable’s numeric version. Both metadata and the download depend on trust in the GitHub repository. There is no independent publisher signature. Forks should change the repository name and numeric ID, installer identity and Windows registration before enabling updates.

`.\build.ps1 -PrintTest` exercises update reminders and tutorial lifetime in a separate profile without opening the settings window. Run `out\UpdatesTest.exe` after `.\build.ps1 -Test` for offline checks. Before tagging, run `out\UpdatesTest.exe --download` to test a real stable package in a temporary folder without executing it. The test calls the same download method as Settings from an MTA thread. Attachment Services must run in its own STA. The release workflow tests the installer’s readiness signal and background restart in a disposable Windows account.

## Website

Build both languages with `node site/build.mjs`. Serve `out/site` as the web root. The local preview uses the assembly version. [Pages](../.github/workflows/pages.yml) uses the latest published release and checks that the installer, portable ZIP and checksum file exist before deploying. It runs after a successful **Release Krusofiya ScreenPick** workflow or changes to the site and its media on main. Keep that workflow name stable when updating the tag filter. To republish an existing release, choose **ScreenPick website → Run workflow** on main.

## Privacy

The GitHub release check sends the application version in the User-Agent header. Daily checks can be turned off independently of Google features. Opening Updates still contacts GitHub. Windows OCR, QR and editing work locally. Search loads the Google homepage on the first typed character by default. The query is sent on submit. Local translation uses an isolated child process and anonymous pipes. Online translation sends recognized text to Google. Lens sends a PNG. A missed word can trigger an image search. The monitor button sends only the display containing the toolbar. Dragging across displays can include parts of both. You can disable Google persistently or exclude individual applications. Settings and WebView2 data continue to use `%LOCALAPPDATA%\Krusofiya\CircleSnip` for compatibility. Uninstalling keeps this data, screenshots and videos.

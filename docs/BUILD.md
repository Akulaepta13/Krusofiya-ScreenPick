# Building Krusofiya ScreenPick

Use Windows PowerShell on Windows x64 with .NET Framework 4.8. Run from the repository root.

```powershell
.\build.ps1
.\bin\ScreenPick.exe
```

The build uses the system C# compiler and Windows metadata. It verifies the SHA-256 of Microsoft.Web.WebView2 1.0.4402.50 and ZXing.Net 0.16.11. Their notices ship alongside the executable. See [MIT](../LICENSE) and [brand terms](../BRAND.md).

## Recording

When system audio or microphone is enabled (`src\Sound.cs`, WASAPI capture), ScreenPick records H.264 + AAC (48 kHz stereo) through Windows Media Foundation. For silent recording without FFmpeg, ScreenPick also uses Windows Media Foundation. Windows N may need the Media Feature Pack. A fresh interactive installation can optionally fetch the [Gyan 9.1 Essentials ZIP](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) from GitHub, verify its SHA-256 and install ffmpeg.exe, LICENSE and README under the app folder. No additional downloads during upgrades. ScreenPick prefers this copy for silent recording, followed by Gyan.FFmpeg from WinGet and `%ProgramFiles%\FFmpeg\bin\ffmpeg.exe`. The default output is Videos → ScreenPick. Choose 30 or 60 fps. Actual frame rate varies with load.

## Setup and verification

Compile [installer.iss](../installer.iss) with Inno Setup 6.7.3 after building the app. The [release workflow](../.github/workflows/release.yml) verifies the compiler package, builds Setup, tests per-user installation and removal, creates a ZIP and checks the published assets.

- `.\build.ps1 -PrintTest` checks shortcut routing, the dim curve, mixed alphabets and translation. GitHub Actions also checks the actual clipboard and PNG output, focus and a test text provider on an isolated Windows runner.
- `.\build.ps1 -Test` runs component checks (including `out\RecordingTest.exe`; pass `--long` to `out\RecordingTest.exe` for a 10-minute synthetic A/V sync run). Use an interactive non-sandboxed Windows account with FFmpeg and Russian and English OCR installed (sandboxed environments block `RegisterHotKey` in `HotkeysTest` and `PreferencesTest`).
- `.\build.ps1 -Lab` builds integration programs. `out\FirstRun.exe` uses isolated settings and activation events. Leave login startup unchecked. `out\BrowserTest.exe` uses a separate browser profile and local responses to check startup, cancellation, preloading and repeated search. `out\SearchTransitionTest.exe`, `out\DisplayLayoutTest.exe` and `out\EdgeTest.exe` check window placement, simulated displays and animation startup. `out\PreferencesTest.exe` exercises preferences. `out\SoundProbe.exe` tests real WASAPI loopback (or `--mic`, `--none`, `--seconds=N`). Other lab programs can move the pointer, change the clipboard, capture the display or contact Google. Use a dedicated test session.
- With one idle instance running, Snipping Tool shortcuts enabled and an English or Russian keyboard, run `out\SearchFocusTest.exe "C:\path\to\ScreenPick.exe" 50 150 800`. It opens a scratch draft, presses Win+Shift+S and types at each delay in milliseconds. It checks the exact query, the unchanged draft and focus after Esc. Allow six seconds of idle time before the first trial for a cold start. The test never presses Enter.
- `.\tests\SetupTest.ps1` uses an isolated directory under out. On the GitHub runner it upgrades the published 1.1.0 to the current build. It verifies files, protocol registration and Start shortcuts, then runs the uninstaller. Use an account without ScreenPick installed.
- See the [Russian guide](../GUIDE.ru.md) for additional checks and [Alpha 7 results](ALPHA7.md) for historical timings.

## Update checks

Installed copies from 1.0.5 check the latest stable release of [Akulaepta13/Krusofiya-ScreenPick](https://github.com/Akulaepta13/Krusofiya-ScreenPick) by GitHub repository ID `1508581719` and download the matching installer by asset ID. Only the HTTPS redirect to GitHub's release asset host is allowed.

Keep `Akulaepta13/CircleSnip-Windows` and its 1.0.5 installer available. The 1.0.4 client requests that exact name and rejects repository redirects. After installing 1.0.5 it uses the main channel. Preserve the original tag and installer bytes on both channels. Never rebuild the migration package for the old address.

The resident schedules a check 2.5 seconds after startup and rechecks eligibility hourly, including when the overlay is open. The success interval is 24 hours. Failed checks retry at most hourly while running. The local cache stores a version, never a trusted download URL or digest. Installation requires a click. Portable builds check manually and link to the release.

Keep the assembly, Inno Setup and tag versions aligned. The installer must be named `Krusofiya-ScreenPick-X.Y.Z-x64-Setup.exe`. The client requires GitHub’s SHA-256 digest and file size and checks the executable’s numeric version. Both metadata and the download depend on trust in the GitHub repository. There is no independent publisher signature. Forks should change the repository name and numeric ID, installer identity and Windows registration before enabling updates.

`.\build.ps1 -PrintTest` exercises update reminders and tutorial lifetime in a separate profile without opening the settings window. Run `out\UpdatesTest.exe` after `.\build.ps1 -Test` for offline checks. Before tagging, run `out\UpdatesTest.exe --download` to test a real stable package in a temporary folder without executing it. The test calls the same download method as Settings from an MTA thread. Attachment Services must run in its own STA. The release workflow tests the installer’s readiness signal and background restart in a disposable Windows account.

## Website

Build both languages with `node site/build.mjs`. Serve `out/site` as the web root. The local preview uses the assembly version. [Pages](../.github/workflows/pages.yml) uses the latest published release and checks that the installer, portable ZIP and checksum file exist before deploying. It runs after a successful **Release Krusofiya ScreenPick** workflow or changes to the site and its media on main. Keep that workflow name stable when updating the tag filter. To republish an existing release, choose **ScreenPick website → Run workflow** on main.

## Privacy

The GitHub release check sends the application version in the User-Agent header. It can be turned off independently of Google features. Windows OCR, QR and editing work locally. Search loads the Google homepage on the first typed character by default. The query is sent on submit. Translation sends recognized text. Lens sends a PNG. A missed word can trigger an image search. The monitor button sends only the display containing the toolbar. Dragging across displays can include parts of both. You can disable Google persistently or exclude individual applications. Settings and WebView2 data continue to use `%LOCALAPPDATA%\Krusofiya\CircleSnip` for compatibility. Uninstalling keeps this data, screenshots and videos.

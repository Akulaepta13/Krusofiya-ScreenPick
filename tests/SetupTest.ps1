param(
    [string]$Installer = 'out\Krusofiya-ScreenPick-1.2.5-x64-Setup.exe',
    [string]$PreviousInstaller,
    [switch]$PublishedUpdate
)
$ErrorActionPreference = 'Stop'
if ($PublishedUpdate -and ($env:GITHUB_ACTIONS -ne 'true' -or
    ($env:GITHUB_REF_TYPE -ne 'tag' -and $env:GITHUB_REF -ne 'refs/heads/main'))) {
    throw 'The live upgrade test needs a clean release runner.'
}
if ($PreviousInstaller) { $PreviousInstaller = (Resolve-Path -LiteralPath $PreviousInstaller).Path }
Set-Location (Split-Path $PSScriptRoot)
$target = Join-Path "$PWD\out" ('install-' + [guid]::NewGuid().ToString('N'))
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Krusofiya.ScreenPick_is1'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$prog = 'HKCU:\Software\Classes\Krusofiya.ScreenPick.Clip'
$caps = 'Software\Krusofiya\ScreenPick\Capabilities'
$registered = 'HKCU:\Software\RegisteredApplications'
function Get-CaptureEntry {
    (Get-ItemProperty -Path $registered -Name 'Krusofiya ScreenPick' -ErrorAction SilentlyContinue).'Krusofiya ScreenPick'
}
if ((Get-CaptureEntry) -or (Test-Path $prog) -or (Test-Path "HKCU:\$caps")) { throw 'Existing ScreenPick protocol registration' }
$menu = [Environment]::GetFolderPath('Programs')
$links = @('Krusofiya ScreenPick.lnk','ScreenPick Settings.lnk','Настройки ScreenPick.lnk')
if ((Test-Path $reg) -or (Get-Process -Name ScreenPick -ErrorAction SilentlyContinue)) { throw 'Use a test account without an existing ScreenPick installation.' }
foreach ($item in $links) {
    if (Test-Path -LiteralPath (Join-Path $menu $item)) { throw "Existing shortcut: $item" }
}
function Get-StartupEntries {
    foreach ($name in 'CircleSnip','ScreenPick') {
        (Get-ItemProperty -Path $run -Name $name -ErrorAction SilentlyContinue).$name
    }
}
function Invoke-Package([string]$File,[string]$Options) {
    $process = Start-Process -FilePath $File -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $Options" -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "$File returned $($process.ExitCode)" }
}
function Assert-ScreenPickRegistration {
    if ((Get-ItemProperty $reg).InstallLocation.TrimEnd('\') -ne $target) { throw 'Unexpected installation path' }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($item in $links[0..1]) {
        $shortcut = $shell.CreateShortcut((Join-Path $menu $item))
        if ($shortcut.TargetPath -ne "$target\ScreenPick.exe") { throw "Invalid shortcut: $item" }
    }
    if ($shortcut.Arguments -ne '--settings') { throw 'Missing settings argument' }
    if ((Get-CaptureEntry) -ne $caps -or (Get-Item "HKCU:\$caps\URLAssociations").GetValue('ms-screenclip') -ne 'Krusofiya.ScreenPick.Clip') { throw 'Missing capture registration' }
    if ((Get-Item "$prog\shell\open\command").GetValue('') -ne ('"' + $target + '\ScreenPick.exe" --screenclip "%1"')) { throw 'Unexpected capture command' }
    if ((Get-Item $prog).GetValueNames() -notcontains 'URL Protocol') { throw 'Missing protocol marker' }
}
$before = @(Get-StartupEntries) -join '|'
try {
    $initial = (Resolve-Path -LiteralPath $Installer).Path
    if ((Get-Item -LiteralPath $initial).VersionInfo.FileVersion.Trim() -ne '1.2.5.0') { throw 'Expected the 1.2.5 installer' }
    $upgrade = $PreviousInstaller -or $env:GITHUB_ACTIONS -eq 'true'
    if ($PreviousInstaller) {
        $initial = $PreviousInstaller
    } elseif ($env:GITHUB_ACTIONS -eq 'true') {
        $initial = "$PWD\out\upgrade-from-1.2.4.exe"
        Invoke-WebRequest -UseBasicParsing 'https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.2.4/Krusofiya-ScreenPick-1.2.4-x64-Setup.exe' -OutFile $initial
    }
    if ($upgrade) {
        $profileFile = Join-Path $env:LOCALAPPDATA 'Krusofiya\CircleSnip\settings.ini'
        if (Test-Path -LiteralPath $profileFile) { throw 'Use a disposable runner with no existing settings' }
        if ((Get-FileHash -LiteralPath $initial).Hash -ne '73BD09103B618B0838B1341D48A758C98A8E8F16C021A77FC9EF2A779303EC5B') { throw 'Legacy installer hash mismatch' }
    }
    Invoke-Package $initial ('/LANG=en /DIR="' + $target + '"')
    Assert-ScreenPickRegistration
    Write-Output 'PASS per-user install, entry, shortcuts, capture registration'
    if ($upgrade) {
        if ((Get-Item "$target\ScreenPick.exe").VersionInfo.FileVersion -ne '1.2.4.0') { throw 'Legacy installation failed' }
        Write-Output 'PASS installed verified original 1.2.4'
        $null = New-Item -ItemType Directory -Path (Split-Path $profileFile) -Force
        # Only the exact legacy default should migrate. A custom subfolder must survive.
        $clips = Join-Path ([Environment]::GetFolderPath('MyVideos','DoNotVerify')) 'CircleSnip\Мои записи'
        $options = @('guide=1','updates=0','offline=1','snip=0','key=Ctrl+Alt+F11','theme=dark','lang=en','videoFps=30','previewMs=4800',"videoFolder=$clips")
        [IO.File]::WriteAllLines($profileFile,[string[]]($options+'guideVisits=2'))
        if ($PublishedUpdate) {
            & "$PSScriptRoot\PublishedUpdate.ps1" -App "$target\ScreenPick.exe" -ProfileFile $profileFile -Installer $Installer
        } else {
            # Before publication, simulate the old resident's lock and use the local Setup.
            $token = [Guid]::NewGuid().ToString('N')
            $running = [Threading.Mutex]::new($false, 'Local\Krusofiya.ScreenPick.Running')
            $ready = $null
            try {
                $replace = Start-Process -FilePath (Resolve-Path -LiteralPath $Installer).Path -ArgumentList "/LANG=en /SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SCREENPICKUPDATE=$token" -WindowStyle Hidden -PassThru
                for ($i=0; $i -lt 200 -and !$replace.HasExited; $i++) {
                    if ([Threading.Mutex]::TryOpenExisting("Local\Krusofiya.ScreenPick.Ready.$token",[ref]$ready)) { break }
                    Start-Sleep -Milliseconds 100
                }
                if (!$ready) { throw 'Setup did not acknowledge the running application' }
                $ready.Dispose()
            } finally { $running.Dispose() }
            if (!$replace.WaitForExit(60000) -or $replace.ExitCode -ne 0) { throw 'Update failed' }
        }
        try {
            $settingsTitle = if ((Get-UICulture).TwoLetterISOLanguageName -eq 'ru') { 'Настройки ScreenPick' } else { 'ScreenPick settings' }
            for ($i=0; $i -lt 100; $i++) {
                $resumed = @(Get-Process -Name ScreenPick -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$target\ScreenPick.exe" })
                $settings = @($resumed | Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -eq $settingsTitle })
                if ($resumed.Count -eq 2 -and $settings.Count -eq 1) { break }
                Start-Sleep -Milliseconds 150
            }
            if ($i -eq 100) { throw 'Setup did not resume the resident and open Settings' }
            $exit = [Threading.EventWaitHandle]::OpenExisting('Local\Krusofiya.ScreenPick.Settings.Setup')
            try {
                foreach ($instance in $resumed) { $null = $instance.Handle }
                if (!$exit.Set()) { throw 'Could not request exit for manual Setup' }
                foreach ($instance in $resumed) {
                    if (!$instance.WaitForExit(5000) -or $instance.ExitCode -ne 0) { throw 'Setup exit request failed' }
                }
            } finally { $exit.Dispose() }
            Write-Output 'PASS manual Setup closes the idle installed resident and its settings'
        } finally {
            foreach ($instance in $resumed) {
                if (!$instance.HasExited) { $instance.Kill() }
                if (!$instance.WaitForExit(5000)) { throw 'Test instance still running' }
            }
        }
        Assert-ScreenPickRegistration
        $preserved = [IO.File]::ReadAllLines($profileFile)
        foreach ($option in $options) {
            if ($preserved -cnotcontains $option) { throw "Lost setting during upgrade: $option" }
        }
        Write-Output 'PASS update acknowledgement, in-place install, restart, profile, shortcuts and handler registration'
    }
    foreach ($name in 'ScreenPick.exe','WebView2Loader.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','zxing.dll','LICENSE','LICENSE.txt','NOTICE.txt','BRAND.md','ZXing-LICENSE.txt','Tabler-LICENSE.txt') {
        if ((Get-FileHash "$target\$name").Hash -ne (Get-FileHash "bin\$name").Hash) { throw "Changed file: $name" }
    }
    $ocrFiles=@('onnxruntime.dll','onnxruntime_providers_shared.dll','Microsoft.ML.OnnxRuntime.dll',
        'System.Memory.dll','System.Buffers.dll','System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll')
    $ocrFiles+=Get-ChildItem -LiteralPath 'bin\OCR' -File | ForEach-Object { "OCR\$($_.Name)" }
    foreach($name in $ocrFiles){
        if((Get-FileHash -LiteralPath "$target\$name").Hash -ne (Get-FileHash -LiteralPath "bin\$name").Hash){throw "Changed OCR file: $name"}
    }
    if (@(Get-ChildItem -LiteralPath "$target\OCR" -File -Filter '*.onnx').Count -ne 7) { throw 'Expected seven OCR models' }
    if ((Get-Item "$target\ScreenPick.exe").VersionInfo.FileVersion -ne '1.2.5.0' -or
        (Get-ItemProperty $reg).DisplayVersion -ne '1.2.5') { throw 'Version mismatch' }
    Write-Output 'PASS final version and installed files'
} finally {
    # Silent uninstall refuses a running app. Preserve the actual failure on the disposable runner.
    if ($PublishedUpdate -and (Get-Process -Name ScreenPick -ErrorAction SilentlyContinue | Where-Object Path -eq "$target\ScreenPick.exe")) {
        Write-Warning 'Update test left the original process running. Skipping uninstall on this disposable runner.'
    } elseif (Test-Path -LiteralPath "$target\unins000.exe") {
        Invoke-Package "$target\unins000.exe" ''
    }
}
if ((Test-Path $reg) -or (Test-Path "$target\ScreenPick.exe")) { throw 'Uninstall incomplete' }
foreach ($item in $links) {
    if (Test-Path -LiteralPath (Join-Path $menu $item)) { throw "Shortcut not removed: $item" }
}
if ((Get-CaptureEntry) -or (Test-Path $prog) -or (Test-Path "HKCU:\$caps")) { throw 'Capture registration not removed' }
if ($before -ne (@(Get-StartupEntries) -join '|')) { throw 'Startup entry changed' }
Write-Output 'PASS uninstall and startup preservation'

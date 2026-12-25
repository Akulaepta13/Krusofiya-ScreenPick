param([string]$Installer = 'out\Krusofiya-ScreenPick-1.1.4-x64-Setup.exe')
$ErrorActionPreference = 'Stop'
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
$before = @(Get-StartupEntries) -join '|'
try {
    $initial = (Resolve-Path $Installer).Path
    if ($env:GITHUB_ACTIONS -eq 'true') {
        $initial = "$PWD\out\upgrade-from-1.1.3.exe"
        Invoke-WebRequest -UseBasicParsing 'https://github.com/Akulaepta13/Krusofiya-ScreenPick/releases/download/v1.1.3/Krusofiya-ScreenPick-1.1.3-x64-Setup.exe' -OutFile $initial
        if ((Get-FileHash $initial).Hash -ne '7382A5EECC958B18995A8DED8503547AA6844B6E545FF273D668184B42F2C110') { throw 'Legacy installer hash mismatch' }
    }
    Invoke-Package $initial ('/LANG=en /DIR="' + $target + '"')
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
    Write-Output 'PASS per-user install, entry, shortcuts, capture registration'
    # Simulate the old resident's lock and let Setup replace the actual test installation.
    if ($env:GITHUB_ACTIONS -eq 'true') {
        if ((Get-Item "$target\ScreenPick.exe").VersionInfo.FileVersion -ne '1.1.3.0') { throw 'Legacy installation failed' }
        Write-Output 'PASS installed original 1.1.3 from main release channel'
        $token = [Guid]::NewGuid().ToString('N')
        $running = [Threading.Mutex]::new($false, 'Local\Krusofiya.ScreenPick.Running')
        $ready = $null
        try {
            $replace = Start-Process -FilePath (Resolve-Path $Installer).Path -ArgumentList "/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SCREENPICKUPDATE=$token" -WindowStyle Hidden -PassThru
            for ($i=0; $i -lt 200 -and !$replace.HasExited; $i++) {
                if ([Threading.Mutex]::TryOpenExisting("Local\Krusofiya.ScreenPick.Ready.$token",[ref]$ready)) { break }
                Start-Sleep -Milliseconds 100
            }
            if (!$ready) { throw 'Setup did not acknowledge the running application' }
            $ready.Dispose()
        } finally { $running.Dispose() }
        if (!$replace.WaitForExit(60000) -or $replace.ExitCode -ne 0) { throw 'Update failed' }
        try {
            for ($i=0; $i -lt 100; $i++) {
                $resumed = @(Get-Process -Name ScreenPick -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$target\ScreenPick.exe" })
                $settings = @($resumed | Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -eq 'Настройки ScreenPick' })
                if ($resumed.Count -eq 2 -and $settings.Count -eq 1) { break }
                Start-Sleep -Milliseconds 150
            }
            if ($i -eq 100) { throw 'Setup did not resume the resident and open Settings' }
        } finally {
            foreach ($instance in $resumed) {
                if (!$instance.HasExited) { $instance.Kill() }
                if (!$instance.WaitForExit(5000)) { throw 'Test instance still running' }
            }
        }
        if ((Get-ItemProperty $reg).InstallLocation.TrimEnd('\') -ne $target -or (Get-CaptureEntry) -ne $caps) { throw 'Update changed registered path' }
        Write-Output 'PASS update acknowledgement, in-place install, settings restart and handler registration'
    }
    foreach ($name in 'ScreenPick.exe','WebView2Loader.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','zxing.dll','LICENSE','LICENSE.txt','NOTICE.txt','BRAND.md','ZXing-LICENSE.txt') {
        if ((Get-FileHash "$target\$name").Hash -ne (Get-FileHash "bin\$name").Hash) { throw "Changed file: $name" }
    }
    if ((Get-Item "$target\ScreenPick.exe").VersionInfo.FileVersion -ne '1.1.4.0') { throw 'Version mismatch' }
    Write-Output 'PASS final version and installed files'
} finally {
    if (Test-Path -LiteralPath "$target\unins000.exe") {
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

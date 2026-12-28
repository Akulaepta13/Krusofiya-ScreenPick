param(
    [Parameter(Mandatory)][string]$PreviousInstaller,
    [string]$Installer,
    [string]$OutputDir
)
$ErrorActionPreference = 'Stop'
# Windows PowerShell may not populate $PSScriptRoot in parameter defaults.
if (!$Installer) { $Installer = "$PSScriptRoot\..\out\Krusofiya-ScreenPick-1.1.10-x64-Setup.exe" }
if (!$OutputDir) { $OutputDir = "$PSScriptRoot\..\out\Upgrade-119-1110" }
if (Test-Path -LiteralPath $OutputDir) { throw 'Specify a new output folder for the offline test.' }
if ((Get-FileHash -LiteralPath $PreviousInstaller).Hash -ne 'F018994AF7519DB8921F2B8F264D53D884E8F3D77F020552A858F2FA4FAE735E') {
    throw 'Legacy installer hash mismatch'
}
$currentHash = (Get-FileHash -LiteralPath $Installer).Hash
$bin = (Resolve-Path -LiteralPath "$PSScriptRoot\..\bin").Path
if ((Get-Item -LiteralPath "$bin\ScreenPick.exe").VersionInfo.FileVersion -ne '1.1.10.0') {
    throw 'Build the matching 1.1.10 application first.'
}

# Share only the test and its input files. All writes and launches happen inside the guest.
$root = (New-Item -ItemType Directory -Path $OutputDir).FullName
$share = (New-Item -ItemType Directory -Path "$root\input").FullName
$null = New-Item -ItemType Directory -Path "$share\tests","$share\bin"
Copy-Item -LiteralPath "$PSScriptRoot\SetupTest.ps1" -Destination "$share\tests"
Copy-Item -LiteralPath $PreviousInstaller -Destination "$share\previous.exe"
Copy-Item -LiteralPath $Installer -Destination "$share\current.exe"
Set-Content -LiteralPath "$share\current.sha256" -Value $currentHash -Encoding Ascii
Copy-Item -Path "$bin\ScreenPick.exe","$bin\*.dll","$bin\*LICENSE*","$bin\NOTICE.txt","$bin\BRAND.md","$bin\OCR" -Destination "$share\bin" -Recurse

@'
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\ScreenPickInput') {
    throw 'Start Test-Upgrade.wsb in Windows Sandbox.'
}
$work = Join-Path $env:TEMP 'ScreenPickUpgrade'
if (Test-Path -LiteralPath $work) { throw 'Use a fresh Windows Sandbox.' }
Copy-Item -LiteralPath $PSScriptRoot -Destination $work -Recurse
$null = New-Item -ItemType Directory -Path "$work\out"
if ((Get-FileHash -LiteralPath "$work\current.exe").Hash -ne (Get-Content -LiteralPath "$work\current.sha256")) {
    throw 'New installer hash mismatch'
}
& "$work\tests\SetupTest.ps1" -Installer "$work\current.exe" -PreviousInstaller "$work\previous.exe"
Write-Host 'PASS offline upgrade from 1.1.9 to 1.1.10' -ForegroundColor Green
'@ | Set-Content -LiteralPath "$share\Run.ps1" -Encoding UTF8

@"
<Configuration>
  <Networking>Disable</Networking>
  <VGpu>Disable</VGpu>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($share))</HostFolder>
      <SandboxFolder>C:\ScreenPickInput</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -NoExit -ExecutionPolicy Bypass -File C:\ScreenPickInput\Run.ps1</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath "$root\Test-Upgrade.wsb" -Encoding UTF8
Write-Output "$root\Test-Upgrade.wsb"

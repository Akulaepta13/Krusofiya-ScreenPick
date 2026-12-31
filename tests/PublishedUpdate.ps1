param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$ProfileFile,
    [Parameter(Mandatory)][string]$Installer
)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or ($env:GITHUB_REF_TYPE -ne 'tag' -and $env:GITHUB_REF -ne 'refs/heads/main') -or
    $App -notlike "$env:GITHUB_WORKSPACE\out\install-*\ScreenPick.exe") {
    throw 'Run from SetupTest on the disposable release runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$expected = ([version](Get-Item -LiteralPath $Installer).VersionInfo.FileVersion.Trim()).ToString(3)
if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -ne "v$expected") { throw 'Tag mismatch' }
$cache = [IO.Path]::ChangeExtension($ProfileFile,'updates')
$download = Join-Path (Split-Path $ProfileFile) "Updates\Krusofiya-ScreenPick-$expected-x64-Setup.exe"

function Wait-ScreenPickControl([string]$Name) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$Name)
    for ($i=0; $i -lt 150; $i++) {
        $windows = Get-Process -Name ScreenPick -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq $App -and $_.MainWindowTitle -eq 'ScreenPick settings' }
        foreach ($window in $windows) {
            $root = [Windows.Automation.AutomationElement]::FromHandle($window.MainWindowHandle)
            $item = $root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
            if ($item -and $item.Current.IsEnabled) { return $item }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "Timed out waiting for $Name in the installed 1.2.4"
}

function Show-UpdateState {
    $instances = @(Get-Process -Name ScreenPick -ErrorAction SilentlyContinue | Where-Object Path -eq $App)
    $windows = [Windows.Automation.AutomationElement]::RootElement.FindAll(
        [Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)
    foreach ($window in $windows) {
        if ($window.Current.ProcessId -notin $instances.Id -and $window.Current.Name -notmatch 'Security Warning|SmartScreen') { continue }
        Write-Output "Window: $($window.Current.Name)"
        if ($window.Current.Name -eq 'ScreenPick settings') {
            $items = $window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
            foreach ($item in $items) {
                if ($item.Current.Name -match 'download|GitHub|update|installation|verification|try again') {
                    Write-Output "Status: $($item.Current.Name)"
                }
            }
        }
    }
}

$resident = Start-Process -FilePath $App -ArgumentList '--settings' -WindowStyle Hidden -PassThru
$null = $resident.Handle
$updates = Wait-ScreenPickControl 'Updates'
$updates.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
$button = Wait-ScreenPickControl 'Update and restart'
if ((Get-Content -LiteralPath $cache -Raw) -ne $expected) { throw 'Unexpected update offered' }
Write-Output "PASS Settings in 1.2.4 found $expected"
$button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
for ($i=1; $i -le 90 -and !$resident.WaitForExit(1000); $i++) {
    if ($i -in 10,55,90) {
        Write-Output "Waiting for restart after $i seconds. Installer present: $(Test-Path -LiteralPath $download)"
        Show-UpdateState
    }
}
if (!$resident.HasExited -or $resident.ExitCode -ne 0) { throw 'Old resident did not exit for update' }
if ((Get-FileHash -LiteralPath $download).Hash -ne (Get-FileHash -LiteralPath $Installer).Hash) {
    throw 'Installed updater did not download the published build'
}
Write-Output 'PASS installer downloaded by 1.2.4 matches the build artifact'

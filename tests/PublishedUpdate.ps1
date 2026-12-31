param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$ProfileFile,
    [Parameter(Mandatory)][string]$Installer
)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:GITHUB_REF_TYPE -ne 'tag' -or
    $App -notlike "$env:GITHUB_WORKSPACE\out\install-*\ScreenPick.exe") {
    throw 'Run from SetupTest on the disposable release runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$expected = $env:GITHUB_REF_NAME.TrimStart('v')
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

$resident = Start-Process -FilePath $App -ArgumentList '--settings' -WindowStyle Hidden -PassThru
$updates = Wait-ScreenPickControl 'Updates'
$updates.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
$button = Wait-ScreenPickControl 'Update and restart'
if ((Get-Content -LiteralPath $cache -Raw) -ne $expected) { throw 'Unexpected update offered' }
Write-Output "PASS Settings in 1.2.4 found $expected"
$button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
if (!$resident.WaitForExit(90000) -or $resident.ExitCode -ne 0) { throw 'Old resident did not exit for update' }
if ((Get-FileHash -LiteralPath $download).Hash -ne (Get-FileHash -LiteralPath $Installer).Hash) {
    throw 'Installed updater did not download the published build'
}
Write-Output 'PASS installer downloaded by 1.2.4 matches the build artifact'

param(
    [Parameter(Mandatory=$true)][string]$PreviousSetup,
    [Parameter(Mandatory=$true)][string]$NewSetup
)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') {
    throw 'Run this smoke test only on a disposable GitHub Actions Windows runner.'
}

$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{AB41514A-9B40-4BC5-B153-8223D45F4F01}_is1'
$install = Join-Path $env:LOCALAPPDATA 'Programs\AI Usage Widget'
$data = Join-Path $env:LOCALAPPDATA 'AIUsageWidget'
$legacy = Join-Path $env:LOCALAPPDATA 'QuotaWidget'
$userPrograms = [Environment]::GetFolderPath('Programs')
$shortcut = Join-Path $userPrograms 'AI Usage Widget.lnk'
$outside = Join-Path $env:LOCALAPPDATA 'Widget smoke unrelated.txt'
$logDir = Join-Path $env:RUNNER_TEMP 'widget-smoke-logs'
New-Item -ItemType Directory -Path $logDir | Out-Null

function Require($condition, [string]$message) {
    if (!$condition) { throw $message }
}
function Run-Setup([string]$file, [string]$test, [string]$extra = '') {
    $log = Join-Path $logDir "$test.log"
    $proc = Start-Process -FilePath $file -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG:`"$log`" $extra" -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log -Tail 75 | Write-Host }
        throw "$test failed (exit $($proc.ExitCode))."
    }
}
function Run-Uninstall([string]$test, [string]$extra = '') {
    $record = Get-ItemProperty -LiteralPath $key
    $uninstaller = $record.UninstallString.Trim('"')
    Require (Test-Path -LiteralPath $uninstaller) 'Uninstaller is missing.'
    Run-Setup $uninstaller $test $extra
    Require (!(Test-Path -LiteralPath $key)) 'Installed Apps entry was not removed.'
}
function Wait-Removed([string]$path) {
    for ($i = 0; ($i -lt 20) -and (Test-Path -LiteralPath $path); $i++) { Start-Sleep -Milliseconds 250 }
    Require (!(Test-Path -LiteralPath $path)) "Uninstall left $path."
}

Require (!(Test-Path -LiteralPath $key)) 'The runner already has this widget installed.'
Require (!(Test-Path -LiteralPath $data) -and !(Test-Path -LiteralPath $legacy)) 'The runner already has widget data.'
Run-Setup (Resolve-Path -LiteralPath $PreviousSetup).Path 'previous-install'
Require ((Get-ItemProperty -LiteralPath $key).DisplayVersion -eq '1.0.3') 'Previous release did not register.'
Require (Test-Path -LiteralPath (Join-Path $install 'AI Usage Widget v1.0.3.ico')) 'Previous installed icon is missing.'

New-Item -ItemType Directory -Path $data, $legacy | Out-Null
New-Item -ItemType Directory -Path (Join-Path $data 'work') | Out-Null
Set-Content -LiteralPath (Join-Path $data 'settings.json') -Value '{"Pinned":false}'
Set-Content -LiteralPath (Join-Path $data 'settings.json.fixture.tmp') -Value 'Temporary settings'
Set-Content -LiteralPath (Join-Path $legacy 'settings.json') -Value '{"Pinned":true}'
Set-Content -LiteralPath $outside -Value 'Must remain'

Run-Setup (Resolve-Path -LiteralPath $NewSetup).Path 'upgrade-install'
Require ((Get-ItemProperty -LiteralPath $key).DisplayVersion -eq '1.0.4') 'New release did not register.'
Require (!(Test-Path -LiteralPath (Join-Path $install 'AI Usage Widget v1.0.3.ico'))) 'Upgrade left an old app icon.'
Require (Test-Path -LiteralPath (Join-Path $install 'AI Usage Widget v1.0.4.ico')) 'New app icon is missing.'
Require (Test-Path -LiteralPath $shortcut) 'Start Menu shortcut is missing.'
Require ((Get-Content -LiteralPath (Join-Path $data 'settings.json') -Raw).Trim() -eq '{"Pinned":false}') 'Upgrade erased or changed settings.'

$app = Start-Process -FilePath (Join-Path $install 'AI Usage Widget.exe') -PassThru
try {
    for ($i = 0; $i -lt 40; $i++) {
        $app.Refresh()
        if ($app.HasExited -or $app.MainWindowHandle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 250
    }
    Require (!$app.HasExited -and $app.MainWindowHandle -ne [IntPtr]::Zero) 'Installed widget did not open a Windows desktop window.'
} finally {
    if (!$app.HasExited) {
        $null = $app.CloseMainWindow()
        if (!$app.WaitForExit(4000)) { $app.Kill(); $app.WaitForExit() }
    }
}

Run-Uninstall 'preserve-data-uninstall' '/KEEPWIDGETDATA'
Require (Test-Path -LiteralPath (Join-Path $data 'settings.json')) 'Upgrade-mode uninstall removed settings.'
Run-Setup (Resolve-Path -LiteralPath $NewSetup).Path 'clean-install'
Run-Uninstall 'ordinary-uninstall'
Wait-Removed $install
Require (!(Test-Path -LiteralPath $shortcut)) 'Uninstall left a Start Menu shortcut.'
Require (!(Test-Path -LiteralPath $data) -and !(Test-Path -LiteralPath $legacy)) 'Uninstall left widget data.'
Require ((Get-Content -LiteralPath $outside -Raw).Trim() -eq 'Must remain') 'Uninstall touched an unrelated file.'
Write-Host 'Windows clean install, GUI launch, upgrade, preserve-data uninstall, and full uninstall passed.'

param([Parameter(Mandatory=$true)][string]$Executable,
      [Parameter(Mandatory=$true)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore, PresentationFramework
if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    throw 'Run this test with Windows PowerShell -STA.'
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Executable).Path)
function New-WidgetType([string]$Name) {
    [Activator]::CreateInstance($assembly.GetType("AIUsageWidget.$Name", $true), $true)
}
function Assert-Equal($Expected, $Actual) {
    if ($Expected -cne $Actual) { throw "Expected '$Expected'; got '$Actual'." }
}
$type = $assembly.GetType('AIUsageWidget.AIUsageWidgetWindow', $true)
$instance = [Activator]::CreateInstance($type, [object[]]@( $null ))
$flags = [Reflection.BindingFlags]'Instance, NonPublic'
$show = $type.GetMethod('ShowReading', $flags)
$overview = $type.GetMethod('UpdateOverview', $flags)
$codex = $type.GetField('codex', $flags).GetValue($instance)
$claude = $type.GetField('claude', $flags).GetValue($instance)
$antigravity = $type.GetField('antigravity', $flags).GetValue($instance)
$status = $instance.Content.FindName('Status')
$resets = $type.GetField('resets', $flags).GetValue($instance)
$now = [DateTimeOffset]::Now
function Invoke-Reading($Card, $Reading) {
    $null = $show.Invoke($instance, [object[]]@($Card, $Reading))
}
function New-QuotaSample($Timestamp, [double]$Short, [double]$Week) {
    $sample = New-WidgetType QuotaReading
    $field = $sample.GetType().GetField('Pools')
    $pools = [Activator]::CreateInstance($field.FieldType)
    $pool = New-WidgetType QuotaPool
    foreach ($item in @(@{ Label = '5h'; Value = $Short; Hours = 2 }, @{ Label = 'Weekly'; Value = $Week; Hours = 28 })) {
        $window = New-WidgetType QuotaWindow
        $window.Label = $item.Label
        $window.Remaining = $item.Value
        $window.GetType().GetField('Reset').SetValue($window, $now.AddHours($item.Hours))
        $pool.Windows.Add($window)
    }
    $pools.Add($pool)
    $field.SetValue($sample, $pools)
    $sample.Updated = $Timestamp
    $sample
}
function Write-Preview([string]$File, [int]$Width) {
    $layout = $instance.Content
    $layout.Measure([Windows.Size]::new($Width, 600))
    $height = [int][Math]::Ceiling($layout.DesiredSize.Height)
    $layout.Arrange([Windows.Rect]::new(0, 0, $Width, $height))
    $layout.UpdateLayout()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($Width, $height, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($layout)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create((Join-Path $OutputDirectory $File))
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
}
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$null = $overview.Invoke($instance, [object[]]@($now))
Assert-Equal '3 connecting' $status.Text
$failure = New-WidgetType QuotaReading
$failure.Problem = 'Sample provider temporarily unavailable.'
Invoke-Reading $claude $failure
Assert-Equal '1 unavailable  ·  2 connecting' $status.Text
Invoke-Reading $codex (New-QuotaSample $now 74 21)
Invoke-Reading $antigravity (New-QuotaSample ($now.AddMinutes(-12)) 46 93)
Assert-Equal 4 $resets.Count
Invoke-Reading $antigravity $failure
Assert-Equal '1 current  ·  1 saved  ·  1 unavailable' $status.Text
Assert-Equal 2 $resets.Count
Assert-Equal $true $antigravity.IsSavedReading
Assert-Equal ($now.AddMinutes(-12)) $antigravity.Latest.Updated
Write-Preview 'mixed-readings.png' 360
Write-Preview 'mixed-readings-minimum-width.png' 300
Invoke-Reading $antigravity (New-QuotaSample $now 42 90)
Invoke-Reading $claude (New-QuotaSample $now 7 52)
Assert-Equal '3 current' $status.Text
Assert-Equal 6 $resets.Count
Assert-Equal $false $antigravity.IsSavedReading
Write-Preview 'all-current.png' 360
Write-Output 'Windows WPF presentation checks passed with synthetic data.'

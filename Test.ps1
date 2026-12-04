$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
$out = Join-Path ([IO.Path]::GetTempPath()) ("widget-tests-" + [guid]::NewGuid().ToString('N') + ".exe")
try {
    & $compiler /nologo /target:exe /warnaserror+ /checked+ "/out:$out" `
        "/reference:$framework\System.Web.Extensions.dll" `
        "$root\app\QuotaSources.cs" "$root\app\ClaudeQuota.cs" "$root\app\QuotaUpdates.cs" `
        "$root\tests\QuotaRegression.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Regression test compilation failed.' }
    & $out
    if ($LASTEXITCODE -ne 0) { throw 'Quota regressions failed.' }
} finally {
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out }
}

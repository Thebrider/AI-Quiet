$ErrorActionPreference='Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$src = Join-Path $PSScriptRoot '..\src'
$output = Join-Path $PSScriptRoot 'Integration.exe'
& "$PSScriptRoot\build.ps1"
$oldTmp = $env:TMP
$oldTemp = $env:TEMP
try {
    $env:TMP = $env:TEMP = $PSScriptRoot
    # Watcher assigns Dictation.NextCheck in production. This suite drives the mock directly.
    & "$framework\csc.exe" /nologo /target:exe /platform:x64 /define:TEST /nowarn:0649 /codepage:65001 /optimize+ /main:AIQuiet.Integration "/out:$output" "/r:$wpf\WindowsBase.dll" "/r:$wpf\UIAutomationClient.dll" "/r:$wpf\UIAutomationTypes.dll" "$PSScriptRoot\Integration.cs" "$src\Controls.cs" "$src\CaptureProbe.cs" "$src\HermesAudio.cs" "$src\Lease.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Integration test compilation failed' }
    & $output
    if ($LASTEXITCODE -ne 0) { throw 'Integration test failed' }
}
finally {
    $env:TMP=$oldTmp
    $env:TEMP=$oldTemp
}

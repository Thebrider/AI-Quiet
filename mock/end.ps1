$ErrorActionPreference='Stop'
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path -LiteralPath "$fx\csc.exe")) {
    throw 'These tests require the .NET Framework 4.x compiler for 64-bit Windows.'
}
$files=Get-ChildItem -LiteralPath "$PSScriptRoot\..\src" -Filter '*.cs' | Where-Object Name -ne 'Tray.cs' | Select-Object -ExpandProperty FullName
$oldTmp=$env:TMP
$oldTemp=$env:TEMP
try {
    $env:TMP=$env:TEMP=$PSScriptRoot
    & "$fx\csc.exe" /nologo /target:exe /platform:x64 /main:EndTests /nowarn:0649 /codepage:65001 "/out:$PSScriptRoot\EndTests.exe" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\UIAutomationClient.dll" "/r:$fx\WPF\UIAutomationTypes.dll" $files "$PSScriptRoot\EndTests.cs"
    if ($LASTEXITCODE -ne 0){throw 'End test compilation failed'}
    & "$PSScriptRoot\EndTests.exe"
    if ($LASTEXITCODE -ne 0){throw 'End test failed'}
}
finally {
    $env:TMP=$oldTmp
    $env:TEMP=$oldTemp
}

$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$out = Join-Path $PSScriptRoot '..\AIQuiet.exe'
if (-not (Test-Path -LiteralPath "$fx\csc.exe")) {
    throw 'Build requires the .NET Framework 4.x compiler on x64 Windows.'
}
$files = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Select-Object -ExpandProperty FullName
& "$fx\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$out" "/win32icon:$PSScriptRoot\..\assets\AIQuiet.ico" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\UIAutomationClient.dll" "/r:$fx\WPF\UIAutomationTypes.dll" /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll $files
if ($LASTEXITCODE -ne 0) {throw 'Build failed'}

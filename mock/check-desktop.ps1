$ErrorActionPreference='Stop'
$fx=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$files=Get-ChildItem -LiteralPath "$PSScriptRoot\..\src" -Filter '*.cs' | Where-Object Name -ne 'Tray.cs' | Select-Object -ExpandProperty FullName
& "$fx\csc.exe" /nologo /target:exe /nowarn:0649 /codepage:65001 "/out:$PSScriptRoot\CheckDesktop.exe" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\UIAutomationClient.dll" "/r:$fx\WPF\UIAutomationTypes.dll" $files "$PSScriptRoot\CheckDesktop.cs"
if ($LASTEXITCODE -ne 0){throw 'Build failed'}
& "$PSScriptRoot\CheckDesktop.exe"

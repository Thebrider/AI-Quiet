$ErrorActionPreference='Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
if (!(Test-Path -LiteralPath "$framework\csc.exe") -or !(Test-Path -LiteralPath "$wpf\PresentationFramework.dll")) {
    throw 'VoiceMock needs 64-bit Windows with the .NET Framework 4.x compiler and WPF.'
}
$oldTmp = $env:TMP
$oldTemp = $env:TEMP
try {
    $env:TMP = $env:TEMP = $PSScriptRoot
    & "$framework\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ "/out:$PSScriptRoot\VoiceMock.exe" "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" "/r:$wpf\UIAutomationTypes.dll" "/r:$wpf\UIAutomationProvider.dll" /r:System.Xaml.dll "$PSScriptRoot\VoiceMock.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Mock compilation failed' }
}
finally {
    $env:TMP=$oldTmp
    $env:TEMP=$oldTemp
}

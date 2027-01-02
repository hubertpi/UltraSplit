param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$null = New-Item -ItemType Directory -Force $OutputDirectory
$exe = Join-Path $OutputDirectory 'UltraSplit.exe'
$wpf = Join-Path (Split-Path $compiler) WPF
& $compiler "/r:$wpf\UIAutomationClient.dll" "/r:$wpf\UIAutomationTypes.dll" "/r:$wpf\WindowsBase.dll" /nologo /target:winexe /platform:anycpu /optimize+ "/out:$exe" "/win32manifest:$PSScriptRoot\app.manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\UltraSplit.cs" "$PSScriptRoot\WindowBars.cs" "$PSScriptRoot\ShellBars.cs" "$PSScriptRoot\NativeTray.cs" "$PSScriptRoot\LocalStart.cs" "$PSScriptRoot\WindowPreviews.cs" "$PSScriptRoot\WindowIdentities.cs" "$PSScriptRoot\BarSurface.cs"
if ($LASTEXITCODE) { throw 'UltraSplit build failed' }
Write-Output $exe

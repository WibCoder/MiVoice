$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
New-Item -ItemType Directory -Force "$PSScriptRoot\bin" | Out-Null
$refs = @('Windows.Foundation','Windows.Devices','Windows.Storage') | ForEach-Object { '/r:' + (Join-Path $metadata ($_ + '.winmd')) }
$refs += '/r:' + (Join-Path $framework 'System.Runtime.WindowsRuntime.dll')
$refs += '/r:' + (Join-Path $framework 'System.Runtime.InteropServices.WindowsRuntime.dll')
$refs += Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Runtime\*\System.Runtime.dll" | ForEach-Object { '/r:' + $_.FullName }
$refs += Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech\*\System.Speech.dll" | ForEach-Object { '/r:' + $_.FullName }
$refs += '/r:System.Windows.Forms.dll'
$refs += '/r:System.Drawing.dll'
$refs += '/r:System.Web.Extensions.dll'
$refs += '/r:' + (Join-Path $framework 'netstandard.dll')
$managed = @('Microsoft.ML.OnnxRuntime.dll','System.Memory.dll','System.Buffers.dll','System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll')
foreach($file in $managed) { $refs += '/r:' + (Join-Path "$PSScriptRoot\deps" $file) }
$sources = Get-ChildItem "$PSScriptRoot\*.cs" | ForEach-Object FullName
& "$framework\csc.exe" /nologo /target:exe /platform:x64 /optimize+ /win32manifest:"$PSScriptRoot\app.manifest" /out:"$PSScriptRoot\bin\XiaomiRemoteVoice.exe" $refs $sources
if ($LASTEXITCODE -ne 0) { throw "C# build failed: $LASTEXITCODE" }
Get-ChildItem "$PSScriptRoot\deps\*.dll" | Copy-Item -Destination "$PSScriptRoot\bin"

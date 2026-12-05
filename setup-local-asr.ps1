$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$modelRoot = Join-Path $PSScriptRoot 'models\sensevoice'
$packageRoot = Join-Path $PSScriptRoot 'deps\downloads'
New-Item -ItemType Directory -Force $modelRoot,$packageRoot | Out-Null
$revision = '2365baeacb507f821a0c8120fcee3d484dba7a07'
$base = "https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17/resolve/$revision"
foreach ($file in @('model.int8.onnx','tokens.txt','LICENSE')) {
    $target = Join-Path $modelRoot $file
    if (!(Test-Path -LiteralPath $target)) {
        Write-Output "Downloading model data: $file from HuggingFace k2-fsa maintainer repository"
        Invoke-WebRequest "$base/$file" -OutFile "$target.partial" -TimeoutSec 300
        Move-Item -LiteralPath "$target.partial" -Destination $target
    }
    Get-Item -LiteralPath $target | Select-Object Name,Length
}
foreach ($package in @(@('microsoft.ml.onnxruntime','1.29.0'),@('microsoft.ml.onnxruntime.managed','1.29.0'),@('system.memory','4.5.5'),@('system.buffers','4.5.1'),@('system.numerics.vectors','4.5.0'),@('system.runtime.compilerservices.unsafe','4.5.3'))) {
    $id=$package[0]; $version=$package[1]
    $target = Join-Path $packageRoot "$id.$version.nupkg"
    $uri = "https://api.nuget.org/v3-flatcontainer/$id/$version/$id.$version.nupkg"
    if (!(Test-Path -LiteralPath $target)) {
        Write-Output "Downloading Microsoft official NuGet: $id $version"
        Invoke-WebRequest $uri -OutFile "$target.partial" -TimeoutSec 300
        Move-Item -LiteralPath "$target.partial" -Destination $target
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($target)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -match '(^|/)(LICENSE[^/]*|ThirdPartyNotices[^/]*)$') {
                $licenseDir=Join-Path "$PSScriptRoot\deps\licenses" "$id.$version"
                New-Item -ItemType Directory -Force $licenseDir | Out-Null
                $licensePath=Join-Path $licenseDir $entry.Name
                if(!(Test-Path -LiteralPath $licensePath)){[IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$licensePath)}
            }
            if ($entry.FullName.EndsWith('.nuspec')) {
                $reader = [IO.StreamReader]::new($entry.Open())
                try { Write-Output $reader.ReadToEnd() } finally { $reader.Dispose() }
            }
            if ($entry.FullName -match '^(lib/netstandard2.0/.*\.dll|runtimes/win-x64/native/.*\.dll)$') {
                Write-Output ("Available runtime file: " + $entry.FullName + " bytes=" + $entry.Length)
                $dest = Join-Path "$PSScriptRoot\deps" $entry.Name
                if (!(Test-Path -LiteralPath $dest)) { [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest) }
            }
        }
    } finally { $zip.Dispose() }
}
Write-Output 'ASR model and Microsoft runtime files downloaded.'

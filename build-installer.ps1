param(
    [string]$FfmpegPath = ''
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$build = Join-Path $root 'build'
$appOut = Join-Path $build 'app'
$ffmpegOut = Join-Path $build 'ffmpeg'

function Find-Ffmpeg {
    param([string]$Explicit)
    if ($Explicit) {
        if (Test-Path $Explicit) { return (Resolve-Path $Explicit).Path }
        throw "ffmpeg.exe не найден по пути: $Explicit"
    }

    if ($env:FFMPEG_PATH -and (Test-Path $env:FFMPEG_PATH)) {
        return (Resolve-Path $env:FFMPEG_PATH).Path
    }

    $command = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    $winget = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Gyan.FFmpeg*\ffmpeg-*\bin\ffmpeg.exe" -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($winget) { return $winget.FullName }

    throw 'ffmpeg.exe не найден. Установите FFmpeg (winget install Gyan.FFmpeg) или укажите -FfmpegPath.'
}

function Find-InnoCompiler {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    foreach ($candidate in @(
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe")) {
        if (Test-Path $candidate) { return $candidate }
    }

    throw 'ISCC.exe не найден. Установите Inno Setup 6.'
}

$ffmpeg = Find-Ffmpeg $FfmpegPath
$iscc = Find-InnoCompiler

Write-Host "FFmpeg: $ffmpeg"
Write-Host "Inno Setup: $iscc"

if (Test-Path $appOut) { Remove-Item $appOut -Recurse -Force }
New-Item -ItemType Directory -Force -Path $appOut, $ffmpegOut, (Join-Path $build 'installer') | Out-Null

Write-Host 'Сборка self-contained приложения...'
dotnet publish (Join-Path $root 'Skrinshoter\Skrinshoter.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=false `
    -p:DebugType=None -p:DebugSymbols=false `
    -o $appOut

Write-Host 'Подготовка FFmpeg...'
Copy-Item $ffmpeg (Join-Path $ffmpegOut 'ffmpeg.exe') -Force
$ffmpegRoot = Split-Path (Split-Path $ffmpeg -Parent) -Parent
$license = Join-Path $ffmpegRoot 'LICENSE'
$readme = Join-Path $ffmpegRoot 'README.txt'
if (-not (Test-Path $license)) { throw "Не найден LICENSE рядом с FFmpeg: $license" }
if (-not (Test-Path $readme)) { throw "Не найден README.txt рядом с FFmpeg: $readme" }
Copy-Item $license (Join-Path $ffmpegOut 'LICENSE.txt') -Force
Copy-Item $readme (Join-Path $ffmpegOut 'README.txt') -Force

Write-Host 'Сборка установщика...'
& $iscc (Join-Path $root 'installer\Skrinshoter.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC завершился с кодом $LASTEXITCODE" }

$setup = Join-Path $build 'installer\Skrinshoter_Setup_1.1.exe'
if (-not (Test-Path $setup)) { throw "Установщик не найден: $setup" }
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
Set-Content (Join-Path $build 'installer\SHA256.txt') "$hash  Skrinshoter_Setup_1.1.exe"
$size = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "SHA-256: $hash"
Write-Host "Готово: $setup ($size МБ)"

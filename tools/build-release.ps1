<#
.SYNOPSIS
  Собирает релиз клиента: публикация, апдейтер, zip и manifest.json с SHA256.

.EXAMPLE
  ./tools/build-release.ps1 -Version 1.0.1

  Результат в папке artifacts/:
    MuseumSpace-1.0.1.zip
    manifest.json
  Оба файла нужно приложить к GitHub Release с тегом v1.0.1.
#>
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    [string]$OutDir = 'artifacts'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$out      = Join-Path $repoRoot $OutDir
$stage    = Join-Path $out 'stage'
$updaterTmp = Join-Path $out 'updater'
$zipName  = "MuseumSpace-$Version.zip"
$zipPath  = Join-Path $out $zipName

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out | Out-Null

# 1. Клиент. Версию задаём явно: программа сравнивает её с тегом релиза,
#    поэтому AssemblyVersion обязан совпадать с версией релиза.
#    Папку публикации не переопределяем (-o), чтобы цель CleanupLibVLC
#    из MuseumClient.csproj отработала как обычно.
$client = Join-Path $repoRoot 'MuseumClient/MuseumClient.csproj'
dotnet publish $client -c Release `
    "-p:Version=$Version" "-p:AssemblyVersion=$Version.0" "-p:FileVersion=$Version.0"
if ($LASTEXITCODE -ne 0) { throw 'Публикация клиента не удалась.' }

$publishDir = Join-Path $repoRoot 'MuseumClient/bin/Release/net8.0-windows/publish'
if (-not (Test-Path $publishDir)) { throw "Не найдена папка публикации: $publishDir" }

Copy-Item $publishDir $stage -Recurse

# 2. Апдейтер: один exe, который кладём рядом с клиентом.
$updater = Join-Path $repoRoot 'MuseumUpdater/MuseumUpdater.csproj'
dotnet publish $updater -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -o $updaterTmp
if ($LASTEXITCODE -ne 0) { throw 'Публикация апдейтера не удалась.' }

Copy-Item (Join-Path $updaterTmp 'MuseumUpdater.exe') $stage -Force
Remove-Item $updaterTmp -Recurse -Force

# pdb в релиз не нужны
Get-ChildItem $stage -Recurse -Filter *.pdb | Remove-Item -Force

# 3. Zip (корень архива = корень папки программы)
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stage, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# 4. manifest.json: SHA256 архива и каждого файла (пути через "/")
$stageFull = (Resolve-Path $stage).Path.TrimEnd('\', '/')
$files = [ordered]@{}
Get-ChildItem $stageFull -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative = $_.FullName.Substring($stageFull.Length + 1).Replace('\', '/')
    $files[$relative] = (Get-FileHash $_.FullName -Algorithm SHA256).Hash
}

$manifest = [ordered]@{
    version = $Version
    archive = [ordered]@{
        name   = $zipName
        sha256 = (Get-FileHash $zipPath -Algorithm SHA256).Hash
    }
    files   = $files
}

$manifestPath = Join-Path $out 'manifest.json'
$manifest | ConvertTo-Json -Depth 5 | Set-Content -Path $manifestPath -Encoding UTF8

Remove-Item $stage -Recurse -Force

Write-Host ''
Write-Host "Готово: $zipPath"
Write-Host "        $manifestPath"
Write-Host "Файлов в манифесте: $($files.Count)"

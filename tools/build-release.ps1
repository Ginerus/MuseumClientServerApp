<#
.SYNOPSIS
  Собирает релиз клиента для win-x64 и win-x86: публикация, апдейтер, zip и manifest с SHA256.

.EXAMPLE
  ./tools/build-release.ps1 -Version 1.0.1

  Результат в папке artifacts/:
    MuseumSpace-win-x64.zip   manifest-win-x64.json
    MuseumSpace-win-x86.zip   manifest-win-x86.json
  Эти файлы прикладываются к GitHub Release с тегом client-v1.0.1.

.PARAMETER SelfContained
  Укажите, если клиент у вас публикуется вместе со средой .NET (self-contained).
  Тогда и апдейтер будет самодостаточным и запустится на компьютере без установленного .NET.
#>
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    [string[]]$Runtimes = @('win-x64', 'win-x86'),

    [switch]$SelfContained,

    [string]$OutDir = 'artifacts'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent $PSScriptRoot
$out      = Join-Path $repoRoot $OutDir
$client   = Join-Path $repoRoot 'MuseumClient/MuseumClient.csproj'
$updater  = Join-Path $repoRoot 'MuseumUpdater/MuseumUpdater.csproj'
$sc       = if ($SelfContained) { 'true' } else { 'false' }

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out | Out-Null

foreach ($rid in $Runtimes) {
    Write-Host ''
    Write-Host "=== $rid ==="

    $stage      = Join-Path $out "stage-$rid"
    $updaterTmp = Join-Path $out "updater-$rid"
    $zipName    = "MuseumSpace-$rid.zip"
    $zipPath    = Join-Path $out $zipName

    # 1. Клиент. Версию задаём явно: программа сравнивает её с тегом релиза,
    #    поэтому AssemblyVersion обязан совпадать с версией релиза.
    #    Папку публикации не переопределяем (-o), чтобы цель CleanupLibVLC
    #    из MuseumClient.csproj отработала как обычно.
    dotnet publish $client -c Release -r $rid --self-contained $sc `
        "-p:Version=$Version" "-p:AssemblyVersion=$Version.0" "-p:FileVersion=$Version.0"
    if ($LASTEXITCODE -ne 0) { throw "Публикация клиента ($rid) не удалась." }

    $publishDir = Join-Path $repoRoot "MuseumClient/bin/Release/net8.0-windows/$rid/publish"
    if (-not (Test-Path $publishDir)) { throw "Не найдена папка публикации: $publishDir" }

    Copy-Item $publishDir $stage -Recurse

    # 2. Апдейтер той же разрядности: один exe рядом с клиентом.
    $updaterArgs = @('-c', 'Release', '-r', $rid, '--self-contained', $sc,
                     '-p:PublishSingleFile=true', '-o', $updaterTmp)
    if ($SelfContained) { $updaterArgs += '-p:EnableCompressionInSingleFile=true' }

    dotnet publish $updater @updaterArgs
    if ($LASTEXITCODE -ne 0) { throw "Публикация апдейтера ($rid) не удалась." }

    Copy-Item (Join-Path $updaterTmp 'MuseumUpdater.exe') $stage -Force
    Remove-Item $updaterTmp -Recurse -Force

    # pdb в релиз не нужны
    Get-ChildItem $stage -Recurse -Filter *.pdb | Remove-Item -Force

    # 3. Zip (корень архива = корень папки программы)
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stage, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    # 4. manifest: SHA256 архива и каждого файла (пути через "/")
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

    $manifestPath = Join-Path $out "manifest-$rid.json"
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -Path $manifestPath -Encoding UTF8

    Remove-Item $stage -Recurse -Force

    Write-Host "Готово: $zipPath"
    Write-Host "        $manifestPath ($($files.Count) файлов)"
}

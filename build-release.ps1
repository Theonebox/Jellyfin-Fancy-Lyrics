# Builds a release: FancyLyrics_<version>.zip (what Jellyfin downloads) and its entry in
# manifest.json (the plugin repository/catalog file).
#
#   .\build-release.ps1 -Changelog "What changed"
#
# The version comes from the project file. Upload the zip to a GitHub release tagged
# v<major.minor> (e.g. v1.0); the manifest's sourceUrl points there.
param(
    [string]$Changelog = 'See the README for the full list of changes.',
    [string]$Repository = 'Theonebox/Jellyfin-Fancy-Lyrics',
    [string]$TargetAbi = '12.4.0.0'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'Jellyfin.Plugin.FancyLyrics.csproj'

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'No <Version> in the project file.' }
$short = ($version -split '\.')[0..1] -join '.'

dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$output = Join-Path $root 'bin\Release\net10.0'
$staging = Join-Path $root "obj\release\$version"
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force $staging | Out-Null

# The plugin and the two libraries it ships with. Jellyfin's own assemblies (and ICU4N,
# which Jellyfin already has) are not included.
foreach ($file in 'Jellyfin.Plugin.FancyLyrics.dll', 'YamlDotNet.dll', 'LibNMeCab.dll') {
    Copy-Item (Join-Path $output $file) $staging
}
Copy-Item (Join-Path $root 'images\banner.png') $staging

$timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
$guid = 'b2e65112-c37d-4629-b41e-b0aa23693933'
$description = 'Apple Music style, word-by-word animated lyrics for the Jellyfin web client.'
$overview = 'Replaces the lyrics screen with big, spring-animated lyrics: word-by-word highlighting (real or estimated), a moving album-art background, interlude dots, duets and backing vocals, romanization, a per-song timing offset, fullscreen mode, and missing lyrics from LRCLIB, including a scheduled task that downloads the best lyrics for the whole library.'

$meta = [ordered]@{
    category    = 'General'
    changelog   = $Changelog
    description = $description
    guid        = $guid
    name        = 'Fancy Lyrics'
    overview    = $overview
    owner       = 'Theonebox'
    targetAbi   = $TargetAbi
    timestamp   = $timestamp
    version     = $version
    status      = 'Active'
    autoUpdate  = $true
    imagePath   = 'banner.png'
    assemblies  = @()
}
# UTF-8 without a BOM: Jellyfin can't parse meta.json with one.
[IO.File]::WriteAllText((Join-Path $staging 'meta.json'), ($meta | ConvertTo-Json), [Text.UTF8Encoding]::new($false))

$zipName = "FancyLyrics_$version.zip"
$zip = Join-Path $root $zipName
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip
$checksum = (Get-FileHash $zip -Algorithm MD5).Hash.ToLowerInvariant()

# manifest.json: one plugin, newest version first; an existing entry for this version is replaced.
$manifestPath = Join-Path $root 'manifest.json'
$entry = [ordered]@{
    version   = $version
    changelog = $Changelog
    targetAbi = $TargetAbi
    sourceUrl = "https://github.com/$Repository/releases/download/v$short/$zipName"
    checksum  = $checksum
    timestamp = $timestamp
}
$versions = @()
if (Test-Path $manifestPath) {
    $existing = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $versions = @($existing[0].versions | Where-Object { $_.version -ne $version })
}
$plugin = [ordered]@{
    guid        = $guid
    name        = 'Fancy Lyrics'
    description = $description
    overview    = $overview
    owner       = 'Theonebox'
    category    = 'General'
    imageUrl    = "https://raw.githubusercontent.com/$Repository/main/images/banner.png"
    versions    = @($entry) + $versions
}
$json = ConvertTo-Json @($plugin) -Depth 6
[IO.File]::WriteAllText($manifestPath, $json, [Text.UTF8Encoding]::new($false))

Write-Host "Built $zipName (MD5 $checksum) and updated manifest.json."

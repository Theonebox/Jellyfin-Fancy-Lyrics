# Builds Fancy Lyrics and copies it into the local test server's plugin folder
# (..\Jellyfin\data\plugins\FancyLyrics_dev). Restart the server afterwards:
# Jellyfin only loads plugins at startup.
$ErrorActionPreference = 'Stop'

$project = $PSScriptRoot
$server = Join-Path (Split-Path $project -Parent) 'Jellyfin'

if (Get-Process jellyfin -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$server*" }) {
    throw 'The test server is running and has the plugin DLL locked. Stop it first (Ctrl+C in its window).'
}

dotnet build (Join-Path $project 'Jellyfin.Plugin.FancyLyrics.csproj') -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$target = Join-Path $server 'data\plugins\FancyLyrics_dev'
New-Item -ItemType Directory -Force $target | Out-Null
$output = Join-Path $project 'bin\Release\net10.0'
# The plugin plus its own dependencies: YamlDotNet (LRCLIB's word-timed lyrics) and LibNMeCab
# (Japanese romanization). Jellyfin's assemblies and ICU4N aren't in the output
# (ExcludeAssets=runtime), the server provides them.
Copy-Item (Join-Path $output 'Jellyfin.Plugin.FancyLyrics.dll'), (Join-Path $output 'Jellyfin.Plugin.FancyLyrics.pdb'), (Join-Path $output 'YamlDotNet.dll'), (Join-Path $output 'LibNMeCab.dll') $target -Force

$meta = [ordered]@{
    category    = 'General'
    changelog   = 'Local development build'
    description = 'Apple Music style, word-by-word animated lyrics for Jellyfin.'
    guid        = 'b2e65112-c37d-4629-b41e-b0aa23693933'
    name        = 'Fancy Lyrics'
    overview    = 'Local development build'
    owner       = 'Theonebox'
    targetAbi   = '12.4.0.0'
    timestamp   = (Get-Date).ToUniversalTime().ToString('o')
    version     = '99.0.0.0'
    status      = 'Active'
    autoUpdate  = $false
    assemblies  = @()
}
# UTF-8 without a BOM: Jellyfin can't parse meta.json with one.
[IO.File]::WriteAllText((Join-Path $target 'meta.json'), ($meta | ConvertTo-Json), [Text.UTF8Encoding]::new($false))

Write-Host "Installed Fancy Lyrics into $target"

#requires -Version 7.2
# A fresh, stopped ReadyM instance. The same process serves the lobby and all worlds.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$StockArchive,
    [Parameter(Mandatory)][string]$SdkFeed,
    [Parameter(Mandatory)][string]$Destination
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (![IO.Path]::IsPathFullyQualified($Destination)) { throw 'Choose an absolute destination path.' }
$Destination = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $Destination) { throw 'Choose a new folder. Existing installations are left intact.' }
$StockArchive = (Resolve-Path -LiteralPath $StockArchive).Path
$SdkFeed = (Resolve-Path -LiteralPath $SdkFeed).Path
if (!(Test-Path -LiteralPath $SdkFeed -PathType Container)) { throw 'The SDK feed must be a directory.' }
$rd = Split-Path $PSScriptRoot
$repo = Split-Path $rd
$content = "$repo/mod/Content"
$ui = "$repo/ui/CoopQuestSyncUI"
$target = 'mods/RedDiamond.Coop'
$loader = 'modloader/@APPDATA/Mods'
$world = "$loader/OblivionMp/world.sav"
$stockHash = '9AE458939BCDE523428021DE347CA02FC57249D02F718B16ABD5FB1CBD43B74C'
$seedHash = 'F7FFA55BA4414F5D578B2CC32A9A4D7FB1F19D64249A395065350E2B173111D7'

function Assert-SeamlessHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "Unexpected input or copy mismatch at $Path"
    }
}
Assert-SeamlessHash $StockArchive $stockHash
Assert-SeamlessHash "$content/prison-start.sav" $seedHash
Assert-SeamlessHash "$content/CoopQuestSync.esp" '5C1C9B62B3BA6D4CD85E6B55DF32125EE181ADC9690810ECA474D66DF80E9AE4'

# This build handles quest stage tokens only. The separate dialogue ESP and
# server-wide quest dispatcher both require features outside this host.
$assets = [ordered]@{ "$target/client/CoopQuestSync.esp" = "$content/CoopQuestSync.esp" }
foreach ($name in 'enabled.txt','Scripts/main.lua','Scripts/coop.lua','Scripts/opening.lua') {
    $assets["$loader/CoopQuestSyncUI/$name"] = "$ui/$name"
}
foreach ($path in $assets.Values) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing client file $path" }
}

$manifest = Get-Content -LiteralPath "$rd/readym/manifest.json" -Raw | ConvertFrom-Json
if ($manifest.uniqueId -cne 'RedDiamond.Coop' -or $manifest.version -notmatch '^\d+\.\d+\.\d+$' -or
    !($manifest.dependencies | Where-Object { $_.uniqueId -eq 'OblivionMP.SDK' -and $_.minimumVersion -eq '1.3.0' })) {
    throw 'Expected the RedDiamond.Coop manifest for ReadyM 1.3.0.'
}
& "$rd/package.ps1" -SdkFeed $SdkFeed
$package = "$rd/dist/Red-Diamond-Coop-$($manifest.version).zip"
$required = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
[void]$required.Add("$target/manifest.json")
foreach ($side in 'Server','Client') {
    foreach ($assembly in $side,'Common') {
        [void]$required.Add("$target/$($side.ToLowerInvariant())/RedDiamond.Coop.$assembly.dll")
    }
}
foreach ($name in 'index.html','app.js','style.css','crest.svg','red-diamond-wordmark.webp') {
    [void]$required.Add("$target/client/web/$name")
}
$names = @($required)
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($entry in $archive.Entries) {
        if (!$required.Remove($entry.FullName)) { throw "Unexpected or duplicate package entry $($entry.FullName)" }
    }
    if ($required.Count) { throw "Missing mod files $($required -join ', ')" }
} finally { $archive.Dispose() }

Assert-SeamlessHash $StockArchive $stockHash
[void](New-Item -ItemType Directory -Path $Destination)
[IO.Compression.ZipFile]::ExtractToDirectory($StockArchive,$Destination)
[IO.Compression.ZipFile]::ExtractToDirectory($package,$Destination)
foreach ($name in $names) {
    Assert-SeamlessHash "$Destination/$name" (Get-FileHash -LiteralPath "$rd/dist/$name").Hash
}
Assert-SeamlessHash "$Destination/$target/client/RedDiamond.Coop.Common.dll" (Get-FileHash -LiteralPath "$Destination/$target/server/RedDiamond.Coop.Common.dll").Hash
foreach ($name in $assets.Keys) {
    $output = Join-Path $Destination $name
    [void][IO.Directory]::CreateDirectory((Split-Path $output))
    [IO.File]::Copy($assets[$name],$output)
    Assert-SeamlessHash $output (Get-FileHash -LiteralPath $assets[$name]).Hash
}

# Keep the stock seed outside the launcher-managed tree. No existing player saves are imported.
$start = Join-Path $Destination $world
Assert-SeamlessHash $start '71DDC4403558FBAF8EB588B996D6A492BFF88D81FBE1A78113371203337F71AA'
[IO.File]::Move($start,(Join-Path $Destination 'coop-quest-sync-original-world.sav'))
[IO.File]::Copy("$content/prison-start.sav",$start)
Assert-SeamlessHash $start $seedHash

$configPath = Join-Path $Destination 'config.json'
$config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
$config.Server.Port = 9072
$config.Server.Password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(12))
$config.ServerList.Enabled = $false
$config.ServerList.MaxPlayers = 96
$config.Telemetry.Mode = 'Basic'
$config.Save.RootPath = 'saves'
[IO.File]::WriteAllText($configPath, ($config | ConvertTo-Json -Depth 12))
$data = Join-Path $Destination 'data/red-diamond-coop'
[void][IO.Directory]::CreateDirectory($data)
foreach ($marker in 'isolated-test-only','seamless-worlds') {
    [IO.File]::WriteAllText((Join-Path $data $marker),'')
}

$guide = @(
    'OBLIVION CO-OP     |     Presented by Red Diamond RP'
    'Co-op Quest Sync by Nicolas (Dashrendar2507)     |     Local preview'
    ''
    '1. Run Start Seamless Co-op.cmd. Keep its window open.'
    '2. In ReadyM, choose Direct Connect and enter 127.0.0.1:9072.'
    '   Use Server.Password in config.json. Keep the password private.'
    '3. Create a public or private room, join a public party, or continue'
    '   by room ID. A first visit to a private room needs its invite code.'
    '4. Wait for the selected world to load. Stay connected to this server.'
    '   Press Alt+L to reopen the room controls.'
    ''
    'This preview starts with an empty room list. Use test characters.'
    'Keep old worlds in their original folders. This is a new save format.'
    'Check appearance, equipment and quest progress across two test rooms.'
    'Custom spells, dynamic items and modded load orders have limitations.'
    'Public rooms are visible inside this lobby. Keep port forwarding off.'
    'Press Ctrl+C in the host window to save and stop all worlds.'
    'Wait for shutdown, then back up saves and data together.'
)
[IO.File]::WriteAllLines((Join-Path $Destination 'How to play.txt'),$guide,[Text.Encoding]::ASCII)
$launcher = @(
    '@echo off'
    'cd /d "%~dp0" || exit /b 1'
    'if not exist "data\red-diamond-coop\seamless-worlds" exit /b 1'
    'if not exist "data\red-diamond-coop\isolated-test-only" exit /b 1'
    'if exist "data\red-diamond-coop\story-hosts" exit /b 1'
    'echo Press Ctrl+C here to save and stop all worlds.'
    '".\server.exe"'
    'exit /b %errorlevel%'
)
[IO.File]::WriteAllLines((Join-Path $Destination 'Start Seamless Co-op.cmd'),$launcher,[Text.Encoding]::ASCII)
Write-Host "Installed Seamless Co-op $($manifest.version) at $Destination. The server is stopped."

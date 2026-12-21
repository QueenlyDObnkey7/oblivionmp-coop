#requires -Version 7.2
# Provision a new, stopped story server. Never upgrade an existing server in place.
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
if (Test-Path -LiteralPath $Destination) { throw 'Choose a fresh directory. Existing installations are left intact.' }
$StockArchive = (Resolve-Path -LiteralPath $StockArchive).Path
$SdkFeed = (Resolve-Path -LiteralPath $SdkFeed).Path
if (!(Test-Path -LiteralPath $SdkFeed -PathType Container)) { throw 'The SDK feed must be a directory.' }
$stockHash = '9AE458939BCDE523428021DE347CA02FC57249D02F718B16ABD5FB1CBD43B74C'
if ((Get-FileHash -LiteralPath $StockArchive -Algorithm SHA256).Hash -ne $stockHash) {
    throw 'Expected the reviewed ReadyM Windows 1.3.0 archive.'
}
$rd = Split-Path $PSScriptRoot
$template = Join-Path $Destination 'Template'
$lobby = Join-Path $Destination 'Lobby'
$manager = Join-Path $Destination 'Manager'
[void](New-Item -ItemType Directory -Path $Destination)
& "$PSScriptRoot/Build-Story.ps1" -StockArchive $StockArchive -Template $template -SdkFeed $SdkFeed
# Any extra save, quest or player file must prevent cloning this seed.
$hashes = [ordered]@{}
foreach ($file in (Get-ChildItem -LiteralPath $template -File -Recurse -Force)) {
    $name = [IO.Path]::GetRelativePath($template,$file.FullName).Replace('\','/')
    $hashes[$name] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}
[IO.File]::WriteAllText("$Destination/template-files.json", ($hashes | ConvertTo-Json -Compress))
& "$rd/package.ps1" -SdkFeed $SdkFeed

# The stock host has no campaign mod. Extract just the freshly built package alongside it.
$version = (Get-Content -LiteralPath "$rd/readym/manifest.json" -Raw | ConvertFrom-Json).version
$package = Join-Path $rd "dist/Red-Diamond-Coop-$version.zip"
$names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName
        if ($name -cnotmatch '^mods/RedDiamond\.Coop/[A-Za-z0-9_./-]+$' -or
            $name.Contains('..') -or !$names.Add($name)) { throw "Invalid lobby package entry $name" }
    }
    foreach ($required in 'manifest.json','client/RedDiamond.Coop.Client.dll','server/RedDiamond.Coop.Server.dll','client/web/index.html') {
        if (!$names.Contains("mods/RedDiamond.Coop/$required")) { throw "Incomplete lobby package, missing $required" }
    }
} finally { $archive.Dispose() }
if ((Get-FileHash -LiteralPath $StockArchive).Hash -ne $stockHash) { throw 'Stock archive changed during build.' }
[IO.Compression.ZipFile]::ExtractToDirectory($StockArchive,$lobby)
[IO.Compression.ZipFile]::ExtractToDirectory($package,$lobby)
foreach ($name in $names) {
    if ((Get-FileHash -LiteralPath "$lobby/$name").Hash -ne (Get-FileHash -LiteralPath "$rd/dist/$name").Hash) {
        throw "Installed file does not match build output $name"
    }
}
$configPath = Join-Path $lobby 'config.json'
$config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
$config.Server.Port = 9071
$config.Server.Password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(12))
$config.ServerList.Enabled = $false
$config.ServerList.MaxPlayers = 96
$config.Telemetry.Mode = 'Basic'
$config.Save.RootPath = 'saves'
[IO.File]::WriteAllText($configPath, ($config | ConvertTo-Json -Depth 12))

$data = Join-Path $lobby 'data/red-diamond-coop'
[void][IO.Directory]::CreateDirectory($data)
foreach ($marker in 'isolated-test-only','story-hosts') {
    [IO.File]::WriteAllText((Join-Path $data $marker),'')
}
[void](New-Item -ItemType Directory -Path (Join-Path $Destination 'Rooms'))
dotnet publish "$PSScriptRoot/StoryManager.csproj" -c Release -o $manager --no-self-contained -p:UseAppHost=false -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath "$manager/StoryManager.dll" -PathType Leaf)) {
    throw 'Story manager publish failed.'
}

$guide = @(
    'OBLIVION CO-OP     |     Presented by Red Diamond RP'
    'Co-op Quest Sync by Nicolas (Dashrendar2507)     |     Local preview'
    ''
    '1. Run Start Story Co-op.cmd and leave its window open.'
    '2. In ReadyM, use Direct Connect to 127.0.0.1:9071.'
    '   Find Server.Password in Lobby\config.json. Keep it private.'
    '3. Choose a public or private room, or continue by room ID.'
    '   Alt+L reopens the lobby. A private guest needs an invite code.'
    '4. Note the room address and its own password. Exit the game, restart'
    '   ReadyM and use Direct Connect again with those room details.'
    '   Room passwords are also in Rooms\<room ID without hyphens>\config.json.'
    '5. New characters begin in the prison, or catch up if the party escaped.'
    '   Enter skips the opening after one second. Return with the same account.'
    ''
    'Press Ctrl+C in the host window to save and stop all worlds. Let saving'
    'finish. Back up the entire installation together while stopped.'
    'Only start the command file. Never launch the server inside Template.'
    'This build displays local addresses. Do not port-forward this preview.'
)
[IO.File]::WriteAllLines((Join-Path $Destination 'How to play.txt'),$guide,[Text.Encoding]::ASCII)

# Create the launcher last so an incomplete installation cannot be started by accident.
$launcher = @(
    '@echo off'
    'cd /d "%~dp0" || exit /b 1'
    'echo Press Ctrl+C to shut down Story Co-op cleanly.'
    'dotnet Manager\StoryManager.dll'
    'exit /b %errorlevel%'
)
[IO.File]::WriteAllLines((Join-Path $Destination 'Start Story Co-op.cmd'),$launcher,[Text.Encoding]::ASCII)
Write-Host "Installed Story Co-op $version at $Destination. The lobby is stopped."

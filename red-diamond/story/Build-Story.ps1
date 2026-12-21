#requires -Version 7.0
# Creates one pristine offline template. Run each campaign from its own copy
# with its own working directory, password and server port.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$StockArchive,
    [Parameter(Mandatory)][string]$Template,
    [string]$SdkFeed,
    [switch]$SkipBuild
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (![IO.Path]::IsPathFullyQualified($Template)) { throw 'Choose an absolute template path.' }
$Template = [IO.Path]::GetFullPath($Template)
if (Test-Path -LiteralPath $Template) { throw 'The template destination already exists.' }
$StockArchive = (Resolve-Path -LiteralPath $StockArchive).Path
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$mod = Join-Path $repo 'mod'
$content = Join-Path $mod 'Content'
$ui = Join-Path $repo 'ui/CoopQuestSyncUI'
$target = 'mods/CoopQuestSync'
$loader = 'modloader/@APPDATA/Mods'
$world = "$loader/OblivionMp/world.sav"
$original = 'coop-quest-sync-original-world.sav'

function Assert-StoryHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "Unexpected story input or copy mismatch at $Path"
    }
}

# Only the reviewed ReadyM 1.3.0 Windows distribution and matching upstream data.
Assert-StoryHash $StockArchive '9AE458939BCDE523428021DE347CA02FC57249D02F718B16ABD5FB1CBD43B74C'
Assert-StoryHash "$content/prison-start.sav" 'F7FFA55BA4414F5D578B2CC32A9A4D7FB1F19D64249A395065350E2B173111D7'
Assert-StoryHash "$content/CoopQuestSync.esp" '5C1C9B62B3BA6D4CD85E6B55DF32125EE181ADC9690810ECA474D66DF80E9AE4'
Assert-StoryHash "$content/CoopQuestSyncDialogue.esp" 'AD169179A809D9FBF1C23991ACE5F755C28DC73FE26228A46B9D77BD0B283442'

if (!$SkipBuild) {
    $feed = @()
    if ($SdkFeed) {
        $feed = @('--source', (Resolve-Path -LiteralPath $SdkFeed).Path, '-p:NuGetAudit=false')
    }
    Push-Location -LiteralPath $mod
    try {
        dotnet build CoopQuestSync.sln -c Release --nologo @feed
        if ($LASTEXITCODE) { throw 'Story mod build failed.' }
    } finally { Pop-Location }
}

# Never copy a build directory, a client cache, an operator's config or a save tree.
$files = [ordered]@{ "$target/manifest.json" = "$content/manifest.json" }
foreach ($side in 'Server','Client') {
    $bin = "$mod/CoopQuestSync.$side/bin/Release/net10.0"
    foreach ($name in "CoopQuestSync.$side.dll",'CoopQuestSync.Common.dll') {
        $files["$target/$($side.ToLowerInvariant())/$name"] = "$bin/$name"
    }
}
foreach ($page in 'index.html','down.html','notice.html','travel.html') {
    $files["$target/client/web/$page"] = "$mod/CoopQuestSync.Client/web/$page"
}
foreach ($esp in 'CoopQuestSync.esp','CoopQuestSyncDialogue.esp') {
    $files["$target/client/$esp"] = "$content/$esp"
}
foreach ($name in 'enabled.txt','Scripts/main.lua','Scripts/coop.lua','Scripts/opening.lua') {
    $files["$loader/CoopQuestSyncUI/$name"] = "$ui/$name"
}
foreach ($file in $files.Values) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing story asset $file" }
}
$manifest = Get-Content -LiteralPath "$content/manifest.json" -Raw | ConvertFrom-Json
if ($manifest.uniqueId -ne 'CoopQuestSync' -or
    !($manifest.dependencies | Where-Object { $_.uniqueId -eq 'OblivionMP.SDK' -and $_.minimumVersion -eq '1.3.0' })) {
    throw 'The story manifest must target the ReadyM 1.3 SDK.'
}
Assert-StoryHash $files["$target/client/CoopQuestSync.Common.dll"] (Get-FileHash -LiteralPath $files["$target/server/CoopQuestSync.Common.dll"]).Hash

$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$zip = [IO.Compression.ZipFile]::OpenRead($StockArchive)
try {
    foreach ($entry in $zip.Entries) {
        if ($entry.Name -and !$expected.Add($entry.FullName)) {
            throw "Duplicate stock file $($entry.FullName)"
        }
    }
} finally { $zip.Dispose() }
foreach ($name in @($files.Keys) + @($original,"$target/server/config.json")) {
    if (!$expected.Add($name)) { throw "Story file collides with stock file $name" }
}
[void](New-Item -ItemType Directory -Path $Template)
[IO.Compression.ZipFile]::ExtractToDirectory($StockArchive, $Template)
$start = Join-Path $Template $world
Assert-StoryHash $start '71DDC4403558FBAF8EB588B996D6A492BFF88D81FBE1A78113371203337F71AA'
[IO.File]::Move($start,(Join-Path $Template $original))
[IO.File]::Copy("$content/prison-start.sav",$start)
Assert-StoryHash $start (Get-FileHash -LiteralPath "$content/prison-start.sav").Hash

foreach ($name in $files.Keys) {
    $dest = Join-Path $Template $name
    [void][IO.Directory]::CreateDirectory((Split-Path $dest))
    [IO.File]::Copy($files[$name],$dest)
    Assert-StoryHash $dest (Get-FileHash -LiteralPath $files[$name]).Hash
}
$configFile = Join-Path $Template 'config.json'
$config = Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json
$config.ServerList.Enabled = $false
$config.Telemetry.Mode = 'Basic'
$config.Save.RootPath = 'saves'
[IO.File]::WriteAllText($configFile, ($config | ConvertTo-Json -Depth 12))
$story = [ordered]@{
    NativeCampaign = $true
    AutoSync = $true
    WebPort = 0
    StateFile = 'coop-quest-sync-state.json'
}
[IO.File]::WriteAllText("$Template/$target/server/config.json", ($story | ConvertTo-Json))

foreach ($file in (Get-ChildItem -LiteralPath $Template -File -Recurse -Force)) {
    $name = [IO.Path]::GetRelativePath($Template, $file.FullName).Replace('\','/')
    if (!$expected.Remove($name)) { throw "Unexpected template file $name" }
}
if ($expected.Count) { throw "Incomplete template. Missing $($expected -join ', ')" }
Write-Host "Verified ReadyM 1.3.0 campaign template with CoopQuestSync $($manifest.version) at $Template"

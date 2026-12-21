# Run from PowerShell 7 with .NET 10 and Node.js 20+. A local SDK feed is optional.
param([string]$SdkFeed)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $feed = @()
    if ($SdkFeed) { $feed = @('--source', (Resolve-Path -LiteralPath $SdkFeed).Path, '-p:NuGetAudit=false') }
    foreach ($role in 'Server','Client') {
        dotnet build "readym/$role/$role.csproj" -c Release --nologo @feed
        if ($LASTEXITCODE) { throw "$role build failed" }
    }
    foreach ($test in 'camp-tests','journal-tests','room-tests','client-tests') {
        dotnet run --project $test -c Release
        if ($LASTEXITCODE) { throw "$test failed" }
    }
    foreach ($test in 'intro-tests','quest-tests','room-quest-tests','travel-tests','character-tests') {
        dotnet restore $test @feed --nologo
        if ($LASTEXITCODE) { throw "$test dependencies failed" }
        dotnet run --project $test -c Release --no-restore
        if ($LASTEXITCODE) { throw "$test failed" }
    }
    node --check web/app.js
    if ($LASTEXITCODE) { throw 'Invalid lobby script' }
    node test-preview.mjs
    if ($LASTEXITCODE) { throw 'Browser preview tests failed' }

    $dest = Join-Path $PSScriptRoot 'dist/mods/RedDiamond.Coop'
    $version = (Get-Content readym/manifest.json -Raw | ConvertFrom-Json).version
    $files = [ordered]@{ 'manifest.json' = 'readym/manifest.json' }
    foreach ($role in 'Server','Client') {
        foreach ($assembly in $role,'Common') {
            $name = "RedDiamond.Coop.$assembly.dll"
            $files["$($role.ToLowerInvariant())/$name"] = "readym/$role/bin/Release/net10.0/$name"
        }
    }
    foreach ($asset in 'index.html','app.js','style.css','crest.svg','red-diamond-wordmark.webp') {
        $files["client/web/$asset"] = "web/$asset"
    }
    foreach ($name in $files.Keys) {
        $out = Join-Path $dest $name
        [void][IO.Directory]::CreateDirectory((Split-Path $out))
        Copy-Item -LiteralPath $files[$name] -Destination $out
        if ((Get-FileHash -LiteralPath $out).Hash -ne (Get-FileHash -LiteralPath $files[$name]).Hash) {
            throw "Package verification failed for $name"
        }
    }
    $path = Join-Path $PSScriptRoot "dist/Red-Diamond-Coop-$version.zip"
    $zip = [IO.Compression.ZipArchive]::new([IO.File]::Create($path),[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files.Keys) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, (Join-Path $dest $name), "mods/RedDiamond.Coop/$name")
        }
    } finally { $zip.Dispose() }
    Get-FileHash -LiteralPath $path
} finally { Pop-Location }

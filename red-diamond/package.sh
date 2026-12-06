#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet build readym/Server/Server.csproj -c Release
dotnet build readym/Client/Client.csproj -c Release
dest=dist/mods/RedDiamond.Coop
mkdir -p "$dest/client/web" "$dest/server"
cp readym/manifest.json "$dest/"
cp readym/Client/bin/Release/net10.0/RedDiamond.Coop.{Client,Common}.dll "$dest/client/"
cp readym/Server/bin/Release/net10.0/RedDiamond.Coop.{Server,Common}.dll "$dest/server/"
cp web/* "$dest/client/web/"

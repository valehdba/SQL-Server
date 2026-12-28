#!/usr/bin/env bash
# Runs the unit tests and publishes the Windows executable using the .NET SDK container.
set -euo pipefail
cd "$(dirname "$0")"

docker run --rm -v "$PWD":/src -v sql2pg-nuget:/root/.nuget/packages -w /src \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 mcr.microsoft.com/dotnet/sdk:10.0 bash -euo pipefail -c '
    dotnet test tests/Sql2Pg.Tests --nologo
    dotnet build src/Sql2Pg.Cli -c Release --nologo
    dotnet publish src/Sql2Pg.App -c Release -r win-x64 --self-contained true --nologo \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
      -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
  '
ls -lh dist

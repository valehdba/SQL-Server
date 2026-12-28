# Builds the executable on Windows with a locally installed .NET 10 SDK.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet test tests/Sql2Pg.Tests
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet publish src/Sql2Pg.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
exit $LASTEXITCODE

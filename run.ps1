$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet restore TradingPropPnL.sln
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet test TradingPropPnL.Tests/TradingPropPnL.Tests.csproj --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet run --project TradingPropPnL/TradingPropPnL.csproj --no-restore
exit $LASTEXITCODE

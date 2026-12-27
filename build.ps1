# Builds Synqra into .\dist\Synqra.exe (one self-contained file, no .NET install needed on the target PC)
# and runs the engine tests first.
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

Write-Host "Running engine tests..." -ForegroundColor Cyan
dotnet run --project tests\Synqra.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed" }

Write-Host "Publishing..." -ForegroundColor Cyan
dotnet publish src\Synqra.App -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o dist
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }
Remove-Item dist\*.pdb -ErrorAction SilentlyContinue
Write-Host "Done: $PSScriptRoot\dist\Synqra.exe" -ForegroundColor Green

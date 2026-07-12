# Builds the Windows MSI locally, mirroring what .github/workflows/release.yml does on windows-latest.
# Usage: pwsh Packaging/windows/build-local.ps1 [-Version 1.2.0]
param(
    [string]$Version = "1.2.0"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path "$PSScriptRoot\..\..").Path
$publishDir = Join-Path $repoRoot "artifacts\publish\win-x64"
$outDir = Join-Path $repoRoot "artifacts\dist"

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

dotnet publish (Join-Path $repoRoot "PDFStudio.csproj") -c Release -r win-x64 --self-contained true `
    "-p:Version=$Version" -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

if (-not (Get-Command wix -ErrorAction SilentlyContinue)) {
    dotnet tool install --global wix
}
wix eula accept wix7 | Out-Null
wix extension add WixToolset.UI.wixext WixToolset.Util.wixext | Out-Null

wix build (Join-Path $repoRoot "Packaging\windows\Product.wxs") `
    -ext WixToolset.UI.wixext `
    -ext WixToolset.Util.wixext `
    -sw1077 `
    -arch x64 `
    -d "ProductVersion=$Version.0" `
    -d "PublishDir=$publishDir" `
    -d "RepoRoot=$repoRoot" `
    -out (Join-Path $outDir "PDFStudio-$Version-win-x64.msi")

Write-Host "Built $(Join-Path $outDir "PDFStudio-$Version-win-x64.msi")"

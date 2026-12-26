$ErrorActionPreference = "Stop"

$gameRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $gameRoot "..\..")).Path
$playerProject = Join-Path $repoRoot "KEngine.Player\KEngine.Player.csproj"
$assetsSource = Join-Path $gameRoot "Assets"
$output = Join-Path $gameRoot "Build"
$license = Join-Path $repoRoot "ThirdPartyLicenses\StirlingLabs.Assimp.Net-LICENSE.txt"

if (-not (Test-Path (Join-Path $assetsSource "Scenes\MainScene.json"))) {
    throw "SHUNT scene file is missing."
}

Write-Host "Publishing SHUNT for Windows x64..." -ForegroundColor Cyan
dotnet publish $playerProject --configuration Release --runtime win-x64 --self-contained true -p:PublishTrimmed=false --output $output
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$targetAssets = Join-Path $output "Assets"
if (Test-Path $targetAssets) {
    Remove-Item $targetAssets -Recurse -Force
}
Copy-Item $assetsSource $targetAssets -Recurse -Force
if (Test-Path $license) {
    Copy-Item $license (Join-Path $output "LICENSE-Assimp.txt") -Force
}

Write-Host ""
Write-Host "SHUNT build complete!" -ForegroundColor Green
Write-Host "Run: $output\KEngine.Player.exe"

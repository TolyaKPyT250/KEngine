$ErrorActionPreference = "Stop"

$gameRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $gameRoot "..\..")).Path
$playerProject = Join-Path $repoRoot "KEngine.Player\KEngine.Player.csproj"
$assetsSource = Join-Path $gameRoot "Assets"
$output = Join-Path $gameRoot "Build"

if (-not (Test-Path $playerProject)) {
    throw "KEngine.Player project was not found: $playerProject"
}

if (-not (Test-Path (Join-Path $assetsSource "Scenes\MainScene.json"))) {
    throw "Neon Circuit scene file is missing."
}

Write-Host "Publishing NEON CIRCUIT for Windows x64..." -ForegroundColor Cyan
dotnet publish $playerProject --configuration Release --runtime win-x64 --self-contained true -p:PublishTrimmed=false --output $output
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$targetAssets = Join-Path $output "Assets"
if (Test-Path $targetAssets) {
    Remove-Item $targetAssets -Recurse -Force
}
Copy-Item $assetsSource $targetAssets -Recurse -Force

Write-Host ""
Write-Host "Build complete!" -ForegroundColor Green
Write-Host "Run: $output\KEngine.Player.exe"

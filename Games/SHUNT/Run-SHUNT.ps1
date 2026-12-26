$ErrorActionPreference = "Stop"

$gameRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $gameRoot "..\..")).Path
$playerProject = Join-Path $repoRoot "KEngine.Player\KEngine.Player.csproj"
$scene = Join-Path $gameRoot "Assets\Scenes\MainScene.json"
$assets = Join-Path $gameRoot "Assets"

if (-not (Test-Path $scene)) {
    throw "SHUNT scene not found: $scene"
}

dotnet run --project $playerProject -- --scene $scene --assets $assets
if ($LASTEXITCODE -ne 0) {
    throw "KEngine Player exited with code $LASTEXITCODE"
}

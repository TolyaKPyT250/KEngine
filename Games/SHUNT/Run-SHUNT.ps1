$ErrorActionPreference = "Stop"

$gameRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $gameRoot "..\\..")).Path
$playerProject = Join-Path $repoRoot "KEngine.Player\\KEngine.Player.csproj"
$unityProject = Join-Path $gameRoot "UnitySource"
$unityScene = Join-Path $unityProject "Assets\\Scenes\\SampleScene.unity"
$manifest = Join-Path $gameRoot "Assets\\Scenes\\SampleScene.RebuildManifest.json"
$scene = Join-Path $gameRoot "Assets\\Scenes\\SampleScene.KEngine.json"
$assets = Join-Path $gameRoot "Assets"

if (-not (Test-Path $unityScene)) {
    throw "UnitySource submodule is missing. Run: git submodule update --init --recursive"
}
if (-not (Test-Path $manifest)) {
    python (Join-Path $gameRoot "Tools\\rebuild_scene.py") --unity-project $unityProject --scene Assets/Scenes/SampleScene.unity
    if ($LASTEXITCODE -ne 0) { throw "Unity scene manifest generation failed." }
}
if (-not (Test-Path $scene)) {
    python (Join-Path $gameRoot "Tools\\convert_scene.py") --manifest $manifest --output $scene
    if ($LASTEXITCODE -ne 0) { throw "KEngine scene conversion failed." }
}
python (Join-Path $gameRoot "Tools\\expand_prefabs.py") --manifest $manifest --scene $scene --unity-assets (Join-Path $unityProject "Assets")
if ($LASTEXITCODE -ne 0) { throw "Nested prefab expansion failed." }

$originalAssets = Join-Path $assets "OriginalUnity\\Assets"
if (-not (Test-Path $originalAssets)) {
    New-Item -ItemType Directory -Force $originalAssets | Out-Null
}
Copy-Item (Join-Path $unityProject "Assets\\*") $originalAssets -Recurse -Force

dotnet run --project $playerProject -- --scene $scene --assets $assets
if ($LASTEXITCODE -ne 0) {
    throw "KEngine Player exited with code $LASTEXITCODE"
}

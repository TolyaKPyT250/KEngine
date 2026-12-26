$ErrorActionPreference = "Stop"

$gameRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $gameRoot "..\..")).Path
$editorProject = Join-Path $repoRoot "KEngine.Editor\KEngine.Editor.csproj"
$unityProject = Join-Path $gameRoot "UnitySource"
$scene = Join-Path $gameRoot "Assets\Scenes\SampleScene.KEngine.json"
$assets = Join-Path $gameRoot "Assets"

if (-not (Test-Path $scene)) {
    if (-not (Test-Path (Join-Path $unityProject "Assets\Scenes\SampleScene.unity"))) {
        throw "UnitySource submodule is missing. Run: git submodule update --init --recursive"
    }
    python (Join-Path $gameRoot "Tools\rebuild_scene.py") --unity-project $unityProject --scene Assets/Scenes/SampleScene.unity
    if ($LASTEXITCODE -ne 0) { throw "Unity scene manifest generation failed." }
    python (Join-Path $gameRoot "Tools\convert_scene.py") --manifest (Join-Path $gameRoot "Assets\Scenes\SampleScene.RebuildManifest.json") --output $scene
    if ($LASTEXITCODE -ne 0) { throw "KEngine scene conversion failed." }
    python (Join-Path $gameRoot "Tools\expand_prefabs.py") --manifest (Join-Path $gameRoot "Assets\Scenes\SampleScene.RebuildManifest.json") --scene $scene --unity-assets (Join-Path $unityProject "Assets")
    if ($LASTEXITCODE -ne 0) { throw "Nested prefab expansion failed." }
}

$originalAssets = Join-Path $assets "OriginalUnity\Assets"
if (-not (Test-Path $originalAssets)) {
    New-Item -ItemType Directory -Force $originalAssets | Out-Null
    Copy-Item (Join-Path $unityProject "Assets\*") $originalAssets -Recurse -Force
}

dotnet run --project $editorProject -- --scene $scene --assets $assets
if ($LASTEXITCODE -ne 0) {
    throw "KEngine Editor exited with code $LASTEXITCODE"
}

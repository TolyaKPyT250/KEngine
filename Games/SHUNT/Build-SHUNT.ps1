$ErrorActionPreference = "Stop"

$gameRoot = $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $gameRoot "..\..")).Path
$playerProject = Join-Path $repoRoot "KEngine.Player\KEngine.Player.csproj"
$assetsSource = Join-Path $gameRoot "Assets"
$unityProject = Join-Path $gameRoot "UnitySource"
$output = Join-Path $gameRoot "Build"
$license = Join-Path $repoRoot "ThirdPartyLicenses\StirlingLabs.Assimp.Net-LICENSE.txt"

if (-not (Test-Path (Join-Path $unityProject "Assets\Scenes\SampleScene.unity"))) {
    throw "UnitySource submodule is missing. Run: git submodule update --init --recursive"
}

python (Join-Path $gameRoot "Tools\rebuild_scene.py") --unity-project $unityProject --scene Assets/Scenes/SampleScene.unity
if ($LASTEXITCODE -ne 0) { throw "Unity scene manifest generation failed." }
python (Join-Path $gameRoot "Tools\convert_scene.py") --manifest (Join-Path $assetsSource "Scenes\SampleScene.RebuildManifest.json") --output (Join-Path $assetsSource "Scenes\SampleScene.KEngine.json")
if ($LASTEXITCODE -ne 0) { throw "KEngine scene conversion failed." }

Write-Host "Publishing SHUNT for Windows x64..." -ForegroundColor Cyan
dotnet publish $playerProject --configuration Release --runtime win-x64 --self-contained true -p:PublishTrimmed=false --output $output
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$targetAssets = Join-Path $output "Assets"
if (Test-Path $targetAssets) { Remove-Item $targetAssets -Recurse -Force }
Copy-Item $assetsSource $targetAssets -Recurse -Force
$originalAssets = Join-Path $targetAssets "OriginalUnity\Assets"
New-Item -ItemType Directory -Force $originalAssets | Out-Null
Copy-Item (Join-Path $unityProject "Assets\*") $originalAssets -Recurse -Force
if (Test-Path $license) { Copy-Item $license (Join-Path $output "LICENSE-Assimp.txt") -Force }

Write-Host ""
Write-Host "SHUNT KEngine scene conversion build complete." -ForegroundColor Green
Write-Host "Run: $output\KEngine.Player.exe --scene Assets\Scenes\SampleScene.KEngine.json --assets Assets"

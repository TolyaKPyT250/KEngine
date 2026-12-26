#!/usr/bin/env python3
"""Build a loss-aware reconstruction manifest from a Unity YAML scene.

This does not pretend to convert Unity components into working KEngine systems.
It preserves the scene graph, local transforms, component type inventory, asset GUID
references and prefab overrides so the KEngine port can be rebuilt deliberately.
Only Python's standard library is required.
"""
from __future__ import annotations

import argparse
import json
import re
from collections import Counter
from pathlib import Path
from typing import Any

DOC_RE = re.compile(r"(?m)^--- !u!(\d+) &(-?\d+)(?: stripped)?\s*$")
GUID_RE = re.compile(r"guid:\s*([0-9a-f]{32})")
REF_RE = re.compile(r"\{fileID:\s*(-?\d+)(?:,\s*guid:\s*([0-9a-f]{32}))?(?:,\s*type:\s*(\d+))?\}")
VECTOR_RE = re.compile(r"\{x:\s*([^,}]+),\s*y:\s*([^,}]+),\s*z:\s*([^}]+)\}")
CLASS_NAMES = {
    1: "GameObject", 4: "Transform", 20: "Camera", 23: "MeshRenderer",
    33: "MeshFilter", 43: "Mesh", 54: "Rigidbody", 64: "MeshCollider",
    65: "BoxCollider", 81: "AudioListener", 82: "AudioSource",
    95: "Animator", 108: "Light", 114: "MonoBehaviour",
    120: "LineRenderer", 135: "SphereCollider", 136: "CapsuleCollider",
    143: "CharacterController", 156: "Terrain", 157: "LightmapSettings",
    196: "NavMeshSettings", 223: "Canvas", 224: "RectTransform",
    1001: "PrefabInstance",
}

def scalar(text: str, key: str, default: str = "") -> str:
    match = re.search(rf"(?m)^\s*{re.escape(key)}:\s*(.*?)\s*$", text)
    return match.group(1).strip().strip('"\'') if match else default

def reference_id(text: str, key: str, default: int = 0) -> int:
    match = re.search(rf"(?m)^\s*{re.escape(key)}:\s*\{{fileID:\s*(-?\d+)", text)
    return int(match.group(1)) if match else default

def vector(text: str, key: str, default: tuple[float, float, float]) -> list[float]:
    match = re.search(rf"(?m)^\s*{re.escape(key)}:\s*({{[^}}]+}})", text)
    if not match:
        return list(default)
    values = VECTOR_RE.search(match.group(1))
    if not values:
        return list(default)
    try:
        return [float(values.group(i).strip()) for i in range(1, 4)]
    except ValueError:
        return list(default)

def documents(text: str):
    matches = list(DOC_RE.finditer(text))
    for index, match in enumerate(matches):
        end = matches[index + 1].start() if index + 1 < len(matches) else len(text)
        yield int(match.group(1)), int(match.group(2)), text[match.end():end]

def guid_index(assets: Path) -> dict[str, str]:
    result: dict[str, str] = {}
    for meta in assets.rglob("*.meta"):
        try:
            content = meta.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        match = re.search(r"(?m)^guid:\s*([0-9a-f]{32})\s*$", content)
        if match:
            source = Path(str(meta)[:-5])
            result[match.group(1)] = source.relative_to(assets.parent).as_posix()
    return result

def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity-project", required=True, type=Path,
                        help="Root of the original Unity project (folder containing Assets)")
    parser.add_argument("--scene", default="Assets/Scenes/SampleScene.unity",
                        help="Scene path relative to the Unity project")
    parser.add_argument("--output", default="Games/SHUNT/Assets/Scenes/SampleScene.RebuildManifest.json",
                        help="Output manifest path")
    args = parser.parse_args()

    project = args.unity_project.resolve()
    assets = project / "Assets"
    scene_path = project / args.scene
    if not assets.is_dir():
        parser.error(f"Assets folder not found: {assets}")
    if not scene_path.is_file():
        parser.error(f"Unity scene not found: {scene_path}")

    source = scene_path.read_text(encoding="utf-8", errors="replace")
    docs = list(documents(source))
    guids = guid_index(assets)
    components: dict[int, tuple[int, str]] = {}
    game_objects: dict[int, dict[str, Any]] = {}
    transforms: dict[int, dict[str, Any]] = {}
    prefab_instances: list[dict[str, Any]] = []
    asset_refs: Counter[str] = Counter()
    unresolved: Counter[str] = Counter()

    for class_id, file_id, body in docs:
        if class_id == 1:
            component_ids = [int(x) for x in re.findall(r"(?m)^\s*-\s*component:\s*\{fileID:\s*(-?\d+)\}", body)]
            game_objects[file_id] = {
                "fileId": file_id,
                "name": scalar(body, "m_Name", f"GameObject_{file_id}"),
                "tag": scalar(body, "m_TagString", "Untagged"),
                "layer": int(scalar(body, "m_Layer", "0") or 0),
                "active": scalar(body, "m_IsActive", "1") != "0",
                "componentFileIds": component_ids,
            }
        elif class_id in (4, 224):
            owner = reference_id(body, "m_GameObject")
            parent = reference_id(body, "m_Father")
            children_match = re.search(r"(?ms)^\s*m_Children:\s*(?:\[(.*?)\]|\n((?:\s+-\s*\{fileID:\s*-?\d+\}\s*\n?)+))", body)
            children_text = (children_match.group(1) or "") + (children_match.group(2) or "") if children_match else ""
            children = [int(x) for x in re.findall(r"fileID:\s*(-?\d+)", children_text)]
            transforms[owner] = {
                "fileId": file_id,
                "parentFileId": parent,
                "childrenFileIds": children,
                "localPosition": vector(body, "m_LocalPosition", (0, 0, 0)),
                "localEulerAngles": vector(body, "m_LocalEulerAnglesHint", (0, 0, 0)),
                "localScale": vector(body, "m_LocalScale", (1, 1, 1)),
                "localRotation": {k: float(v) for k, v in re.findall(r"([xyzw]):\s*(-?[\d.eE+-]+)", re.search(r"(?m)^\s*m_LocalRotation:\s*\{([^}]+)\}", body).group(1))} if re.search(r"(?m)^\s*m_LocalRotation:\s*\{([^}]+)\}", body) else {},
            }
        elif class_id == 1001:
            source_match = re.search(r"(?m)^\s*m_SourcePrefab:\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})", body)
            guid = source_match.group(1) if source_match else ""
            modifications = []
            for block in re.findall(r"(?ms)^\s*-\s*target:\s*(\{[^}]+\})\s*\n(.*?)(?=^\s*-\s*target:|^\s*m_RemovedComponents:|^\s*m_RemovedGameObjects:|^\s*m_AddedGameObjects:|^\s*m_AddedComponents:|^\s*m_SourcePrefab:)", body):
                target, rest = block
                prop = scalar(rest, "propertyPath")
                value = scalar(rest, "value")
                ref = re.search(r"objectReference:\s*(\{[^}]+\})", rest)
                modifications.append({"target": target, "propertyPath": prop, "value": value,
                                      "objectReference": ref.group(1) if ref else ""})
            parent_match = re.search(r"(?m)^\s*m_TransformParent:\s*\{fileID:\s*(-?\d+)", body)
            prefab_instances.append({
                "fileId": file_id,
                "sourceGuid": guid,
                "sourcePath": guids.get(guid, ""),
                "parentTransformFileId": int(parent_match.group(1)) if parent_match else 0,
                "modifications": modifications,
            })
            if guid:
                asset_refs[guid] += 1
                if guid not in guids:
                    unresolved[guid] += 1

    # Associate component documents with their owning GameObject and collect external references.
    component_types: dict[int, list[str]] = {go_id: [] for go_id in game_objects}
    render_data: dict[int, dict[str, Any]] = {}
    for class_id, file_id, body in docs:
        if class_id in (1, 4, 224, 1001, 157, 196, 29, 104):
            continue
        owner = reference_id(body, "m_GameObject")
        if owner in component_types:
            component_types[owner].append(CLASS_NAMES.get(class_id, f"UnityClass_{class_id}"))
        for guid in GUID_RE.findall(body):
            asset_refs[guid] += 1
            if guid not in guids and not guid.startswith("0000000000000000"):
                unresolved[guid] += 1
        if class_id == 33 and owner:
            mesh_ref = re.search(r"(?m)^\s*m_Mesh:\s*(\{[^}]+\})", body)
            render_data.setdefault(owner, {})["meshReference"] = mesh_ref.group(1) if mesh_ref else ""
        elif class_id == 23 and owner:
            mats = re.findall(r"(?m)^\s*-\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})", body)
            render_data.setdefault(owner, {})["materialGuids"] = mats

    objects = []
    for go_id, go in game_objects.items():
        transform = transforms.get(go_id, {})
        component_ids = go.pop("componentFileIds")
        objects.append({
            **go,
            "transformFileId": transform.get("fileId", 0),
            "parentTransformFileId": transform.get("parentFileId", 0),
            "childrenTransformFileIds": transform.get("childrenFileIds", []),
            "localPosition": transform.get("localPosition", [0, 0, 0]),
            "localEulerAngles": transform.get("localEulerAngles", [0, 0, 0]),
            "localRotation": transform.get("localRotation", {}),
            "localScale": transform.get("localScale", [1, 1, 1]),
            "componentFileIds": component_ids,
            "components": component_types.get(go_id, []),
            "renderData": render_data.get(go_id, {}),
        })

    output = {
        "format": "KEngine.UnitySceneRebuildManifest",
        "formatVersion": 1,
        "sourceProject": project.name,
        "sourceScene": args.scene.replace("\\", "/"),
        "sceneDocumentCount": len(docs),
        "gameObjectCount": len(objects),
        "prefabInstanceCount": len(prefab_instances),
        "resolvedGuidCount": len(guids),
        "objects": objects,
        "prefabInstances": prefab_instances,
        "assetGuidIndex": guids,
        "assetReferenceCounts": dict(asset_refs),
        "unresolvedGuids": dict(unresolved),
        "notes": [
            "This is a reconstruction manifest, not a playable converted scene.",
            "Prefab instances are preserved as source GUIDs plus serialized overrides; prefab hierarchies must be expanded before final runtime conversion.",
            "Unity MonoBehaviour scripts, URP materials, Animator/Timeline graphs and UI behaviours require native KEngine implementations.",
        ],
    }
    destination = Path(args.output)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(json.dumps(output, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"Manifest: {destination}")
    print(f"Scene objects: {len(objects)}")
    print(f"Prefab instances: {len(prefab_instances)}")
    print(f"Resolved GUIDs: {len(guids)}")
    print(f"Unresolved GUIDs: {len(unresolved)}")
    print("Component types:")
    for name, count in Counter(c for obj in objects for c in obj["components"]).most_common():
        print(f"  {name}: {count}")
    return 0

if __name__ == "__main__":
    raise SystemExit(main())

#!/usr/bin/env python3
"""Convert a Unity scene reconstruction manifest into a KEngine scene JSON.

The converter keeps every scene GameObject, resolves imported FBX meshes through
Unity .meta GUIDs, composes the scene transform hierarchy and maps basic camera,
light and collider components. Unsupported Unity behaviours remain in the
manifest and are reported; this is a first runtime conversion pass, not a claim
that Unity MonoBehaviours or prefab graphs are fully emulated.
"""
from __future__ import annotations

import argparse
import json
import math
import re
from pathlib import Path
from typing import Any

REF_RE = re.compile(r"\{fileID:\s*(-?\d+)(?:,\s*guid:\s*([0-9a-f]{32}))?")

def quat_mul(a: tuple[float, float, float, float], b: tuple[float, float, float, float]):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw*bx + ax*bw + ay*bz - az*by,
            aw*by - ax*bz + ay*bw + az*bx,
            aw*bz + ax*by - ay*bx + az*bw,
            aw*bw - ax*bx - ay*by - az*bz)

def quat_from_euler(v: list[float]):
    x, y, z = (math.radians(n) * 0.5 for n in v)
    sx, cx, sy, cy, sz, cz = math.sin(x), math.cos(x), math.sin(y), math.cos(y), math.sin(z), math.cos(z)
    return (sx*cy*cz - cx*sy*sz, cx*sy*cz + sx*cy*sz,
            cx*cy*sz - sx*sy*cz, cx*cy*cz + sx*sy*sz)

def rotate(v: tuple[float, float, float], q: tuple[float, float, float, float]):
    x, y, z, w = q
    # q * (v, 0) * conjugate(q)
    ix, iy, iz = w*v[0] + y*v[2] - z*v[1], w*v[1] + z*v[0] - x*v[2], w*v[2] + x*v[1] - y*v[0]
    iw = -x*v[0] - y*v[1] - z*v[2]
    return (ix*w + iw*-x + iy*-z - iz*-y,
            iy*w + iw*-y + iz*-x - ix*-z,
            iz*w + iw*-z + ix*-y - iy*-x)

def euler_from_quat(q):
    x, y, z, w = q
    sinr = 2*(w*x + y*z); cosr = 1 - 2*(x*x + y*y)
    sinp = 2*(w*y - z*x)
    siny = 2*(w*z + x*y); cosy = 1 - 2*(y*y + z*z)
    pitch = math.copysign(math.pi/2, sinp) if abs(sinp) >= 1 else math.asin(sinp)
    return [math.degrees(math.atan2(siny, cosy)), math.degrees(pitch), math.degrees(math.atan2(sinr, cosr))]

def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--manifest", required=True, type=Path)
    ap.add_argument("--output", required=True, type=Path)
    ap.add_argument("--asset-prefix", default="OriginalUnity/Assets")
    args = ap.parse_args()
    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    objects = manifest.get("objects", [])
    by_transform = {int(o.get("transformFileId", 0)): o for o in objects if o.get("transformFileId")}
    guid_index: dict[str, str] = manifest.get("assetGuidIndex", {})
    world_cache: dict[int, tuple[list[float], list[float], list[float]]] = {}

    def world(o: dict[str, Any], visiting: set[int] | None = None):
        key = int(o.get("fileId", 0))
        if key in world_cache:
            return world_cache[key]
        visiting = visiting or set()
        if key in visiting:
            return o.get("localPosition", [0,0,0]), o.get("localEulerAngles", [0,0,0]), o.get("localScale", [1,1,1])
        visiting.add(key)
        lp = tuple(float(x) for x in o.get("localPosition", [0,0,0]))
        le = [float(x) for x in o.get("localEulerAngles", [0,0,0])]
        ls = tuple(float(x) for x in o.get("localScale", [1,1,1]))
        qraw = o.get("localRotation") or {}
        q = tuple(float(qraw.get(k, d)) for k, d in zip("xyzw", (0,0,0,1)))
        parent = by_transform.get(int(o.get("parentTransformFileId", 0)))
        if parent:
            pp, pe, ps = world(parent, visiting)
            pq = quat_from_euler(pe)
            scaled = (lp[0]*ps[0], lp[1]*ps[1], lp[2]*ps[2])
            rp = rotate(scaled, pq)
            pos = [pp[i] + rp[i] for i in range(3)]
            rotq = quat_mul(pq, q)
            rot = euler_from_quat(rotq)
            scale = [ps[i]*ls[i] for i in range(3)]
        else:
            pos, rot, scale = list(lp), le, list(ls)
        visiting.discard(key)
        world_cache[key] = (pos, rot, scale)
        return world_cache[key]

    converted = []
    skipped_meshes: dict[str, int] = {}
    for index, src in enumerate(objects):
        if not src.get("active", True):
            visible = False
        else:
            visible = True
        components = set(src.get("components", []))
        if "Transform" in components and len(components) == 1:
            # Empty transforms are still retained as hierarchy nodes.
            kind = "Empty"
        elif "Camera" in components:
            kind = "Camera"
        elif "Light" in components:
            kind = "Light"
        else:
            kind = "Cube"

        pos, rot, scale = world(src)
        render = src.get("renderData") or {}
        mesh_ref = REF_RE.search(render.get("meshReference", ""))
        model_path = ""
        if mesh_ref:
            guid = mesh_ref.group(2)
            if guid and guid in guid_index:
                relative = guid_index[guid].replace("\\", "/")
                if relative.startswith("Assets/"):
                    model_path = args.asset_prefix.rstrip("/") + "/" + relative[len("Assets/"):]
            if not model_path:
                skipped_meshes[src.get("name", "unnamed")] = skipped_meshes.get(src.get("name", "unnamed"), 0) + 1
        if model_path:
            kind = "Model"
        elif "MeshRenderer" in components or "MeshFilter" in components:
            kind = "Cube"

        collidable = bool(components.intersection({"BoxCollider", "MeshCollider", "CapsuleCollider", "SphereCollider", "CharacterController"}))
        item = {
            "Id": f"60000000-0000-4000-8000-{index+1:012d}",
            "Name": src.get("name") or f"GameObject_{src.get('fileId', index)}",
            "Type": kind,
            "Position": dict(zip(("X","Y","Z"), pos)),
            "Rotation": dict(zip(("X","Y","Z"), rot)),
            "Scale": dict(zip(("X","Y","Z"), scale)),
            "ScriptPath": "",
            "ModelPath": model_path,
            "Tag": "" if src.get("tag") == "Untagged" else src.get("tag", ""),
            "Visible": visible,
            "Color": {"X":0.30,"Y":0.34,"Z":0.38,"W":1.0},
            "InteractionType": "",
            "InteractionPrompt": "",
            "InteractionText": "",
            "DataId": "",
            "ColliderEnabled": collidable,
            "BlocksMovement": collidable,
            "IsTrigger": False,
            "ColliderSize": {"X":max(0.05,abs(scale[0])),"Y":max(0.05,abs(scale[1])),"Z":max(0.05,abs(scale[2]))},
            "ColliderCenter": {"X":0,"Y":0,"Z":0},
            "FieldOfView": 60.0,
            "LightEnabled": True,
            "LightRange": 14.0,
            "LightAngle": 65.0,
            "LightIntensity": 1.0,
        }
        converted.append(item)

    output = {
        "Name": "SHUNT — SampleScene (Unity scene reconstruction)",
        "Objects": converted,
        "Source": {
            "Project": manifest.get("sourceProject", "SHUNT"),
            "Scene": manifest.get("sourceScene", "Assets/Scenes/SampleScene.unity"),
            "UnityGameObjects": manifest.get("gameObjectCount", len(objects)),
            "PrefabInstancesNotExpanded": manifest.get("prefabInstanceCount", 0),
            "UnsupportedUnityComponents": True,
            "ConversionNotes": [
                "Transforms and direct scene mesh references are converted.",
                "Prefab instance hierarchies, Unity scripts, URP materials, textures, animation, audio and Timeline still require native KEngine systems.",
                "Original Unity assets are copied under Assets/OriginalUnity/Assets."
            ]
        }
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(output, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"KEngine scene: {args.output}")
    print(f"Converted objects: {len(converted)}")
    print(f"Direct FBX mesh references: {sum(bool(o['ModelPath']) for o in converted)}")
    print(f"Unresolved/direct mesh references: {sum(skipped_meshes.values())}")
    print(f"Prefab instances awaiting expansion: {manifest.get('prefabInstanceCount', 0)}")
    return 0

if __name__ == "__main__":
    raise SystemExit(main())

#!/usr/bin/env python3
"""Expand scene instances of Unity prefab assets into KEngine model objects.

This first pass recursively follows nested PrefabInstance -> source prefab links
until it reaches imported FBX assets. Scene-instance transform overrides are
preserved. Prefab-internal child transforms are not fully composed yet; the
report marks this limitation instead of claiming a lossless conversion.
"""
from __future__ import annotations

import argparse
import json
import re
from pathlib import Path
from typing import Any

SOURCE_RE = re.compile(r"(?m)^\s*m_SourcePrefab:\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})")
MOD_RE = re.compile(r"(?ms)^\s*-\s*target:\s*(\{[^}]+\})\s*\n(.*?)(?=^\s*-\s*target:|^\s*m_RemovedComponents:|^\s*m_RemovedGameObjects:|^\s*m_AddedGameObjects:|^\s*m_AddedComponents:|^\s*m_SourcePrefab:)")
COMPONENT_RE = re.compile(r"(?m)^--- !u!(\d+) &(-?\d+)")
def scene_vec(obj: dict[str, Any], key: str, default: tuple[float,float,float]) -> list[float]:
    value = obj.get(key)
    if isinstance(value, dict):
        return [float(value.get(axis, fallback)) for axis, fallback in zip("XYZ", default)]
    if isinstance(value, (list, tuple)) and len(value) >= 3:
        return [float(value[i]) for i in range(3)]
    return list(default)

def overrides(text: str) -> dict[str, str]:
    result: dict[str,str] = {}
    for _, block in MOD_RE.findall(text):
        p = re.search(r"(?m)^\s*propertyPath:\s*(.*?)\s*$", block)
        v = re.search(r"(?m)^\s*value:\s*(.*?)\s*$", block)
        if p and v:
            result[p.group(1).strip()] = v.group(1).strip()
    return result

def resolve(guid: str, guid_index: dict[str,str], assets: Path,
            stack: tuple[str,...]=()) -> list[tuple[str, dict[str,str]]]:
    if guid in stack:
        return []
    rel = guid_index.get(guid, "")
    if not rel:
        return []
    rel = rel.replace("\\", "/")
    if rel.lower().endswith(".fbx"):
        return [(rel, {})]
    if not rel.lower().endswith(".prefab"):
        return []
    path = assets.parent / rel
    if not path.is_file():
        return []
    text = path.read_text(encoding="utf-8", errors="replace")
    found: list[tuple[str,dict[str,str]]] = []
    # Ordinary prefab assets can contain MeshFilter components directly,
    # without any nested PrefabInstance document.
    docs = list(COMPONENT_RE.finditer(text))
    game_names: dict[int, str] = {}
    transforms: dict[int, dict[str, str]] = {}
    for index, doc in enumerate(docs):
        end = docs[index + 1].start() if index + 1 < len(docs) else len(text)
        block = text[doc.end():end]
        class_id = int(doc.group(1))
        if class_id == 1:
            name_match = re.search(r"(?m)^\s*m_Name:\s*(.*?)\s*$", block)
            if name_match:
                game_names[int(doc.group(2))] = name_match.group(1).strip().strip("\\\"'")
        elif class_id == 4:
            owner = re.search(r"(?m)^\s*m_GameObject:\s*\{fileID:\s*(-?\d+)", block)
            if owner:
                values = {}
                for source_key, target_key in (("m_LocalPosition","m_LocalPosition"),("m_LocalScale","m_LocalScale"),("m_LocalEulerAnglesHint","m_LocalEulerAnglesHint")):
                    vector_match = re.search(rf"(?m)^\s*{source_key}:\s*\{{([^}}]+)\}}", block)
                    if vector_match:
                        for axis, value in re.findall(r"([xyz]):\s*([^,}]+)", vector_match.group(1)):
                            values[target_key+"."+axis] = value.strip()
                transforms[int(owner.group(1))] = values
        elif class_id == 33:
            owner = re.search(r"(?m)^\s*m_GameObject:\s*\{fileID:\s*(-?\d+)", block)
            mesh = re.search(r"(?m)^\s*m_Mesh:\s*\{fileID:\s*-?\d+,\s*guid:\s*([0-9a-f]{32})", block)
            if owner and mesh:
                mesh_guid = mesh.group(1)
                mesh_path = guid_index.get(mesh_guid, "")
                if mesh_path.lower().endswith(".fbx"):
                    found.append((mesh_path, transforms.get(int(owner.group(1)), {})))
    for match in SOURCE_RE.finditer(text):
        nested_guid = match.group(1)
        # Each nested prefab's serialized overrides live in its own YAML document.
        start = text.rfind("--- !u!1001", 0, match.start())
        end_match = COMPONENT_RE.search(text, match.end())
        block = text[start:end_match.start() if end_match else len(text)] if start >= 0 else ""
        nested_overrides = overrides(block)
        for model_path, inner in resolve(nested_guid, guid_index, assets, stack + (guid,)):
            found.append((model_path, {**inner, **nested_overrides}))
    return found

def main() -> int:
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--manifest",required=True,type=Path)
    ap.add_argument("--scene",required=True,type=Path)
    ap.add_argument("--unity-assets",required=True,type=Path)
    ap.add_argument("--report",type=Path)
    args=ap.parse_args()
    manifest=json.loads(args.manifest.read_text(encoding="utf-8"))
    scene=json.loads(args.scene.read_text(encoding="utf-8"))
    guid_index=manifest.get("assetGuidIndex",{})
    by_transform={int(o.get("transformFileId",0)):o for o in manifest.get("objects",[]) if o.get("transformFileId")}
    cache={}
    def world(o, visiting=None):
        key=int(o.get("transformFileId",0))
        if key in cache:return cache[key]
        visiting=set() if visiting is None else visiting
        if key in visiting:return (scene_vec(o,"localPosition",(0,0,0)),scene_vec(o,"localEulerAngles",(0,0,0)),scene_vec(o,"localScale",(1,1,1)))
        visiting.add(key)
        p=scene_vec(o,"localPosition",(0,0,0)); r=scene_vec(o,"localEulerAngles",(0,0,0)); s=scene_vec(o,"localScale",(1,1,1))
        parent=by_transform.get(int(o.get("parentTransformFileId",0)))
        if parent:
            pp,pr,ps=world(parent,visiting)
            p=[pp[i]+p[i]*ps[i] for i in range(3)]
            r=[r[i]+pr[i] for i in range(3)]
            s=[s[i]*ps[i] for i in range(3)]
        visiting.discard(key);cache[key]=(p,r,s);return cache[key]
    existing_prefab_keys={o.get("DataId","") for o in scene.get("Objects",[]) if str(o.get("DataId","")).startswith("unity-prefab:")}
    added=[]; unresolved=[]; prefab_count=0
    for instance_index, instance in enumerate(manifest.get("prefabInstances",[])):
        guid=instance.get("sourceGuid","")
        source=guid_index.get(guid,"")
        if not source or not source.lower().endswith(".prefab"):continue
        prefab_count+=1
        leaves=resolve(guid,guid_index,args.unity_assets)
        if not leaves:
            unresolved.append({"source":source,"guid":guid})
            continue
        mods={m.get("propertyPath",""):m.get("value","") for m in instance.get("modifications",[])}
        def n(prefix,axis,default):
            try:return float(mods.get(prefix+"."+axis,default))
            except (TypeError,ValueError):return default
        local_p=[n("m_LocalPosition",a,0.0) for a in "xyz"]
        local_s=[n("m_LocalScale",a,1.0) for a in "xyz"]
        local_r=[n("m_LocalEulerAnglesHint",a,0.0) for a in "xyz"]
        parent=by_transform.get(int(instance.get("parentTransformFileId",0)))
        if parent:
            pp,pr,ps=world(parent)
            pos=[pp[i]+local_p[i]*ps[i] for i in range(3)]
            rot=[pr[i]+local_r[i] for i in range(3)]
            scale=[ps[i]*local_s[i] for i in range(3)]
        else:pos,rot,scale=local_p,local_r,local_s
        label=mods.get("m_Name",Path(source).stem)
        for leaf,inner in leaves:
            model_path="OriginalUnity/Assets/"+leaf.removeprefix("Assets/")
            prefab_key=f"unity-prefab:{instance.get('fileId', instance_index)}:{guid}:{leaf}"
            if prefab_key in existing_prefab_keys:continue
            def inner_number(prefix, axis, default):
                try:return float(inner.get(prefix+"."+axis, default))
                except (TypeError,ValueError):return default
            child_p=[inner_number("m_LocalPosition",a,0.0) for a in "xyz"]
            child_s=[inner_number("m_LocalScale",a,1.0) for a in "xyz"]
            child_r=[inner_number("m_LocalEulerAnglesHint",a,0.0) for a in "xyz"]
            final_p=[pos[i]+child_p[i]*scale[i] for i in range(3)]
            final_r=[rot[i]+child_r[i] for i in range(3)]
            final_s=[scale[i]*child_s[i] for i in range(3)]
            idx=len(scene.get("Objects",[]))+len(added)+1
            added.append({
                "Id":f"61000000-0000-4000-8000-{idx:012d}",
                "Name":label if len(leaves)==1 else f"{label} / {Path(leaf).stem}",
                "Type":"Model","Position":dict(zip("XYZ",final_p)),
                "Rotation":dict(zip("XYZ",final_r)),"Scale":dict(zip("XYZ",final_s)),
                "ScriptPath":"","ModelPath":model_path,"Tag":"","Visible":True,
                "Color":{"X":0.30,"Y":0.34,"Z":0.38,"W":1.0},
                "InteractionType":"","InteractionPrompt":"","InteractionText":"","DataId":prefab_key,
                "ColliderEnabled":False,"BlocksMovement":False,"IsTrigger":False,
                "ColliderSize":{"X":0.5,"Y":0.5,"Z":0.5},
                "ColliderCenter":{"X":0,"Y":0,"Z":0},"FieldOfView":60.0,
                "LightEnabled":True,"LightRange":14.0,"LightAngle":65.0,"LightIntensity":1.0,
            })
            existing_prefab_keys.add(prefab_key)
    scene["Objects"].extend(added)
    source_meta=scene.setdefault("Source",{})
    source_meta["NestedPrefabInstancesExpanded"]=prefab_count-len(unresolved)
    source_meta["NestedPrefabModelObjectsAdded"]=len(added)
    source_meta["NestedPrefabInstancesUnresolved"]=len(unresolved)
    source_meta.setdefault("ConversionNotes",[]).append(
        "Nested prefab expansion is a first pass: prefab-internal child transforms, removed/added overrides and multi-model relative transforms are not fully composed."
    )
    report={"prefabInstancesVisited":prefab_count,"modelObjectsAdded":len(added),"unresolved":unresolved,
            "note":"Prefab-internal child transforms are not fully composed in this pass."}
    args.scene.write_text(json.dumps(scene,ensure_ascii=False,indent=2),encoding="utf-8")
    serialized=json.dumps(report,ensure_ascii=False,indent=2)
    print(serialized)
    if args.report:
        args.report.parent.mkdir(parents=True,exist_ok=True)
        args.report.write_text(serialized+"\n",encoding="utf-8")
    return 0

if __name__=="__main__":
    raise SystemExit(main())

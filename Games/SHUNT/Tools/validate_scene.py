#!/usr/bin/env python3
"""Validate a generated KEngine scene and its referenced model assets.

This is an asset-integrity check, not a visual or gameplay test. It deliberately
reports unsupported/empty objects so a successful build cannot be mistaken for
a complete Unity port.
"""
from __future__ import annotations

import argparse
import json
from collections import Counter
from pathlib import Path


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scene", required=True, type=Path)
    parser.add_argument("--assets", required=True, type=Path,
                        help="KEngine Assets directory containing the scene's model paths")
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()

    document = json.loads(args.scene.read_text(encoding="utf-8"))
    objects = document.get("Objects", [])
    types = Counter(str(item.get("Type", "Unknown")) for item in objects)
    missing: list[dict[str, str]] = []
    model_objects = 0

    for item in objects:
        model_path = str(item.get("ModelPath") or "").strip()
        if not model_path:
            continue
        model_objects += 1
        relative = model_path.replace("\\\\", "/").replace("\\", "/")
        candidate = args.assets / relative
        if not candidate.is_file():
            missing.append({"object": str(item.get("Name", "<unnamed>")),
                            "modelPath": model_path})

    ids = [str(item.get("Id", "")) for item in objects]
    duplicate_ids = sorted(value for value, count in Counter(ids).items()
                           if value and count > 1)
    empty_ids = sum(not value for value in ids)

    report = {
        "scene": str(args.scene),
        "objectCount": len(objects),
        "typeCounts": dict(sorted(types.items())),
        "objectsWithModel": model_objects,
        "missingModelFiles": missing,
        "duplicateObjectIds": duplicate_ids,
        "objectsWithoutIds": empty_ids,
        "source": document.get("Source", {}),
        "checks": {
            "allModelFilesExist": not missing,
            "objectIdsUnique": not duplicate_ids and empty_ids == 0,
        },
        "scope": "Asset integrity only; does not validate rendering, materials, animation, audio or gameplay."
    }

    serialized = json.dumps(report, ensure_ascii=False, indent=2)
    print(serialized)
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(serialized + "\\n", encoding="utf-8")

    return 0 if all(report["checks"].values()) else 1


if __name__ == "__main__":
    raise SystemExit(main())

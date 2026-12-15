#!/usr/bin/env python3
"""Materialize the sandbox brush layout from the same authoritative map as the match.

Optional CLI arg is a map.json path. A standalone sandbox already ships the verified projection.
"""
import json
import math
import sys
from pathlib import Path

HERE = Path(__file__).resolve()
source = Path(sys.argv[1]) if len(sys.argv)>1 else HERE.parents[3]/"data"/"balance"/"map.json"
destination = HERE.parents[1]/"data"/"visual"/"brushes.json"
root = json.loads(source.read_text(encoding="utf-8"))
rows = root["brushes"]
if not isinstance(rows,list):
    raise ValueError(f"{source}: brushes must be an array")
out=[]
for i,row in enumerate(rows):
    if not isinstance(row,dict):
        raise ValueError(f"{source}: invalid brush row {i}")
    pos,radii=row.get("pos"),row.get("radii")
    for pair in (pos,radii):
        if not isinstance(pair,list) or len(pair)!=2 or not all(type(v) in (float,int) and math.isfinite(v) for v in pair):
            raise ValueError(f"{source}: invalid brush coordinates at row {i}")
    if min(radii)<=0:
        raise ValueError(f"{source}: non-positive brush radius at row {i}")
    out.append({"pos":pos,"radii":radii})
destination.parent.mkdir(parents=True,exist_ok=True)
destination.write_text(json.dumps(out,indent=2,ensure_ascii=False)+"\n",encoding="utf-8")
print(f"{len(out)} canonical brush ellipses synchronized")

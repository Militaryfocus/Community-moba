"""Renderer-only port of the reviewed Godot FreeMapArt placement list.

The three Court props have already been ported in SkirmishTerrain.cs.
This module derives only the remaining five models / sixty placements.
"""
import hashlib
import json
import math
from collections import Counter

SOURCE = "prototypes/ratibor_sandbox/scripts/view/free_map_art/layer.gd"
SOURCE_SHA256 = "76c15d92b92a33f2a82e33234875ab1d8b9e009c17bc8624fd8c2a8e58792e57"
OUTPUT = "ports/unity/Art/Map/free_map_dressing.json"
RIVER_SOURCES = {
    "prototypes/ratibor_sandbox/scripts/view/map_life.gd":
        "b96098d8b284a367acdbef04a11b5a4dbb5b171004c8ac6c98c870dff5bd8baa",
    "prototypes/ratibor_sandbox/scripts/view/map_life/foam.gdshader":
        "46c1e4dff3cf28d8a60de8d1fe5c8349e8cf01d6158180454dee2d62163ba388",
    "prototypes/ratibor_sandbox/scripts/view/free_map_art/current.gdshader":
        "720555f3947e118c329b8c490d2bf0e19a2962569814ba142f4d87026fc5321a",
}


def verify_river_sources(repo):
    for source, expected in RIVER_SOURCES.items():
        if hashlib.sha256((repo / source).read_bytes()).hexdigest() != expected:
            raise ValueError(f"Original river presentation changed: {source}; review the Unity port")

# Count and visible triangle cardinalities of the original WISPMERE GLBs.
PROPS = {
    "fern": (16, 80),
    "grass_tufts": (20, 54),
    "rock_medium": (16, 80),
    "lantern_post": (4, 142),
    "ruin_wall_low": (4, 397),
}


def dressing_layout(source_bytes):
    if hashlib.sha256(source_bytes).hexdigest() != SOURCE_SHA256:
        raise ValueError("Original FreeMapArt placements changed; review the Unity port")
    placements = []

    def at(asset, x, y, z, yaw, scale):
        # Same handedness conversion as export_woodland.gd and PlaceCourtProp.
        placements.append({
            "asset": asset,
            "x": x,
            "y": y,
            "z": -z,
            "yaw": 180.0 - math.degrees(yaw),
            "scale": scale,
        })

    for side in (-1, 1):
        for edge in (-1, 1):
            at("ruin_wall_low", 4.05 * edge, .02, 29.5 * side, .7 * edge * side, .57)
            at("lantern_post", 3.55 * edge, .02, 23.8 * side, math.pi * side, .67)
            at("grass_tufts", 12.8 * edge, .02, 22.8 * side, edge * 1.5, .54)
        for i in range(8):
            z = i * 7.6 - 26.6
            x = (16.15 + .28 * math.sin(z * .8)) * side
            at("fern", x, -.03, z, z + side * .9, .88)
            at("rock_medium", x + .50 * side, -.06, z + 1.85, z * .6, .62)
            at("grass_tufts", x - .38 * side, -.03, z + .88, z, .66)

    if Counter(row["asset"] for row in placements) != {name: n for name, (n, _) in PROPS.items()}:
        raise ValueError("FreeMapArt placement count changed")
    if any(not (-17 < p["x"] < 17 and -32 < p["z"] < 32) for p in placements):
        raise ValueError("Original decoration anchor outside the canonical arena")
    return (json.dumps({"sourceSha256": SOURCE_SHA256, "placements": placements},
                       ensure_ascii=False, indent=2, allow_nan=False) + "\n").encode()

#!/usr/bin/env python3
"""Сверка layout.json из 3D-пакета с docs/MAP.md и генерация scripts/view/rubezh_layout.gd.

В пакете z = y из MAP.md (синяя сторона на отрицательном z). Сцена песочницы использует
мировую Z = −y, перевод делает MapWorld.w(). Здесь координаты остаются как в MAP.md.
Запуск из корня репозитория: python3 prototypes/ratibor_sandbox/tools/make_layout.py
"""
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SB = os.path.abspath(os.path.join(HERE, ".."))
LAYOUT = os.path.join(SB, "assets", "rubezh", "maps", "layout.json")
OUT = os.path.join(SB, "scripts", "view", "rubezh_layout.gd")

# Эталон из docs/MAP.md (м): (модель, x, y).
EXPECT = [("core_blue", 0, -27), ("core_red", 0, 27), ("guardian", 0, 0),
          ("healing_stone", -13, 0), ("speed_stone", 13, 0)]
for team in ("blue", "red"):
    sign = -1 if team == "blue" else 1
    for x in (-5, 5):
        for y in (12.5, 20):
            EXPECT.append(("tower_" + team, x, sign * y))


def main():
    with open(LAYOUT, encoding="utf-8") as f:
        data = json.load(f)
    assert data["bounds"] == {"x": [-17, 17], "z": [-32, 32]}, "границы не по MAP.md"
    pl = data["placements"]
    for model, x, y in EXPECT:
        assert any(p["model"] == model and abs(p["x"] - x) < 1e-6 and abs(p["z"] - y) < 1e-6 for p in pl), (model, x, y)
    n_expected = len(EXPECT)
    fixed = {"core_blue", "core_red", "guardian", "healing_stone", "speed_stone", "tower_blue", "tower_red"}
    assert sum(1 for p in pl if p["model"] in fixed) == n_expected, "лишние или пропавшие объекты"

    def pts(model):
        return sorted((round(p["x"], 3), round(p["z"], 3)) for p in pl if p["model"] == model)

    def vec(model):
        return ", ".join("Vector2(%s, %s)" % (x, y) for x, y in pts(model))

    lines = ["class_name RubezhLayout", "extends RefCounted",
             "## Декор из 3D-пакета v0.3 (assets/rubezh/maps/layout.json), координаты как в MAP.md: Vector2(x, y).",
             "## Файл создаёт tools/make_layout.py, руками не править.", ""]
    for name, model in (("PINES", "pine"), ("ROCKS", "rock"), ("PALISADE", "palisade"),
                        ("NEUTRAL_GREEN", "neutral_green"), ("NEUTRAL_CYAN", "neutral_cyan")):
        lines.append("const %s: PackedVector2Array = [%s]" % (name, vec(model)))
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print("layout ok:", {m: len(pts(m)) for m in ("pine", "rock", "palisade", "neutral_green", "neutral_cyan")})
    # Проверка: деревья и камни не лезут на дорогу и на крупные объекты.
    bad = 0
    for model in ("pine", "rock"):
        for x, y in pts(model):
            if abs(x) < 3.5 and abs(y) < 31:
                bad += 1
            for m, bx, by in EXPECT:
                if math.hypot(x - bx, y - by) < 2.2:
                    bad += 1
    print("overlaps with road or big objects:", bad)
    if bad:
        sys.exit(1)


if __name__ == "__main__":
    main()

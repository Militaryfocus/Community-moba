#!/usr/bin/env python3
"""Нарезка утверждённого арта v1 (2026-12-15) для песочницы.

Запуск из корня репозитория:  python3 prototypes/ratibor_sandbox/tools/make_art.py
Источники: docs/art/*.jpg. Результат: prototypes/ratibor_sandbox/assets/art/.
"""
import os
from collections import deque
import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
SRC = os.path.join(ROOT, "docs", "art")
OUT = os.path.join(ROOT, "prototypes", "ratibor_sandbox", "assets", "art")

PX_PER_M = 20            # плотность текстуры земли
SRC_X_PX_PER_M = 19.0    # масштаб по x на исходной карте (башни пары на +-5 м)
SRC_CX = 360.0
# Узлы по y: координата y из docs/MAP.md (м) -> строка исходной карты 720x1280 (px).
KNOTS = [(33.0, 0.0), (27.0, 81.0), (20.0, 225.0), (12.5, 362.0), (0.0, 562.0),
         (-12.5, 694.0), (-20.0, 862.0), (-27.0, 1069.0), (-33.0, 1179.0)]
GROUND_X = 19.0          # половина ширины текстуры земли без отражённой рамки, м
GROUND_Y = 33.0
PAD_X = 12.0             # отражённая рамка (лес за рекой), м
PAD_Y = 7.0


def remove_minions(img):
    """Затираем нарисованных миньонов на дороге куском чистой дороги."""
    a = np.asarray(img).astype(np.float32)
    x0, x1 = 316, 404
    patch = a[226:286, x0:x1]
    tile = np.concatenate([patch, patch[::-1]], axis=0)
    for (y0, y1) in [(284, 458), (740, 974)]:
        h = y1 - y0
        reps = int(np.ceil(h / tile.shape[0])) + 1
        fill = np.concatenate([tile] * reps, axis=0)[:h]
        w = x1 - x0
        yy = np.minimum(np.arange(h), np.arange(h)[::-1])[:, None]
        xx = np.minimum(np.arange(w), np.arange(w)[::-1])[None, :]
        m = np.clip(np.minimum(yy, xx) / 10.0, 0.0, 1.0)[..., None]
        a[y0:y1, x0:x1] = a[y0:y1, x0:x1] * (1 - m) + fill * m
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def src_row(y_m):
    ys = [k[0] for k in KNOTS][::-1]
    ps = [k[1] for k in KNOTS][::-1]
    return np.interp(y_m, ys, ps)


def make_ground(src):
    s = np.asarray(src).astype(np.float32)
    w = int(GROUND_X * 2 * PX_PER_M)
    h = int(GROUND_Y * 2 * PX_PER_M)
    u = (np.arange(w) + 0.5) / PX_PER_M - GROUND_X
    v = GROUND_Y - (np.arange(h) + 0.5) / PX_PER_M
    sx = np.clip(SRC_CX + u * SRC_X_PX_PER_M, 0, s.shape[1] - 1.001)
    sy = np.clip(src_row(v), 0, s.shape[0] - 1.001)
    X, Y = np.meshgrid(sx, sy)
    x0 = np.floor(X).astype(int); y0 = np.floor(Y).astype(int)
    fx = (X - x0)[..., None]; fy = (Y - y0)[..., None]
    out = (s[y0, x0] * (1 - fx) * (1 - fy) + s[y0, x0 + 1] * fx * (1 - fy)
           + s[y0 + 1, x0] * (1 - fx) * fy + s[y0 + 1, x0 + 1] * fx * fy)
    return np.clip(out, 0, 255).astype(np.uint8)


def cutout(cell, thr=20.0, var_thr=9.0, feather=1.0):
    """Вырезка с гладкого тёмного фона: объект отличается от фона цветом или фактурой."""
    from scipy import ndimage
    a = np.asarray(cell).astype(np.float32)
    h, w, _ = a.shape
    # Фон с виньеткой: сглаженная модель по рамке ячейки (билинейно между краями).
    top, bot = a[:6].mean(0), a[-6:].mean(0)
    t = np.linspace(0, 1, h)[:, None, None]
    bg = top[None] * (1 - t) + bot[None] * t
    left, right = a[:, :6].mean(1), a[:, -6:].mean(1)
    s_ = np.linspace(0, 1, w)[None, :, None]
    bg = 0.5 * bg + 0.5 * (left[:, None] * (1 - s_) + right[:, None] * s_)
    dist = np.sqrt(((a - bg) ** 2).sum(-1))
    lum = a.mean(-1)
    gm = np.hypot(ndimage.sobel(lum, 0), ndimage.sobel(lum, 1)) / 8.0
    tex = ndimage.uniform_filter(gm, 5)
    brighter = (lum - bg.mean(-1)) > thr * 0.6
    fg = (tex > var_thr) | brighter | (dist > thr * 1.6)
    fg = ndimage.binary_closing(fg, iterations=3)
    fg = ndimage.binary_fill_holes(fg)
    fg = ndimage.binary_opening(fg, iterations=2)
    lab, n = ndimage.label(fg)
    # Куски соседней ячейки сверху (касаются верхнего края) отбрасываем.
    for i in np.unique(lab[0]):
        if i:
            fg[lab == i] = False
    lab, n = ndimage.label(fg)
    if n > 1:
        sizes = ndimage.sum(fg, lab, range(1, n + 1))
        keep = [i + 1 for i, sz in enumerate(sizes) if sz >= 0.04 * sizes.max()]
        fg = np.isin(lab, keep)
    alpha = Image.fromarray((fg * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(feather))
    rgba = Image.fromarray(a.astype(np.uint8)).convert("RGBA")
    rgba.putalpha(alpha)
    bbox = alpha.point(lambda p: 255 if p > 20 else 0).getbbox()
    return rgba.crop(bbox) if bbox else rgba


def main():
    os.makedirs(os.path.join(OUT, "map"), exist_ok=True)
    os.makedirs(os.path.join(OUT, "objects"), exist_ok=True)
    os.makedirs(os.path.join(OUT, "items"), exist_ok=True)
    src = Image.open(os.path.join(SRC, "map_v1.jpg")).convert("RGB")
    src = remove_minions(src)
    g = make_ground(src)
    # Мини-карта: только играбельная часть x in [-17, 17], y in [-32, 32].
    mx = int((GROUND_X - 17) * PX_PER_M); my = int((GROUND_Y - 32) * PX_PER_M)
    mini = Image.fromarray(g[my:g.shape[0] - my, mx:g.shape[1] - mx])
    mini.resize((204, 384), Image.LANCZOS).save(os.path.join(OUT, "map", "minimap.png"))
    px, py = int(PAD_X * PX_PER_M), int(PAD_Y * PX_PER_M)
    H, W = g.shape[0] + 2 * py, g.shape[1] + 2 * px
    # Рамка за краем: лес, плитка из чистого куска леса (без отражения объектов карты).
    forest = np.asarray(src).astype(np.float32)[4:150, 528:714]
    tile = np.concatenate([np.concatenate([forest, forest[:, ::-1]], 1),
                           np.concatenate([forest[::-1], forest[::-1, ::-1]], 1)], 0)
    reps = (H // tile.shape[0] + 1, W // tile.shape[1] + 1, 1)
    big = np.tile(tile, reps)[:H, :W]
    blend = 1.5 * PX_PER_M
    yy = np.minimum(np.arange(g.shape[0]), np.arange(g.shape[0])[::-1])[:, None]
    xx = np.minimum(np.arange(g.shape[1]), np.arange(g.shape[1])[::-1])[None, :]
    m = np.clip(np.minimum(yy, xx) / blend, 0, 1)[..., None]
    big[py:py + g.shape[0], px:px + g.shape[1]] = big[py:py + g.shape[0], px:px + g.shape[1]] * (1 - m) + g * m
    # Чем дальше за край, тем темнее.
    dy = np.maximum(0, np.maximum(py - np.arange(H), np.arange(H) - (py + g.shape[0] - 1)))[:, None]
    dx = np.maximum(0, np.maximum(px - np.arange(W), np.arange(W) - (px + g.shape[1] - 1)))[None, :]
    d = np.sqrt(dx.astype(np.float32) ** 2 + dy.astype(np.float32) ** 2) / PX_PER_M
    shade = 1.0 - 0.55 * np.clip(d / 8.0, 0, 1)
    big = np.clip(big * shade[..., None], 0, 255).astype(np.uint8)
    Image.fromarray(big).save(os.path.join(OUT, "map", "ground.jpg"), quality=90)
    print("ground", big.shape, "meters", big.shape[1] / PX_PER_M, big.shape[0] / PX_PER_M)

    sheet = Image.open(os.path.join(SRC, "objects_v1.jpg")).convert("RGB")
    names = [["core_blue", "core_red", "strazh"],
             ["tower_blue", "tower_red", "tower_shielded"],
             ["stone_heal", "stone_speed", "wolf_moss"],
             ["minion_blue", "minion_red", "river_beast"]]
    cw, ch = sheet.width // 3, sheet.height // 4
    top_pad = [4, 44, 48, 32]  # низ объектов предыдущего ряда заходит в ячейку
    for r, row in enumerate(names):
        for c, n in enumerate(row):
            cell = sheet.crop((c * cw + 4, r * ch + top_pad[r], (c + 1) * cw - 4, (r + 1) * ch - 4))
            img = cutout(cell)
            img.save(os.path.join(OUT, "objects", n + ".png"))
            print(n, img.size)

    items = Image.open(os.path.join(SRC, "items_v1.jpg")).convert("RGB")
    inames = ["bulat_sword", "varyag_axe", "falcon_bow", "chainmail", "ostrog_shield",
              "vityaz_helmet", "volkhv_staff", "obereg", "skorokhody_boots"]
    iw = items.width / 3
    for i, n in enumerate(inames):
        r, c = divmod(i, 3)
        box = (int(c * iw + 30), int(r * iw + 30), int((c + 1) * iw - 26), int((r + 1) * iw - 26))
        items.crop(box).resize((192, 192), Image.LANCZOS).save(os.path.join(OUT, "items", n + ".png"))
    print("items ok")


if __name__ == "__main__":
    main()

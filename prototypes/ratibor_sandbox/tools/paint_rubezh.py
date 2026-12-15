#!/usr/bin/env python3
"""Seamless, original Rubezh V3 game textures; Python standard library only."""
import base64
import json
import math
import random
import struct
import zlib
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "assets/rubezh_textures"
SIZE = 256
TAU = math.tau
rng = random.Random(746234)
grids = {n: [rng.random() for _ in range(n*n)] for n in (3, 5, 8, 13, 23, 39, 67, 117)}
points = [[(i + rng.uniform(.22, .78), j + rng.uniform(.22, .78)) for i in range(5)] for j in range(5)]


def smooth(t):
    return t*t*(3-2*t)


def noise(u, v, n):
    x, y = u*n, v*n
    a, b = math.floor(x), math.floor(y)
    i, j = a % n, b % n
    k, l = (i+1) % n, (j+1) % n
    f, g = smooth(x-a), smooth(y-b)
    grid = grids[n]
    lo = grid[j*n+i]*(1-f)+grid[j*n+k]*f
    hi = grid[l*n+i]*(1-f)+grid[l*n+k]*f
    return lo*(1-g)+hi*g


def edge(u, v):
    x, y = u*5, v*5
    i, j = math.floor(x), math.floor(y)
    a = b = 10.0
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            px, py = points[(j+dy)%5][(i+dx)%5]
            d = (x-(px+((i+dx)//5)*5))**2+(y-(py+((j+dy)//5)*5))**2
            if d < a:
                a, b = d, a
            elif d < b:
                b = d
    return math.sqrt(b)-math.sqrt(a)


def sample(kind, u, v):
    a= noise(u,v,5)
    b= noise(u,v,13)
    c= noise(u,v,39)
    d= noise(u,v,117)
    f= .49*a+.28*b+.15*c+.08*d
    if kind == "sandstone":
        crack = edge(u+.017*b,v+.018*c)
        thin = max(0, 1-crack*49)*(.42 if a>.39 else .12)
        rim = max(0, 1-abs(crack-.045)*37)*.06
        pit = max(0, c+d-1.42)*.18
        moss = max(0, a+b-1.25)*.64
        q = .77+.30*f-thin*.67+rim-pit
        return q*(1-moss*.6),q*(1+moss*.035),q*(.96-moss*.89)
    if kind == "loam":
        q = .70+.29*f+.10*max(0,c+d-1.1)
        return q*1.04,q*.965,q*.87
    if kind == "meadow":
        fine = noise(u+.045*c,v*2+.014*b,67)
        blade = max(0, fine+d-1.09)
        q = .66+.40*f+.19*blade
        dry = max(0,a+b-1.23)*.38
        blossom = .22 if a>.53 and c>.69 and d>.83 else 0
        return q*(.94+dry)+blossom, q*1.015+blossom*.45, q*(.81-dry*.3)+blossom*.1
    if kind == "canopy":
        curl = .5+.5*math.sin(TAU*(23*v+3*u+c*.6+b*.42))
        leaf = max(0, curl*.51 + c*.64 + d*.22-.65)
        q = .59+.42*f+.36*leaf
        return q*(.93+a*.12),q*(1.015+a*.035),q*(.78+a*.18)
    if kind == "oak":
        grain = .5+.5*math.sin(TAU*(19*u + .73*a + .31*b + .21*c))
        grooves = max(0,grain-.72)*.66
        q=.75+.30*f-grooves
        return q*1.07,q*.94,q*.83
    if kind == "current":
        warp = noise(u,v,8)
        wave = .5+.5*math.sin(TAU*(5*u+3*v+.78*a+.73*warp))
        glint = max(0,wave-.865)*1.9*(.45+c*.55)
        q = .74+.20*f+glint
        return q*.77,q*1.03,q*1.09
    # Satin gold and gems: gentle polish without competing with team color.
    q = .88+.10*f+.07*max(0, 2*c-1)
    return q,q,q


def chunk(tag, data):
    return struct.pack(">I",len(data))+tag+data+struct.pack(">I",zlib.crc32(tag+data)&0xffffffff)


def write(kind):
    data = b"".join(b"\x00"+bytes(
        max(0,min(255,round(value*255)))
        for x in range(SIZE) for value in sample(kind,x/SIZE,y/SIZE)
    ) for y in range(SIZE))
    header = struct.pack(">2I5B",SIZE,SIZE,8,2,0,0,0)
    (OUT/f"{kind}.png").write_bytes(b"\x89PNG\r\n\x1a\n"+chunk(b"IHDR",header)+chunk(b"IDAT",zlib.compress(data,9))+chunk(b"IEND",b""))


if __name__ == "__main__":
    OUT.mkdir(parents=True,exist_ok=True)
    for name in ("loam", "oak", "current", "inlay"):
        write(name)
    tiles_path = Path(__file__).with_name("painted_tiles.json")
    tiles = json.loads(tiles_path.read_text(encoding="utf-8"))
    for name in ("sandstone", "meadow", "canopy", "basalt"):
        (OUT/f"{name}.webp").write_bytes(base64.b64decode(tiles[name], validate=True))
        (OUT/f"{name}.png").unlink(missing_ok=True)

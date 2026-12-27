"""Jade Rift forest contract. Layout checks, independent of Unity's mesh bounds."""
from collections import Counter
import json
from math import cos, radians, sin
from pathlib import Path
import unittest


MAP = Path(__file__).resolve().parents[1] / "Art" / "Map" / "arena_three_lane.json"


def clearance(a, b, circles):
    """Signed gap from an entire segment to the nearest solid disk."""
    step = b - a
    def gap(obstacle):
        center = complex(*obstacle["pos"])
        fraction = ((center - a) / step).real if step else 0
        near = a + step * min(1, max(0, fraction))
        return abs(center - near) - obstacle["radius"]
    return min(map(gap, circles))


def sector(p):
    x, z = p
    if x + z < 0:
        return "lotus" if x < z else "tea"
    return "amber" if x < z else "basalt"


class JadeForest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.layout = json.loads(MAP.read_text(encoding="utf-8"))
        cls.walls = cls.layout["obstacles"]
        cls.solids = cls.walls + cls.layout["stones"] + cls.layout["towers"]

    def test_connected_outcrops(self):
        # Independent connected-component walk, not the editor's union pass.
        unseen = set(range(len(self.walls)))
        ridges = Counter()
        while unseen:
            group = [self.walls[unseen.pop()]]
            for rock in group:
                for i in sorted(unseen):
                    link = self.walls[i]
                    d = abs(complex(*rock["pos"]) - complex(*link["pos"]))
                    overlap = rock["radius"] + link["radius"] - d
                    if overlap >= 0:
                        self.assertGreater(overlap, .015, "too little overlap for a joined ledge")
                        group.append(link)
                        unseen.remove(i)
            self.assertEqual(len(group), 3)
            regions = {sector(o["pos"]) for o in group}
            self.assertEqual(len(regions), 1)
            ridges[regions.pop()] += 1
        self.assertEqual(ridges, dict(lotus=4, amber=4, tea=4, basalt=4))

    def test_trail_width(self):
        # A few paths end on a buff shrine. Only cliff intrusions count here.
        trails = self.layout["side_paths"]
        self.assertEqual({p["id"] for p in trails},
                         {f"{t}{s}" for t in ("turn", "grove", "ford", "watch", "ruin") for s in range(4)})
        for trail in trails:
            with self.subTest(trail=trail["id"]):
                path = [complex(*v) for v in trail["points"]]
                self.assertGreater(len(path), 1)
                self.assertGreater(trail["width"], 0)
                for a, b in zip(path, path[1:]):
                    self.assertGreater(clearance(a, b, self.walls), trail["width"] / 2)

    def test_cover_approaches(self):
        # Sweep from 0.15 m inside each ellipse to 0.15 m outside.
        # A nearby ledge can obscure a cardinal point. Require a clear crossing
        # in each quadrant for a 0.75 m body, not a tunnel through that ledge.
        brushes = self.layout["brushes"]
        self.assertEqual(len(brushes), 20)
        for i, brush in enumerate(brushes):
            x, z = brush["radii"]
            center = complex(*brush["pos"])
            for side in range(4):
                with self.subTest(brush=i, side=side):
                    def free(degrees):
                        a = radians(90 * side + degrees)
                        d = complex(cos(a), sin(a))
                        edge = center + d / abs(complex(d.real / x, d.imag / z))
                        return clearance(edge - .15 * d, edge + .15 * d, self.solids)
                    self.assertGreater(max(free(a) for a in range(-40, 41, 5)), .75)

    def test_camp_choices(self):
        camps = self.layout["side_camps"]
        sites = camps["sites"]
        self.assertEqual(Counter(c["reward"] for c in sites),
                         dict(purple=2, orange=2, small=2, special=2))
        points = []
        for site in sites:
            self.assertEqual(len(site["members"]), 2 if site["reward"] in ("purple", "orange") else 1)
            for position in site["members"]:
                p = complex(*position)
                self.assertGreater(clearance(p, p, self.solids), camps["body_radius"])
                self.assertTrue(all(abs(p - q) > 2 * camps["body_radius"] for q in points))
                points.append(p)
        self.assertEqual(len(points), 12)


if __name__ == "__main__":
    unittest.main()

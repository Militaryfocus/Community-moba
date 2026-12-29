"""Integration boundaries between Unity GUI, combat indicators and map authority."""
from itertools import combinations
from pathlib import Path
import re
import unittest


ROOT = Path(__file__).resolve().parents[1] / "Assets/Rubezh"


def compact(path):
    source = (ROOT / path).read_text(encoding="utf-8")
    return "".join(source.split())


class GuardBadge(unittest.TestCase):
    def test_only_visible_living_heroes_get_current_status(self):
        view = compact("Preview/SkirmishView.cs")
        bars = view.split("privatevoidDrawHeroBars(", 1)[1].split("privatevoidDrawBattleSkill(", 1)[0]
        order = ["heroBars.Begin()", "if(!frame.Alive)", "if(!sim.CanSeeHero(sim.LocalTeam,i))continue;",
                 "QueueHeroBar(i,above,hudScale)", "PackHeroBars(CameraSubjectIndex,hudScale)",
                 "if(!heroBars.Get(i,outvarcenter))continue;",
                 "BattleHud.StatusBadges(hp,hudScale,sim.VisualStatus(i))"]
        offsets = [bars.index(part) for part in order]
        self.assertEqual(offsets, sorted(offsets))
        self.assertEqual(bars.count("sim.VisualStatus(i)"), 1)
        self.assertNotIn("guardedSeats", view)
        projected = compact("Preview/SkirmishView.NetworkQa.cs")
        authority = compact("Simulation/MapMatchAuthority.cs")
        self.assertIn("((int)match.VisualStatus(i,team)<<2)", authority)
        self.assertNotIn("((int)match.VisualStatus(i)<<2)", authority)
        self.assertIn("TeamGuardActive(index,team)", compact("Simulation/OfflineSkirmish.Visuals.cs"))
        self.assertIn("observerTeam<0||CanSeeHero(observerTeam,j)", compact("Simulation/OfflineSkirmish.HeroKits.cs"))
        self.assertIn("BattleHud.StatusBadges(hp,Scale,(OfflineSkirmish.KitVisualStatus)(e.Flags>>2))", projected)
        self.assertLess(projected.index("!heroBars.Get(e.Id,outvarpos)"), projected.index("BattleHud.StatusBadges("))

    def test_only_actual_skill_areas_mark_ground(self):
        src = compact("Preview/SkirmishView.SkillVisuals.cs")
        self.assertNotIn("KitVisualStatus.", src)
        self.assertEqual(src.count("SkillRing(pos,"), 1)
        self.assertEqual(src.count("SkillRing(cue.Point,"), 1)
        self.assertIn("if(MarksArea(cue))SkillRing(cue.Point,cue.Radius,tint);", src)
        area = src.split("boolMarksArea(", 1)[1].split(";", 1)[0]
        self.assertIn("cue.Radius>0f", area)
        self.assertEqual(set(re.findall(r"SkillVisualKind\.(\w+)", area)), {"Zone", "Dash", "Cast"})
        self.assertIn('skill.kind=="heal"||skill.kind=="warcry"?skill.radius:0f',
                      compact("Simulation/OfflineSkirmish.HeroKits.cs"))
        self.assertNotIn("skillFlashes", compact("Preview/SkirmishView.Footing.cs"))
        light = compact("Preview/SkirmishView.Radiance.cs")
        self.assertEqual(light.count("Ripple(at,"), 1)
        self.assertIn("Ripple(at,radius*1.52f,tint)", light)  # recall
        self.assertIn("SkillRing(center,basicAttackReach,", src)
        self.assertIn("SkillRing(ping.Point,", src)
        self.assertIn("SkillRing(pos,sim.HeroSightRadius,", src)
        self.assertIn("DrawConfirmedCombo(now);", src)

    def test_independent_condensed_badges_and_buffs(self):
        hud = compact("Preview/BattleHud.cs")
        badges = hud.split("boolStatusBadges(", 1)[1].split("internalstaticVector2StickInput(", 1)[0]
        flags = re.findall(r'Badge\(Status\.(\w+),(-?\d+),"([a-z]+)"', badges)
        self.assertEqual({name for name, _, _ in flags}, {"Stun", "Root", "Slow", "Haste", "Guard", "Taunt"})
        self.assertEqual(sorted(int(tile) for _, tile, _ in flags), list(range(-1, 5)))
        self.assertEqual(len({glyph for _, _, glyph in flags}), 6)
        self.assertIn("Plate(badge,960,0,64,64,Color.white)", badges)
        self.assertIn("Plate(badge,960+32*(tile%2),64+32*(tile/2),32,32,Color.white)", badges)
        self.assertIn("Pixel(960+32*(tileIndex%2)+x,64+32*(tileIndex/2)+y,", compact("Editor/JadeEnamel.cs"))
        view = compact("Preview/SkirmishView.cs").split("privatevoidDrawHeroBars(", 1)[1]
        buff_y, buff_h = map(int, re.search(
            r"hp.y\+\(hasStatus\?(\d+)f:0f\)\*hudScale,h=\(hasStatus\?(\d+)f:9f\)", view).groups())
        self.assertEqual(view.count("5f*hudScale,h)"), 3)
        sizes = re.search(r"floatsize=count==1\?([.\d]+)f:count==2\?([.\d]+)f:count<=4\?([.\d]+)f:([.\d]+)f;", badges)
        single, pair, four, six = map(float, sizes.groups())
        for n in range(7):
            size = [0, single, pair, four, four, six, six][n]
            cols = 3 if n > 4 else 2
            top = -.5 if n == 2 else -5
            rects = [(50 + (i % cols)*(size+1), top + (i // cols)*(size+1), size, size) for i in range(n)]
            rects += [(50+7*i, buff_y if n else 0, 5, buff_h if n else 9) for i in range(3)]
            for x, y, w, h in rects:
                self.assertTrue(x > 49 and y > -6 and x+w < 72 and y+h < 19)
            for (x, y, w, h), (u, v, a, b) in combinations(rects, 2):
                self.assertTrue(x+w < u or u+a < x or y+h < v or v+b < y)


if __name__ == "__main__":
    unittest.main()

"""Unity GUI wiring checks for the grouped tank passive and temporary shields."""
from pathlib import Path
import re
import unittest


ROOT = Path(__file__).resolve().parents[1] / "Assets/Rubezh"


def compact(path):
    source = (ROOT / path).read_text(encoding="utf-8")
    return "".join(source.split())


class GuardBadge(unittest.TestCase):
    def test_only_visible_living_heroes_get_a_guard_flag(self):
        src = compact("Preview/SkirmishView.SkillVisuals.cs")
        status = src.split("privateuintDrawHeroStatuses()", 1)[1].split("returnguardedSeats;", 1)[0]
        self.assertIn("uintguardedSeats=0;", status)
        self.assertLess(status.index("if(!hero.Alive||!sim.CanSeeHero(sim.LocalTeam,i))continue;"),
                        status.index("sim.VisualStatus(i)"))
        self.assertEqual(status.count("sim.VisualStatus(i)"), 1)
        self.assertIn("if((status&OfflineSkirmish.KitVisualStatus.Guard)!=0)guardedSeats|=1u<<i;", status)
        self.assertNotIn("SkillRing(pos,r,", status)
        for flag in ("Root", "Stun", "Taunt", "Haste", "Slow"):
            self.assertIn("KitVisualStatus." + flag, status)
        self.assertEqual(status.count("SkillRing(pos,"), 3)

    def test_guard_draws_with_the_packed_bar(self):
        view = compact("Preview/SkirmishView.cs")
        self.assertLess(view.index("uintguardedSeats=DrawHeroStatuses();"),
                        view.index("DrawHeroBars(style.fontSize,guardedSeats);"))
        bars = view.split("privatevoidDrawHeroBars(", 1)[1].split("privatevoidDrawBattleSkill(", 1)[0]
        self.assertLess(bars.index("if(!heroBars.Get(i,outvarcenter))continue;"),
                        bars.index("if(guarded)BattleHud.GuardBadge(hp,hudScale);"))
        self.assertIn("boolguarded=(guardedSeats&(1u<<i))!=0;", bars)
        self.assertNotIn("VisualStatus(", bars)
        self.assertIn("Plate(badge,960,0,64,64,Color.white);", compact("Preview/BattleHud.cs"))
        self.assertIn("Pixel(960+x,y,", compact("Editor/JadeEnamel.cs"))

    def test_badge_and_buffs_fit_without_overlapping(self):
        badge = compact("Preview/BattleHud.cs").split("voidGuardBadge(", 1)[1]
        view = compact("Preview/SkirmishView.cs").split("privatevoidDrawHeroBars(", 1)[1]
        x, y, w, h = map(int, re.search(
            r"newRect\(hp.xMax\+(\d+)f\*scale,hp.y(-\d+)f\*scale,(\d+)f\*scale,(\d+)f\*scale\)",
            badge).groups())
        buff_y, buff_h = map(int, re.search(
            r"hp.y\+\(guarded\?(\d+)f:0f\)\*hudScale,h=\(guarded\?(\d+)f:9f\)", view).groups())
        # HP frame ends at xMax + 2. Captions end at y - 6.
        # HeroBars reserves 72 units either side and 19 below the anchor.
        self.assertGreater(x, 2)
        self.assertGreater(y, -6)
        self.assertLessEqual(47 + x + w, 72)
        self.assertLess(y + h, buff_y)
        self.assertLess(buff_y + buff_h, 19)
        self.assertEqual(view.count("5f*hudScale,h)"), 3)


if __name__ == "__main__":
    unittest.main()

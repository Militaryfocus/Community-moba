import unittest

from compare_balance import pressure


class TowerContact(unittest.TestCase):
    def test_radius_is_not_damage(self):
        heroes = [{"Id": i + 1, "Team": i//5, "role": ("Jungle", "Gold", "Mid", "Roam", "Exp")[i % 5]}
                  for i in range(10)]
        tower = dict(core=False, route=2, defender=1, idx=7, tick=100, wave=[{}], nearby=[2, 4, 6])
        contacts = [dict(tower=7, hero=2, firstHit=50, lastHit=90, hp=67, shield=10),
                    dict(tower=7, hero=-1, firstHit=85, lastHit=100, hp=33, shield=0),
                    dict(tower=8, hero=1, firstHit=25, lastHit=99, hp=200, shield=0)]
        game = dict(first=100, positions=heroes, contributors=contacts, destroyed=[tower])
        stats = pressure([game, dict(game, destroyed=[tower, tower]), dict(game, first=-1, destroyed=[])])["2"]
        self.assertEqual(stats["single"], 1)
        self.assertEqual(stats["touched_jungle"], 0)
        self.assertEqual(stats["touched_roam"], 0)
        self.assertEqual(stats["undefended_10m"], 0)
        self.assertEqual(stats["hp_share"], {"Gold": .67, "wave": .33})
        self.assertEqual(stats["shield_share"], {"Gold": 1})
        contacts[0]["lastHit"] = 101
        with self.assertRaises(ValueError):
            pressure([game])

using System.Numerics;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Wave = Rubezh.Simulation.OfflineSkirmish.WaveAction;

internal static partial class LiveKitChecks
{
    private static void CheckLaneBots(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        foreach (int team in new[] { 0, 1 })
        {
            // Mirror across the diagonal, keeping the same Gold route.
            Vector2 Point(float x, float y) => team == 0 ? new Vector2(x, y) : new Vector2(-y, -x);
            Duel Setup(string escort,uint seed=0)
            {
                var d = new Duel(balance, kits, escort, 1, team, bot:true, wave:true,
                    allyId:"strizh", teamDrill:true, seed:seed);
                d.Sim.BotSkillPolicy = null;
                d.Place(d.Foe, d.Forward * 22f);
                d.Place(d.Ally, -d.Forward * 18f);
                for (int tick = 0; tick < MatchMotion.TickRate; tick++) d.Sim.AdvanceAuthoritative();
                d.Check(d.Sim.PositionRole(d.Ally) == ArenaRole.Gold && d.Sim.PlayerAt(d.Ally).LastShot == 0,
                    "opening Gold fixture");
                return d;
            }

            // Each support gets every spacing over the same three seeds,
            // regardless of side. A fourth match repeats the initial spacing.
            string[] supports = { "granit", "ratibor", "tikhon" };
            for (int partner=0;partner<supports.Length;partner++)
            for (int seed=0;seed<4;seed++)
            {
                var d = Setup(supports[partner],(uint)seed);
                int pacing=(partner+seed)%3;
                var own = d.Sim.Lanes!.Creeps.First(c => c.Team == team && c.Route == 2);
                own.Position = Point(13.5f, -29f);
                d.Place(d.Ally, own.Position);
                bool Paused() => d.Sim.HoldGoldAdvance(d.Ally, d.Motion.HeroAt(d.Ally));
                d.Check(Paused() == (pacing == 0), "incorrect spacing at the wave front");
                d.Place(d.Ally, Point(15.5f, -28.65f));
                d.Check(Paused() == (pacing != 2), "incorrect lead over the wave");
                own.Health = 0;
                d.Check(!Paused(), "stalled after interception of the friendly wave");
            }

            var lane = Setup("granit");
            var sim = lane.Sim;
            var allies = sim.Lanes!.Creeps.Where(c => c.Team == team && c.Route == 2).ToArray();
            var enemies = sim.Lanes.Creeps.Where(c => c.Team != team && c.Route == 2).ToArray();
            lane.Place(lane.Ally, Point(22f, -26f));
            lane.Place(lane.Me, Vector2.Zero);
            allies[0].Position = Point(17f, -28f);
            allies[1].Position = Point(16f, -28f);
            enemies[0].Position = Point(26f, -22f);
            float full = enemies[0].Health;
            sim.AdvanceAuthoritative();
            Wave Decide(out LaneCombat.Creep? target) => sim.GoldWaveAction(lane.Ally, 7.5f, out target);
            lane.Check(Decide(out _) == Wave.Hold && enemies[0].Health == full &&
                sim.PlayerAt(lane.Ally).LastShot == 0, "an uncontested lead should be held");
            enemies[0].Health = 1f;
            sim.AdvanceAuthoritative();
            lane.Check(enemies[0].Health == 0f && sim.PlayerAt(lane.Ally).LastShot != 0,
                "holding a wave must not sacrifice a last hit");

            allies[1].Health = 0f;
            enemies[1].Position = Point(25f, -23f);
            enemies[2].Position = Point(26f, -22f);
            enemies[2].Health = 34f;
            lane.Check(Decide(out var clear) == Wave.Clear && clear == enemies[2],
                "thin the incoming wave by finishing the weaker unit first");
            lane.Place(lane.Foe, Point(24f, -25f));
            lane.Check(Decide(out _) == Wave.Normal, "a visible hero in reach must retain priority");
            sim.GrantInvisibility(lane.Foe, 2f);
            lane.Check(Decide(out _) == Wave.Clear, "hidden opponent affected the wave decision");
        }
    }
}

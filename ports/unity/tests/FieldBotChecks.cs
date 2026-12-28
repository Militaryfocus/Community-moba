using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Kind = Rubezh.Simulation.LaneCombat.CreepKind;

internal static partial class LiveKitChecks
{
    private static void CheckFieldVariants(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        var options = new JsonSerializerOptions { IncludeFields = true };
        T Read<T>(string file) => JsonSerializer.Deserialize<T>(
            File.ReadAllText(Path.Combine(balance, file + ".json")), options)!;
        var rules = Read<MatchEconomy.EconomyRules>("economy");
        var config = new MatchEconomy.Config(rules, Read<MatchEconomy.ProgressionRules>("progression"),
            Read<MatchEconomy.ItemRules>("items"));
        var roles = new[] { "marksman", "tank", "fighter", "mage", "assassin" };
        var lineup = Enumerable.Range(1, 10).ToDictionary(j => j, j => roles[(j - 1) % 5]);
        for (int team = 0; team <= 1; team++)
        {
            Duel Match(int variant, bool river = false)
            {
                var d = new Duel(balance, kits, "strizh", 1, team, riverDrill:river);
                d.Sim.ConfigureEconomy(config, lineup, 25f, 4.5f);
                var selected = new BattlePlan().With(9, variant);
                d.Sim.ConfigureMapRoles(90f, 30f, 3.5f, selected);
                d.Check(d.Sim.FieldVariant == variant && BattlePlan.Decode(selected.Code, out var copy) &&
                    copy.Field == variant, "field selection");
                return d;
            }

            var wisps = Match(1);
            var site = wisps.Sim.WispSite(team);
            wisps.Place(wisps.Me, site);
            wisps.Place(wisps.Foe, site + 3f * Vector2.UnitX);
            wisps.Sim.GrantInvisibility(wisps.Foe, 5f);
            wisps.Check(!wisps.Sim.CanSeeHero(team, wisps.Foe) && wisps.Sim.WispVisible(team, team),
                "pickup and concealment setup");
            wisps.Step();
            wisps.Check(wisps.Sim.FieldActive(wisps.Me) && !wisps.Sim.WispVisible(team, team) &&
                wisps.Sim.CanSeeHero(team, wisps.Foe), "picked wisp failed to reveal");
            wisps.Place(wisps.Foe, site + 7f * Vector2.UnitX);
            for (int i = 0; i <= SkillTiming.Ticks(rules.field!.wisp_reveal); i++) wisps.Step();
            wisps.Check(!wisps.Sim.CanSeeHero(team, wisps.Foe), "wisp reveals outside radius");
            while (wisps.Sim.TickIndex <= SkillTiming.Ticks(rules.field!.wisp_duration)) wisps.Step();
            wisps.Check(!wisps.Sim.FieldActive(wisps.Me) && !wisps.Sim.WispVisible(team, team),
                "carrier buff must expire before the next pickup");

            var seeker = new Duel(balance, kits, "granit", 1, team, bot:true);
            var roster = new Dictionary<int, string>(lineup);
            (roster[seeker.Me + 1], roster[seeker.Ally + 1]) = (roster[seeker.Ally + 1], roster[seeker.Me + 1]);
            seeker.Sim.ConfigureEconomy(config, roster, 25f, 4.5f);
            seeker.Sim.ConfigureMapRoles(90f, 30f, 3.5f, new BattlePlan().With(9, 1));
            seeker.Place(seeker.Me, site + 3f * Vector2.UnitX);
            seeker.Place(seeker.Foe, 20f * seeker.Forward);
            for (int t = 0; t < 24 && !seeker.Sim.FieldActive(seeker.Me); t++) seeker.Sim.AdvanceAuthoritative();
            seeker.Check(seeker.Sim.FieldActive(seeker.Me), "roamer did not collect a nearby visible wisp");

            var wind = Match(2);
            var baseline = Match(0);
            foreach (var d in new[] { wind, baseline })
            {
                d.Place(d.Me, -25f * d.Forward);
                d.Step();
                d.Step(move:d.Forward);
            }
            wind.Check(wind.Sim.FieldActive(wind.Me) && !baseline.Sim.FieldActive(baseline.Me) &&
                Vector2.Dot(wind.Pos(wind.Me) - baseline.Pos(baseline.Me), wind.Forward) > 0f, "base haste");
            wind.Place(wind.Foe, wind.Pos(wind.Me) + wind.Forward * 2f);
            wind.Step(attack:true);
            wind.Check(!wind.Sim.FieldActive(wind.Me), "combat retained base haste");

            foreach (int variant in new[] { 0, 3 })
            {
                var d = Match(variant);
                var wallet = d.Sim.Economy!;
                int[] before = Enumerable.Range(0, d.Sim.PlayerCount).Select(wallet.TotalGold).ToArray();
                d.Sim.CreditEconomyTower(team);
                for (int i = 0; i < d.Sim.PlayerCount; i++)
                {
                    float expected = i/5 != team ? 0f : rules.tower_team_gold + (variant == 3 ? rules.field!.tower_bonus : 0f);
                    d.Near(wallet.TotalGold(i) - before[i], expected, "team tower bounty");
                }
            }

            foreach (int variant in new[] { 0, 4 })
            {
                var d = Match(variant, true);
                var lanes = d.Sim.Lanes!;
                var board = lanes.Objectives;
                int middle = -1;
                for (int i = 0; i < board.BuildingCount; i++)
                {
                    var b = board.BuildingAt(i);
                    if (b.Team == team || b.IsCore || b.Tier != 0) continue;
                    if (b.Route == 1) middle = i;
                    else board.Hit(i, team, 50f, true, true, 0);
                }
                for (int t = 0; t < 2 * MatchMotion.TickRate; t++) d.Step();
                var river = d.Sim.Neutrals!;
                var spirit = river.Spirit!;
                d.Check(spirit != null && river.TryAttackObjective(d.Sim, d.Motion.HeroAt(d.Me),
                    spirit, 8f, spirit.Health), "river secure");
                d.Step();
                if (variant == 0)
                {
                    d.Check(d.Sim.PlayerAt(d.Me).Shield > 0f && !lanes.Creeps.Any(c => c.Kind == Kind.Escort),
                        "ordinary river reward replaced");
                    continue;
                }
                var escort = lanes.Creeps.Single(c => c.Kind == Kind.Escort);
                d.Check(d.Sim.PlayerAt(d.Me).Shield == 0f && river.TurtleBuffUntil(d.Me) == 0 &&
                    escort.Route == 1 && middle >= 0, "escort route or duplicate shield");
                d.Place(d.Me, escort.Position + d.Forward * 2f);
                d.Sim.ApplyLaneDamage(d.Me, 200f, 1-team);
                float wounded = d.Hp(d.Me);
                for (int t = 0; t < SkillTiming.Ticks(rules.field!.escort_period); t++) d.Step();
                var companion = lanes.Creeps.Single(c => c.Kind == Kind.Companion);
                d.Check(d.Hp(d.Me) > wounded && companion.Route == escort.Route,
                    "accompanied escort failed to heal or spawn companion");
                companion.Position = board.BuildingAt(middle).Position + Vector2.UnitX;
                d.Step();
                d.Check(board.BuildingAt(middle).Health == 0 && !lanes.Creeps.Contains(companion),
                    "single-use companion siege strike");
                lanes.DamageCreep(escort, escort.Health, d.Foe, d.Sim);
                d.Step();
                d.Check(!lanes.Creeps.Contains(escort), "escort could not be killed");
            }
        }
        Console.WriteLine("PASS both teams: field exclusivity, detection expiry, out-of-combat haste, tower gold, healing escort and siege companion.");
    }
}

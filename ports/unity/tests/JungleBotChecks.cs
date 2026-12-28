using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;

internal static partial class LiveKitChecks
{
    private static void CheckJungleSpell(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        var options = new JsonSerializerOptions { IncludeFields = true };
        T Read<T>(string file) => JsonSerializer.Deserialize<T>(
            File.ReadAllText(Path.Combine(balance, file + ".json")), options)!;
        var config = new MatchEconomy.Config(Read<MatchEconomy.EconomyRules>("economy"),
            Read<MatchEconomy.ProgressionRules>("progression"), Read<MatchEconomy.ItemRules>("items"));
        var roles = new[] { "assassin", "tank", "fighter", "mage", "marksman" };
        var lineup = Enumerable.Range(1, 10).ToDictionary(j => j, j => roles[(j - 1) % 5]);
        for (int team = 0; team <= 1; team++)
        {
            Duel Match(int path, bool wave = false, bool local = false, bool bot = false)
            {
                var d = new Duel(balance, kits, "mgla", 1, team, wave:wave, riverDrill:true, local:local, bot:bot);
                d.Sim.ConfigureEconomy(config, lineup, 25f, 4.5f);
                d.Sim.ConfigureMapRoles(90f, 30f, 3.5f, new BattlePlan().With(10, path));
                d.Place(d.Me, new Vector2(11f, 4f));
                d.Place(d.Foe, d.Pos(d.Me) + 2f * d.Forward);
                return d;
            }
            static void Unlock(Duel d)
            {
                for (int i = 0; i < 3; i++) d.Sim.CreditJungleObjective(d.Me);
                d.Sim.CreditEconomyKill(d.Me, d.Foe + 1);
                d.Check(d.Sim.JungleSpellProgress(d.Me).Progress == 4 &&
                    !d.Sim.TryBattleSpell(d.Me, new CombatTarget(AttackMode.Hero, d.Foe)) &&
                    d.Sim.SpellReady(d.Me) == 0, "locked jungle spell spent cooldown");
                d.Sim.CreditEconomyKill(d.Ally, d.Foe + 2, new[] { d.Me, d.Me });
                d.Check(d.Sim.Economy!.JungleStacks(d.Me) == 5 && d.Sim.JungleSpellProgress(d.Me).Required == 5,
                    "monster, kill and unique assist credits");
            }
            foreach (int path in new[] { 0, 1, 2 })
            {
                var d = Match(path);
                Unlock(d);
                if (path == 1) d.Sim.Economy!.GrantXp(d.Me, 100000);
                d.Step();
                var cfg = d.Sim.Neutrals!.RetributionRules;
                float Before(int seat) => path == 0 ? d.Sim.MoveSpeedBonus(seat) : d.Sim.AttackDamageBonus(seat);
                float self = Before(d.Me), other = Before(d.Foe), hp = d.Hp(d.Foe);
                if (path == 2) d.Sim.ApplyLaneDamage(d.Me, 200f, 1-team);
                float wounded = d.Hp(d.Me);
                d.Check(d.Sim.TryBattleSpell(d.Me, new CombatTarget(AttackMode.Hero, d.Foe)), "hero cast");
                d.Near(hp - d.Hp(d.Foe), cfg.retribution_hero_damage, "initial hero damage");
                d.Check(d.Sim.SpellReady(d.Me) == d.Sim.TickIndex + SkillTiming.Ticks(cfg.retribution_cooldown_sec) &&
                    !d.Sim.TryRetribution(d.Me), "shared cooldown");
                if (path != 2)
                {
                    float fraction = (d.Sim.Economy!.Level(d.Me) - 1f) / (MatchEconomy.LevelCap - 1f);
                    float expected = path == 0 ? cfg.retribution_speed_min +
                        fraction * (cfg.retribution_speed_max - cfg.retribution_speed_min) : cfg.retribution_attack_max;
                    d.Near(Before(d.Me) - self, expected, "caster transfer");
                    d.Near(other - Before(d.Foe), expected, "victim transfer");
                }
                for (int t = 0; t < SkillTiming.Ticks(cfg.retribution_duration); t++) d.Step();
                if (path == 2)
                {
                    float drained = hp - d.Hp(d.Foe) - cfg.retribution_hero_damage;
                    d.Check(drained >= cfg.retribution_drain - .01f && d.Hp(d.Me) > wounded, "health drain");
                }
                else
                {
                    d.Near(Before(d.Me), self, "caster transfer expiry");
                    d.Near(Before(d.Foe), other, "victim transfer expiry");
                }
            }
            foreach (bool manual in new[] { false, true })
            {
                var d = Match(0);
                Unlock(d);
                for (int t = 0; t < 2 * MatchMotion.TickRate; t++) d.Step();
                var spirit = d.Sim.Neutrals!.Spirit!;
                d.Place(d.Me, spirit.Position + Vector2.UnitX);
                d.Place(d.Foe, spirit.Position + 2f * Vector2.UnitX);
                float boss = spirit.Health, foe = d.Hp(d.Foe);
                var choice = manual ? new CombatTarget(AttackMode.Hero, d.Foe) : default;
                d.Check(d.Sim.TryBattleSpell(d.Me, choice) && (spirit.Health < boss) != manual &&
                    (d.Hp(d.Foe) < foe) == manual, "boss default vs explicit hero");
            }
            var bot = Match(1, bot:true);
            Unlock(bot);
            bot.Sim.BotSkillPolicy = null;
            bot.Sim.AdvanceAuthoritative();
            bot.Check(bot.Sim.SpellReady(bot.Me) == 0, "bot spent execute before a nearby objective");
            bot.Sim.Neutrals!.RiverTactics!.join_radius = 4f;
            bot.Sim.AdvanceAuthoritative();
            bot.Check(bot.Sim.SpellReady(bot.Me) > bot.Sim.TickIndex,
                "bot held upgraded spell in combat outside objective area");

            var wave = Match(0, wave:true);
            while (wave.Sim.TickIndex < SkillTiming.Ticks(wave.Sim.Lanes!.FirstWaveSeconds)) wave.Step();
            var minion = wave.Sim.Lanes.Creeps.First(c => c.Team != team);
            minion.Position = wave.Pos(wave.Me) + Vector2.UnitX;
            minion.Health = 10f;
            wave.Sim.GrantInvisibility(wave.Foe, 1f);
            wave.Check(!wave.Sim.TryBattleSpell(wave.Me, new CombatTarget(AttackMode.Hero, wave.Foe)) &&
                wave.Sim.TryRetribution(wave.Me) && minion.Health == 0f &&
                wave.Sim.Economy!.JungleStacks(wave.Me) == 0, "minion fallback or hidden lock");

            var recorded = Match(1, local:true);
            Unlock(recorded);
            var tape = new ReplayTape(1, 0, Enumerable.Range(0, 10).ToArray(), "jungle-test", false,
                new BattlePlan().With(10, 1));
            recorded.Sim.EnableReplayRecording(tape);
            recorded.Check(recorded.Sim.TryBattleSpell(recorded.Me, new CombatTarget(AttackMode.Hero, recorded.Foe)),
                "replay setup");
            while (!recorded.Sim.Ended) recorded.Sim.Advance(Vector2.Zero, false);
            using var bytes = new MemoryStream();
            tape.Save(bytes);
            bytes.Position = 0;
            var saved = ReplayTape.Load(bytes);
            var fresh = Match(saved.Plan.Value(10), local:true);
            Unlock(fresh);
            var player = new ReplayPlayer(saved, fresh.Sim);
            while (player.Step()) { }
            fresh.Check(player.Complete && !player.Diverged &&
                fresh.Sim.ReplayDigest() == recorded.Sim.ReplayDigest(), "jungle effect replay");
        }
        Console.WriteLine("PASS both teams: five jungle events, three paths, transfer expiry, boss and hero locks, minion, cooldown and replay.");
    }
}

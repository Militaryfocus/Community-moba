using System.Numerics;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;

internal static partial class LiveKitChecks
{
    private static void CheckSkirmishBots(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        static void Next(Duel d, int expected)
        {
            d.Sim.AdvanceAuthoritative();
            for (int slot = 1; slot <= 3; slot++)
                d.Check((d.Sim.HeroSkillCue(d.Me, slot) == d.Sim.TickIndex) == (expected == slot),
                    $"bot expected {expected}, slot {slot} last cast {d.Sim.HeroSkillCue(d.Me, slot)}");
        }

        for (int team = 0; team <= 1; team++)
        {
            Duel Bot(string id, int slot = 1, bool hidden = false) => new(balance, kits, id, slot, team, hidden, bot: true);
            foreach (string id in new[] { "iskra", "omela" })
            {
                var caster = Bot(id, 3);
                caster.Place(caster.Foe + 1, caster.Pos(caster.Foe) + 4f * Vector2.UnitX);
                Next(caster, 2);
                Next(caster, 3);
                Next(caster, 1);
                var sim = caster.Sim;
                var field = sim.KitFieldAt(sim.KitFieldCount - 1);
                caster.Check(field.Contains(caster.Pos(caster.Foe)) && field.Contains(caster.Pos(caster.Foe + 1)),
                    "bot failed to cover both visible targets");
                while (sim.TickIndex < field.StartsAt) sim.AdvanceAuthoritative();
                caster.Check(sim.VisualStatus(caster.Foe).HasFlag(id == "iskra" ? Status.Stun : Status.Root),
                    "control did not cover field start");

                var hidden = Bot(id, 3, hidden: true);
                hidden.Place(hidden.Foe + 1, hidden.Pos(hidden.Foe) + 4f * Vector2.UnitX);
                Next(hidden, 2);
                Next(hidden, 3);
                var area = hidden.Sim.KitFieldAt(hidden.Sim.KitFieldCount - 1);
                hidden.Near(Vector2.Distance(area.Center, hidden.Pos(hidden.Foe + 1)), 0f, "concealed hero biased aim");
            }
            var assassin = Bot("mgla");
            Next(assassin, 1);
            Next(assassin, 2);
            assassin.Check(assassin.Sim.VisualStatus(assassin.Foe).HasFlag(Status.Root), "no root after dash");
            var close = Bot("mgla", 2);
            Next(close, 2);
            Next(close, 0);
            close.Check(close.Sim.SeatSkillCooldown(close.Me, 1) == 0f, "dash wasted in melee");

            var chase = new Duel(balance, kits, "mgla", 1, team, wave: true, bot: true);
            chase.Place(chase.Foe, chase.Forward * 23f);
            var arrival = SkillTiming.Ticks(chase.Sim.Lanes!.FirstWaveSeconds);
            while (chase.Sim.TickIndex < arrival) chase.Sim.AdvanceAuthoritative();
            chase.Place(chase.Me, Vector2.Zero);
            chase.Place(chase.Foe, chase.Forward * 9.5f);
            chase.Sim.ApplyLaneDamage(chase.Foe, 600, 1 - team);
            var creep = chase.Sim.Lanes.Creeps.First(c => c.Team != team);
            creep.StunnedUntil = chase.Sim.TickIndex + MatchMotion.TickRate;
            creep.Position = Vector2.UnitX;
            float creepHp = creep.Health;
            Next(chase, 3);
            chase.Check(chase.Sim.HeroVisibility(1 - team, chase.Me) == OfflineSkirmish.VisibilityState.Invisible &&
                creep.Health == creepHp, "revealed chase by hitting the wave");

            var archer = Bot("strizh", 3);
            archer.Place(archer.Foe + 1, -archer.Forward * kits["strizh"].skills[1].range);
            Next(archer, 3);
            Next(archer, 2);
            archer.Check(Math.Abs(archer.Pos(archer.Me).X) > 1f, "roll failed to avoid enemy behind");
            Next(archer, 1);
        }
        Console.WriteLine("PASS both teams: visible cluster aim, stun and trap timing, dash reserve, flanking roll.");
    }
}

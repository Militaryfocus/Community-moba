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
            // Tikhon opens while Iskra is out of range, independent of seat order.
            foreach (bool lethal in new[] { false, true })
            {
                var mage = new Duel(balance, kits, "iskra", 3, team, bot: true, allyId: "tikhon");
                mage.Place(mage.Me, -8f * mage.Forward);
                mage.Sim.SetAuthorityInput(mage.Ally, new(Vector2.Zero, false, 3, mage.Pos(mage.Foe) - mage.Pos(mage.Ally)));
                Next(mage, 0);
                mage.Check(mage.Sim.VisualStatus(mage.Foe).HasFlag(Status.Stun), "allied stun missing");
                mage.Place(mage.Me, Vector2.Zero);
                if (lethal)
                {
                    mage.Sim.ApplyLaneDamage(mage.Foe, mage.Hp(mage.Foe) - kits["iskra"].skills[1].damage * .5f, team);
                    Next(mage, 2);
                    mage.Check(mage.Hp(mage.Foe) == 0f, "lethal chain did not finish target");
                    continue;
                }
                uint release = mage.Sim.TickIndex + SkillTiming.Ticks(kits["tikhon"].skills[2].stun_sec) + 1;
                Next(mage, 3);
                Next(mage, 1);
                for (uint tick = mage.Sim.TickIndex + 1; tick < release; tick++) Next(mage, 0);
                Next(mage, 2);
                mage.Check(mage.Sim.VisualStatus(mage.Foe).HasFlag(Status.Stun), "chain failed to extend allied stun");
            }

            // The raw chain damage would finish Granit, but his nearby
            // teammate keeps group guard active through the allied stun.
            var guarded = new Duel(balance, kits, "iskra", 3, team, bot: true, allyId: "tikhon", foeId: "granit");
            guarded.Place(guarded.Me, -8f * guarded.Forward);
            guarded.Place(guarded.Foe + 1, guarded.Pos(guarded.Foe) + 4f * Vector2.UnitX);
            guarded.Sim.SetAuthorityInput(guarded.Ally, new(Vector2.Zero, false, 3,
                guarded.Pos(guarded.Foe) - guarded.Pos(guarded.Ally)));
            Next(guarded, 0);
            guarded.Place(guarded.Me, Vector2.Zero);
            guarded.Sim.ApplyLaneDamage(guarded.Foe, guarded.Hp(guarded.Foe) - 120f, team);
            guarded.Near(guarded.Hp(guarded.Foe), 120f, "guarded target health");
            float chain = kits["iskra"].skills[1].damage;
            guarded.Check(guarded.Sim.TeamGuardActive(guarded.Foe) &&
                guarded.Sim.VisualStatus(guarded.Foe).HasFlag(Status.Stun) &&
                chain >= 120f && chain * (1f - kits["granit"].map_group_guard_reduction) < 120f,
                "expected group protection against an otherwise lethal chain");
            Next(guarded, 3);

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

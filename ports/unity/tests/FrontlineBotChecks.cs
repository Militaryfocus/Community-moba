using Rubezh.Simulation;
using System.Numerics;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;
using static Rubezh.Simulation.SkillTiming;

internal static partial class LiveKitChecks
{
    private static void CheckFrontlineBots(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        for (int team = 0; team <= 1; team++)
        {
            Duel Bot(string id, int slot = 1, bool hidden = false) => new(balance, kits, id, slot, team, hidden, bot: true);
            static uint Cue(Duel d, int slot) => d.Sim.HeroSkillCue(d.Me, slot);
            static void AdvanceTo(Duel d, uint tick)
            {
                while (d.Sim.TickIndex < tick && !d.Sim.Ended) d.Sim.AdvanceAuthoritative();
                d.Check(d.Sim.TickIndex == tick, "bot fixture stopped");
            }

            var wall = Bot("granit");
            var rules = new MapMotion.ObstacleRules { blocks_projectile = true, blocks_vision = false };
            wall.Check(wall.Motion.TryAddTemporaryBarrier(new MapMotion.Circle(wall.Forward * 2.5f, .5f, rules), 30, 0),
                "projectile wall fixture");
            AdvanceTo(wall, 1);
            wall.Check(wall.Sim.CanSeeHero(team, wall.Foe) && Cue(wall, 1) == 0, "hook spent against visible wall");
            var hidden = Bot("granit", hidden: true);
            AdvanceTo(hidden, 1);
            hidden.Check(!hidden.Sim.CanSeeHero(team, hidden.Foe) && Cue(hidden, 1) == 0, "hook at concealed target");

            var focus = Bot("granit");
            int weak = focus.Foe + 1;
            focus.Place(weak, focus.Forward * 5 + Vector2.UnitX * 4);
            focus.Sim.ApplyLaneDamage(weak, 600, 1 - team);
            float before = focus.Hp(weak), nearestHp = focus.Hp(focus.Foe);
            AdvanceTo(focus, 20);
            focus.Check(focus.Hp(weak) < before && focus.Hp(focus.Foe) == nearestHp,
                "hook should prefer an exposed wounded hero on the free ray");

            var hook = Bot("granit");
            AdvanceTo(hook, 1);
            hook.Check(Cue(hook, 1) == 1, "did not hook exposed hero");
            AdvanceTo(hook, 2 * MatchMotion.TickRate);
            hook.Check(Cue(hook, 2) > 1 && Cue(hook, 3) > Cue(hook, 2), "expected hook then slam then channel");
            AdvanceTo(hook, Cue(hook, 3) + Ticks(kits["granit"].skills[2].windup_sec));
            hook.Check(hook.Sim.VisualStatus(hook.Foe).HasFlag(Status.Root), "channel missed pulled hero");
            var close = Bot("granit", 2);
            AdvanceTo(close, 1);
            close.Check(Cue(close, 2) == 1 && Cue(close, 1) == 0, "melee slam should precede hook");

            var charge = Bot("ratibor", 2);
            AdvanceTo(charge, 1);
            charge.Check(Cue(charge, 2) == 1 && charge.Sim.VisualStatus(charge.Foe).HasFlag(Status.Stun),
                "expected charge to open");
            var stunEnd = 1 + Ticks(charge.Skill.stun_sec) + 1;
            AdvanceTo(charge, stunEnd - 1);
            charge.Check(Cue(charge, 1) > 1 && Cue(charge, 3) == 0, "taunt overlapped charge, or spear missing");
            AdvanceTo(charge, stunEnd);
            charge.Check(Cue(charge, 3) == stunEnd && charge.Sim.VisualStatus(charge.Foe).HasFlag(Status.Taunt),
                "taunt did not follow charge");

            var approach = Bot("gorn", 3);
            approach.Place(approach.Foe, 5.5f * approach.Forward);
            approach.Sim.SetAuthorityInput(approach.Foe, new(-approach.Forward, false));
            AdvanceTo(approach, 1 + Ticks(approach.Skill.windup_sec));
            approach.Check(approach.Sim.VisualStatus(approach.Foe).HasFlag(Status.Stun), "missed closing target");

            // The first team to act alternates. Shield on tick one when
            // needed so the remote dash always resolves before the anvil.
            var remote = Bot("gorn", 3);
            int runner = remote.Foe + 1;
            uint cast = 1u + (uint)team;
            if (team == 1) remote.Sim.ApplyLaneDamage(remote.Me, 450, 1 - team);
            AdvanceTo(remote, cast - 1);
            remote.Place(remote.Foe, 5.5f * remote.Forward);
            remote.Sim.SetAuthorityInput(remote.Foe, new(-remote.Forward, false));
            remote.Sim.SetAuthorityInput(runner, new(Vector2.Zero, false, 1, Vector2.UnitX));
            AdvanceTo(remote, cast);
            remote.Check(remote.Sim.AuthorityActionActor(0) == remote.Foe &&
                remote.Sim.HeroSkillCue(runner, 1) == cast && !remote.Sim.CanSeeHero(team, runner) &&
                Cue(remote, 3) == cast, "expected distant dash before anvil on same tick");
            AdvanceTo(remote, cast + Ticks(remote.Skill.windup_sec));
            remote.Check(remote.Sim.VisualStatus(remote.Foe).HasFlag(Status.Stun),
                "unrelated dash erased closing target movement");

            var anvil = Bot("gorn", 3);
            anvil.Sim.ApplyLaneDamage(anvil.Me, 450, 1 - team);
            AdvanceTo(anvil, 1);
            anvil.Check(Cue(anvil, 2) == 1, "low health shield missing");
            AdvanceTo(anvil, 2 + Ticks(anvil.Skill.windup_sec));
            anvil.Check(Cue(anvil, 3) == 2 && Cue(anvil, 1) > 2 && anvil.Sim.VisualStatus(anvil.Foe).HasFlag(Status.Stun)
                && anvil.Motion.TemporaryBarriers.Count == 1, "expected legal anvil placement, stun and hammer");
        }
        Console.WriteLine("PASS frontline bots on both teams: hook path, pull and slam, timed taunt, shield and barrier.");
    }
}

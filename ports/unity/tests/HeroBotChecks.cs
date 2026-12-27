using System.Numerics;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;

internal static partial class LiveKitChecks
{
    private static void CheckHeroBots(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        for (int team = 0; team < 2; team++)
        {
            Duel Bot(string id, int slot, string ally = "mgla", string foe = "mgla") =>
                new(balance, kits, id, slot, team, bot:true, allyId:ally, foeId:foe, teamDrill:true);
            static void Advance(Duel d, int ticks = 1)
            {
                for (int j = 0; j < ticks; j++) d.Sim.AdvanceAuthoritative();
            }
            static uint Cue(Duel d, int slot) => d.Sim.HeroSkillCue(d.Me, slot);

            var guard = Bot("ratibor", 3, "strizh", "klin");
            guard.Place(guard.Ally, guard.Forward * 2f);
            guard.Place(guard.Foe, guard.Forward * 3.5f);
            Advance(guard);
            guard.Check(Cue(guard, 3) == 1 && Cue(guard, 2) == 0 &&
                guard.Sim.VisualStatus(guard.Foe).HasFlag(Status.Taunt), "charged instead of peeling the diver");

            var ward = Bot("tikhon", 2, "strizh");
            ward.Place(ward.Foe, ward.Forward * 2f);
            ward.Place(ward.Ally, ward.Forward * 3.5f);
            ward.Place(ward.Me+2, Vector2.UnitX * 1.4f);
            ward.Sim.ApplyLaneDamage(ward.Me+2, ward.Hp(ward.Me+2) * .46f, 1-team);
            ward.Sim.ApplyLaneDamage(ward.Ally, ward.Hp(ward.Ally) * .55f, 1-team);
            ward.Sim.GrantNeutralShield(ward.Ally, ward.Skill.amount + 10f, 60);
            Advance(ward);
            ward.Check(ward.Sim.PlayerAt(ward.Me+2).Shield > 0f, "wasted ward on a larger Spirit shield");

            var howl = Bot("lada", 3);
            howl.Place(howl.Me+2, -Vector2.UnitX * 3f);
            for (int seat = howl.Me; seat <= howl.Me+2; seat++)
                howl.Sim.ApplyLaneDamage(seat, howl.Skill.amount * .75f, 1-team);
            Advance(howl);
            howl.Check(Cue(howl, 3) == 1, "ignored three nearby partial wounds");

            var phase = Bot("klin", 1);
            phase.Place(phase.Ally, -Vector2.UnitX * 3f);
            phase.Place(phase.Foe, phase.Forward * 4f);
            phase.Place(phase.Foe+2, phase.Forward * 6f + Vector2.UnitX * 1.5f);
            Advance(phase, 2);
            phase.Check(Cue(phase, 1) == 1 && Cue(phase, 2) == 0, "spent both dashes on contested entry");
            phase.Sim.ApplyLaneDamage(phase.Foe, phase.Hp(phase.Foe) - 145f, team);
            Advance(phase);
            phase.Check(Cue(phase, 3) == 3 && phase.Hp(phase.Foe) == 0f, "failed to finish the wounded target");
            float before = Vector2.Distance(phase.Pos(phase.Me), phase.Pos(phase.Foe+2));
            Advance(phase);
            phase.Check(Cue(phase, 2) == 4 && Vector2.Distance(phase.Pos(phase.Me), phase.Pos(phase.Foe+2)) > before,
                "failed to escape the second enemy after finishing");

            foreach (bool cover in new[] { false, true })
            {
                var mage = Bot("asteria", 3);
                mage.Place(mage.Ally, -Vector2.UnitX * 12f);
                mage.Place(mage.Foe, mage.Forward * 4.5f);
                mage.Place(mage.Foe+2, mage.Forward * 4.5f + Vector2.UnitX * 1.5f);
                if (cover) mage.Place(mage.Me+2, mage.Forward * 2f);
                Advance(mage, 2);
                mage.Check(Cue(mage, 2) == 1 && (Cue(mage, 3) == 2) == cover, "ignored channel cover");
            }

            var trap = Bot("omela", 2, "iskra");
            trap.Sim.SetAuthorityInput(trap.Foe, new AuthorityInput(Vector2.UnitX, false, 0, null));
            Advance(trap);
            trap.Check(Cue(trap, 2) == 1 && trap.Sim.KitFieldAt(0).Center.X > trap.Pos(trap.Foe).X &&
                trap.Sim.KitFieldAt(0).Contains(trap.Pos(trap.Foe)), "trap did not lead visible movement");

            var partner = Bot("granit", 1, "iskra");
            partner.Place(partner.Ally, Vector2.UnitX * 6.4f);
            Advance(partner);
            partner.Check(partner.Pos(partner.Me).X > 0f, "pursuit ignored a nearby back-line partner");

            var hook = Bot("granit", 1, "iskra");
            hook.Place(hook.Foe, hook.Forward * 5.3f);
            hook.Place(hook.Foe+1, hook.Forward * 5f + Vector2.UnitX * 3f);
            int caught = -1;
            hook.Sim.TeamDecision += (kind, source, target) =>
            {
                if (kind == OfflineSkirmish.TeamEvent.HookHit && source == hook.Me) caught = target;
            };
            Advance(hook, 22);
            hook.Check(Cue(hook, 1) == 1 && caught == hook.Foe+1, "did not prioritise the open mid-lane target");
        }
        Console.WriteLine("PASS both teams: hook priority, peel, ward, group heal, phase escape, channel cover and trap lead.");
    }
}

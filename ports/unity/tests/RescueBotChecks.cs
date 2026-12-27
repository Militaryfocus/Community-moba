using System.Numerics;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;

internal static partial class LiveKitChecks
{
    private static void CheckRescueBots(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        for (int t = 0; t < 2; t++)
        {
            Duel Bot(string id) => new(balance, kits, id, 1, t, bot: true);
            var ward = Bot("tikhon");
            ward.Sim.ApplyLaneDamage(ward.Ally, 500, 1 - t);
            float hp = ward.Hp(ward.Ally);
            ward.Sim.AdvanceAuthoritative();
            ward.Near(ward.Sim.PlayerAt(ward.Ally).Shield, kits["tikhon"].skills[1].amount, "ward before heal");
            ward.Near(ward.Hp(ward.Ally), hp, "only one cast");
            ward.Sim.AdvanceAuthoritative();
            ward.Check(ward.Hp(ward.Ally) > hp, "follow up with healing");
            ward.Sim.AdvanceAuthoritative();
            ward.Check(ward.Sim.HeroSkillCue(ward.Me, 3) == 3, "stun after rescue");

            // The first visible enemy is already stunned by the teammate.
            // A second one on the same ray cannot be singled out by a drag.
            var ray = new Duel(balance, kits, "tikhon", 1, t, bot: true, allyId: "iskra");
            ray.Place(ray.Foe + 1, ray.Forward * 5);
            ray.Sim.ApplyLaneDamage(ray.Ally, 500, 1 - t);
            ray.Sim.SetAuthorityInput(ray.Ally, new(Vector2.Zero, false, 2, ray.Pos(ray.Foe) - ray.Pos(ray.Ally)));
            ray.Sim.AdvanceAuthoritative();
            ray.Sim.SetAuthorityInput(ray.Ally, default);
            ray.Sim.AdvanceAuthoritative();
            ray.Sim.AdvanceAuthoritative();
            ray.Check(ray.Sim.VisualStatus(ray.Foe).HasFlag(OfflineSkirmish.KitVisualStatus.Stun) &&
                ray.Sim.HeroSkillCue(ray.Me, 3) == 0, "avoid stunning the same hero on an obstructed ray");
            ray.Place(ray.Foe + 1, ray.Forward * 5 + Vector2.UnitX * 2);
            ray.Sim.AdvanceAuthoritative();
            ray.Check(ray.Sim.HeroSkillCue(ray.Me, 3) == 4 &&
                ray.Sim.VisualStatus(ray.Foe + 1).HasFlag(OfflineSkirmish.KitVisualStatus.Stun), "stun free hero when aim clears");

            var group = Bot("lada");
            group.Sim.ApplyLaneDamage(group.Me, 240, 1 - t);
            group.Sim.ApplyLaneDamage(group.Ally, 240, 1 - t);
            group.Sim.AdvanceAuthoritative();
            group.Check(group.Sim.HeroSkillCue(group.Me, 3) == 1, "two full healing portions");

            var bite = Bot("lada");
            bite.Place(bite.Foe, 2.5f * bite.Forward);
            bite.Sim.AdvanceAuthoritative();
            bite.Sim.AdvanceAuthoritative();
            bite.Check(bite.Sim.HeroSkillCue(bite.Me, 2) == 1 && bite.Sim.HeroSkillCue(bite.Me, 1) == 0,
                "bite without wasting leap in melee");

            var gap = Bot("lada");
            gap.Place(gap.Foe, 6f * gap.Forward);
            gap.Sim.AdvanceAuthoritative();
            gap.Sim.AdvanceAuthoritative();
            gap.Check(gap.Sim.HeroSkillCue(gap.Me, 1) == 1 && gap.Sim.HeroSkillCue(gap.Me, 2) == 2,
                "gap closer into bite");

            var crowd = Bot("lada");
            crowd.Place(crowd.Ally, -crowd.Forward * 12f);
            for (int j = -1; j <= 1; j++)
                crowd.Place(crowd.Foe + j + 1, crowd.Forward * (j == 0 ? 6 : 9) + Vector2.UnitX * j * 2);
            crowd.Sim.AdvanceAuthoritative();
            crowd.Check(crowd.Sim.HeroSkillCue(crowd.Me, 1) == 0, "avoid solo jump into three");
        }
        Console.WriteLine("PASS both teams: rescue priorities, group heal, melee bite, leap follow-up, visible crowd.");
    }
}

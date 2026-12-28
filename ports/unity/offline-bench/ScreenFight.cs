// Deliberately outside Assets. No additional policy is shipped to the app.
namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    internal int ScreenTeam = -1;
    internal int UnsafeEntries, ProtectedTargets;

    partial void ScreenFight(int team,int front,int guard,int foe,int threats,int ready,
        TacticsRules rules,ref bool unsafeEntry,ref float score)
    {
        RankTeamTarget(team, front, guard, foe, threats, ready, rules, ref unsafeEntry, ref score);
        if (team != ScreenTeam || !HasCombatModel(front)) return;
        // PickFight has already checked visibility, reach, crowd control and towers.
        // Never start a discretionary chase into a lethal visible volley.
        float hit = 0f;
        var actor = motion.HeroAt(front);
        for (int j = 0; j < hp.Length; j++)
        {
            if (!VisibleFoe(team,j) || TickIndex < blockActionUntil[j]) continue;
            var attacker = motion.HeroAt(j);
            float reach = attacks[j].Range + actor.Spec.BodyRadius;
            if (System.Numerics.Vector2.DistanceSquared(actor.Position,attacker.Position) > reach * reach ||
                !motion.ClearSight(actor.Position,attacker.Position)) continue;
            hit += IncomingDamage(front,BasicPreview(j),attacker.Spec.Team,j,out _,basic:true);
        }
        float reserve = (hp[front] - hit) / MaxHealth(front);
        if (guard < 0)
        {
            if (reserve < rules.retreat_hp_frac ||
                (threats > ready && reserve < rules.outnumbered_health_frac))
            {
                unsafeEntry = true;
                UnsafeEntries++;
            }
            return;
        }
        // Keep legal rescues available. Rank an imminent threat to a vulnerable
        // marksman or mage above a secondary chase when the responder can help.
        if (reserve < rules.retreat_hp_frac || hp[guard] >= MaxHealth(guard)*(BotSkillPolicy?.support_hp_frac ?? rules.return_hp_frac))
            return;
        float range = attacks[foe].Range + motion.HeroAt(guard).Spec.BodyRadius;
        if (System.Numerics.Vector2.DistanceSquared(motion.HeroAt(foe).Position,
                motion.HeroAt(guard).Position) > range * range && !KitCasting(foe,TickIndex)) return;
        score -= rules.team_peel_weight * (1f - hp[guard] / MaxHealth(guard));
        ProtectedTargets++;
    }
}

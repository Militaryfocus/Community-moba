#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        // Both teams in the client. The offline comparison can limit this to one draft.
        private int squadMask;
        private bool Squad(int team) => (squadMask & (1 << team)) != 0 && TeamPlay;

        private bool ReadyForCall(int i, int team) => CanJoin(i,team) &&
            !KitCasting(i,TickIndex) && KitTaunter(i,TickIndex)<0 && TickIndex>=rosterKits[i].Rooted &&
            !(orders[team].Includes(i) && orders[team].Task is TeamTask.Withdraw or TeamTask.Defend);

        // Only a projectile already on its way, in sight and arriving before our
        // control can reserve a target. Re-evaluate each tick in case it misses.
        private bool IncomingControl(int team,int foe,uint impact)
        {
            if(!VisibleFoe(team,foe))return false;
            for(int k=0;k<kitBolts.Count;k++)
            {
                var shot=kitBolts[k];
                var s=shot.Skill;
                float duration=Math.Max(s.stun_sec,s.root_sec);
                if(duration<=0f || motion.HeroAt(shot.Owner).Spec.Team!=team ||
                   !MapAllows(s,HeroHit) || !KitProjectileVisible(k,team))continue;
                var p=shot.Motion;
                float seconds=(float)p.Life;
                if(seconds<=0f)continue;
                var end=p.Position+p.Direction*(s.speed*seconds);
                // ResolveBoltStep consumes a bolt on the first hero. Keep its
                // seat-order tie break, but never probe an unseen blocker.
                float wall=s.projectile_terrain=="stop"?motion.ProjectileEntry(p.Position,end,s.radius):float.PositiveInfinity;
                float at=float.PositiveInfinity;
                int first=-1;
                for(int j=0;j<hp.Length;j++)
                {
                    if(!VisibleFoe(team,j))continue;
                    var actor=motion.HeroAt(j);
                    float entry=MapMotion.SegmentEntry(p.Position,end,actor.Position,actor.Spec.BodyRadius+s.radius);
                    if(entry>=wall || entry>=at-.0001f)continue;
                    first=j;
                    at=entry;
                }
                if(first!=foe)continue;
                uint arrival=TickIndex+SkillTiming.Ticks(at*seconds);
                if(arrival<=impact && impact<arrival+SkillTiming.Ticks(duration))return true;
            }
            return false;
        }

        // Compare reachable targets using only attacks that are currently
        // in range. A channel can threaten an ally beyond basic attack range.
        private bool CanThreaten(int foe,int ally)
        {
            var attacker=motion.HeroAt(foe);
            var victim=motion.HeroAt(ally);
            return TickIndex>=blockActionUntil[foe] &&
                (KitCasting(foe,TickIndex) ||
                 (Vector2.Distance(attacker.Position,victim.Position)<=attacks[foe].Range+victim.Spec.BodyRadius &&
                  motion.ClearSight(attacker.Position,victim.Position)));
        }

        private float VisibleReserve(int team,int front)
        {
            float remaining=hp[front]+Math.Max(ActiveSkillShield(front),ActiveNeutralShield(front));
            for(int j=0;j<PlayerCount;j++)
            {
                if(!VisibleFoe(team,j) || TickIndex<blockActionUntil[j])continue;
                var actor=motion.HeroAt(front);
                var attacker=motion.HeroAt(j);
                if(Vector2.Distance(attacker.Position,actor.Position)>attacks[j].Range+actor.Spec.BodyRadius ||
                   !motion.ClearSight(attacker.Position,actor.Position))continue;
                remaining-=IncomingDamage(front,BasicPreview(j),attacker.Spec.Team,j,out _,basic:true,observerTeam:team);
            }
            return remaining/MaxHealth(front);
        }

        private void SquadPriority(int team,int front,int guard,int foe,int threats,int ready,
            TacticsRules rules,ref bool unsafeEntry,ref float score)
        {
            float reserve=VisibleReserve(team,front);
            if(guard>=0)
            {
                if(CanThreaten(foe,guard))
                    score-=rules.team_peel_weight*(1f-hp[guard]/MaxHealth(guard));
                return;
            }
            if(reserve<rules.retreat_hp_frac || (threats>ready && reserve<rules.outnumbered_health_frac))
            {
                unsafeEntry=true;
                return;
            }
            // Do not lure the back line into a chase without superior numbers.
            bool ranged=mapRoles[front] is ArenaRole.Mid or ArenaRole.Gold;
            var target=motion.HeroAt(foe);
            bool chasing=Vector2.Distance(motion.HeroAt(front).Position,target.Position)>
                attacks[front].Range+target.Spec.BodyRadius;
            if(ranged && chasing && threats>=ready)score+=rules.team_follow_weight;
            if(ready>=threats && hp[foe]<=rules.dive_finish_hp_frac*MaxHealth(foe))
                score-=rules.team_follow_weight;
        }

        private bool SafeFlank(int scout,Vector2 point,TacticsRules rules)
        {
            var local=TacticalCountsAt(scout,point,rules.tactical_group_radius);
            if(local.VisibleEnemies>local.Allies || !SafeDash(motion.HeroAt(scout).Spec.Team,point))return false;
            for(int k=0;k<kitZones.Count;k++)
            {
                var zone=kitZones[k];
                int team=motion.HeroAt(scout).Spec.Team;
                if(motion.HeroAt(zone.Owner).Spec.Team!=team && zone.Field.Contains(point) &&
                   MapAllows(zone.Skill,HeroHit) && KitFieldVisible(k,team))return false;
            }
            return true;
        }
    }
}

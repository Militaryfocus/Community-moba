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

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        private struct RiverPair
        {
            internal bool Live;
            internal int Execute,Members,Screen,Threat;
            internal Vector2 Post;
        }
        private readonly RiverPair[] riverPairs=new RiverPair[2];
        private readonly int[] baseGuard={-1,-1};
        private readonly uint[] regroupBefore=new uint[2];
        private void PlanRiver(int team,TacticsRules rules)
        {
            if(Neutrals?.Spirit is not {Alive:true} target || Neutrals.RiverTactics is not {} river ||
                target.Phase==NeutralObjectives.CampPhase.Return || !CanSeePoint(team,target.Position,target.Radius))
            {riverPairs[team]=default;return;}
            if(TickIndex%(uint)rules.team_step_ticks!=0&&riverPairs[team].Live)return;
            int jungle=AllyAtRole(-1,team,ArenaRole.Jungle);
            int execute=-1,helpers=0;
            if(jungle>=0&&!Away(jungle)&&IsControlled(jungle)&&Neutrals.RetributionEnabled&&
                Neutrals.RetributionReadyAt(jungle)<=TickIndex&&
                Vector2.Distance(motion.HeroAt(jungle).Position,target.Position)<=target.Radius+Neutrals.RetributionRules.retribution_range)
                execute=jungle;
            int screen=-1;
            for(int n=0;n<Math.Min(2,river.join_limit);n++)
            {
                float best=float.PositiveInfinity;int seat=-1;
                for(int j=0;j<hp.Length;j++)
                {
                    if(!CanJoin(j,team)||Assigned(team,j)||baseGuard[team]==j||(helpers&(1<<j))!=0||
                        hp[j]<MaxHealth(j)*river.min_hp_frac||KitCasting(j,TickIndex)||KitTaunter(j,TickIndex)>=0||
                        (orders[team].Includes(j)&&orders[team].Task is TeamTask.Intercept or TeamTask.Withdraw or TeamTask.Siege))continue;
                    float d=Vector2.Distance(motion.HeroAt(j).Position,target.Position);
                    if(d>river.join_radius)continue;
                    if(n==0&&execute<0&&j==jungle&&Neutrals.RetributionEnabled&&Neutrals.RetributionReadyAt(j)<=TickIndex)d=-1;
                    else if(n==0&&execute<0&&cooldown[j]>Math.Max(0,d-attacks[j].Range-target.Radius)/motion.HeroAt(j).Spec.MoveSpeed+.2f)
                        d+=river.join_radius;
                    if(d<best){seat=j;best=d;}
                }
                if(seat<0)break;
                helpers|=1<<seat;
                if(execute<0)execute=seat;
                else if(screen<0)screen=seat;
            }
            var pair=new RiverPair{Live=true,Execute=execute,Members=helpers,Screen=-1,Threat=-1};
            if(screen>=0)
            {
                float best=rules.team_focus_radius;
                for(int j=0;j<hp.Length;j++)
                {
                    if(!VisibleFoe(team,j))continue;
                    var delta=motion.HeroAt(j).Position-target.Position;
                    float d=delta.Length();
                    if(d>=best||d<.01f)continue;
                    var point=target.Position+delta*(Math.Min(d*.5f,river.rally_radius)/d);
                    var actor=motion.HeroAt(screen);
                    if(!motion.IsBodyLegal(point,actor.Spec.BodyRadius)||!SafeFlank(screen,point,rules)||
                        WalkTicks(screen,actor.Position,point,actor.Spec.BodyRadius,out _)==int.MaxValue)continue;
                    pair.Screen=screen;pair.Threat=j;pair.Post=point;best=d;
                }
            }
            riverPairs[team]=pair;
        }

        private bool OnScreen(int team,int seat)
        {
            var pair=riverPairs[team];
            return pair.Live&&pair.Screen==seat&&VisibleFoe(team,pair.Threat);
        }
        private bool RespondToRiver(int i,int team,TacticsRules rules,out Vector2 move)
        {
            move=default;
            var pair=riverPairs[team];
            if(!pair.Live||(pair.Members&(1<<i))==0||Neutrals?.Spirit is not {Alive:true} spirit||
                !CanSeePoint(team,spirit.Position,spirit.Radius))return false;
            var actor=motion.HeroAt(i);
            intentions[i]=BotIntent.River;
            if(RiverScreen(i,spirit.Position,rules,out var away))
            {move=SafeApproach(actor,away,rules);return true;}
            if(OnScreen(team,i))
            {
                move=SafeApproach(actor,StopNear(actor.Position,pair.Post,actor.Spec.BodyRadius),rules);
                return true;
            }
            objectiveTargets[i]=spirit;
            move=SafeApproach(actor,StopNear(actor.Position,spirit.Position,
                Math.Max(.1f,attacks[i].Range+spirit.Radius-rules.approach_margin)),rules);
            return true;
        }

        // Releasing just the selected rescuer leaves the original withdrawal
        // deadline intact for every other survivor, even after an order change.
        private TeamOrder LostInitiator(int team,TeamOrder old,TacticsRules rules)
        {
            var fallback=Cancel(team,old,TeamEvent.LostLeader,old.Task!=TeamTask.Defend);
            if(old.Task is not (TeamTask.Focus or TeamTask.Ambush or TeamTask.Intercept))return fallback;
            regroupBefore[team]=fallback.Until;
            for(int i=0;i<hp.Length;i++)if(old.Includes(i))follow[i]=default;
            return TickIndex%(uint)rules.team_step_ticks==0?RescueAfterLoss(team,fallback,rules):fallback;
        }
        private TeamOrder RescueAfterLoss(int team,TeamOrder fallback,TacticsRules rules)
        {
            int gold=AllyAtRole(-1,team,ArenaRole.Gold);
            int enemy=DirectThreat(team,gold);
            if(enemy<0)return fallback;
            var point=motion.HeroAt(enemy).Position;
            int rescue=-1;float best=rules.team_focus_radius;
            for(int j=0;j<hp.Length;j++)
            {
                if(j==gold||j==fallback.Front||!CanJoin(j,team)||Assigned(team,j)||
                    KitCasting(j,TickIndex)||KitTaunter(j,TickIndex)>=0||TickIndex<rosterKits[j].Rooted||
                    VisibleReserve(team,j)<rules.retreat_hp_frac||!SafeFlank(j,point,rules))continue;
                var actor=motion.HeroAt(j);
                float distance=Vector2.Distance(actor.Position,point);
                if(distance>=best||WalkTicks(j,actor.Position,point,attacks[j].Range,out _)==int.MaxValue)continue;
                rescue=j;best=distance;
            }
            if(rescue<0)return fallback;
            for(int j=0;j<hp.Length;j++)
                if(j!=rescue&&fallback.Includes(j))retreatUntil[j]=Math.Max(retreatUntil[j],fallback.Until);
            regroupBefore[team]=0;
            return NewOrder(TeamTask.Intercept,rescue,enemy,1<<rescue,point);
        }

        private bool LeaveLair(int i,int team,TacticsRules r,out Vector2 move)
        {
            move=default;
            if(baseGuard[team]<0||Guardian is not {Alive:true} boss||
                CanContestGuardian(team,boss.Position,r))return false;
            var actor=motion.HeroAt(i);
            var away=actor.Position-boss.Position;
            if(away.Length()>boss.LairRadius+r.lair_margin)return false;
            intentions[i]=BotIntent.Retreat;
            move=SafeApproach(actor,away.LengthSquared()>.0001f?away:EconomyCore(team)-actor.Position,r);
            return true;
        }
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        private struct Chase
        {
            internal int Foe,Elapsed;
            internal uint Last,ReturnUntil;
        }
        private Chase[] chasing=Array.Empty<Chase>();
        internal long PursuitTicks {get;private set;}
        internal void AssessChases(bool limit)
        {
            if(!BotScrimmage||!TeamPlay||TickIndex!=0||IsRecordingReplay||authorityInputs!=null||chasing.Length!=0||teamTrial!=TeamTrial.None)
                throw new InvalidOperationException("Only a fresh, unrecorded bot scrimmage can measure pursuits.");
            tactics!.chase_limit_trial=limit;
            chasing=new Chase[PlayerCount];
            TeamDamage+=(attacker,victim)=>
            {
                if((uint)attacker<(uint)PlayerCount&&chasing[attacker].Foe==victim)chasing[attacker]=default;
            };
        }

        private bool LimitPursuit(int i,int team,int foe,TacticsRules rules,out Vector2 move)
        {
            move=default;
            if(chasing.Length==0)return false;
            ref var chase=ref chasing[i];
            if(orders[team].Includes(i)&&orders[team].Task is TeamTask.Intercept or TeamTask.Defend)
            {chase=default;return false;}
            if(chase.ReturnUntil<=TickIndex)
            {
                if(foe<0||!VisibleFoe(team,foe)||CanFollowNow(i,foe)){chase=default;return false;}
                if(team==LocalTeam)PursuitTicks++;
                chase.Elapsed=chase.Last+1==TickIndex&&chase.Foe==foe?chase.Elapsed+1:1;
                chase.Last=TickIndex;chase.Foe=foe;
                if(!rules.chase_limit_trial||chase.Elapsed<rules.chase_limit_ticks)return false;
                chase.ReturnUntil=TickIndex+(uint)rules.team_fallback_ticks;
            }
            var actor=motion.HeroAt(i);float best=float.PositiveInfinity;
            Vector2 point=EconomyCore(team);
            int route=ArenaRoles.Route(mapRoles[i]);
            for(int n=0;n<Lanes!.Creeps.Count;n++)
            {
                var c=Lanes.Creeps[n];
                if(c.Health<=0||c.IsSummon||c.Team!=team||c.Route!=route)continue;
                float d=Vector2.DistanceSquared(actor.Position,c.Position);
                if(d>=best||!SafeFlank(i,c.Position,rules))continue;
                point=c.Position;best=d;
            }
            intentions[i]=BotIntent.Retreat;
            move=SafeApproach(actor,StopNear(actor.Position,point,rules.lane_width),rules);
            return true;
        }
    }
}

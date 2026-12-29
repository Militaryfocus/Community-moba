#if PUBLIC_TOWER_ALARM
// Compiled by tower_alarm.py only, outside Assets and outside the standard TeamChecks build.
using System.Numerics;
using System.Text.Json;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    private sealed class PublicAlarm
    {
        internal readonly float[] Health, Shield;
        internal readonly uint[] Until;
        internal readonly bool[] ShieldOnly;
        internal readonly int[] AssignedAt;
        internal readonly List<object> Dispatches=new();
        internal int RoamTicks, JungleTicks, LossTicks, ShieldTicks;
        internal PublicAlarm(int buildings)
        {
            Health=new float[buildings]; Shield=new float[buildings]; Until=new uint[buildings];
            ShieldOnly=new bool[buildings]; AssignedAt=Enumerable.Repeat(-1,buildings).ToArray();
        }
    }

    private PublicAlarm? publicAlarm;

    private void StartPublicAlarm()
    {
        if(publicAlarm!=null||TickIndex!=0||!BotScrimmage||!TeamPlay||authorityInputs!=null||
            Training!=null||Expedition!=null||IsRecordingReplay||Watch!=null||
            teamTrial!=TeamTrial.None||chasing.Length!=0)
            throw new InvalidOperationException("Public tower alarms require a fresh, isolated 5v5 bot match.");
        publicAlarm=new PublicAlarm(Lanes!.Objectives.BuildingCount);
    }

    private void AdvanceProbe()
    {
        if(publicAlarm is not {} a){Advance(default,false);return;}
        if(!BotScrimmage||authorityInputs!=null||IsRecordingReplay||Training!=null||Expedition!=null)
            throw new InvalidOperationException("The tower experiment cannot accept external inputs or recordings.");
        var structures=Lanes!.Objectives;
        for(int b=0;b<structures.BuildingCount;b++)
        {
            a.Health[b]=structures.BuildingAt(b).Health;
            // Sample the SAME effective tick before and after the advance. An expiring
            // shield can reach zero without taking damage and must not raise an alarm.
            a.Shield[b]=structures.ShieldAt(b,TickIndex+1);
        }
        Advance(default,false);
        for(int b=0;b<structures.BuildingCount;b++)
        {
            var tower=structures.BuildingAt(b);
            if(tower.IsCore||tower.Health<=0f||tower.Route<0)continue;
            bool lostHP=tower.Health<a.Health[b];
            bool lostShield=structures.ShieldAt(b,TickIndex)<a.Shield[b];
            if(!lostHP&&!lostShield)continue;
            a.LossTicks++;
            if(lostShield)a.ShieldTicks++;
            a.ShieldOnly[b]=!lostHP;
            a.Until[b]=TickIndex+Lanes.DefenseCycle(b);
        }
    }

    // No target, attacker coordinates, projectile history or enemy wave data.
    // The destination is fixed by the public lane and the damaged tower.
    private bool TryPublicAlarm(int i,int team,TacticsRules rules,out Vector2 move)
    {
        move=default;
        if(publicAlarm is not {} a||TickIndex<=roamMidTicks||baseGuard[team]>=0||
            orders[team].Task==TeamTask.Defend||!AlarmAvailable(i,team,rules))return false;
        int other=AllyAtRole(-1,team,mapRoles[i]==ArenaRole.Roam?ArenaRole.Jungle:ArenaRole.Roam);
        var actor=motion.HeroAt(i);
        var structures=Lanes!.Objectives;
        int chosen=-1,best=int.MaxValue;
        Vector2 step=default;
        for(int b=0;b<structures.BuildingCount;b++)
        {
            if(TickIndex>=a.Until[b])continue;
            var tower=structures.BuildingAt(b);
            if(tower.Team!=team||tower.Health<=0f||tower.IsCore||HasLaneGuard(team,tower.Route))continue;
            int owner=Owner(team,tower.Route);
            if(!Away(owner)&&Vector2.Distance(motion.HeroAt(owner).Position,tower.Position)<=rules.tower_range)continue;
            if(Vector2.Distance(actor.Position,tower.Position)>rules.defend_dist)continue;
            var route=Lanes.TacticalRoute(tower.Route);
            Vector2 point=route.TeamAt(team,route.TeamProgress(team,tower.Position)+rules.tower_range);
            int eta=WalkTicks(i,actor.Position,point,Math.Max(.1f,attacks[i].Range-rules.approach_margin),out var via);
            if(eta>=best)continue;
            // Choose one available responder, preserving the existing roamer tie-break.
            if(other>=0&&AlarmAvailable(other,team,rules))
            {
                var from=motion.HeroAt(other).Position;
                if(Vector2.Distance(from,tower.Position)<=rules.defend_dist)
                {
                    int alt=WalkTicks(other,from,point,Math.Max(.1f,attacks[other].Range-rules.approach_margin),out _);
                    if(alt<eta||alt==eta&&mapRoles[other]==ArenaRole.Roam)continue;
                }
            }
            chosen=b;best=eta;step=via;
        }
        if(chosen<0)return false;
        if(a.AssignedAt[chosen]<0||TickIndex>a.AssignedAt[chosen]+1)
            a.Dispatches.Add(new{tick=TickIndex,team,tower=chosen,role=mapRoles[i].ToString(),shieldOnly=a.ShieldOnly[chosen]});
        a.AssignedAt[chosen]=(int)TickIndex;
        if(mapRoles[i]==ArenaRole.Roam)a.RoamTicks++;else a.JungleTicks++;
        intentions[i]=BotIntent.Defend;
        move=SafeApproach(actor,step-actor.Position,rules);
        return true;
    }

    private bool AlarmAvailable(int i,int team,TacticsRules r)=>
        (mapRoles[i]==ArenaRole.Roam||mapRoles[i]==ArenaRole.Jungle&&TickIndex>=roleOpeningTicks)&&
        !orders[team].Includes(i)&&!Assigned(team,i)&&CanJoin(i,team)&&!KitCasting(i,TickIndex)&&
        hp[i]>=MaxHealth(i)*r.objective_min_hp_frac&&!RecentAlliedHeroCombat(team,i)&&
        DirectThreat(team,i)<0&&Target(i,tacticalEngageRange,out _)<0;

    private static object ObserveFirst(int[] roster,int seed,bool inverse,bool enabled)
    {
        var match=new ArenaFixture(roster[2],0,false,roster,seed,inverse).Match;
        if(enabled)match.StartPublicAlarm();
        var lanes=match.Lanes!;
        var structures=lanes.Objectives;
        var losses=new List<object>();
        var hits=new int[structures.BuildingCount];
        var uncovered=new int[structures.BuildingCount];
        var hpLoss=new double[structures.BuildingCount];
        var shieldLoss=new double[structures.BuildingCount];
        // Detached observer for post-match metrics. These values never feed the policy.
        var balance=JsonSerializer.Deserialize<LaneCombat.DefenseData>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory,"balance","tower.json")),new JsonSerializerOptions{IncludeFields=true})!;
        lanes.StructureDamaged+=hit=>{
            if(hit.HeroIndex<0)return;
            int b=hit.Index;
            var tower=structures.BuildingAt(b);
            hits[b]++;
            if(lanes.Creeps.Any(c=>c.Team!=tower.Team&&c.Route==tower.Route&&c.Health>0&&!c.IsSummon&&
                Vector2.DistanceSquared(c.Position,tower.Position)<=balance.fortify_radius*balance.fortify_radius))return;
            uncovered[b]++;
            hpLoss[b]+=hit.Hp;shieldLoss[b]+=hit.Shield;
        };
        int first=-1;
        structures.BuildingDestroyed+=idx=>{
            var b=structures.BuildingAt(idx);
            if(b.IsCore)return;
            if(first<0)first=idx;
            var nearby=Enumerable.Range(0,match.PlayerCount).Where(i=>match.PlayerAt(i).Alive&&
                Vector2.DistanceSquared(match.PlayerAt(i).Hero.Position,b.Position)<=100f).ToArray();
            string[] Roles(int side)=>nearby.Where(i=>match.PlayerAt(i).Hero.Spec.Team==side)
                .Select(i=>match.PositionRole(i).ToString()!).ToArray();
            var wave=lanes.Creeps.Where(c=>c.Route==b.Route&&c.Team!=b.Team&&c.Health>0&&
                Vector2.DistanceSquared(c.Position,b.Position)<=100f).Select(c=>new{c.Id,c.Kind}).ToArray();
            losses.Add(new{idx,lane=b.Route,side=b.Team,wave,attackers=Roles(1-b.Team),defenders=Roles(b.Team)});
        };
        while(first<0&&!match.Ended)match.AdvanceProbe();
        var a=match.publicAlarm;
        return new{tick=match.TickIndex,losses,heroHits=first<0?0:hits[first],uncoveredHits=first<0?0:uncovered[first],
            uncoveredHP=first<0?0:hpLoss[first],uncoveredShield=first<0?0:shieldLoss[first],
            lossTicks=a?.LossTicks,shieldTicks=a?.ShieldTicks,alarmRoamTicks=a?.RoamTicks,
            alarmJungleTicks=a?.JungleTicks,dispatches=a?.Dispatches};
    }

    private static void Main(string[] args)
    {
        if(args is not ["--tower-alarm",var output,var workers]||workers is not ("1" or "2"))
            throw new ArgumentException("Only --tower-alarm FILE WORKERS is supported.");
        var ids=Enumerable.Range(0,5).SelectMany(n=>Enumerable.Range(196*n,4)).ToArray();
        using var file=new StreamWriter(new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        file.AutoFlush=true;
        Parallel.ForEach(ids,new ParallelOptions{MaxDegreeOfParallelism=int.Parse(workers)},id=>{
            int row=id/4%12,seed=51000+id/48;
            bool swap=(id&1)!=0,inverse=(id&2)!=0;
            int[] roster=Matrix.Seats(row,swap,distinct:true);
            var pair=new{id,row=row+1,seed,swap,inverse,roster=roster.Select(i=>ArenaFixture.Order[i]),
                control=ObserveFirst(roster,seed,inverse,false),alarm=ObserveFirst(roster,seed,inverse,true)};
            lock(file)file.WriteLine(JsonSerializer.Serialize(pair));
        });
    }
}
#endif

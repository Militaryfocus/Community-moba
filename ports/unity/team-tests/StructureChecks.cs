using System.Numerics;
using System.Reflection;

namespace Rubezh.Simulation;

public sealed partial class LaneCombat
{
    internal int AggroProbe(OfflineSkirmish sim,int team,int route,Vector2 from)=>
        NearestHero(sim,team,from,cfg.aggro_range,0,route);
    internal void WardProbe(OfflineSkirmish sim,MatchMotion world,int towerIndex)=>TryBaseWard(towerIndex,sim,world,sim.TickIndex);
    internal (int Hero,int Count,uint Next) Locks(int towerIndex)=>
        (defenseHero[towerIndex],repeatedHits[towerIndex],nextDefense[towerIndex]);
    internal (float Damage,float Ramp,float Max) Fire(int index)=>
        (DefenseAt(index).attack_damage,DefenseAt(index).hero_ramp_per_hit,DefenseAt(index).hero_ramp_max);
}
public sealed partial class OfflineSkirmish
{
    static bool Near(double value,double expected,double tolerance=.001)=>Math.Abs(value-expected)<=tolerance;
    void CheckWaves()
    {
        var lanes=Lanes!;
        foreach(var sample in new (uint Tick,int Count)[]{(299,0),(300,20),(8400,20),(9000,0),(9300,18)})
        {
            Tick(sample.Tick);int start=lanes.Creeps.Count;
            lanes.Tick(this,motion);
            var fresh=lanes.Creeps.Skip(start).ToArray();
            Check(fresh.Length==sample.Count,"wave "+sample.Tick+" count="+fresh.Length);
            if(fresh.Length==0)continue;
            int at=0;
            for(int team=0;team<2;team++)for(int route=0;route<3;route++)
            {
                int count=sample.Count==20&&route==1?4:3;
                for(int slot=0;slot<count;slot++)
                {
                    var c=fresh[at++];
                    var kind=slot==0?LaneCombat.CreepKind.Melee:count==3&&slot==2?LaneCombat.CreepKind.Siege:LaneCombat.CreepKind.Ranged;
                    Check(c.Team==team&&c.Route==route&&c.Kind==kind,"formation");
                }
            }
        }
        Tick(12900);lanes.Tick(this,motion);
        var late=lanes.Creeps.Last(c=>c.Route==1&&c.Kind==LaneCombat.CreepKind.Melee);
        Check(Near(late.MaxHealth,306),"wave power");
        foreach(var e in new (uint Tick,float Speed)[]{(21599,3.5f),(21600,3.64f),(27000,4.06f)})
        {
            Tick(e.Tick);lanes.Tick(this,motion);
            Check(Near(late.MoveSpeed,e.Speed)&&Near(lanes.MarchSpeed(0,e.Tick),1.05f*e.Speed),"march");
        }
        var path=lanes.TacticalRoute(1);
        var wave=lanes.ForecastWave(0,1,path.TeamAt(0,40),298*30);
        Check(wave.Spawn==310*30&&wave.Size==3&&wave.Arrival==320*30,"forecast "+wave);
    }
    void RewardWave(uint seconds,int route,double expected)
    {
        Tick(seconds*30);Lanes!.Tick(this,motion);
        var unit=Lanes.Creeps.First(c=>c.Route==route&&c.Team==1&&c.Kind==LaneCombat.CreepKind.Siege);
        int owner=Seat(LaneCombat.LaneRole(route));
        At(owner,Vector2.Zero);unit.Position=Vector2.One;
        double before=Economy!.Xp(owner);
        if(seconds==280)Tick(301*30);
        Lanes.DamageCreep(unit,99999,owner,this);Lanes.FlushEconomy(this);
        if(route==0)Check(Near(Economy.Xp(owner)-before,expected),"xp "+(Economy.Xp(owner)-before));
        else Check(Near(unit.GoldMultiplier*Economy.RoleRules.creep_last_hit_gold,expected),"gold");
    }
    void Corridor()
    {
        var r=Lanes!.TacticalRoute(1);var from=r.At(r.Length*.5f);
        var side=Vector2.Normalize(new Vector2(1,-1));
        var edge=r.width*.5f+1.5f;
        Wave(0,1,from);At(1,from+side*(edge-.0001f));
        Check(Lanes.AggroProbe(this,0,1,from)==1,"corridor in "+r.DistanceTo(motion.HeroAt(1).Position));
        At(1,from+side*(edge+.01f));Check(Lanes.AggroProbe(this,0,1,from)==-1,"corridor out");
    }
    void Lock()
    {
        At(0,Vector2.Zero);
        var shooter=Wave(1,1,Vector2.One,LaneCombat.CreepKind.Ranged);
        var siege=Wave(1,1,Vector2.One,LaneCombat.CreepKind.Siege);
        var choice=new CombatTarget(AttackMode.Creep,siege.Id);
        float hit=BasicPreview(0);shooter.Health=10;siege.Health=hit+1;
        Check(ManualSiege(0,choice)==SiegeHold.Waiting,"wait");
        siege.Position=new(23,23);Check(ManualSiege(0,choice)==SiegeHold.Canceled,"lost vision");
        siege.Position=Vector2.One;siege.Health=hit;
        Check(ManualSiege(0,choice)==SiegeHold.Strike,"threshold");
        Check(TryManualAttack(0,choice,hit,true,out _,out _,out _,out _)&&siege.Health==0&&shooter.Health==10,"one target");
        Check(ManualSiege(0,choice)==SiegeHold.Canceled,"dead");
    }
    void TowerGates()
    {
        var o=Lanes!.Objectives;int core=Building(1,-1);
        for(int route=0;route<3;route++)o.Hit(Building(1,route),0,1e5f,false,true,10000);
        Check(o.Hit(core,0,100,false,true,10000)==0,"three outers");
        Tick(10200);Lanes.Tick(this,motion);
        var prior=Lanes.Creeps.First(c=>c.Team==0&&c.Route==1);
        Breach(1,1);Check(!o.IsProtected(core),"breach");
        Tick(20100);Lanes.Tick(this,motion);
        Check(!prior.Super&&Lanes.Creeps.Count(c=>c.Team==0&&c.Super&&c.Route==1)==3&&
            !Lanes.Creeps.Any(c=>c.Super&&(c.Team==1||c.Route!=1)),"upgrade for next wave");
        Check(o.Hit(core,1,100,false,true,20200)==0,"friendly core");
        foreach(int route in new[]{0,2})Check(o.Hit(Building(1,route,2),0,100,false,true,20200)==0,"tier chain");
    }
    void CoverRange(bool core)
    {
        if(core)Breach(1,1);
        int id=Building(1,core?-1:1);var o=Lanes!.Objectives;
        var site=o.BuildingAt(id).Position;
        float range=core?8.4f:7.5f;
        var creep=Wave(0,1,site-Vector2.UnitX*range);
        float Hit()
        {
            float before=o.BuildingAt(id).Health;Lanes.KitHitBuilding(id,0,100,20200);
            return before-o.BuildingAt(id).Health;
        }
        Check(Lanes.BotHasTowerCover(0,site,tactics!.tower_range)&&Near(Hit(),100),"cover boundary "+range);
        creep.Position-=Vector2.UnitX*.01f;
        Check(!Lanes.BotHasTowerCover(0,site,tactics.tower_range)&&Near(Hit(),core?25:40),"uncovered");
        Check(Near(o.Hit(id,0,100,true,false,20200),60),"creep factor");
    }
    void ArmWard(int side,int route)
    {
        var o=Lanes!.Objectives;
        o.Hit(Building(side,route),1-side,99999,false,true,15000);
        o.Hit(Building(side,route,1),1-side,99999,false,true,15001);
    }
    void Shields()
    {
        var o=Lanes!.Objectives;int outer=Building(1,1),inner=Building(1,1,1);
        var c=Wave(0,1,o.BuildingAt(outer).Position+Vector2.One);
        int before=Economy!.Gold(0);Lanes.KitHitBuilding(outer,0,120,3000,0,this);
        Check(Near(o.ShieldAt(outer,3000),380)&&Economy.Gold(0)==before+12,"shield + gold");
        Check(o.ShieldAt(outer,9000)==0&&o.ShieldAt(outer,8999)>0,"shield boundary");
        o.Hit(outer,0,99999,false,true,14399);
        Check(o.Hit(inner,0,100,false,true,16198)==50&&o.Hit(inner,0,100,false,true,16199)==100,"guard limit");
        o.Hit(Building(1,0),0,99999,false,true,14400);
        Check(o.Hit(Building(1,0,1),0,100,false,true,14401)==100,"no late guard");
    }
    void Ward(bool held=false,bool destroyed=false)
    {
        if(held)EnableTeamTrial(TeamTrial.Ward);
        ArmWard(0,1);
        var o=Lanes!.Objectives;int index=Building(0,1,2);
        var site=o.BuildingAt(index).Position;
        At(0,site+Vector2.One);At(1,site+new Vector2(2,0));Tick(15002);
        Check(WardReady(index),"armed");
        Lanes.WardProbe(this,motion,index);Check(WardReady(index),"heroes cannot spend");
        if(held)Check(Lanes.HoldWard(this,index,0),"armed by player");
        Tick(15003);
        var troop=Wave(1,1,site+Vector2.One);
        if(held)
        {
            Lanes.WardProbe(this,motion,index);Check(troop.Health==500,"held");
            Tick(15033);
        }
        var lord=Wave(1,1,site+new Vector2(2,0),LaneCombat.CreepKind.Lord);
        var prior=lord.Position;
        if(destroyed){o.Hit(index,1,1e5f,false,true,15034);Tick(15035);}
        else if(held){Tick(15035);Check(Lanes.HoldWard(this,index,0),"manual trigger");}
        Lanes.WardProbe(this,motion,index);
        if(destroyed){Check(troop.Health==500&&o.BaseWardPulseTick(index)==0,"destroyed");return;}
        Check(Near(troop.Health,100)&&Near(lord.Health,175)&&lord.Position==prior&&!WardReady(index),"pulse 80/65");
        Lanes.WardProbe(this,motion,index);Check(Near(troop.Health,100),"single pulse");
    }
    void Shots(bool core)
    {
        int i=Building(1,core?-1:1);var b=Lanes!.Objectives.BuildingAt(i);
        var site=b.Position;var creep=Wave(0,1,site-new Vector2(2,0));creep.StunnedUntil=11000;
        At(0,site-new Vector2(2,0));At(1,site-new Vector2(3,0));
        Tick(10001);Lanes.Tick(this,motion);
        Check(Lanes.DefenseCreepTarget(i)==creep.Id,"creep lock");
        uint step=core?36u:30u;
        Tick(10002);Lanes.Retaliate(this,0,1);Lanes.Tick(this,motion);
        Check(Lanes.Locks(i)==(0,0,10001+step),"retaliate does not advance fire");
        var p=Lanes.Fire(i);
        for(int k=0;k<6;k++)
        {
            Tick(10001+(uint)(k+1)*step);hp[0]=MaxHealth(0);Lanes.Tick(this,motion);
            var data=Lanes.Locks(i);
            float actual=p.Damage*Math.Min(p.Max,1+p.Ramp*data.Count);
            Check(data.Hero==0&&data.Next==TickIndex+step&&Near(actual,core?60*Math.Min(1.8,1+.2*k):Math.Min(220,100+30*k)),"ramp "+k);
        }
        At(0,Vector2.Zero);Tick(TickIndex+1);Lanes.Tick(this,motion);
        Check(Lanes.Locks(i).Count==0&&Lanes.Locks(i).Hero==-1,"lock reset");
    }
    void Core()
    {
        var o=Lanes!.Objectives;Breach(1,0);Breach(0,1);
        int a=Building(0,-1),b=Building(1,-1);const uint t=22000;
        float Health()=>o.BuildingAt(a).Health;
        o.Hit(a,1,100,false,true,t);o.Hit(a,1,10,false,true,t+360);o.RepairCore(a,t+360);
        Check(Health()==2890,"cancel heal");
        o.RepairCore(a,t+720);Check(Health()==2935,"first heal");
        o.RepairCore(a,t+840);Check(Health()==2980,"second heal");
        o.Hit(b,0,20,false,true,t+840);Check(Lanes.WinnerAtTimeLimit()==null,"draw");
        o.Hit(b,0,1,false,true,t+841);Check(Lanes.WinnerAtTimeLimit()==0,"hp ratio");
        o.Hit(b,0,1e5f,false,true,t+842);o.RepairCore(a,t+1000);
        Check(o.Winner==0&&o.Hit(a,1,1e5f,false,true,t+842)==0&&Health()==2980,"first core wins");
    }
    void TimeoutFractions()
    {
        var o=Lanes!.Objectives;Breach(0,0);Breach(1,1);
        int a=Building(0,-1),b=Building(1,-1);
        var data=(LaneObjectives.Building[])typeof(LaneObjectives).GetField("buildings",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(o)!;
        Tick(53999);At(0,data[b].Position-Vector2.One);
        void Pair(float own,float enemy,float max,int? winner)
        {
            data[a]=data[a].WithHealth(own);
            data[b]=new LaneObjectives.Building(1,data[b].Position,max,true,true).WithHealth(enemy);
            int sign=winner==0?1:winner==1?-1:0;
            Check(Lanes.WinnerAtTimeLimit()==winner&&KnownCoreLead()==sign,"normalized cores "+own+"/"+enemy);
        }
        Pair(900,1000,4000,0);
        Pair(900,1200,4000,null);
        Pair(1502,MathF.BitIncrement(1502),3000,1);
        Pair(1502,1502,3000,null);
        o.Hit(a,1,1,false,true,53999);Tick(54000);FinalizeMatch();
        var result=FinalResult;
        Check(result!=null&&result.Winner==1&&!result.CoreDestroyed&&!o.Winner.HasValue,"timeout snapshot");
        Check(o.Hit(b,0,9999,false,true,54001)==0,"frozen damage");
        o.RepairCore(a,55000);FinalizeMatch();
        Check(o.BuildingAt(a).Health==1501&&o.BuildingAt(b).Health==1502&&
            FinalResult==result&&Lanes.WinnerAtTimeLimit()==1,"frozen repair");
    }
    void Repair()
    {
        var o=Lanes!.Objectives;Breach(1,0);Breach(0,1);
        int a=Building(0,-1),b=Building(1,-1);const uint t=52000;
        o.Hit(a,1,15,false,true,t);Tick(t+270);
        Check(RepairForecast(a)==(90u,15f),"repair cap");
        Tick(t+359);o.Hit(a,1,10,false,true,TickIndex);
        Check(RepairForecast(a)==(360u,25f),"repair rescheduled");
        Tick(53000);o.Hit(b,0,99,false,true,53000);
        Check(FinalMinute&&KnownCoreLead()==null&&RepairForecast(b)==default,"hidden core");
        At(0,o.BuildingAt(b).Position-Vector2.One);
        Check(KnownCoreLead()==1&&RepairForecast(b).Ticks==360,"visible core");
    }
    void WaveTrial(bool meet)
    {
        EnableTeamTrial(TeamTrial.Wave);
        int seat=Seat(ArenaRole.Mid);Tick(1920);
        Check(Lanes!.CallWave(this,seat),"64s command");
        Tick(2100);Lanes.Tick(this,motion);
        var c=Lanes.Creeps.First(z=>z.Team==0&&z.Route==1);
        var spot=c.Position;Check(Lanes.Waiting(c,TickIndex),"paused");
        if(meet)At(1,spot);
        Tick(2130);Lanes.Tick(this,motion);
        Check(Lanes.Waiting(c,TickIndex)!=meet,"contact");
        if(meet)return;
        Tick(2190);Lanes.Tick(this,motion);
        Check(!Lanes.Waiting(c,TickIndex)&&c.Position!=spot&&Lanes.NextWaveAfter(TickIndex)==3000,"released");
    }
    static void Structures()
    {
        Live().CheckWaves();Live().RewardWave(100,0,37.44);Live().RewardWave(130,0,46.08);
        Live().RewardWave(280,0,46.08);Live().RewardWave(280,2,21.84);Scene().Corridor();Scene().Lock();
        Console.WriteLine("LAN-01..06 births, rewards, corridor, clock, prediction and lethal lock");
        Live().TowerGates();Scene().CoverRange(false);Scene().CoverRange(true);Scene().Shields();
        Scene().Shots(false);Scene().Shots(true);Scene().Core();Scene().Ward();Live().Repair();Live().TimeoutFractions();
        Console.WriteLine("TWR-01..07 gates, cover, shield, locks, core, ward, repair + MAT-06");
        Live(spectate:true).WaveTrial(false);Live(spectate:true).WaveTrial(true);
        Live(spectate:true).Ward(true);Live(spectate:true).Ward(true,true);
        Console.WriteLine("LAN-07 and TWR-08 trials disabled by default");
    }
}

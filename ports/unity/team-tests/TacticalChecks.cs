using System.Numerics;
using System.Reflection;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    static OfflineSkirmish Live(int hero=0,int side=0,int seed=ArenaFixture.Seed,bool spectate=false)
    {
        int[] roster=new ArenaFixture(hero,side,true,seed:seed).Roster;
        return new ArenaFixture(hero,side,false,roster,seed,spectate:spectate).Match;
    }
    static void CompareChases(string[] args)
    {
        int count=args.Length>1?int.Parse(args[1]):100;
        if(count<1||count>100)throw new ArgumentOutOfRangeException(nameof(args));
        var control=new List<long>();var trial=new List<long>();
        int[] lost=new int[2];
        Console.WriteLine("seed,side,limit,ticks,pursuit,towers");
        int workers=args.Length>2?int.Parse(args[2]):1;
        if(workers<1 || workers>16)throw new ArgumentOutOfRangeException(nameof(args));
        var samples=new (int seed,int side,int limit,uint tick,long pursuit,int fallen)[count*4];
        Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=workers},draft=>{
            for(int side=0;side<2;side++)
                for(int limit=0;limit<2;limit++)
                {
                    int seed=ArenaFixture.Seed+draft;
                    var sim=Live(draft%12,side,seed,true);
                    sim.AssessChases(limit==1);
                    while(!sim.Ended)sim.Advance(default,false);
                    var structures=sim.Lanes!.Objectives;
                    int fallen=Enumerable.Range(0,structures.BuildingCount)
                        .Select(structures.BuildingAt).Count(t=>!t.IsCore&&t.Team==side&&t.Health<=0);
                    samples[4*draft+2*side+limit]=(seed,side,limit,sim.TickIndex,sim.PursuitTicks,fallen);
                }
        });
        foreach(var (seed,side,limit,tick,pursuit,fallen) in samples)
        {
            lost[limit]+=fallen;
            (limit==0?control:trial).Add(pursuit);
            Console.WriteLine($"{seed},{side},{limit},{tick},{pursuit},{fallen}");
        }
        double Median(List<long> v){v.Sort();return (v[v.Count/2-1]+v[v.Count/2])*.5;}
        Console.WriteLine($"control={Median(control)} trial={Median(trial)} lost={lost[0]}/{lost[1]}");
        Check(Median(trial)<=Median(control)*.8&&lost[1]<=lost[0]*1.05,"experiment failed");
    }
    int Building(int team,int route,int tier=0)
    {
        var o=Lanes!.Objectives;
        return Enumerable.Range(0,o.BuildingCount).First(i=>
        {
            var b=o.BuildingAt(i);
            return b.Team==team&&(route<0?b.IsCore:!b.IsCore&&b.Route==route&&b.Tier==tier);
        });
    }
    void Breach(int team,int route,uint tick=20000)
    {
        for(int t=0;t<3;t++)Lanes!.Objectives.Hit(Building(team,route,t),1-team,999999,false,true,tick);
    }
    void RallySteps()
    {
        Check(!RallyGesture.Opens(349)&&RallyGesture.Opens(351),"hold threshold");
        Check(!ConfigureLocalRallies(0,6)&&!TryLocalRally(RallyAction.Wave),"legacy");
        Check(ConfigureLocalRallies(1,6)&&TryLocalRally(RallyAction.Wave),"local");
        int key=LocalRally!.Value.Key;
        Check(LocalRally.Value.Participants==1,"author");
        int[] friends=Enumerable.Range(0,10).Where(i=>i!=humanIndex&&motion.HeroAt(i).Spec.Team==0).ToArray();
        void Join(int n,int count)
        {
            Check(ApplyRally(friends[n],RallyAction.Join,default,key,false)&&LocalRally!.Value.Participants==count,"join");
        }
        Check(!ApplyRally(friends[1],RallyAction.Wave,default,0,false)&&rallySerial[friends[1]]==0,"collision");
        Join(0,2);Join(1,3);Join(1,3);
        hp[friends[0]]=0;Tick(1);MaintainRallies();Check(LocalRally.Value.Participants==2,"death");Join(2,3);
        Tick(225);Check(LocalRally.Value.Remaining(TickIndex)==15,"absolute deadline");
        Tick(240);MaintainRallies();Check(LocalRally==null&&RallyLog.Last().End==RallyEnd.Expired,"expire");
        Tick(329);Check(!TryLocalRally(RallyAction.Wave),"cooldown");Tick(330);Check(TryLocalRally(RallyAction.Wave),"unlock");
        Check(!ApplyRally(friends[1],RallyAction.Join,default,key,false),"stale response");
        key=LocalRally!.Value.Key;Join(1,2);
        Check(TrySendTacticalSignal(friends[1],TacticalSignalKind.Retreat,Vector2.Zero),"first");
        Check(TrySendTacticalSignal(1,TacticalSignalKind.Retreat,Vector2.Zero)&&LocalRally!=null,"enemy");
        Join(2,3);
        Check(TrySendTacticalSignal(friends[2],TacticalSignalKind.Retreat,Vector2.One)&&LocalRally==null&&
            !ApplyRally(friends[3],RallyAction.Join,default,key,false)&&RallyLog.Last().End==RallyEnd.Retreat,"two retreats");
    }
    static void RallyTape()
    {
        static OfflineSkirmish Fresh()
        {
            var sim=Scene();
            typeof(OfflineSkirmish).GetField("endTick",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(sim,260u);
            return sim;
        }
        var a=Fresh();
        a.ConfigureLocalRallies(1,6);
        var tape=new ReplayTape(0,0,new int[10],"rally",false);
        a.EnableReplayRecording(tape);
        Check(a.TryLocalRally(RallyAction.Wave,new(-12,-12)),"command on tape");
        while(!a.Ended)a.Advance(default,false);
        using var buffer=new MemoryStream();tape.Save(buffer);buffer.Position=0;
        var loaded=ReplayTape.Load(buffer);var b=Fresh();
        var player=new ReplayPlayer(loaded,b);
        while(player.Step())if(player.Frame==225)Check(b.LocalRally?.Remaining(225)==15,"seek +225");
        Check(player.Complete&&!player.Diverged&&a.RallyLog.SequenceEqual(b.RallyLog),"replay");
    }
    void Rotate()
    {
        Check(!RoomToRotate(90,90,60,239)&&RoomToRotate(90,90,60,240),"exp margin");
        var rules=tactics!;
        int mid=Seat(ArenaRole.Mid),gold=Seat(ArenaRole.Gold),enemy=1;
        At(mid,Vector2.Zero);At(Seat(ArenaRole.Roam),new(-1,0));At(enemy,Vector2.One);
        Tick(900);Check(OpeningEscort(0,rules)==mid,"delay");
        Tick(930);At(enemy,new(20,20));Check(OpeningEscort(0,rules)==gold,"handoff");
        hp[gold]=0;Check(OpeningEscort(0,rules)==mid,"fallback");hp[gold]=MaxHealth(gold);
        At(enemy,Vector2.One);Tick(990);Check(OpeningEscort(0,rules)==gold,"cap");
        int exp=Seat(ArenaRole.Exp);
        At(exp,new(-8,0));At(gold,new(8,0));At(mid,Vector2.Zero);
        At(Seat(ArenaRole.Mid,1),new(-8,0));At(Seat(ArenaRole.Exp,1),new(8,0));
        hp[exp]=MaxHealth(exp)*.4f;hp[gold]=MaxHealth(gold)*.7f;
        Tick(3000);UpdateLaneDuties(0,rules);PlanVisit(0,1,rules);
        Check(visits[0,1].Out&&visits[0,1].Ally==exp,$"mid prefers wounded ally. out={visits[0,1].Out} ally={visits[0,1].Ally} exp={exp} threat={DirectThreat(0,exp)} mid={mid} target={Target(mid,attacks[mid].Range,out _)} path={WalkTicks(mid,Vector2.Zero,motion.HeroAt(exp).Position,.6f,out _)}");
        var tower=Lanes!.Objectives.BuildingAt(Building(0,1));
        Wave(1,1,tower.Position+Vector2.One);Tick(3006);UpdateLaneDuties(0,rules);PlanVisit(0,1,rules);
        Check(visits[0,1].Returning,"return to mid");
    }
    void CampMemory()
    {
        var camp=Neutrals!.Monsters.First(c=>!CanSeePoint(0,c.Home,c.Radius));
        camp.InitialSpawnAt=1;camp.Health=0;
        Tick(100);At(0,camp.Home);
        Check(!TryKnownCamp(0,camp,out _,out _),"observed empty");
        Tick(130);motion.ResetHero(0);camp.Health=camp.MaxHealth;camp.Phase=NeutralObjectives.CampPhase.Guard;
        Check(!TryKnownCamp(0,camp,out _,out _),"hidden respawn");
        Tick(279);Check(!TryKnownCamp(0,camp,out _,out _),"memory");
        Tick(280);Check(TryKnownCamp(0,camp,out _,out var unknown)&&unknown==null,"scout again");
        Tick(140);At(0,camp.Home);Check(TryKnownCamp(0,camp,out _,out var target)&&target==camp,"reacquire");
    }
    void Cover()
    {
        Tick(3000);int owner=Seat(ArenaRole.Exp),roam=Seat(ArenaRole.Roam);
        var tower=Lanes!.Objectives.BuildingAt(Building(0,0));
        var path=Lanes.TacticalRoute(0);
        var point=path.TeamAt(0,path.TeamProgress(0,tower.Position)+6);
        Wave(1,0,point);At(owner,Vector2.Zero);heroCombatUntil[owner]=3200;
        At(roam,point);
        UpdateLaneDuties(0,tactics!);
        var duty=LocalLaneDuty(0);
        Check(duty.Owner==owner&&duty.Guard==roam&&mapRoles[roam]==ArenaRole.Roam,"single cover");
        hp[roam]=0;Check(LocalLaneDuty(0).Uncovered,"death");
        At(owner,tower.Position);UpdateLaneDuties(0,tactics!);
        Check(LocalLaneDuty(0)==(owner,-1,false),"release");
    }
    void River(bool human)
    {
        Tick(3600);Neutrals!.BeginTick(this);
        var site=Neutrals.Spirit!.Position;
        int jungle=Seat(ArenaRole.Jungle),roam=Seat(ArenaRole.Roam);
        At(jungle,site+Vector2.One);At(roam,site+new Vector2(2,0));At(Seat(ArenaRole.Mid),site+new Vector2(4,0));
        At(1,site+new Vector2(3,0));
        PlanRiver(0,tactics!);
        var pair=riverPairs[0];
        Check(IsControlled(jungle)==human&&pair.Execute==jungle&&TeamRally.Count(pair.Members)<=2&&pair.Screen>=0,"river pair");
        Tick(3606);motion.ResetHero(1);PlanRiver(0,tactics!);
        Check(riverPairs[0].Screen<0,"release screen");
        Neutrals.Spirit.Health=0;PlanRiver(0,tactics!);Check(!riverPairs[0].Live,"no target");
    }
    void Failover(bool stun,bool hidden)
    {
        Tick(3000);int roam=Seat(ArenaRole.Roam),gold=Seat(ArenaRole.Gold),front=Seat(ArenaRole.Exp);
        At(roam,new(-1,0));At(gold,Vector2.Zero);if(!hidden)At(1,Vector2.One);
        var plan=NewOrder(TeamTask.Focus,front,1,(1<<roam)|(1<<front)|(1<<gold),Vector2.One);
        hp[front]=0;if(stun)blockActionUntil[roam]=3010;
        var after=PlanSide(0,plan,tactics!);
        Check(stun||hidden?after.Task==TeamTask.Withdraw:after.Task==TeamTask.Intercept&&after.Members==1<<roam,"rescue");
    }
    void Danger()
    {
        Tick(15000);Breach(0,2);
        var core=Lanes!.Objectives.BuildingAt(Building(0,-1));
        Wave(1,2,core.Position+new Vector2(1.5f,0));
        for(int i=0;i<10;i++)
            if(motion.HeroAt(i).Spec.Team==0)At(i,Vector2.Zero);
        PlanBothSides();
        Check(baseGuard[0]>=0&&!IsControlled(baseGuard[0])&&orders[0].Task==TeamTask.Defend&&
            TeamRally.Count(orders[0].Members)==1,"one core guard");
    }
    void LordAlarm()
    {
        Nature(15000);Breach(0,2);
        var boss=Guardian!;var rules=tactics!;
        int[] group=Enumerable.Range(0,10).Where(i=>motion.HeroAt(i).Spec.Team==0).Take(3).ToArray();
        int remaining=2;
        for(int i=0;i<10;i++)
        {
            if(group.Contains(i))At(i,boss.Position+new Vector2(2,Array.IndexOf(group,i)));
            else if(motion.HeroAt(i).Spec.Team==0||remaining--<=0)hp[i]=0;
        }
        Check(CanContestGuardian(0,boss.Position,rules),"3v2 advantage");
        int core=Building(0,-1);
        var o=Lanes!.Objectives;
        var wave=Wave(1,2,o.BuildingAt(core).Position+new Vector2(1.5f,0));
        o.Hit(core,1,100,false,true,TickIndex);
        orders[0]=NewOrder(TeamTask.Withdraw,group[0],-1,1<<group[0],boss.Position);
        Tick(15006);PlanBothSides();
        Check(group.Contains(baseGuard[0])&&orders[0].Task==TeamTask.Defend&&
            !CanContestGuardian(0,boss.Position,rules),"reduced group");
        foreach(int i in group.Where(i=>i!=baseGuard[0]))
            Check(LeaveLair(i,0,rules,out var move)&&move.LengthSquared()>0&&Intent(i)==BotIntent.Retreat,"leave lair");
        int foe=Enumerable.Range(0,10).First(i=>motion.HeroAt(i).Spec.Team==1&&hp[i]>0);
        Check(!VisibleFoe(0,foe),"hidden foe");
        orders[0]=NewOrder(TeamTask.Focus,group[0],foe,1<<group[0],boss.Position);
        Tick(15012);PlanBothSides();
        Check(group.Contains(baseGuard[0])&&orders[0].Task==TeamTask.Defend,"same poll as lost focus");
        int reserve=Enumerable.Range(0,10).First(i=>motion.HeroAt(i).Spec.Team==0&&hp[i]<=0);
        hp[reserve]=MaxHealth(reserve);At(reserve,boss.Position+new Vector2(3,0));
        Check(CanContestGuardian(0,boss.Position,rules)&&CanJoinGuardian(reserve,0,boss.Position,rules)&&
            !CanJoinGuardian(baseGuard[0],0,boss.Position,rules),"still enough for Lord");
        wave.Health=0;Tick(15018);PlanBothSides();Check(baseGuard[0]==-1,"stand down");
    }
    void ChaseLimit(bool enabled)
    {
        AssessChases(enabled);
        int i=Seat(ArenaRole.Exp);
        At(i,new(-4,0));At(1,new(4,0));
        At(Seat(ArenaRole.Mid),new(4,0));
        Array.Fill(rosterKits[i].Ready,1000u);
        Wave(0,0,new(-6,0));
        bool Limit()=>LimitPursuit(i,0,1,tactics!,out _);
        for(uint t=1;t<90;t++){Tick(t);Check(!Limit(),"early");}
        Tick(90);Check(Limit()==enabled&&PursuitTicks==90,"limit");
        TeamDamage?.Invoke(i,1);
        Tick(91);Check(!Limit()&&chasing[i].Elapsed==1,"damage resets");
        orders[0]=NewOrder(TeamTask.Intercept,i,1,1<<i,new(4,0));
        Tick(92);Check(!Limit()&&chasing[i].Elapsed==0,"interception exempt");
    }
    void Vote(bool warningsFirst)
    {
        Check(ConfigureLocalRallies(1,6),"rally config");
        tactics!.rally_vote_trial=true;
        Nature(3600);
        var point=Neutrals!.Spirit!.Position;
        At(0,point);
        int[] team=Enumerable.Range(0,10).Where(i=>i!=0&&motion.HeroAt(i).Spec.Team==0).ToArray();
        int tower=Building(1,2);
        var destination=Lanes!.Objectives.BuildingAt(tower).Position;
        At(team[0],destination);Wave(0,2,destination);
        Check(TryLocalRally(RallyAction.Objective,point)&&LocalRally!.Value.Alternative==tower,"alternative tower");
        int key=LocalRally!.Value.Key;
        Check(ApplyRally(team[0],RallyAction.Join,default,key,false),"join original");
        bool VoteTower(int actor)=>ApplyRally(actor,RallyAction.Siege,default,key,false);
        Check(VoteTower(team[1])&&VoteTower(team[2])&&!LocalRally.Value.Switched&&LocalRally.Value.Participants==2,"2v2");
        Tick(3611);
        Check(TrySendTacticalSignal(team[0],TacticalSignalKind.Retreat,point),"warning");
        if(warningsFirst)Check(TrySendTacticalSignal(team[1],TacticalSignalKind.Retreat,point)&&!VoteTower(team[3]),"priority");
        else
        {
            Check(VoteTower(team[3])&&LocalRally.Value.Switched&&LocalRally.Value.Participants==3&&
                LocalRally.Value.Point==destination&&!LocalRally.Value.Includes(0)&&LocalRally.Value.Expires==3840&&
                !VoteTower(team[0]),"3 siege");
            Check(TrySendTacticalSignal(team[1],TacticalSignalKind.Retreat,point),"same tick");
        }
        Check(LocalRally==null&&RallyLog.Last().End==RallyEnd.Retreat,"retreat overrides vote");
    }
    static void Assignments()
    {
        for(int side=0;side<2;side++)for(int role=0;role<5;role++)
        {
            var a=new ArenaFixture(0,side,true,plan:new BattlePlan().With(0,role+1)).Match;
            Check(a.PositionRole(a.humanIndex)==(ArenaRole)role&&a.LocalTeam==side,"position");
            var point=a.FirstAssignment();Check(point.HasValue,"point "+role+"/"+side);
            a.Tick(900);Check(!a.FirstAssignment().HasValue,"hide");
        }
        var sim=Scene();
        sim.motion.EnableConstrainedMap();
        var actor=sim.motion.HeroAt(sim.humanIndex);
        for(int n=0;n<10;n++)
        {
            var direction=new Vector2(MathF.Cos(n*.6f),MathF.Sin(n*.6f));
            var end=direction*2;
            sim.At(sim.humanIndex,Vector2.Zero);
            int predicted=sim.EstimateWalk(Vector2.Zero,end);
            Check(predicted>0,"known walk");
            var input=new Dictionary<int,Vector2>{{actor.Spec.Id,direction}};
            for(int t=0;t<predicted;t++)sim.motion.Advance(input);
            var position=sim.motion.HeroAt(sim.humanIndex).Position;
            Check(Vector2.Distance(position,end)<actor.Spec.MoveSpeed/30+.001f,"estimate "+n);
        }
        Check(sim.EstimateWalk(Vector2.Zero,new Vector2(999,0))==-1,"unconfirmed");
        sim.motion.ResetHero(sim.humanIndex);
        int plain=sim.EstimateWalk(new(-2,0),new(2,0));
        sim.At(1,new(2,2));
        var wall=new MapMotion.Circle(Vector2.Zero,.35f);
        Check(!sim.CanSeePoint(0,wall.Center,wall.Radius)&&sim.motion.TryAddTemporaryBarrier(wall,300,sim.TickIndex),"hidden barrier");
        Check(plain==sim.EstimateWalk(new(-2,0),new(2,0)),"secret wall");
        sim.At(sim.humanIndex,new(-2,0));
        int observed=sim.EstimateWalk(new(-2,0),new(2,0));
        Check(observed>plain||observed<0,"known barrier");
    }
    static void TacticalChecks()
    {
        Assignments();
        Console.WriteLine("MAT-04/05 10 assignments, 10 walks, unseen and revealed barrier");
        Scene().RallySteps();RallyTape();Live().Vote(false);Live().Vote(true);Live().BotVote();
        Live().NetworkRally();Live().SignalTransport();
        Live().RallyTargetFalls(true);Live().RallyTargetFalls(false);
        Console.WriteLine("SIG-03/04 immediate death, tower and neutral snapshots, cooldown +90");
        Scene(Array.IndexOf(ArenaFixture.Order,"ratibor")).PartnerGeometry();
        Console.WriteLine("SIG-05/06 loopback v4/v6, snapshot +225, mixed clients, automatic siege votes");
        Console.WriteLine("SIG-02..06 local lifecycle, replay @225/240, alternative 2v2, 3 and retreat");
        Scene(1).Rotate();Scene().CampMemory();Scene(2).Cover();
        Console.WriteLine("ROL-02/04..08 path budget, escort, mid, camp, replacement");
        Scene().River(false);Scene(0,4).River(true);Scene().Danger();
        Scene().Failover(false,false);Scene().Failover(true,false);Scene().Failover(false,true);
        Live(spectate:true).LordAlarm();Live(spectate:true).ChaseLimit(false);Live(spectate:true).ChaseLimit(true);
        Live(spectate:true).LateResponse();Live(side:1,spectate:true).LateResponse();
        Live(spectate:true).EarlyCover();Live(side:1,spectate:true).EarlyCover();
        Scene(0,1).TimedCover();
        Live(spectate:true).CoreRace(false);Live(spectate:true).CoreRace(true);
        Console.WriteLine("ROL-07 BOT-05/07 late responder, actual handoff and concurrent core threats");
        Console.WriteLine("BOT-06..09 executor, screen, 3v2 base guard, failover and chase 89/90");
    }
}

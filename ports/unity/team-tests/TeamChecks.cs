using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace Rubezh.Simulation;

// These fixture-only controls compile in this executable, never in the player.
// The production bot receives the same vision and movement interface as usual.
public sealed partial class OfflineSkirmish
{
    static void Check(bool ok,string detail)
    {
        if(!ok)throw new InvalidOperationException(detail);
    }
    static OfflineSkirmish Scene(int hero=0,int position=0)=>
        new ArenaFixture(hero,0,true,plan:new BattlePlan().With(0,position)).Match;
    int Seat(ArenaRole role,int team=0)=>AllyAtRole(-1,team,role);
    void At(int i,Vector2 point)
    {
        var actors=(MatchMotion.HeroState[])typeof(MatchMotion).GetField("heroes",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(motion)!;
        actors[i]=new(actors[i].Spec,point,0);
    }
    void Tick(uint t)=>typeof(MatchMotion).GetProperty("TickIndex")!.SetValue(motion,t);
    LaneCombat.Creep Wave(int team,int route,Vector2 point,LaneCombat.CreepKind kind=LaneCombat.CreepKind.Melee)
    {
        var list=(List<LaneCombat.Creep>)Lanes!.Creeps;
        var cfg=JsonSerializer.Deserialize<LaneCombat.CreepData>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"balance","creep.json")),new JsonSerializerOptions{IncludeFields=true})!;
        var creep=new LaneCombat.Creep(list.Count+1,new LaneObjectives.WaveSpawn(team,0,point,500,1,route),cfg,kind,null,1,1);
        list.Add(creep);return creep;
    }
    static void Roles()
    {
        for(int p=0;p<12;p++)
        {
            var before=Scene(p);
            for(int r=0;r<5;r++)
            {
                var sim=Scene(p,r+1);
                int user=sim.humanIndex;
                Check(sim.PositionRole(user)==(ArenaRole)r && sim.HeroKey(user)==ArenaFixture.Order[p],"selected");
                int swap=before.Seat((ArenaRole)r);
                for(int i=0;i<sim.PlayerCount;i++)
                {
                    int old=i==user?swap:i==swap?user:i;
                    Check(sim.PositionRole(i)==before.PositionRole(old)&&sim.HeroKey(i)==before.HeroKey(i),"swap");
                    Check((sim.BattleSpell(i)==0)==(sim.PositionRole(i)==ArenaRole.Jungle),"spell");
                }
            }
        }
        Console.WriteLine("ROL-01 60 role swaps, both teams, spell and kit");
    }
    void Signals()
    {
        bool Send(int i)=>TrySendTacticalSignal(i,TacticalSignalKind.Attack,Vector2.Zero);
        Check(!Send(-1)&&!Send(PlayerCount)&&!TrySendTacticalSignal(0,(TacticalSignalKind)4,default)&&
            !TrySendTacticalSignal(0,TacticalSignalKind.Retreat,new Vector2(float.NaN,0))&&
            !TrySendTacticalSignal(0,TacticalSignalKind.Attention,new Vector2(9999,0)),"invalid signal");
        Check(Send(0),"t0");Tick(29);Check(!Send(0),"t29");Tick(30);Check(Send(0),"t30");
        for(int pass=0;pass<2;pass++)
        {
            Tick((uint)(30+pass*30));
            for(int i=1;i<PlayerCount;i++)if(motion.HeroAt(i).Spec.Team==0)Check(Send(i),"ally ping");
        }
        Check(TacticalSignals(0).Count==8&&TacticalSignals(1).Count==0&&TacticalSignals(0).All(s=>s.Sender!=0),"fifo");
        Tick(150);ExpireTacticalSignals();Check(TacticalSignals(0).Count==0,"expiry");
        Console.WriteLine("SIG-01 validation, FIFO 8, cooldown 0/29/30, visibility, expiry");
    }
    void Gold()
    {
        int i=humanIndex;
        At(i,Vector2.Zero);
        var a=Wave(0,2,Vector2.One);var b=Wave(0,2,Vector2.One);Wave(0,2,Vector2.One);
        Wave(1,2,Vector2.One);Wave(1,2,Vector2.One);
        Check(GoldWaveAction(i,6,out _)==WaveAction.Hold,"3v2");
        a.Health=b.Health=0;
        Check(GoldWaveAction(i,6,out _)==WaveAction.Clear,"1v2");
        At(1,new Vector2(2,0));Check(GoldWaveAction(i,6,out _)==WaveAction.Normal,"hero priority");
        Console.WriteLine("ROL-03 wave hold/clear + hero");
    }
    void Funding()
    {
        int i=humanIndex;int foe=1;
        At(i,new(-4,0));At(foe,new(4,0));At(Seat(ArenaRole.Exp),new(4,0));
        rosterKits[i].Ready[1]=rosterKits[i].Ready[2]=300;
        Check(ReserveCost(i,0)==32,"base price");
        reserves[i].Amount=31;Check(!CanFollowNow(i,foe),"31");
        reserves[i].Amount=32;Check(CanFollowNow(i,foe),"32");
        blockActionUntil[i]=20;Check(!CanFollowNow(i,foe),"controlled");
        Console.WriteLine("BOT-03 mana 31/32 + control");
    }
    void LostContact(bool observer)
    {
        Tick(61);int front=Seat(ArenaRole.Exp),j=1,ally=Seat(ArenaRole.Gold);
        At(front,Vector2.Zero);At(j,Vector2.One);
        Check(VisibleFoe(0,j),"visible before brush");
        var old=NewOrder(TeamTask.Focus,front,j,1<<front,Vector2.One);orders[0]=old;
        follow[front]=new FollowUp{Opener=ally,Target=j,Until=200};
        var bush=brush.First(x=>Vector2.Distance(x.Center,Vector2.Zero)>6&&!CanSeePoint(0,x.Center));
        At(j,bush.Center);
        if(observer)At(ally,bush.Center);
        bool lost=false;
        TeamDecision+=(ev,who,what)=>lost|=ev==TeamEvent.LostSight;
        PlanBothSides();
        Check(lost!=observer&&orders[0].Task==(observer?TeamTask.Focus:TeamTask.None),"shared sight");
        if(!observer)Check(follow[front].Until==0,"stale combo");
    }
    void Bolt()
    {
        int i=Seat(ArenaRole.Exp),j=1;
        At(i,new(-3,0));At(j,new(3,0));squadMask=3;
        var bolt=new KitSkill{kind="projectile",map_target_mask=1,projectile_terrain="stop",speed=10,radius=.1f,stun_sec=1};
        kitBolts.Add(new KitBolt(i,bolt,new BoltMotion.State(new(-3,0),Vector2.UnitX,1),10,new(-3,0)));
        Check(IncomingControl(0,j,21),"reservation");
        At(j,new(3,2));Check(!IncomingControl(0,j,21),"miss");At(j,new(3,0));
        motion.EnableConstrainedMap();
        var wall=new MapMotion.Circle(Vector2.Zero,.35f,new MapMotion.ObstacleRules{blocks_projectile=true});
        Check(motion.TryAddTemporaryBarrier(wall,30,0),"wall");
        Check(!IncomingControl(0,j,21),"wall interrupts control");
        motion.ExpireTemporaryBarriers(30);
        Check(IncomingControl(0,j,21),"reacquire control");
        At(Seat(ArenaRole.Exp,1),Vector2.Zero);
        Check(!IncomingControl(0,j,21),"intercept");
    }
    void LostWave()
    {
        Tick(121);
        int i=Seat(ArenaRole.Exp),j=Seat(ArenaRole.Gold);
        var o=Lanes!.Objectives;
        int b=Enumerable.Range(0,o.BuildingCount).First(k=>o.BuildingAt(k).Team==1&&o.BuildingAt(k).IsCore);
        var site=o.BuildingAt(b).Position;
        var old=NewOrder(TeamTask.Siege,i,-1,(1<<i)|(1<<j),site,b);
        var unit=Wave(0,2,site);
        Check(PlanSide(0,old,tactics!).Task==TeamTask.Siege,"covered");
        unit.Health=0;bool lost=false;
        TeamDecision+=(ev,who,what)=>lost|=ev==TeamEvent.LostCover;
        var next=PlanSide(0,old,tactics!);
        Check(lost&&next.Task==TeamTask.Withdraw&&next.Until==155,"34 ticks");
        Tick(131);Wave(0,2,site);
        Check(PlanSide(0,next,tactics!).Task==TeamTask.Withdraw,"new wave");
        Tick(155);Check(PlanSide(0,next,tactics!).Task==TeamTask.None,"expired");
    }
    static void Fog(bool monster)
    {
        var a=Scene();var b=Scene();
        int other=1;
        // A visible duel makes the comparison exercise real aim decisions.
        // The second enemy remains unseen for the full observation interval.
        int shooter=a.Seat(ArenaRole.Gold);
        int sparring=Enumerable.Range(0,10).First(i=>i!=other&&a.motion.HeroAt(i).Spec.Team==1);
        foreach(var sim in new[]{a,b})
        {
            sim.EnableSkillVisuals(0);
            sim.At(shooter,new(-3,0));sim.At(sparring,new(3,0));
            sim.blockActionUntil[sparring]=100;
            sim.rosterKits[sparring].Rooted=100;
        }
        bool aimed=false;
        int site=Enumerable.Range(0,a.Neutrals!.Monsters.Count).Last(k=>!a.CanSeePoint(0,a.Neutrals.Monsters[k].Home));
        if(monster)
        {
            var live=a.Neutrals.Monsters[site];var dead=b.Neutrals!.Monsters[site];
            live.InitialSpawnAt=dead.InitialSpawnAt=1;live.RespawnAt=dead.RespawnAt=0;
            live.Health=live.MaxHealth;live.Phase=NeutralObjectives.CampPhase.Guard;dead.Health=0;
        }
        for(int t=0;t<90;t++)
        {
            if(monster)
            {
                var live=a.Neutrals.Monsters[site];var dead=b.Neutrals!.Monsters[site];
                Check(live.Alive&&!dead.Alive&&!a.CanSeePoint(0,live.Position,live.Radius)&&
                    !b.CanSeePoint(0,dead.Home,dead.Radius),"camp hidden "+t);
            }
            else
            {
                float travel=t/89f;
                a.At(other,Vector2.Lerp(new(17,19),new(26,27),travel));
                b.At(other,Vector2.Lerp(new(17,19),new(27,11),travel));
                Check(!a.CanSeeHero(0,other)&&!b.CanSeeHero(0,other),"hidden");
            }
            a.Advance(default,false);b.Advance(default,false);
            Check(a.orders[0].Equals(b.orders[0]),"plan");
            Check(a.SkillVisuals.SequenceEqual(b.SkillVisuals),"visible skill and target "+t);
            for(int i=0;i<10;i++)
            {
                var actor=a.PlayerAt(i);if(actor.Hero.Spec.Team!=0)continue;
                var copy=b.PlayerAt(i);
                bool bearing=a.TryContactFacing(i,out var angle,out var skill);
                Check(bearing==b.TryContactFacing(i,out var angleB,out var skillB)&&angle==angleB&&skill==skillB,
                    "aim direction "+t);
                aimed|=bearing&&skill;
                Check(a.kitBolts.Where(x=>x.Owner==i).Select(x=>x.Motion.Direction)
                    .SequenceEqual(b.kitBolts.Where(x=>x.Owner==i).Select(x=>x.Motion.Direction))&&
                    a.pendingHooks.Where(x=>x.Owner==i).Select(x=>x.Direction)
                    .SequenceEqual(b.pendingHooks.Where(x=>x.Owner==i).Select(x=>x.Direction))&&
                    a.kitZones.Where(x=>x.Owner==i).Select(x=>x.Field.Center)
                    .SequenceEqual(b.kitZones.Where(x=>x.Owner==i).Select(x=>x.Field.Center)),"spell paths "+t);
                Check(a.Intent(i)==b.Intent(i)&&actor.ShotTarget==copy.ShotTarget&&
                    actor.Hero.Position==copy.Hero.Position&&actor.Hero.Facing==copy.Hero.Facing&&
                    a.movement.GetValueOrDefault(actor.Hero.Spec.Id)==b.movement.GetValueOrDefault(actor.Hero.Spec.Id)&&
                    a.rosterKits[i].Cue.SequenceEqual(b.rosterKits[i].Cue),"hidden input "+t);
            }
        }
        Check(aimed,"at least one aimed skill in fog twins");
        if(monster)
        {
            var live=a.Neutrals.Monsters[site];var dead=b.Neutrals!.Monsters[site];
            a.At(shooter,live.Position);b.At(shooter,dead.Home);
            Check(a.TryKnownCamp(0,live,out _,out var observed)&&observed==live&&
                !b.TryKnownCamp(0,dead,out _,out _),"camp revealed");
        }
        else
        {
            a.At(other,a.motion.HeroAt(shooter).Position);
            Check(a.CanSeeHero(0,other)&&a.Target(shooter,2,out _)==other,"enemy revealed");
        }
    }
    static void Main(string[] args)
    {
        if(args.Length>0&&args[0]=="--paired"){CompareChases(args);return;}
        if(args is ["--pressure",var matrix]){ComparePressure(matrix);return;}
        Roles();Scene().Signals();Scene(3).Gold();Scene().Funding();
        Scene().LostContact(false);Scene().LostContact(true);Scene().Bolt();Scene().LostWave();
        Fog(false);Fog(true);
        PairedLastHits();
        TacticalChecks();
        Structures();
        JungleAndRiver();
        Console.WriteLine("BOT-01/02/04/05 shared sight + 2 x 90 fog ticks + control + siege");
    }
}

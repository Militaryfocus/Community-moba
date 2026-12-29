using System.Text.Json;
using System.Numerics;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    private void TimedCover()
    {
        Tick(3000);
        int owner=Seat(ArenaRole.Exp),roam=Seat(ArenaRole.Roam),jungle=Seat(ArenaRole.Jungle);
        Check(IsControlled(owner),"player owns EXP");
        At(owner,Vector2.Zero);heroCombatUntil[owner]=3200;
        var path=Lanes!.TacticalRoute(0);
        var tower=Lanes.Objectives.BuildingAt(Building(0,0));
        float start=path.TeamProgress(0,tower.Position);
        var creep=Wave(1,0,tower.Position);
        var scout=Wave(0,0,tower.Position);
        // Use the real path and real minion speed. The scout supplies
        // normal lane vision without occupying one of the eligible seats.
        for(int step=1;step<=400;step++)
        {
            creep.Position=scout.Position=path.TeamAt(0,start+step*.05f);
            if(Forecast(0,0,tactics!).Deadline==75)break;
        }
        Check(Forecast(0,0,tactics!).Deadline==75,"75-tick attack window");
        void SetArrival(int seat,int ticks)
        {
            var actor=motion.HeroAt(seat);
            float stop=Math.Max(.1f,attacks[seat].Range-tactics!.approach_margin);
            float speed=actor.Spec.MoveSpeed*MovementSpeedFactor(seat,TickIndex+1);
            for(int n=0;n<64;n++)
            {
                var radian=n*MathF.PI/32f;
                var from=creep.Position+new Vector2(MathF.Cos(radian),MathF.Sin(radian))*
                    (stop+(ticks-.5f)*speed/MatchMotion.TickRate);
                if(!motion.IsBodyLegal(from,actor.Spec.BodyRadius))continue;
                At(seat,from);
                if(WalkTicks(seat,from,creep.Position,stop,out _)==ticks)return;
            }
            throw new InvalidOperationException("No legal arrival at "+ticks);
        }
        SetArrival(jungle,60);SetArrival(roam,90);
        UpdateLaneDuties(0,tactics!);
        Check(LocalLaneDuty(0)==(owner,jungle,false)&&!Assigned(0,roam),"60 beats 90 before 75");
        SetArrival(roam,60);Tick(3006);UpdateLaneDuties(0,tactics!);
        Check(LocalLaneDuty(0)==(owner,roam,false)&&!Assigned(0,jungle),"roamer wins equal time");
        At(owner,tower.Position);Tick(3012);UpdateLaneDuties(0,tactics!);
        Check(LocalLaneDuty(0)==(owner,-1,false),"player resumes EXP");
    }

    private void EarlyCover()
    {
        int side=LocalTeam;
        int owner=Seat(ArenaRole.Gold,side),roam=Seat(ArenaRole.Roam,side);
        var path=Lanes!.TacticalRoute(2);
        var wave=Wave(1-side,2,path.TeamAt(side,path.Length*.49f));
        Tick(3000);hp[owner]=0;UpdateLaneDuties(side,tactics!);
        Check(!CanSeePoint(side,wave.Position,wave.BodyRadius)&&!duties[side,2].Requested,"no scouting by hidden wave");
        At(roam,wave.Position);Tick(3006);UpdateLaneDuties(side,tactics!);
        var early=duties[side,2];
        Check(early.OnOurHalf&&!early.UnderFire&&early.Deadline>0&&early.Requested&&early.Guard==roam,
            "intercept a visible wave before the tower is under fire");
        wave.Health=0;Tick(3012);UpdateLaneDuties(side,tactics!);
        Check(!duties[side,2].Requested&&!HasLaneGuard(side,2),"release after clear");
    }

    private void LateResponse()
    {
        int side=LocalTeam;
        UpdateLaneDuties(side,tactics!);
        Tick(3000);
        int owner=Seat(ArenaRole.Gold,side),roam=Seat(ArenaRole.Roam,side),tower=Building(side,2);
        var target=Lanes!.Objectives.BuildingAt(tower);
        var axis=side==0?Vector2.UnitY:-Vector2.UnitX;
        var enemy=Wave(1-side,2,target.Position+axis*2);
        hp[owner]=0;At(roam,target.Position+axis*12);
        UpdateLaneDuties(side,tactics!);
        var duty=duties[side,2];
        Check(duty.Deadline==0&&LocalLaneDuty(2).Uncovered,
            $"cannot reach first blow, side={side} deadline={duty.Deadline} guard={duty.Guard} request={duty.Requested}");
        var response=PlanSide(side,default,tactics!);
        Check(response.Task==TeamTask.Defend&&response.Front==roam&&response.Structure==tower,
            "late responder can still save the tower");
        At(roam,enemy.Position);Tick(3006);UpdateLaneDuties(side,tactics!);
        Check(HasLaneGuard(side,2)&&duties[side,2].Guard==roam,"one defender on site");
        hp[owner]=MaxHealth(owner);motion.ResetHero(owner);
        Tick(3012);UpdateLaneDuties(side,tactics!);
        Check(HasLaneGuard(side,2)&&duties[side,2].Guard==roam,"respawn is not a handoff");
        At(owner,target.Position);Tick(3018);UpdateLaneDuties(side,tactics!);
        Check(!HasLaneGuard(side,2)&&!duties[side,2].Requested,"owner returned to range");
    }

    private void CoreRace(bool urgent)
    {
        Tick(15000);Breach(0,2);Breach(1,2);
        var structures=Lanes!.Objectives;
        int home=Building(0,-1),away=Building(1,-1);
        var own=structures.BuildingAt(home);var target=structures.BuildingAt(away);
        int marksman=Seat(ArenaRole.Gold),helper=Seat(ArenaRole.Mid),defender=Seat(ArenaRole.Roam),foe=Seat(ArenaRole.Exp,1);
        for(int i=0;i<10;i++)At(i,Vector2.Zero);
        At(marksman,target.Position-new Vector2(3,0));At(helper,target.Position-new Vector2(4,0));
        At(foe,target.Position-new Vector2(3,1));At(defender,own.Position+new Vector2(2,0));
        Wave(1,2,own.Position+new Vector2(1.5f,0));Wave(0,2,target.Position-new Vector2(1.5f,0));
        structures.Hit(away,0,target.Health-1,false,true,TickIndex);
        if(urgent)structures.Hit(home,1,own.Health-1,false,true,TickIndex);
        var old=NewOrder(TeamTask.Defend,defender,-1,1<<defender,own.Position,home);
        var plan=PlanSide(0,old,tactics!);
        Check(PlanSide(0,default,tactics!).Task==plan.Task,"same priority with or without a previous order");
        if(urgent)
        {
            Check(plan.Task==TeamTask.Defend&&plan.Front==defender,"own critical core first");
            return;
        }
        Check(plan.Task==TeamTask.Siege&&plan.Structure==away&&plan.Front==marksman,"covered lethal volley");
        orders[0]=plan;
        Check(ExecuteTeamOrder(marksman,tactics!,foe,out _)&&Intent(marksman)==BotIntent.Siege,
            "nearby defender cannot divert finishing attack");
        Check(TryResolveBotAttack(marksman,motion.HeroAt(marksman),attacks[marksman].Range,BasicPreview(marksman),out _)&&
            structures.Winner==0,"final blow");
    }

    // Five fixed quartets on the same roster, seed and alternating initiative
    // as the stored matrix. Never sample by result or file completion order.
    static void ComparePressure(string input)
    {
        int[] ids=Enumerable.Range(0,5).SelectMany(n=>Enumerable.Range(196*n,4)).ToArray();
        var source=new Dictionary<int,JsonElement>();
        foreach(string row in File.ReadLines(input))
        {
            var g=JsonSerializer.Deserialize<JsonElement>(row);
            int id=g.GetProperty("id").GetInt32();
            if(ids.Contains(id))source.Add(id,g);
            if(source.Count==ids.Length)break;
        }
        Check(source.Count==ids.Length,"missing pressure controls");
        Parallel.ForEach(ids,new ParallelOptions{MaxDegreeOfParallelism=2},id=>{
            var g=source[id];
            int seed=g.GetProperty("seed").GetInt32();
            bool inverse=g.GetProperty("inverse").GetBoolean();
            int[] roster=g.GetProperty("roster").EnumerateArray().Select(h=>Array.IndexOf(ArenaFixture.Order,h.GetString())).ToArray();
            Check(seed==51000+id/48&&inverse==((id&2)!=0)&&g.GetProperty("swap").GetBoolean()==((id&1)!=0)&&
                g.GetProperty("row").GetInt32()==1+id/4%12&&roster.Length==10&&roster.All(x=>x>=0),"pressure fixture");
            var sim=new ArenaFixture(roster[2],0,false,roster,seed,inverse).Match;
            var buildings=sim.Lanes!.Objectives;
            int first=-1,lane=-1,side=-1,breach=-1,defenders=0;
            buildings.BuildingDestroyed+=idx=>{
                var b=buildings.BuildingAt(idx);
                if(b.IsCore)return;
                if(b.Tier==2&&breach<0)breach=(int)sim.TickIndex;
                if(first>=0)return;
                first=(int)sim.TickIndex;lane=b.Route;side=b.Team;
                for(int seat=0;seat<10;seat++)
                {
                    var p=sim.PlayerAt(seat);
                    if(p.Alive&&p.Hero.Spec.Team==side&&Vector2.DistanceSquared(p.Hero.Position,b.Position)<=100)defenders++;
                }
            };
            while(!sim.Ended)sim.Advance(default,false);
            Console.WriteLine(JsonSerializer.Serialize(new{id,seed,inverse,first,lane,side,defenders,breach,
                tick=sim.TickIndex,winner=sim.WinningTeam,core=sim.CoreDestroyed}));
        });
    }
}

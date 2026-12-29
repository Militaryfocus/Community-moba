using System.Numerics;
using System.Text.Json;
using Rubezh.Preview;
using Rubezh.Simulation;
using Status=Rubezh.Simulation.MapMatchAuthority.SubmitStatus;
using Outcome=Rubezh.Simulation.MapMatchAuthority.Resolution;

if(args is ["vision-check"]) { OfflineSkirmish.VisionChecks();return; }
if(args is ["river-check"] or ["river",_,_,_]) { RiverChecks.Execute(args);return; }
if(args is ["matrix",_,_,_]) { Matrix.Execute(args);return; }
if(args is not ["check"])throw new ArgumentException("check | matrix <matches> <workers> <new.jsonl>");

void Expect(bool ok,string name)
{
    if(!ok)throw new InvalidOperationException(name);
}

var json=new JsonSerializerOptions{IncludeFields=true};
var path=Path.Combine(AppContext.BaseDirectory,"balance");
var map=JsonDocument.Parse(File.ReadAllText(Path.Combine(path,"arena_three_lane.json"))).RootElement;
int surfaces=0;
void Cross(JsonElement definition,bool ridge)
{
    var rules=definition.Deserialize<MapMotion.ObstacleRules>(json);
    var bodies=new[]{new MapMotion.Circle(Vector2.Zero,1f,rules)};
    var from=new Vector2(-3,0);
    foreach(var travel in Enum.GetValues<MapMotion.AbilityTravel>())
    {
        bool passes=ridge&&travel is not (MapMotion.AbilityTravel.GroundSlide or MapMotion.AbilityTravel.GroundStop);
        var landing=MapMotion.AbilityDestination(from,Vector2.UnitX,6,.5f,bodies,new Vector2(10),0,travel);
        Expect(Math.Abs(landing.X-(passes?3:-1.501f))<.002f,"MOV-03 "+travel);
    }
    Expect(MapMotion.ClearSight(from,-from,bodies)!=ridge&&
        float.IsPositiveInfinity(MapMotion.ProjectileEntry(from,-from,.1f,bodies)),"MOV-03 rays");
    Expect(MapMotion.AbilityDestination(new Vector2(1.5f,0),Vector2.UnitX,2,.5f,bodies,
        new Vector2(10),0,MapMotion.AbilityTravel.GroundStop).X>3.49f,"MOV-02 outward");
    surfaces++;
}
foreach(string key in new[]{"towers","stones","obstacles"})
    foreach(var body in map.GetProperty(key).EnumerateArray())Cross(body.GetProperty("rules"),key=="obstacles");
Cross(map.GetProperty("strazh").GetProperty("rules"),false);
Cross(map.GetProperty("core_obstacle_rules"),false);
Expect(surfaces==72,"MOV-03 authored groups");

var barrier=new[]{new MapMotion.Circle(Vector2.Zero,1)};
var repaired=MapMotion.RepairDisplacement(new Vector2(1.7f,0),new Vector2(1.39f,0),-Vector2.UnitX,.5f,barrier,new Vector2(10));
Expect(repaired.X>=1.5f&&repaired.X<1.6f,"MOV-05 preserve entry side");
bool engaged=false;
Vector2 Thumb(float r)=>ArenaPresentation.Thumb(Vector2.UnitX*48*r,1,.1f,ref engaged);
Expect(Thumb(.1f)==Vector2.Zero&&!engaged&&MathF.Abs(Thumb(.55f).X-.5f)<1e-6f&&engaged&&Thumb(.09f)==Vector2.Zero&&engaged&&
    Thumb(.07f)==Vector2.Zero&&!engaged&&MathF.Abs(Thumb(2).X-1)<1e-6f,"MOV-06 hysteresis");
var focus=new ArenaPresentation.SoftFocus();
Expect(focus.Select(1,2,100,0,false)==2&&focus.Select(2,3,92,100,true)==2&&focus.Select(2,3,92,100,true)==2&&
    focus.Select(3,3,92,100,true)==3&&focus.Select(4,-1,0,0,false)==-1,"AIM-06 hysteresis");
foreach(double ms in new[]{20.82d,20.84d})
{
    var stress=new DeviceStressRun("test",60,60);
    stress.BeginMatch();
    while(stress.Running)stress.Frame(ms);
    Expect(stress.Quantile(95)==ms&&stress.LongBudget()==(ms<1250d/60?"PASS":"INVESTIGATE"),"MOB-04 unrounded budget");
}
var defense=new MatchEconomy.Effects{armor=100,magic_resist=80,burst_resist=.2f};
var attacker=new MatchEconomy.Effects{flat_pierce=30,percent_pierce=.2f};
Expect(MathF.Abs(defense.Taken(150,1500,false,attacker)-80)<.001f&&
       MathF.Abs(defense.Taken(149,1500,false,attacker)-149*100f/150)<.001f&&
       MathF.Abs(defense.Taken(150,1500,true,attacker)-120*100f/134)<.001f,"DMG-01 threshold");
var recall=new RecallMotion(JsonSerializer.Deserialize<OfflineSkirmish.RecallData>(
    File.ReadAllText(Path.Combine(path,"recall.json")),json)!,2);
recall.Input(0,10,true,false,false);
Expect(recall.Status(0)==(220u,550u,210u)&&!recall.Complete(0,219,false)&&recall.Complete(0,220,false),"CTL-03 channel");
recall.Input(0,549,true,false,false);Expect(!recall.Active(0),"CTL-03 cooldown");
recall.Input(0,550,true,false,false);recall.Damaged(0,551);
Expect(!recall.Active(0)&&!recall.Complete(0,760,false),"CTL-03 damage");
var controls=new HardControlChain(JsonSerializer.Deserialize<HardControlChain.Rules>(
    File.ReadAllText(Path.Combine(path,"control.json")),json)!,2);
Expect(controls.Impact(0,0)==1&&controls.Impact(0,209)==.7f&&controls.Impact(0,210)==.5f&&
    controls.Impact(0,420)==1&&controls.Impact(1,420)==1&&controls.Duration(.3f,.5f)==.2f,"CTL-01");
Expect(OfflineSkirmish.DecisiveShield(100,120,21,20)&&!OfflineSkirmish.DecisiveShield(100,120,20,19)&&
    !OfflineSkirmish.DecisiveShield(100,120,21,21)&&!OfflineSkirmish.DecisiveShield(121,120,21,0),"DMG-07 alternative shield");
var history=new MasteryJournal();
for(int i=0;i<10;i++)
    history.Match(new MasteryJournal.Score{Hero="granit",Seconds=120,LearningVersion=1,
        Openings=i%5==4?4:2,OpeningsUsed=i%5==4?0:i<5?1:2});
Expect(Math.Abs((history.ExitHistory("granit",0).Delta??0)-100d/3)<1e-6,"REV-08 4/12 vs 8/12");
history.Recent[9].Openings=1;
history.Recent[8].OpeningsUsed=1;
Expect(history.ExitHistory("granit",0).Delta==null&&history.ExitHistory("granit",0).After==9,"REV-08 low sample");
var book=new MasteryJournal();
var score=new MasteryJournal.Score{Hero="granit",Seconds=123,MatchId=Guid.NewGuid().ToString("N")};
book.Match(score);
var restored=JsonSerializer.Deserialize<MasteryJournal>(JsonSerializer.Serialize(book,json),json)!;
restored.Match(score);
Expect(book.Valid()&&restored.Valid()&&restored.Recent.Count==1&&book.For("granit").Xp==restored.For("granit").Xp,"MAT-02");
restored.Match(new MasteryJournal.Score{Hero="granit",Seconds=123});
Expect(restored.Valid()&&restored.Recent.Count==2,"MAT-02 legacy");
Expect(ArenaPresentation.TouchBefore(1,10,2,0)&&ArenaPresentation.TouchBefore(4,1,4,2),"INP-02");
Expect(ArenaPresentation.Refusal(false,true,false,50,false,false)=="FIELD_DEAD"&&
    ArenaPresentation.Refusal(true,false,true,0,false,false)=="FIELD_COST","INP-05");
var buffer=new ArenaPresentation.SkillBuffer();
Expect(buffer.Begin(2,Vector2.UnitY,1,0,4f/30)&&buffer.Poll(5,.19,0,false,false,out var aim)==2&&aim==Vector2.UnitY&&
    buffer.Poll(5,.19,0,false,false,out _)==0&&buffer.Begin(2,null,10,1,0)&&
    buffer.Poll(11,1.21,0,false,false,out _)==0,"INP-03");

for(int row=0;row<12;row++)
for(int mirror=0;mirror<=1;mirror++)
{
    int[] draft=Matrix.Seats(row,mirror!=0);
    OfflineSkirmish Match()=>new ArenaFixture(draft[2],0,false,draft,51000+row,spectate:false).Match;
    var local=Match();var server=Match();
    int me=Enumerable.Range(0,10).Single(i=>server.PlayerAt(i).Hero.Spec.Id==1);
    var authority=new MapMatchAuthority(server,new[]{me},true);
    uint last=0;int ordinal=0;
    server.Resolution+=e=>{
        if(e.Tick>last){last=e.Tick;ordinal=0;}
        Expect(e.Tick==last&&e.Ordinal==ordinal++&&e.Mask is >=0 and <=3,"BAL-07 ordered journal");
    };
    string invitation=authority.InviteCredential(me);
    Expect(authority.TryConnect(invitation,out var session),"NET seat");
    var log=new List<MapMatchAuthority.Decision>();
    authority.Decided+=log.Add;
    var playback=new MapSnapshotPlayback();
    Expect(authority.TrySnapshot(session,out var initial)&&playback.Accept(initial)&&!playback.Accept(initial),"NET-03 duplicate");
    for(uint step=0;step<330;step++)
    {
        var move=step<180?new Vector2(.5f,.5f):Vector2.Zero;
        bool attack=step>120;
        byte slot=step==130?(byte)1:(byte)0;
        var cmd=new MapInputCommand(step+1,step,move,attack,slot,slot>0?Vector2.UnitY:null);
        var packet=MapMatchWire.EncodeInput(cmd);
        Expect(authority.Submit(session,packet)==Status.Accepted&&authority.Submit(session,packet)==Status.Duplicate,"NET-01");
        if(step==0)Expect(authority.Submit(session,MapMatchWire.EncodeInput(new MapInputCommand(2,0,move)))==Status.Busy,"NET-01 busy");
        authority.Step();local.Advance(move,attack,extraSkill:slot,extraAim:slot>0?Vector2.UnitY:null);
        Expect(log[^1].Executed==step+1&&log[^1].Sequence==step+1&&log[^1].Accepted==step,"NET-04 log");
        for(int i=0;i<10;i++)
        {
            var a=local.PlayerAt(i);var b=server.PlayerAt(i);
            Expect(a.Hero.Position==b.Hero.Position&&a.Health==b.Health&&a.Shield==b.Shield&&a.LastShot==b.LastShot,
                $"NET-04 {row}/{mirror}/{step}/{i}");
        }
        if(step==298)Expect(server.Lanes!.Creeps.Count==0,"MAT-01 early wave");
        if(step==299)Expect(server.Lanes!.Creeps.Count>0,"MAT-01 first wave");
    }
    Expect(authority.TrySnapshot(session,out var end)&&playback.Accept(end)&&!playback.Accept(initial)&&
        playback.Current!.AcknowledgedSequence==330,"NET-03 monotone");
    if(row!=0||mirror!=0)continue;
    byte[] Idle(uint tick)=>MapMatchWire.EncodeInput(new MapInputCommand(331,tick,Vector2.Zero));
    Expect(authority.Submit(session,Idle(331))==Status.Stale&&authority.Submit(session,Idle(239))==Status.Stale&&
        authority.Submit(session,Idle(240))==Status.Accepted,"NET-02 freshness");
    for(int k=0;k<600;k++)authority.Step();
    Expect(log.All(d=>d.Result!=Outcome.Takeover),"NET-06 connected idle");
    authority.Disconnect(session);
    Expect(authority.Submit(session,Idle(0))==Status.Unauthorized,"NET-01 disconnected");
    for(int k=0;k<450;k++)authority.Step();
    Expect(log[^1].Result!=Outcome.Takeover,"NET-06 early");
    authority.Step();
    Expect(log[^1].Result==Outcome.Takeover,"NET-06 relief");
    Expect(authority.TryConnect(invitation,out var next)&&session!=next,"NET-05 fresh");
    authority.Step();
    Expect(log[^1].Result==Outcome.Return,"NET-06 return");
}
Console.WriteLine("Gameplay v3 OK: 72 surfaces, input, control, progress, 24 paired seats x 330 ticks, disconnect and return.");

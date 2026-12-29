using System.Numerics;
using System.Text.Json;
using Rubezh.Preview;
using Rubezh.Simulation;
using Status=Rubezh.Simulation.MapMatchAuthority.SubmitStatus;
using Outcome=Rubezh.Simulation.MapMatchAuthority.Resolution;

if(args is ["prepared-input"]){ OfflineSkirmish.PreparedInputChecks();return; }
if(args is ["prepared-input-live"]){ OfflineSkirmish.PreparedInputChecks(realtime:true);return; }
if(args is ["journal",_]){ OfflineSkirmish.JournalChecks(args[1]);return; }
if(args is ["vision-check"]) { OfflineSkirmish.VisionChecks();return; }
if(args is ["river-check"] or ["river",_,_,_]) { RiverChecks.Execute(args);return; }
if(args.Length>0 && args[0] is "roles-check" or "roles" or "roles-review") { RoleComparison.Execute(args);return; }
if(args is ["matrix",_,_,_]) { Matrix.Execute(args);return; }
if(args is not ["check"])throw new ArgumentException("check | matrix <matches> <workers> <new.jsonl>");

void Expect(bool ok,string name)
{
    if(!ok)throw new InvalidOperationException(name);
}

var fingers=new (int Phase,int Finger)[]{(3,8),(2,9),(3,2),(0,10)};
int permutations=0;
void TouchCases(int start)
{
    if(start==fingers.Length)
    {
        var order=fingers.ToArray();
        for(int i=1;i<order.Length;i++)
            for(int j=i;j>0&&ArenaPresentation.TouchBefore(order[j].Phase,order[j].Finger,order[j-1].Phase,order[j-1].Finger);j--)
                (order[j-1],order[j])=(order[j],order[j-1]);
        Expect(order.Select(q=>q.Finger).SequenceEqual(new[]{10,9,2,8}),"INP-02 permutation");
        permutations++;return;
    }
    for(int k=start;k<fingers.Length;k++)
    {
        (fingers[k],fingers[start])=(fingers[start],fingers[k]);
        TouchCases(start+1);
        (fingers[k],fingers[start])=(fingers[start],fingers[k]);
    }
}
TouchCases(0);Expect(permutations==24,"INP-02 all orders");
long freq=System.Diagnostics.Stopwatch.Frequency;
Expect(MapQaClientSession.MotionFresh(100,111,freq*11/30)&&
    !MapQaClientSession.MotionFresh(100,112,0)&&!MapQaClientSession.MotionFresh(100,101,freq*12/30)&&
    !MapQaClientSession.MotionFresh(100,100,freq)&&!MapQaClientSession.MotionFresh(100,99,0),"NET-02 stalled UI");
Expect(MapQaClientSession.Fresh(1,5,freq/5,true)&&!MapQaClientSession.Fresh(1,5,freq/5+1,true)
    &&!MapQaClientSession.Fresh(1,6,0,true)&&!MapQaClientSession.Fresh(5,4,0,false)
    &&MapQaClientSession.Fresh(5,95,3*freq,false)&&!MapQaClientSession.Fresh(5,96,0,false)
    &&!MapQaClientSession.Fresh(5,95,3*freq+1,false),"NET-02 original clock and tick");
foreach(var mode in new[]{AttackMode.Auto,AttackMode.Building,AttackMode.HeroOnly,AttackMode.WaveOnly})
{
    var packet=MapMatchWire.EncodeInput(new MapInputCommand(1,0,default,true,target:new CombatTarget(mode)));
    Expect(packet[0]==(mode>AttackMode.Structure?5:4)&&MapMatchWire.TryDecodeInput(packet,out var frame)&&frame.Target.Mode==mode,"AIM-05 wire");
    packet[0]=(byte)(9-packet[0]);Expect(!MapMatchWire.TryDecodeInput(packet,out _),"AIM-05 wrong version");
}
Expect(OfflineSkirmish.DecisiveShield(70,100,60,0)&&!OfflineSkirmish.DecisiveShield(70,100,60,90),"DMG-07 real alternative");
OfflineSkirmish.JournalChecks(null);
OfflineSkirmish.PreparedInputChecks();
var json=new JsonSerializerOptions{IncludeFields=true};
var path=Path.Combine(AppContext.BaseDirectory,"balance");
var map=JsonDocument.Parse(File.ReadAllText(Path.Combine(path,"arena_three_lane.json"))).RootElement;
int surfaces=0;
void Cross(JsonElement definition,bool ridge,float radius,bool breakable=false)
{
    var rules=definition.Deserialize<MapMotion.ObstacleRules>(json);
    var bodies=new[]{new MapMotion.Circle(Vector2.Zero,radius,rules)};
    foreach(float side in new[]{1,-1})
    {
        var from=new Vector2(-(radius+2)*side,0);
        foreach(var travel in Enum.GetValues<MapMotion.AbilityTravel>())
        {
            bool passes=ridge&&travel is not (MapMotion.AbilityTravel.GroundSlide or MapMotion.AbilityTravel.GroundStop);
            var direction=Vector2.UnitX*side;
            var landing=MapMotion.AbilityDestination(from,direction,(radius+2)*2,.5f,bodies,new Vector2(36),0,travel);
            Expect(Math.Abs(landing.X*side-(passes?radius+2:-radius-.501f))<.002f&&landing.Length()>=radius+.5f,"MOV-03 "+travel);
            if(breakable)Expect(Vector2.Distance(-from,MapMotion.AbilityDestination(from,direction,(radius+2)*2,.5f,
                Array.Empty<MapMotion.Circle>(),new Vector2(36),0,travel))<.001f,"MOV-03 empty tower slot");
        }
        Expect(MapMotion.ClearSight(from,-from,bodies)!=ridge&&
            float.IsPositiveInfinity(MapMotion.ProjectileEntry(from,-from,.1f,bodies)),"MOV-03 rays");
        Expect(MapMotion.AbilityDestination(new Vector2((radius+.5f)*side,0),Vector2.UnitX*side,2,.5f,bodies,
            new Vector2(36),0,MapMotion.AbilityTravel.GroundStop).X*side>radius+2.49f,"MOV-02 outward");
    }
    surfaces++;
}
foreach(string key in new[]{"towers","stones","obstacles"})
    foreach(var body in map.GetProperty(key).EnumerateArray())Cross(body.GetProperty("rules"),key=="obstacles",body.GetProperty("radius").GetSingle(),key=="towers");
Cross(map.GetProperty("strazh").GetProperty("rules"),false,map.GetProperty("strazh").GetProperty("radius").GetSingle());
Cross(map.GetProperty("core_obstacle_rules"),false,map.GetProperty("core_radius").GetSingle());
Expect(surfaces==72,"MOV-03 authored groups");
var compositions=new HashSet<string>();
for(int row=0;row<12;row++)
    foreach(bool swap in new[]{false,true})
        Expect(compositions.Add(string.Join(",",Matrix.Seats(row,swap,true))),"BAL-01 distinct roster and mirror");
foreach(uint t in new uint[]{299,300,1199,1200})
    Expect(LaneObjectives.IsWaveTick(t,10,30)==(t==300||t==1200),"MAT-01 wave timing");

var barrier=new[]{new MapMotion.Circle(Vector2.Zero,1)};
var repaired=MapMotion.RepairDisplacement(new Vector2(1.7f,0),new Vector2(1.39f,0),-Vector2.UnitX,.5f,barrier,new Vector2(10));
Expect(repaired.X>=1.5f&&repaired.X<1.6f,"MOV-05 preserve entry side");
foreach(int side in new[]{-1,1})
{
    var edge=Vector2.UnitX*side;
    var at=edge*.3f;
    var inside=new[]{new MapMotion.Circle(Vector2.Zero,1f)};
    Expect(MapMotion.RepairDisplacement(at,at,-edge,.5f,inside,new Vector2(10))==at,"MOV-05 no teleport beyond one diameter");
    Expect(MatchMotion.EmergencyExit(at,-edge,.5f,inside[0]).LengthSquared()<1e-10f&&
        MatchMotion.EmergencyExit(at,edge,.5f,inside[0])==edge&&
        MatchMotion.EmergencyExit(edge*1.6f,-edge,.5f,inside[0])==-edge,"MOV-05 outbound until clear");
}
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
foreach(bool change in new[]{false,true})
{
    int pace=MobileFrameRatePolicy.CompatibleTarget(90,60);
    var soak=new DeviceStressRun("display",60,pace);
    soak.BeginMatch();
    while(soak.Running)
    {
        if(soak.BeginComparison())Expect(soak.BeginMatch()&&soak.MatchSeed==77900,"MOB-04 repeat opening");
        soak.DisplayBudget(change&&soak.RepeatOpening?60:45);
        soak.Frame(1000d/45);
    }
    Expect(soak.RepeatOpening&&soak.RequestedFps==60&&soak.TargetFps==45&&soak.LongBudget()==(change?"INCOMPLETE":"PASS"),
        "MOB-04 match compatible cadence");
}
Expect(DeviceStressRun.ParseRss("VmRSS:\t  102400 kB")==102400&&DeviceStressRun.ParseRss("VmSize: 9 kB")==0&&
    DeviceStressRun.ParseRss("VmRSS: invalid kB")==0,"MOB-04 process RSS");
foreach(long late in new long[]{0,1100,1101})
{
    var stress=new DeviceStressRun("test",60,60);
    stress.BeginMatch();
    while(stress.Running)
    {
        if(stress.DueRss)stress.MemoryRss(stress.Report.ElapsedMs>=3300000?late:1000);
        stress.Frame(100);
    }
    Expect(late==0?!stress.RssChange().HasValue:stress.RssChange().HasValue&&(stress.RssChange()>10)==(late>1100),"MOB-04 RSS threshold");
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
Expect(buffer.Begin(2,Vector2.UnitY,1,0,4f/30)&&buffer.Poll(5,.19,0,false,false,out var bufferedAim)==2&&bufferedAim==Vector2.UnitY&&
    buffer.Poll(5,.19,0,false,false,out _)==0&&buffer.Begin(2,null,10,1,0)&&
    buffer.Poll(11,1.21,0,false,false,out _)==0,"INP-03");

Expect(buffer.Begin(1,Vector2.UnitX,100,0,4f/30),"INP-03 projected begin");
var originTick=buffer.OriginTick;
var originClock=buffer.OriginClock;
Expect(buffer.Poll(104,.15,0,false,false,out _)==1&&originTick==100&&
    MapQaClientSession.Fresh(originTick,104,originClock+freq/5-originClock,true)&&
    !MapQaClientSession.Fresh(originTick,106,0,true)&&
    !MapQaClientSession.Fresh(originTick,104,freq/5+1,true),"INP-03 network queue keeps original release");

for(int row=0;row<12;row++)
for(int mirror=0;mirror<=1;mirror++)
{
    int[] draft=ArenaRoles.DraftMatch(ArenaFixture.Classes,Enumerable.Range(0,ArenaFixture.Order.Length).ToArray(),51000+row,row,2);
    OfflineSkirmish Match()=>new ArenaFixture(row,mirror,false,draft,51000+row,spectate:false).Match;
    var local=Match();var server=Match();
    int me=Enumerable.Range(0,10).Single(i=>server.PlayerAt(i).Hero.Spec.Id==1);
    {
        var direct=Match();var remote=Match();
        foreach(var game in new[]{direct,remote})game.Economy!.GrantGold(me,MatchEconomy.GoldReward.Hero,5);
        var tcp=new MapMatchAuthority(remote,new[]{me});
        using var host=new MapLoopbackHost(tcp,0,null,manualClock:true);
        using var socket=new MapLoopbackClient(host.Port,tcp.InviteCredential(me));
        var view=new MapSnapshotPlayback();
        Expect(view.Accept(socket.Snapshot())&&view.Current!.Seat==me,"NET-04 seat projection");
        uint serial=0;
        for(uint step=0;step<330;step++)
        {
            var move=step<180?new Vector2(.5f,.5f):Vector2.Zero;
            bool fire=step>=120;
            byte skill=step==130?(byte)1:(byte)0;
            Vector2? aim=skill==0?null:Vector2.UnitY;
            if(step%10==0)
            {
                var action=step==0?MapCommandAction.Buy:MapCommandAction.None;
                var cmd=new MapInputCommand(++serial,step,move,fire,skill,aim,action:action,arg:step==0?1:0);
                Expect(socket.Send(cmd)==Status.Accepted&&socket.Send(cmd)==Status.Duplicate,"NET-04 TCP submit");
                if(step==0)Expect(direct.TryBuyItem(me,1),"NET-04 purchase");
            }
            tcp.Step();direct.Advance(move,fire,extraSkill:skill,extraAim:aim);
            if(step%10!=9)continue;
            Expect(view.Accept(socket.Snapshot()),"NET-04 TCP order");
            var snapshot=view.Current!;
            Expect(snapshot.Tick==step+1&&snapshot.AcknowledgedSequence==serial&&snapshot.Gold==direct.Economy!.Gold(me)
                &&snapshot.Items.SequenceEqual(Enumerable.Range(0,direct.Economy.SlotCount).Select(i=>direct.Economy.EquipmentAt(me,i)))
                &&Enumerable.Range(1,3).All(i=>snapshot.SkillCooldowns[i-1]==direct.SeatSkillCooldown(me,i)),"NET-04 TCP economy and cooldowns");
            for(int i=0;i<10;i++)
            {
                var a=remote.PlayerAt(i);var b=direct.PlayerAt(i);
                Expect(a.Hero.Position==b.Hero.Position&&a.Health==b.Health&&a.Shield==b.Shield&&a.LastShot==b.LastShot,
                    $"NET-04 TCP {row}/{mirror}/{step}/{i}");
            }
        }
    }
    var authority=new MapMatchAuthority(server,new[]{me},true);
    uint last=0;int ordinal=0;
    server.Resolution+=e=>{
        if(e.Tick>last){last=e.Tick;ordinal=0;}
        Expect(e.Tick==last&&e.Ordinal==ordinal++&&e.Mask is >=0 and <=3,"BAL-07 ordered journal");
    };
    string invitation=authority.InviteCredential(me);
    Expect(authority.TryConnect(invitation,out var session),"NET seat");
    Expect(!authority.Connect(invitation,out _,true),"NET-05 stale resume cannot evict current owner");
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
    Expect(authority.Connect(invitation,out var next,true)&&session!=next,"NET-05 fresh");
    authority.Step();
    Expect(log[^1].Result==Outcome.Return,"NET-06 return");
}
Console.WriteLine("Gameplay v3 OK: 72 surfaces, input, control, progress, 12 heroes x both sides x 330 ticks, local, TCP and authority, disconnect and return.");

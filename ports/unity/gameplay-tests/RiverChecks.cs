using System.Numerics;
using System.Text.Json;
using System.Globalization;
using Rubezh.Simulation;

internal static class RiverChecks
{
    private static readonly JsonSerializerOptions Fields=new(){IncludeFields=true};
    private static readonly JsonElement Map=JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory,"balance","arena_three_lane.json"))).RootElement;
    internal static OfflineSkirmish.RiverWatchRules Rules(bool enable)
    {
        var rules=Map.GetProperty("river_watch").Deserialize<OfflineSkirmish.RiverWatchRules>(Fields)!;
        if(rules.enabled)throw new InvalidOperationException("The released profile must be off");
        rules.enabled=enable;
        return rules;
    }
    internal static ArenaFixture Fixture(int row=0,int seed=51000,bool swap=false,bool spectate=true)
    {
        var slots=Matrix.Seats(row,swap);
        return new ArenaFixture(slots[2],0,false,slots,seed,spectate:spectate);
    }
    private static string Run(int id)
    {
        int row=id/4%12,seed=51000+id/48;
        bool swap=(id&1)!=0,enabled=(id&2)!=0;
        var fixture=Fixture(row,seed,swap);
        var sim=fixture.Match;
        if(enabled&&!sim.ConfigureWatch(Rules(true),fixture.Routes))
            throw new InvalidOperationException("Invalid river watch sites");
        int first=-1;
        double towerLoss=0;
        sim.Lanes!.Objectives.BuildingDestroyed+=idx=>{
            if(first<0&&!sim.Lanes.Objectives.BuildingAt(idx).IsCore)first=(int)sim.TickIndex;
        };
        sim.Lanes.StructureDamaged+=hit=>{
            if(!sim.Lanes.Objectives.BuildingAt(hit.Index).IsCore)towerLoss+=hit.Hp;
        };
        ReplayTape? tape=null;
        if(id<4)
        {
            tape=new ReplayTape(seed,fixture.Roster[2],fixture.Roster,"river-watch-v1",true);
            sim.EnableReplayRecording(tape);
        }
        while(!sim.Ended)sim.Advance(Vector2.Zero,false);
        if(tape!=null)
        {
            using var memory=new MemoryStream();
            tape.Save(memory);memory.Position=0;
            var saved=ReplayTape.Load(memory);
            var fresh=Fixture(row,seed,swap);
            if(enabled&&!fresh.Match.ConfigureWatch(Rules(true),fresh.Routes))throw new Exception("RIV-05 validation");
            var player=new ReplayPlayer(saved,fresh.Match);
            while(player.Step()){}
            if(!player.Complete||player.Diverged)throw new Exception("RIV-05 replay diverged at "+player.Frame);
        }
        var watch=sim.Watch;
        return JsonSerializer.Serialize(new{
            id,row=row+1,seed,swap,enabled,first,towerLoss,tick=sim.TickIndex,winner=sim.WinningTeam,
            attempted=watch?.Attempts??0,botAttempts=watch?.BotAttempts??0,
            plans=watch?.BotStarts??0,awayTicks=watch?.BotTicks??0,whileAwayDamage=watch?.StructureCost??0,
            interruptions=watch?.Interruptions??0,contests=watch?.Contests??0,captures=watch?.Captures??0,
            firstContacts=watch?.Contacts??0,disabled=watch?.Disabled??0,replay=tape!=null
        });
    }
    internal static void Execute(string[] args)
    {
        if(args.Length==1){OfflineSkirmish.WatchChecks();return;}
        int count=int.Parse(args[1],CultureInfo.InvariantCulture),workers=int.Parse(args[2],CultureInfo.InvariantCulture);
        if(count<1||count>240||workers<1)throw new ArgumentOutOfRangeException();
        using var output=new StreamWriter(new FileStream(args[3],FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        output.AutoFlush=true;
        Parallel.For(0,count*4,new ParallelOptions{MaxDegreeOfParallelism=workers},id=>{
            string row=Run(id);lock(output)output.WriteLine(row);
        });
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal static void WatchChecks()
        {
            static void Expect(bool ok,string detail){if(!ok)throw new Exception(detail);}
            var rules=RiverChecks.Rules(true);
            var zero=Vector2.Zero;
            OfflineSkirmish Match(bool bots=false)
            {
                var f=RiverChecks.Fixture();
                var sim=f.Match;
                Expect(sim.ConfigureWatch(rules,f.Routes,bots),"RIV-01 map validation");
                return sim;
            }
            var idle=new Dictionary<int,Vector2>();
            void To(OfflineSkirmish s,uint tick)
            {
                while(s.TickIndex<tick)s.motion.Advance(idle);
            }
            void Hold(OfflineSkirmish s,int seat,int site)
            {
                s.motion.PracticePlace(seat,s.Watch!.Sites[site],Vector2.UnitX);
                Expect(s.HoldWatch(seat,site),"RIV-02 hold "+s.TickIndex+" / "+seat);
            }
            void Step(OfflineSkirmish s,int ticks=1)
            {
                for(int i=0;i<ticks;i++){s.motion.Advance(idle);s.FinishWatchTick();}
            }
            int[] Team(OfflineSkirmish s,int team)=>Enumerable.Range(0,10).Where(i=>s.motion.HeroAt(i).Spec.Team==team).ToArray();
            {
                int count=0;
                foreach(string id in ArenaFixture.Order)
                {
                    int slot=Array.IndexOf(ArenaFixture.Order,id);
                    var f=RiverChecks.Fixture(Enumerable.Range(0,12).First(r=>Matrix.Seats(r,false).Contains(slot)));
                    var sim=f.Match;
                    var pair=sim.FindWatchPair(rules,f.Routes);
                    Expect(pair.HasValue&&pair.Value==new Vector2(4.75f,-4.75f),"RIV-01 first candidate "+id);
                    foreach(var post in new[]{pair!.Value,-pair.Value})
                    for(int i=0;i<8;i++)
                    {
                        var heading=new Vector2(MathF.Cos(i*MathF.PI/4),MathF.Sin(i*MathF.PI/4));
                        var body=Enumerable.Range(0,10).First(index=>sim.HeroKey(index)==id);
                        var radius=sim.motion.HeroAt(body).Spec.BodyRadius;
                        var edge=post+heading*rules.radius;
                        var end=sim.motion.ForceOtherBody(edge,-heading,rules.radius,radius);
                        Expect(radius<=rules.largest_body&&sim.motion.IsBodyLegal(edge,radius)&&Vector2.Distance(end,post)<.001f,
                            "RIV-01 path "+id+" / "+i);
                        count++;
                    }
                }
                var arena=RiverChecks.Fixture();
                Expect(arena.World.TryAddTemporaryBarrier(new MapMotion.Circle(new Vector2(4.75f,-4.75f),.5f),300,0),"RIV-01 obstruction placed");
                Expect(!arena.Match.ConfigureWatch(rules,arena.Routes)&&arena.Match.Watch==null,"RIV-01 moved obstacle");
                Expect(count==192,"RIV-01 count");
                Console.WriteLine("RIV-01 first legal pair ±(4.75,-4.75), 192 solved entries, invalid site rejected");
            }
            foreach(int team in new[]{0,1})
            {
                foreach(int interruption in new[]{59,60,0})
                {
                    var sim=Match();var w=sim.Watch!;int me=Team(sim,team)[0];
                    Expect(!w.Open(5399)&&w.Open(5400)&&w.Open(6299)&&!w.Open(6300)&&w.Open(27000)&&!w.Open(32400),"RIV-02 schedule");
                    To(sim,5400);Hold(sim,me,team);
                    Expect(sim.CanSeeHero(1-team,me),"RIV-02 participant revealed");
                    if(interruption>0)
                    {
                        Step(sim,interruption-1);
                        sim.motion.Advance(idle);
                        sim.ApplyLaneDamage(me,10,1-team);
                        sim.FinishWatchTick();
                        Expect(!w.Holding(me)&&w.Captures==0&&w.Interruptions==1,"RIV-02 final-tick hit "+interruption);
                    }
                    else
                    {
                        Step(sim,59);Expect(w.Captures==0&&w.Active[me].Progress==59,"RIV-02 59");
                        Step(sim);Expect(w.Captures==1&&w.Owner[team]==team,"RIV-02 60");
                    }
                }
                {
                    var sim=Match();var w=sim.Watch!;int me=Team(sim,team)[0],rival=Team(sim,1-team)[0];
                    To(sim,5409);Hold(sim,me,0);Step(sim,40);Hold(sim,rival,0);Step(sim,31);
                    Expect(w.Captures==0&&w.Active[me].Progress==0&&w.Active[rival].Progress==0,"RIV-03 contest");
                    Expect(sim.HoldWatch(rival,-1),"RIV-03 cancel");
                    Step(sim,59);Expect(w.Captures==0,"RIV-03 restart");
                    Step(sim);Expect(w.Captures==1&&w.Owner[0]==team,"RIV-03 post-contest");
                    Hold(sim,rival,0);Step(sim,29);Expect(w.Live(0,sim.TickIndex),"RIV-04 removal 29");
                    Step(sim);Expect(!w.Live(0,sim.TickIndex)&&w.Disabled==1&&!w.Available(team,1,sim.TickIndex),
                        "RIV-04 removal 30, no repeat");
                }
                {
                    var sim=Match();var w=sim.Watch!;var mates=Team(sim,team);
                    To(sim,5400);
                    Hold(sim,mates[1],0);Step(sim,15);Hold(sim,mates[0],0);Step(sim,44);
                    Expect(w.Active[mates[1]].Progress==59&&w.Active[mates[0]].Progress==0,"RIV-03 earliest ally");
                    Step(sim);Expect(w.Captures==1&&!w.Holding(mates[0]),"RIV-03 allied clocks");
                }
                {
                    var sim=Match();var w=sim.Watch!;var mates=Team(sim,team);
                    To(sim,5400);Hold(sim,mates[0],0);Hold(sim,mates[1],1);Step(sim,60);
                    Expect(w.Owner[team]==team&&w.Owner[1-team]<0&&w.Captures==1&&w.Available(1-team,1-team,sim.TickIndex),
                        "RIV-03 team-relative tie break");
                }
            }
            {
                var sim=Match();var w=sim.Watch!;int seat=sim.humanIndex;
                To(sim,5400);sim.motion.PracticePlace(seat,w.Sites[0],Vector2.UnitX);
                sim.GrantInvisibility(seat,4);
                Expect(!sim.HoldWatch(seat,0)&&sim.invisibleThrough[seat]>sim.TickIndex,"RIV-02 explicit consent");
                Expect(sim.HoldWatch(seat,0,true)&&sim.invisibleThrough[seat]==0,"RIV-02 reveal");
                sim.motion.PracticePlace(seat,w.Sites[0]+Vector2.UnitX*.31f,Vector2.UnitX);
                Step(sim);
                Expect(!w.Holding(seat),"RIV-02 displacement");
                Hold(sim,seat,0);sim.rosterKits[seat].Rooted=sim.TickIndex+5;Step(sim);
                Expect(!w.Holding(seat),"RIV-02 control");
                Step(sim,5);Hold(sim,seat,0);sim.lastShot[seat]=sim.TickIndex+1;Step(sim);
                Expect(!w.Holding(seat),"RIV-02 attack");
                Hold(sim,seat,0);sim.rosterKits[seat].Cue[0]=sim.TickIndex+1;Step(sim);
                Expect(!w.Holding(seat),"RIV-02 skill");
            }
            Console.WriteLine("RIV-02/03 four late interruptions, two claims, consent, movement, control, contests, allies, mirrored tie breaks");
            foreach(int team in new[]{0,1})
            {
                var sim=Match();var w=sim.Watch!;
                int seat=Team(sim,team)[0],other=Team(sim,1-team)[0];
                var initial=sim.motion.HeroAt(seat);
                To(sim,6239);Hold(sim,seat,team);
                double xp=sim.Economy!.Xp(seat);int gold=sim.Economy.Gold(seat);
                Step(sim,60);uint claimed=sim.TickIndex;
                Expect(claimed==6299&&w.Until[team]==6659&&sim.Economy.Xp(seat)==xp&&sim.Economy.Gold(seat)==gold,
                    "RIV-04 no payout");
                sim.motion.PracticePlace(seat,initial.Position,CourseAxis);
                var post=w.Sites[team];
                sim.motion.PracticePlace(other,post,CourseAxis);
                Expect(sim.CanSeeHero(team,other),"RIV-04 open sight");
                sim.GrantInvisibility(other,1);
                Expect(!sim.CanSeeHero(team,other),"RIV-04 invisible target");
                Step(sim,31);
                var brush=sim.brush[team==0?1:0];
                sim.motion.PracticePlace(other,brush.Center,CourseAxis);
                Expect(sim.InBrush(other)&&!sim.CanSeeHero(team,other),"RIV-04 brush");
                var dir=CourseAxis;
                var stop=post+dir*1.6f;
                sim.motion.PracticePlace(other,post+dir*3,CourseAxis);
                Expect(sim.CanSeeHero(team,other),"RIV-04 before blocker");
                var wall=new MapMotion.Circle(stop,.5f,new MapMotion.ObstacleRules{blocks_vision=true,blocks_movement=true});
                Expect(sim.motion.TryAddTemporaryBarrier(wall,6500,sim.TickIndex),"RIV-04 wall");
                Expect(!sim.CanSeeHero(team,other),"RIV-04 blocked");
                sim.motion.RemoveTemporaryBarrier(stop,6500);
                To(sim,6658);sim.FinishWatchTick();
                Expect(sim.CanSeeHero(team,other),"RIV-04 full 359");
                Step(sim);Expect(!sim.CanSeeHero(team,other),"RIV-04 exact expiry");
            }
            Console.WriteLine("RIV-04 both projections: open, invisible, brush, occlusion, 30-tick removal, full +360 expiry, no award");
            {
                var off=RiverChecks.Fixture();var on=RiverChecks.Fixture();
                Expect(!off.Match.ConfigureWatch(RiverChecks.Rules(false),off.Routes),"RIV-05 off");
                Expect(on.Match.ConfigureWatch(rules,on.Routes,false),"RIV-05 on without bots");
                foreach(var f in new[]{off,on})
                    f.Match.EnableReplayRecording(new ReplayTape(51000,f.Roster[2],f.Roster,"ignored-watch",true));
                while(!off.Match.Ended&&!on.Match.Ended)
                {
                    off.Match.Advance(zero,false);on.Match.Advance(zero,false);
                    Expect(off.Match.Score(0)==on.Match.Score(0)&&off.Match.Score(1)==on.Match.Score(1),"RIV-05 scores");
                    for(int i=0;i<10;i++)
                        Expect(off.Match.hp[i]==on.Match.hp[i]&&off.World.HeroAt(i).Position==on.World.HeroAt(i).Position&&
                            off.Match.lastShot[i]==on.Match.lastShot[i],"RIV-05 combat changed");
                }
                Expect(on.Match.Watch!.Attempts==0&&off.Match.Ended&&on.Match.Ended,"RIV-05 ignored post");
                foreach(var f in new[]{off,on})
                {
                    using var data=new MemoryStream();
                    f.Match.replayRecording!.Save(data);data.Position=0;
                    var saved=ReplayTape.Load(data);
                    var fresh=RiverChecks.Fixture();
                    if(saved.HasWatch)Expect(fresh.Match.ConfigureWatch(rules,fresh.Routes,saved.WatchBots),"RIV replay map");
                    var replay=new ReplayPlayer(saved,fresh.Match);
                    while(replay.Step()){}
                    Expect(replay.Complete&&!replay.Diverged,"RIV-05 replay at "+replay.Frame);
                }
                on.Match.DisableWatch();
                Expect(off.Match.ReplayDigest()==on.Match.ReplayDigest(),"RIV-05 final parity");
                Console.WriteLine($"RIV-05 ignored run, both replay formats, {off.Match.TickIndex} identical combat ticks and final digest");
            }
        }
    }
}

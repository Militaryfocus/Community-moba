using System;
using System.IO;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Rubezh.Preview;
namespace Rubezh.Simulation
{
    // End-to-end local recording, binary round trip, verified seek,
    // reviewed encounter and detached training for all 12 heroes on both teams.
    internal static class ReplayChecks
    {
        public class Stats
        {
            public float hp_max{get;set;}
            public float move_speed{get;set;}
            public float body_radius{get;set;}
            public float attack_damage{get;set;}
            public float attack_cooldown{get;set;}
            public float attack_range{get;set;}
        }

        public static void Main()
        {
            int ticks=0, simulated=0, forks=0, divergent=0, rejected=0, contacts=0, bytes=0;
            int encounters=0, visible=0, drills=0, shortened=0;
            const int rate=MatchMotion.TickRate;
            void Check(bool v, string name){if(!v)throw new Exception(name);}
            var options=new JsonSerializerOptions{IncludeFields=true};
            var specs=Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"balance"),"hero_*.json").OrderBy(p=>p,StringComparer.Ordinal).Select(p=>File.ReadAllText(p)).ToArray();
            if(specs.Length!=12)throw new Exception();
            for(int j=0;j<48;j++)
            for(int leg=0;leg<2;leg++)
            {
                var heroes=new List<MatchMotion.HeroSpec>();
                var configs=new Dictionary<int,OfflineSkirmish.BasicAttack>();
                var kits=new Dictionary<int,OfflineSkirmish.KitSpec>();
                for(int seat=0;seat<10;seat++)
                {
                    int k=seat+1;
                    string json=specs[(seat+j)%12];
                    var ss=JsonSerializer.Deserialize<Stats>(json,options)!;
                    kits[k]=JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(json,options)!;
                    heroes.Add(new MatchMotion.HeroSpec(k,(seat/5)^leg,seat%5-2,ss.hp_max,ss.move_speed,ss.body_radius));
                    configs[k]=new OfflineSkirmish.BasicAttack(ss.attack_range,ss.attack_damage,ss.attack_cooldown);
                }
                OfflineSkirmish Make()
                {
                    var sim=new OfflineSkirmish(new MatchMotion(heroes,Array.Empty<MapMotion.Circle>(),new Vector2(32,32),1,3.8f,1.55f),
                    1,configs,2.4f,0,2.4f,50,kits:kits);
                    sim.ConfigureBrush(new[]{new OfflineSkirmish.Brush(new Vector2(2.5f,.5f),new Vector2(1.3f,1.6f))},2,9,7,.1f);
                    sim.EnableCombatAudit();
                    sim.EnableSkillVisuals(sim.LocalTeam);
                    sim.ConfigureTally(8,7);
                    return sim;
                }
                void Observe(OfflineSkirmish game,SquadReview fights)
                {
                    game.ReviewContact+=(from,target,position,kind,amount,critical)=>
                    {
                        Check(game.CanSeeHero(game.LocalTeam,from) && game.CanSeeHero(game.LocalTeam,target),
                            "identity leak");
                        Check(position==game.PlayerAt(target).Hero.Position,"incorrect visible point");
                        var action=kind switch
                        {
                            OfflineSkirmish.ReviewAction.Kill=>SquadReview.Event.Kill,
                            OfflineSkirmish.ReviewAction.Shield=>SquadReview.Event.Shield,
                            OfflineSkirmish.ReviewAction.Break=>SquadReview.Event.Break,
                            OfflineSkirmish.ReviewAction.Control=>SquadReview.Event.Control,
                            _=>SquadReview.Event.Hit
                        };
                        fights.Record((int)game.TickIndex,from,target,position,action,amount,critical);
                        visible++;
                    };
                }
                var sim=Make();
                var tape=new ReplayTape(3,0,new int[10],"epoch",false);
                sim.EnableReplayRecording(tape);
                Rubezh.Preview.ReplayReview.Sample Sample(OfflineSkirmish m)
                {
                    var p=m.PlayerAt(0);var row=m.ResultRow(0);
                    var audit=m.CombatAuditAt(0);
                    var skills=kits[p.Hero.Spec.Id].skills;
                    bool dash=false;
                    var locks=OfflineSkirmish.KitVisualStatus.Root|OfflineSkirmish.KitVisualStatus.Stun|OfflineSkirmish.KitVisualStatus.Taunt;
                    if(p.Alive && !m.HeroCastLocked(0) && (m.VisualStatus(0)&locks)==0)
                        for(int slot=1;slot<=skills.Length && slot<=3;slot++)
                            if(skills[slot-1].kind=="dash" && m.SkillUnlocked(0,slot) && m.SkillCooldown(slot)<=0 && m.CanFundSkill(0,slot))
                            {dash=true;break;}
                    int balance=m.Economy?.Gold(0)??0;
                    return new((int)m.TickIndex,p.Hero.Position,p.Alive?p.Health:0,row.Damage,
                        audit.Taken,row.Kills,row.Assists,dash,balance,(m.Economy?.TotalGold(0)??0)-balance,
                        audit.ControlOverlaps,audit.NeutralDamage,p.Shield,
                        new Vector3(m.SkillCooldown(1),m.SkillCooldown(2),m.SkillCooldown(3)),m.MaxHealth(0));
                }
                var journal=new ReplayReview(rate,Sample(sim));
                Observe(sim,journal.Battles);
                int markers=0;
                var rng=new Random(200+j*37);
                var dir=Vector2.Zero;
                while(!sim.Ended)
                {
                    int frame=(int)sim.TickIndex;
                    if(frame%19==0)dir=Vector2.Normalize(new Vector2((float)(rng.NextDouble()*2-1),(leg==0?1:-1)*((frame<70)?.72f:(float)(rng.NextDouble()-.5))));
                    int slot=frame%11==0?(frame/11%3)+1:0;
                    sim.Advance(dir,frame%75<65,extraSkill:slot,extraAim:null,attackPressed:frame%75==0);
                    int marker=-1;
                    if(markers<tape.MarkerCount)
                    {
                        if(tape.MarkerAt(markers).Has(ReplayEvent.Death))marker=markers;
                        markers++;
                    }
                    journal.Push(Sample(sim),marker,0,false);
                    ticks++;
                }
                Check(tape.Complete,"incomplete");
                var buf=new MemoryStream();tape.Save(buf);bytes+=(int)buf.Length;
                buf.Position=0;
                var loaded=ReplayTape.Load(buf);
                if(bytes==buf.Length)
                {
                    using var copy=new MemoryStream(buf.ToArray());
                    var bad=ReplayTape.Load(copy);
                    var field=typeof(ReplayTape).GetField("checkpoints",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                    var checkpointsForTest=(System.Collections.Generic.Dictionary<uint,string>)field!.GetValue(bad)!;
                    Check(checkpointsForTest.ContainsKey(1200),"missing second checkpoint");
                    checkpointsForTest[1200]=new string('A',64);
                    var broken=new ReplayPlayer(bad,Make());
                    while(broken.Step()){}
                    Check(broken.Diverged&&broken.LastVerifiedCheckpoint==600&&broken.FirstMismatch==1200&&
                        !broken.Step()&&broken.FirstMismatch==1200,"REV-01 stop on first mismatch");
                }
                var cancelled=new ReplayPlayer(loaded,Make());
                Check(!cancelled.SeekEpisode(10,10,-1) && !cancelled.SeekEpisode(20,19,-1) &&
                      !cancelled.SeekEpisode(1,2+rate*5,-1) && !cancelled.SeekEpisode(-1,15,-1) &&
                      !cancelled.SeekEpisode(1201,1202,loaded.MarkerCount),"invalid drill bounds");
                Check(cancelled.SeekEpisode(1201,1202,-1),"request cancellable seek");
                cancelled.AdvanceSeek();
                Check(cancelled.Frame==ReplayPlayer.SeekTicksPerFrame && cancelled.Seeking.HasValue,"bounded seek");
                cancelled.CancelSeek();
                Check(!cancelled.Seeking.HasValue && !cancelled.SeekLoopStart(1201) && cancelled.Step(),"cancel resumes, no concurrent seek");
                while(cancelled.Frame<1201 && cancelled.Step()){}
                Check(!cancelled.TakeEpisode(1201,1202,-1),"cancelled practice cannot detach later");
                var practice=new ReplayPlayer(loaded,Make());
                Check(practice.SeekEpisode(2,rate,-1) && !practice.TakeEpisode(2,rate,-1),"must finish seek");
                practice.AdvanceSeek();
                Check(!practice.TakeEpisode(2,rate+1,-1) && !practice.TakeEpisode(2,rate,0) &&
                    practice.TakeEpisode(2,rate,-1) && !practice.Step(),"single matching nonfatal practice handoff");
                drills++;
                var watch=new ReplayPlayer(loaded,Make());
                Check(watch.SeekLoopStart(0) && !watch.Seeking.HasValue && watch.Preview==null && watch.Frame==0,"zero seek");
                var play=Make();
                var replay=new ReplayPlayer(loaded,play);
                int seen=0;
                var playbackLedger=new ReplayReview(rate,Sample(play));
                Observe(play,playbackLedger.Battles);
                int eventCursor=0;
                replay.VerifiedTick+=()=>{
                    seen++;
                    int marker=-1;
                    if(eventCursor<loaded.MarkerCount && loaded.MarkerAt(eventCursor).Tick==play.TickIndex)
                    {
                        if(loaded.MarkerAt(eventCursor).Has(ReplayEvent.Death))marker=eventCursor;
                        eventCursor++;
                    }
                    playbackLedger.Push(Sample(play),marker,0,false);
                };
                Check(!replay.TakeControl(-1) && !replay.TakeControl(9999),"invalid target");
                Check(!replay.SeekLoopStart(-1)&& !replay.SeekLoopStart(loaded.FrameCount),"reject loop out of bounds");
                Check(replay.SeekLoopStart(1133),"loop seek");
                while(replay.Seeking.HasValue)replay.AdvanceSeek();
                Check(!replay.Diverged && replay.Frame==1133 && seen==1133 && replay.Preview==null,"verified loop seek");
                while(replay.Step()){}
                Check(replay.Complete && seen==tape.FrameCount && !replay.Diverged && play.ReplayDigest()==tape.FinalDigest,"verified replay");
                Check(playbackLedger.Events.Count==journal.Events.Count && playbackLedger.LastTick==journal.LastTick,"every event from seeking");
                for(int ev=0;ev<journal.Events.Count;ev++)
                {
                    var x=playbackLedger.Events[ev];var y=journal.Events[ev];
                    Check(x.Anchor.Matches(y.Anchor) && x.End.Matches(y.End) && x.CanRetry==y.CanRetry && x.Marker==y.Marker,"replay ledger mismatch");
                }
                Check(playbackLedger.Battles.Fights.Count==journal.Battles.Fights.Count,"lost teamfight during seek");
                for(int k=0;k<journal.Battles.Fights.Count;k++)
                {
                    var a=journal.Battles.Fights[k];
                    var b=playbackLedger.Battles.Fights[k];
                    Check(a.First==b.First && a.Last==b.Last && a.Participants==b.Participants &&
                          a.Damage.SequenceEqual(b.Damage) && a.Timeline.SequenceEqual(b.Timeline),"observer history mismatch");
                    encounters++;
                }
                simulated+=seen;
                foreach(var clip in journal.Events)
                {
                    if(!clip.Death) continue;
                    Check(clip.Marker>=0,"missing death");
                    var attempt=Make();
                    var take=new ReplayPlayer(loaded,attempt);
                    if(clip.Anchor.Tick>0)Check(!take.TakeControl(clip.Marker),"reject premature handoff");
                    if(clip.Anchor.Tick!=loaded.MarkerAt(clip.Marker).PreviewFrame)shortened++;
                    Check(take.SeekEpisode(clip.Anchor.Tick,clip.End.Tick,clip.Marker),"seek");
                    while(take.Seeking.HasValue)take.AdvanceSeek();
                    Check(!take.Diverged && Sample(attempt).Matches(clip.Anchor),"anchor");
                    if(!clip.CanRetry)
                    {
                        Check(!take.TakeControl(clip.Marker),"cannot retry from dead hero");
                        rejected++;
                        continue;
                    }
                    Check(take.TakeEpisode(clip.Anchor.Tick,clip.End.Tick,clip.Marker) &&
                          !take.Step() && !take.TakeControl(clip.Marker) &&
                          !attempt.IsRecordingReplay,"exclusive control");
                    Check(!take.SeekLoopStart(0) && !take.BeginSeek() && !take.SeekHighlight(clip.Marker),"detached player cannot seek");
                    while(attempt.TickIndex<clip.End.Tick)attempt.Advance(new Vector2(1,0),false);
                    if(!Sample(attempt).Matches(clip.End))divergent++;
                    forks++;
                }
                var after=new MemoryStream();loaded.Save(after);
                Check(buf.ToArray().SequenceEqual(after.ToArray()),"changed tape");
                contacts+=journal.Events.Count;
            }
            Check(encounters>0 && visible>0 && forks>0 && divergent>0 && rejected==0,"missing useful coverage");
            Console.WriteLine($"PASS 96 runs: {encounters} encounters, {visible} witnessed events, {drills} nonfatal drills, {shortened} respawn anchors.");
            Console.WriteLine($"PASS {ticks} original, {simulated} replayed ticks. {forks} exclusive forks, {divergent} divergent choices. {rejected} unavailable, {contacts} clips. {bytes} bytes unchanged.");
        }
    }
}

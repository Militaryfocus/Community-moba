using System.Diagnostics;
using System.Numerics;
using Rubezh.Preview;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    // Both paths use the production TCP client, worker and authority. The CI
    // clock advances input deadlines at 30 Hz alongside the manual host. The
    // optional wall-clock run measures actual scheduling and never retries.
    internal static void PreparedInputChecks(bool realtime=false)
    {
        // Warm the transport and buffer on the explicit wall-clock timeout.
        Run(4,freeze:true);
        Run(5);
        Run(3);
        Run(4);

        void Run(int remaining,bool freeze=false)
        {
            void Check(bool success,string detail)
            {
                if(!success)throw new InvalidOperationException($"INP-03 TCP {remaining} ticks, freeze={freeze}: {detail}");
            }
            const uint origin=100;
            int pick=Array.IndexOf(ArenaFixture.Order,"iskra");
            int[] roster=ArenaRoles.DraftMatch(ArenaFixture.Classes,Enumerable.Range(0,ArenaFixture.Order.Length).ToArray(),51000,pick,2);
            var game=new ArenaFixture(pick,0,false,roster,51000,spectate:false).Match;
            int seat=game.humanIndex;
            var authority=new MapMatchAuthority(game,new[]{seat});
            game.rosterKits[seat].Ready[0]=origin+(uint)remaining;
            while(authority.Tick<origin)authority.Step();
            var decisions=new List<MapMatchAuthority.Decision>();
            authority.Decided+=decisions.Add;
            using var host=new MapLoopbackHost(authority,0,null,manualClock:true);
            long logical=Stopwatch.GetTimestamp();
            long Clock()=>realtime?Stopwatch.GetTimestamp():Interlocked.Read(ref logical);
            var invitation=authority.InviteCredential(seat);
            using var client=realtime?new MapQaClientSession(host.Port,invitation):
                new MapQaClientSession(host.Port,invitation,null,false,Clock);

            MapSnapshot Read()
            {
                long deadline=Stopwatch.GetTimestamp()+3*Stopwatch.Frequency;
                while(Stopwatch.GetTimestamp()<deadline)
                {
                    if(client.TakeSnapshot(out var data,out int generation))
                    {
                        var current=MapMatchWire.DecodeSnapshot(data);
                        Check(generation==1&&current.Seat==seat,"lost session");
                        if(current.Tick==authority.Tick)return current;
                    }
                    Thread.Sleep(1);
                }
                throw new TimeoutException($"TCP snapshot {authority.Tick}");
            }

            var frame=Read();
            Check(frame.Tick==origin&&frame.SkillCooldowns[0]==remaining/(float)MatchMotion.TickRate,"initial cooldown");
            client.SetMotion(Vector2.Zero,false);
            // Hold the old displayed frame until the next real packet is in
            // the worker's mailbox. The simulated world has its own manual
            // clock. None of its setup or cold JIT time is input latency.
            int gap=remaining==3?2:4;
            for(int step=0;step<gap;step++)authority.Step();
            Check(SpinWait.SpinUntil(()=>client.LastSnapshotTick==origin+gap,3000),"next observation");
            bool moving=remaining==4&&!freeze;
            Vector2 stick=moving?Vector2.UnitY:Vector2.Zero;
            var queue=new ArenaPresentation.SkillBuffer();
            long frequency=Stopwatch.Frequency;
            double released=Stopwatch.GetTimestamp()/(double)frequency;
            Check(queue.Begin(1,Vector2.UnitX,frame.Tick,released,frame.SkillCooldowns[0])==(remaining<=4),"initial admission");
            uint tick=queue.OriginTick;
            long at=queue.OriginClock;
            long elapsed=freeze?frequency*215/1000:frequency*gap/MatchMotion.TickRate;
            if(!realtime)Interlocked.Exchange(ref logical,(at>0?at:Clock())+elapsed);
            else if(freeze)Thread.Sleep(215);
            // Sample one tick before readiness or on the last eligible tick.
            // Submit the four-tick case alongside a live move and attack.
            frame=Read();
            double now=realtime?Clock()/(double)frequency:released+elapsed/(double)frequency;
            int slot=queue.Poll(frame.Tick,now,frame.SkillCooldowns[0],false,false,out var aim);
            int expected=remaining<=4&&!freeze?1:0;
            if(slot!=expected||queue.Slot!=0)Check(false,$"poll at {frame.Tick}, slot={slot}, ageMs={(now-released)*1000:F1}");
            if(slot!=0)
            {
                Check(tick==origin&&aim==Vector2.UnitX,"retained gesture");
                client.SetMotion(stick,moving);
                if(!client.QueuePrepared((byte)slot,aim,default,tick,at))
                    Check(false,$"admission rejected at {(Clock()-at)*1000d/frequency:F1} ms");
                if(!SpinWait.SpinUntil(()=>client.SkillRequests!=0,2000))
                    Check(false,$"no send at tick {client.LastSnapshotTick}, worker age {client.SkillQueueAge*1000d/frequency:F1} ms");
                if(!realtime)Check(client.SkillQueueAge==elapsed,"original age at the worker");
                // The worker must not retry an already admitted action before
                // the authority can advance. Read two more snapshots without ACK.
                Read();Read();
            }
            else if(freeze)
                Check(!client.QueuePrepared(1,Vector2.UnitX,default,tick,at),"expired input clock");
            else
                Check(!client.QueuePrepared(1,Vector2.UnitX,default,frame.Tick-5,Clock()),"expired observation");
            authority.Step();
            var after=Read();
            var skills=decisions.Where(d=>d.Skill!=0).ToArray();
            Check(client.SkillRequests==expected&&skills.Length==expected,"wire count versus execution count");
            if(expected!=0)
            {
                var d=skills.Single();
                Check(d.SkillApplied==true&&d.Accepted==frame.Tick&&d.Executed==frame.Tick+1&&d.Move==stick&&d.Attack==moving&&
                    after.AcknowledgedSequence==d.Sequence&&after.SkillCooldowns[0]>1,"confirmed cast and cooldown");
                Check(game.kitBolts.Any(b=>b.Owner==seat&&b.Motion.Direction==Vector2.UnitX),"release direction");
            }
            else Check(after.SkillCooldowns[0]==0f,"rejected gesture spent cooldown");
            Console.WriteLine($"INP-03 TCP: realClock={realtime}, remaining={remaining}, freeze={freeze}, requests={client.SkillRequests}, executed={skills.Length}, workerMs={client.SkillQueueAge*1000d/frequency:F1}");
        }
    }
}

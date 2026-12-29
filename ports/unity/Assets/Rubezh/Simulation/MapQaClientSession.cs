#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Authentication;
using System.Threading;

namespace Rubezh.Simulation
{
    // Private client-side session. The renderer never blocks on a socket and
    // receives only bytes decoded by the network read model.
    public sealed class MapQaClientSession : IDisposable
    {
        private readonly object gate=new object();
        private readonly Func<long> inputClock;
        private readonly Thread worker;
        private readonly int port;
        private readonly string credential;
        private readonly byte[]? pin;
        private readonly Queue<(byte Skill,Vector2? Aim,bool Recall,MapCommandAction Action,int Arg,int Value,Vector2 Point,CombatTarget Recipient,uint Observed,long At)> actions=
            new Queue<(byte,Vector2?,bool,MapCommandAction,int,int,Vector2,CombatTarget,uint,long)>(8);
        private MapLoopbackClient? client;
        private volatile bool stopping;
        private Vector2 movement;
        private bool attack,connected;
        private CombatTarget target;
        private bool press;
        private CombatTarget pressedTarget;
        private byte[]? latest;
        private int generation;
        private long lastPacket;
        private uint latestTick,consumedTick;
        private bool consumed;
        // A release can fall on the last eligible snapshot. Wake the socket
        // worker without blocking the renderer on I/O or allocating a wait handle.
        private bool skillWake;
        private int skillRequests;
        private long skillQueueAge;
        internal int SkillRequests=>Volatile.Read(ref skillRequests);
        internal long SkillQueueAge=>Interlocked.Read(ref skillQueueAge);
        internal uint LastSnapshotTick { get { lock(gate)return latestTick; } }
        internal static bool Fresh(uint observed,uint now,long age,bool skill) =>
            observed<=now&&now-observed<=(skill?4:MapMatchAuthority.MaxObservedLagTicks)&&
            age>=0&&age<=(skill?Stopwatch.Frequency/5:Stopwatch.Frequency*3);
        private long motionAt;
        private uint motionTick;
        internal static bool MotionFresh(uint sampled,uint tick,long elapsed) =>
            tick>=sampled&&tick-sampled<MapMatchAuthority.IdleInputTicks&&elapsed>=0&&
            elapsed<Stopwatch.Frequency*MapMatchAuthority.IdleInputTicks/MatchMotion.TickRate;
        private int cancellation;
        public double LastSnapshotAge { get { lock(gate)return lastPacket==0 ? -1 :
            (Stopwatch.GetTimestamp()-lastPacket)/(double)Stopwatch.Frequency; } }
        public bool Rallies {get;}
        public MapQaClientSession(int port,string credential,byte[]? certificateSha256=null,bool rallies=false)
            :this(port,credential,certificateSha256,rallies,Stopwatch.GetTimestamp){}
        // The manual host can drive intent timestamps in lockstep with its
        // world. Socket health and worker waits always use real elapsed time.
        internal MapQaClientSession(int port,string credential,byte[]? certificateSha256,bool rallies,Func<long> inputClock)
        {
            this.inputClock=inputClock??throw new ArgumentNullException(nameof(inputClock));
            Rallies=rallies;
            if(port<=0||port>65535||credential==null||credential.Length!=44||certificateSha256!=null&&certificateSha256.Length!=32)
                throw new ArgumentException("Invalid private QA endpoint");
            this.port=port;this.credential=credential;pin=certificateSha256==null?null:(byte[])certificateSha256.Clone();
            worker=new Thread(Run){Name="Arena QA client",IsBackground=true};worker.Start();
        }
        public bool Connected{get{lock(gate)return connected&&Stopwatch.GetTimestamp()-lastPacket<=Stopwatch.Frequency/2;}}
        public void CancelMotion()
        {
            lock(gate)
            {
                movement=Vector2.Zero;attack=press=false;target=pressedTarget=default;
                actions.Clear();skillWake=false;cancellation++;
            }
        }
        public void SetMotion(Vector2 move,bool basicAttack,CombatTarget selection=default)
        {
            if(!ReplayFrame.Finite(move))return;
            float length=move.Length();if(float.IsInfinity(length))return;
            if(length>1)move/=length;
            lock(gate)
            {
                if(!Connected||!consumed)return;
                if(!attack&&basicAttack){press=true;pressedTarget=selection;}
                motionAt=inputClock();motionTick=consumedTick;
                movement=move;attack=basicAttack;target=selection;
            }
        }
        public bool Queue(byte skill=0,Vector2? aim=null,bool recall=false,MapCommandAction action=MapCommandAction.None,int arg=0,int value=0,Vector2 point=default,CombatTarget recipient=default)
            =>Enqueue(skill,aim,recall,action,arg,value,point,recipient,null,null);
        internal bool QueuePrepared(byte skill,Vector2? aim,CombatTarget recipient,uint observed,long timestamp)
            =>skill!=0&&Enqueue(skill,aim,false,MapCommandAction.None,0,0,default,recipient,observed,timestamp);
        private bool Enqueue(byte skill,Vector2? aim,bool recall,MapCommandAction action,int arg,int value,
            Vector2 point,CombatTarget recipient,uint? observed,long? timestamp)
        {
            var validation=new MapInputCommand(1,0,Vector2.Zero,false,skill,aim,recall,action,arg,value,point,skillTarget:recipient);
            if(!validation.Valid||!Rallies&&action==MapCommandAction.Rally)return false;
            lock(gate)
            {
                if(!Connected||!consumed||actions.Count>=8)return false;
                if(skill!=0)
                    foreach(var queued in actions)if(queued.Skill!=0)return false;
                long now=inputClock();
                uint tick=observed??consumedTick;
                long started=timestamp??now;
                if(!Fresh(tick,consumedTick,now-started,skill!=0)||
                    !Fresh(tick,latestTick,now-started,skill!=0))return false;
                actions.Enqueue((skill,aim,recall,action,arg,value,point,recipient,tick,started));
                if(skill!=0){skillWake=true;Monitor.Pulse(gate);}
                return true;
            }
        }
        public bool TakeSnapshot(out byte[] packet,out int connectionGeneration)
        {
            lock(gate)
            {
                connectionGeneration=generation;
                if(latest==null){packet=Array.Empty<byte>();return false;}
                packet=latest;consumedTick=latestTick;consumed=true;latest=null;return true;
            }
        }
        private bool MotionDue(MapInputCommand previous,uint sentAt,uint tick)
        {
            // An unchanged idle sample must not occupy the seat's one command
            // slot ahead of this snapshot's skill. Refresh a live hold well
            // before the authority expires it. Send a release exactly once.
            if(press||movement!=previous.Move||attack!=previous.Attack)return true;
            if(attack&&(target.Mode!=previous.Target.Mode||target.Id!=previous.Target.Id))return true;
            return (attack||movement!=Vector2.Zero)&&tick-sentAt>=MapMatchAuthority.IdleInputTicks/2;
        }
        private static bool EnteringCastWindow(float[]? before,float[] after)
        {
            if(before==null)return false;
            for(int i=0;i<after.Length;i++)
                if(after[i]<before[i]&&after[i]<=1f/MatchMotion.TickRate)return true;
            return false;
        }
        private void WaitForInput(bool awaitingGesture)
        {
            lock(gate)
            {
                // A pulse arriving while the worker is in Snapshot or Send
                // is latched too. While queued behind an accepted command,
                // recheck the acknowledgement at most twice per server tick.
                if(!stopping&&!skillWake)
                    Monitor.Wait(gate,actions.Count>0?17:awaitingGesture?34:65);
                skillWake=false;
            }
        }
        private void Run()
        {
            while(!stopping)
            {
                try
                {
                    using var socket=new MapLoopbackClient(port,credential,pin,resume:generation!=0,rallies:Rallies);
                    MapInputCommand? pending=null;long pendingAt=0;
                    int epoch;
                    lock(gate){if(stopping)return;client=socket;connected=consumed=false;generation++;latest=null;epoch=cancellation;}
                    uint ack=0,accepted=0,sentAt=0;
                    MapInputCommand previous=default;
                    float[]? priorCooldowns=null;
                    while(!stopping)
                    {
                        byte[] packet=socket.Snapshot();var frame=MapMatchWire.DecodeSnapshot(packet,Rallies);
                        if(frame.AcknowledgedSequence<ack)throw new InvalidDataException("Stale acknowledgement");
                        ack=frame.AcknowledgedSequence;
                        bool entering=EnteringCastWindow(priorCooldowns,frame.SkillCooldowns);
                        priorCooldowns=frame.SkillCooldowns;
                        bool awaitingGesture=false;
                        lock(gate)
                        {
                            if(connected&&!Connected){CancelMotion();consumed=false;generation++;}
                            if(epoch!=cancellation){pending=null;epoch=cancellation;}
                            if(pending is {} unsent&&(unsent.Move!=Vector2.Zero||unsent.Attack)&&
                                !MotionFresh(motionTick,frame.Tick,inputClock()-motionAt))
                            {
                                // A retry can only carry the discrete action and its original deadline.
                                pending=new MapInputCommand(unsent.Sequence,unsent.ObservedTick,Vector2.Zero,false,
                                    unsent.Skill,unsent.HasAim?unsent.Aim:(Vector2?)null,unsent.Recall,unsent.Action,unsent.Arg,
                                    unsent.Value,unsent.Point,default,unsent.SkillTarget);
                            }
                            latest=packet;latestTick=frame.Tick;lastPacket=Stopwatch.GetTimestamp();connected=true;
                        }
                        if(pending.HasValue&&(pending.Value.Sequence<=ack||
                            !Fresh(pending.Value.ObservedTick,frame.Tick,inputClock()-pendingAt,pending.Value.Skill!=0)))pending=null;
                        if(!frame.Ended&&ack>=accepted)
                        {
                            if(!pending.HasValue)
                            {
                                lock(gate)
                                {
                                    long now=inputClock();
                                    if(!MotionFresh(motionTick,frame.Tick,now-motionAt))
                                    {
                                        movement=Vector2.Zero;attack=press=false;target=pressedTarget=default;
                                    }
                                    while(actions.Count>0)
                                    {
                                        var queued=actions.Peek();
                                        if(queued.Skill!=0)Interlocked.Exchange(ref skillQueueAge,now-queued.At);
                                        if(Fresh(queued.Observed,frame.Tick,now-queued.At,queued.Skill!=0))break;
                                        actions.Dequeue();
                                    }
                                    bool queuedAction=actions.Count>0;
                                    bool sendMotion=MotionDue(previous,sentAt,frame.Tick);
                                    // The renderer polls its prepared skill after it has seen
                                    // this ready frame. Give it one tick to combine a changed
                                    // stick with the cast, instead of occupying the seat first.
                                    awaitingGesture=entering&&sendMotion&&!queuedAction&&(movement!=Vector2.Zero||attack);
                                    if(queuedAction||sendMotion&&!awaitingGesture)
                                    {
                                        var action=queuedAction?actions.Dequeue():default;
                                        if(action.Skill!=0)skillWake=false;
                                        pendingAt=queuedAction?action.At:now;
                                        pending=new MapInputCommand(ack+1,queuedAction?action.Observed:frame.Tick,movement,attack||press,action.Skill,action.Aim,
                                            action.Recall,action.Action,action.Arg,action.Value,action.Point,press?pressedTarget:target,action.Recipient,press);
                                        press=false;
                                    }
                                }
                            }
                            if(pending is {} c)
                            {
                                // Only Busy permits resubmission. An accepted
                                // sequence waits for execution in the snapshot.
                                var status=socket.Send(c);
                                if(c.Skill!=0)Interlocked.Increment(ref skillRequests);
                                if(status==MapMatchAuthority.SubmitStatus.Unauthorized)break;
                                if(status is MapMatchAuthority.SubmitStatus.Accepted or MapMatchAuthority.SubmitStatus.Duplicate)
                                {
                                    accepted=c.Sequence;previous=c;sentAt=frame.Tick;
                                }
                                if(status!=MapMatchAuthority.SubmitStatus.Busy)pending=null;
                            }
                        }
                        else pending=null;
                        WaitForInput(awaitingGesture);
                    }
                }
                catch(IOException){}
                catch(InvalidDataException){}
                catch(SocketException){}
                catch(ObjectDisposedException){}
                catch(AuthenticationException){}
                catch(UnauthorizedAccessException){}
                finally
                {
                    lock(gate){client=null;connected=false;latest=null;actions.Clear();skillWake=false;movement=Vector2.Zero;attack=press=false;target=default;}
                }
                if(stopping)break;
                Thread.Sleep(350);
            }
        }
        public void Dispose()
        {
            stopping=true;
            lock(gate){Monitor.Pulse(gate);client?.Dispose();client=null;connected=false;latest=null;}
            worker.Join(5000);
        }
    }
}

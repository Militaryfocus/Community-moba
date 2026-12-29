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
        private readonly Thread worker;
        private readonly int port;
        private readonly string credential;
        private readonly byte[]? pin;
        private readonly Queue<(byte Skill,Vector2? Aim,bool Recall,MapCommandAction Action,int Arg,int Value,Vector2 Point,CombatTarget Recipient)> actions=
            new Queue<(byte,Vector2?,bool,MapCommandAction,int,int,Vector2,CombatTarget)>(8);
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
        private int cancellation;
        public double LastSnapshotAge { get { lock(gate)return lastPacket==0 ? -1 :
            (Stopwatch.GetTimestamp()-lastPacket)/(double)Stopwatch.Frequency; } }
        public MapQaClientSession(int port,string credential,byte[]? certificateSha256=null)
        {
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
                actions.Clear();cancellation++;
            }
        }
        public void SetMotion(Vector2 move,bool basicAttack,CombatTarget selection=default)
        {
            if(!ReplayFrame.Finite(move))return;
            float length=move.Length();if(float.IsInfinity(length))return;
            if(length>1)move/=length;
            lock(gate)
            {
                if(!Connected)return;
                if(!attack&&basicAttack){press=true;pressedTarget=selection;}
                movement=move;attack=basicAttack;target=selection;
            }
        }
        public bool Queue(byte skill=0,Vector2? aim=null,bool recall=false,MapCommandAction action=MapCommandAction.None,int arg=0,int value=0,Vector2 point=default,CombatTarget recipient=default)
        {
            var validation=new MapInputCommand(1,0,Vector2.Zero,false,skill,aim,recall,action,arg,value,point,skillTarget:recipient);
            if(!validation.Valid)return false;
            lock(gate)
            {
                if(!Connected||actions.Count>=8)return false;
                actions.Enqueue((skill,aim,recall,action,arg,value,point,recipient));return true;
            }
        }
        public bool TakeSnapshot(out byte[] packet,out int connectionGeneration)
        {
            lock(gate)
            {
                connectionGeneration=generation;
                if(latest==null){packet=Array.Empty<byte>();return false;}
                packet=latest;latest=null;return true;
            }
        }
        private void Run()
        {
            while(!stopping)
            {
                try
                {
                    using var socket=new MapLoopbackClient(port,credential,pin);
                    MapInputCommand? pending=null;
                    int epoch;
                    lock(gate){if(stopping)return;client=socket;connected=false;generation++;latest=null;epoch=cancellation;}
                    uint ack=0;
                    while(!stopping)
                    {
                        byte[] packet=socket.Snapshot();var frame=MapMatchWire.DecodeSnapshot(packet);
                        if(frame.AcknowledgedSequence<ack)throw new InvalidDataException("Stale acknowledgement");
                        ack=frame.AcknowledgedSequence;
                        lock(gate)
                        {
                            if(connected&&!Connected){CancelMotion();generation++;}
                            if(epoch!=cancellation){pending=null;epoch=cancellation;}
                            latest=packet;lastPacket=Stopwatch.GetTimestamp();connected=true;
                        }
                        if(pending.HasValue&&pending.Value.Sequence<=ack)pending=null;
                        if(!frame.Ended)
                        {
                            if(!pending.HasValue)
                            {
                                lock(gate)
                                {
                                    var action=actions.Count>0?actions.Dequeue():default;
                                    pending=new MapInputCommand(ack+1,frame.Tick,movement,attack||press,action.Skill,action.Aim,
                                        action.Recall,action.Action,action.Arg,action.Value,action.Point,press?pressedTarget:target,action.Recipient,press);
                                    press=false;
                                }
                            }
                            var c=pending.Value;
                            // Retry on this connection only. Never refresh the observation tick of a stale action.
                            var status=socket.Send(c);
                            if(status==MapMatchAuthority.SubmitStatus.Stale)pending=null;
                            if(status==MapMatchAuthority.SubmitStatus.Unauthorized)break;
                            if(status==MapMatchAuthority.SubmitStatus.Invalid||status==MapMatchAuthority.SubmitStatus.Ended)pending=null;
                        }
                        else pending=null;
                        Thread.Sleep(65);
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
                    lock(gate){client=null;connected=false;latest=null;actions.Clear();movement=Vector2.Zero;attack=press=false;target=default;}
                }
                if(stopping)break;
                Thread.Sleep(350);
            }
        }
        public void Dispose()
        {
            stopping=true;
            lock(gate){client?.Dispose();client=null;connected=false;latest=null;}
            worker.Join(5000);
        }
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace Rubezh.Simulation
{
    // Private QA transport: loopback only, no public listener. Optional
    // pinned TLS protects credentials and frames; public exposure, account
    // authentication and matchmaking remain separate deployment work.
    internal static class MapFrame
    {
        internal const byte Connect=1,Input=2,Snapshot=3,Result=4,State=5,ResumeV2=6,
            ConnectRallies=7,ResumeRallies=8;
        internal static void Write(Stream stream,byte tag,byte[] payload)
        {
            if(payload.Length>MapMatchWire.MaxFrameBytes)throw new InvalidDataException("Frame length");
            using var w=new BinaryWriter(stream,Encoding.UTF8,true);
            w.Write(payload.Length+1);w.Write(tag);w.Write(payload);w.Flush();
        }
        internal static (byte Tag,byte[] Data) Read(Stream stream,int max=MapMatchWire.MaxFrameBytes)
        {
            using var r=new BinaryReader(stream,Encoding.UTF8,true);
            int length=r.ReadInt32();
            if(length<1||length>max+1)throw new InvalidDataException("Frame length");
            byte tag=r.ReadByte();var bytes=r.ReadBytes(length-1);
            if(bytes.Length!=length-1)throw new EndOfStreamException();
            return(tag,bytes);
        }
    }

    public sealed class MapLoopbackHost : IDisposable
    {
        private readonly MapMatchAuthority authority;
        private readonly TcpListener listener;
        private readonly X509Certificate2? certificate;
        private readonly Thread acceptThread;
        private readonly Thread? clockThread;
        private readonly object gate=new object();
        private readonly HashSet<TcpClient> clients=new HashSet<TcpClient>();
        private readonly List<Thread> workers=new List<Thread>();
        private volatile bool stopping;
        public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
        public MapLoopbackHost(MapMatchAuthority authority,int port=0,X509Certificate2? certificate=null)
            : this(authority,port,certificate,false) {}
        // Allow deterministic parity tests to drive the very same transport at an explicit tick boundary.
        internal MapLoopbackHost(MapMatchAuthority authority,int port,X509Certificate2? certificate,bool manualClock)
        {
            this.authority=authority??throw new ArgumentNullException(nameof(authority));
            this.certificate=certificate;
            if(certificate!=null&&!certificate.HasPrivateKey)throw new ArgumentException("TLS host needs private key",nameof(certificate));
            listener=new TcpListener(IPAddress.Loopback,port);listener.Start(20);
            acceptThread=new Thread(Accept){IsBackground=true,Name="Arena QA accept"};
            if(!manualClock)clockThread=new Thread(Clock){IsBackground=true,Name="Arena authority tick"};
            acceptThread.Start();clockThread?.Start();
        }
        private void Clock()
        {
            var timer=Stopwatch.StartNew();
            double interval=Stopwatch.Frequency/(double)MatchMotion.TickRate,next=timer.ElapsedTicks+interval;
            while(!stopping)
            {
                if(timer.ElapsedTicks<next){Thread.Sleep(1);continue;}
                authority.Step();next+=interval;
                // Do not simulate unbounded debt if the QA host is overloaded.
                if(timer.ElapsedTicks-next>interval*4)next=timer.ElapsedTicks+interval;
            }
        }
        private void Accept()
        {
            while(!stopping)
            {
                TcpClient client;
                try{client=listener.AcceptTcpClient();}
                catch(SocketException){return;}
                catch(ObjectDisposedException){return;}
                lock(gate)
                {
                    if(stopping||clients.Count>=20){client.Close();continue;}
                    clients.Add(client);workers.RemoveAll(t=>!t.IsAlive);
                    var worker=new Thread(()=>Serve(client)){IsBackground=true,Name="Arena QA peer"};
                    workers.Add(worker);worker.Start();
                }
            }
        }
        private void Serve(TcpClient client)
        {
            Guid connection=default;
            try
            {
                client.ReceiveTimeout=4000;client.SendTimeout=4000;client.NoDelay=true;
                using var network=client.GetStream();
                using var tls=certificate==null?null:new SslStream(network,false);
                if(tls!=null)tls.AuthenticateAsServer(certificate!,false,SslProtocols.Tls12,false);
                Stream stream=tls??(Stream)network;
                var hello=MapFrame.Read(stream,46);
                bool rallies=hello.Tag is MapFrame.ConnectRallies or MapFrame.ResumeRallies;
                bool resume=hello.Tag is MapFrame.ResumeV2 or MapFrame.ResumeRallies;
                if((!rallies&&hello.Tag!=MapFrame.Connect&&hello.Tag!=MapFrame.ResumeV2)||
                    hello.Data.Length!=(rallies?46:44)||
                    !authority.Connect(Encoding.ASCII.GetString(hello.Data,0,44),out connection,resume,rallies,
                        rallies?hello.Data[44]:(byte)0,rallies?hello.Data[45]:(byte)0))
                {MapFrame.Write(stream,MapFrame.Result,new byte[]{0});return;}
                MapFrame.Write(stream,MapFrame.Result,rallies?
                    new byte[]{1,MapMatchWire.RallyVersion,MapMatchWire.RallyReplayVersion}:new byte[]{1});
                var rate=Stopwatch.StartNew();int calls=0;
                while(!stopping)
                {
                    var (tag,data)=MapFrame.Read(stream,256);
                    if(rate.ElapsedMilliseconds>=1000){rate.Restart();calls=0;}
                    if(++calls>120)return;
                    if(tag==MapFrame.Input)
                    {
                        var status=authority.Submit(connection,data);
                        MapFrame.Write(stream,MapFrame.Result,new[]{(byte)status});
                        if(status==MapMatchAuthority.SubmitStatus.Unauthorized)return;
                    }
                    else if(tag==MapFrame.Snapshot&&data.Length==0)
                    {
                        if(!authority.TrySnapshot(connection,out var snapshot))return;
                        MapFrame.Write(stream,MapFrame.State,snapshot);
                    }
                    else return;
                }
            }
            catch(IOException){}
            catch(InvalidDataException){}
            catch(SocketException){}
            catch(AuthenticationException){}
            catch(ObjectDisposedException){}
            finally
            {
                if(connection!=default)authority.Disconnect(connection);
                client.Close();lock(gate)clients.Remove(client);
            }
        }
        public void Dispose()
        {
            stopping=true;listener.Stop();
            lock(gate)foreach(var c in clients)c.Close();
            acceptThread.Join(5000);clockThread?.Join(5000);
            Thread[] threads;lock(gate)threads=workers.ToArray();
            foreach(var worker in threads)worker.Join(5000);
        }
    }

    public sealed class MapLoopbackClient : IDisposable
    {
        private readonly TcpClient socket;
        private readonly Stream stream;
        private readonly bool rallies;
        public MapLoopbackClient(int port,string credential,byte[]? certificateSha256=null,bool resume=false,bool rallies=false)
        {
            this.rallies=rallies;
            socket=new TcpClient();
            try
            {
                socket.Connect(IPAddress.Loopback,port);socket.NoDelay=true;
                socket.ReceiveTimeout=4000;socket.SendTimeout=4000;
                var network=socket.GetStream();
                if(certificateSha256!=null)
                {
                    if(certificateSha256.Length!=32)throw new ArgumentException("Expected SHA-256 pin",nameof(certificateSha256));
                    var pin=(byte[])certificateSha256.Clone();
                    var tls=new SslStream(network,false,(_,cert,_,errors)=>
                    {
                        if(cert==null||(errors&SslPolicyErrors.RemoteCertificateNameMismatch)!=0)return false;
                        using var hash=SHA256.Create();
                        return CryptographicOperations.FixedTimeEquals(pin,hash.ComputeHash(cert.GetRawCertData()));
                    });
                    try{tls.AuthenticateAsClient("localhost",null,SslProtocols.Tls12,false);}
                    catch{tls.Dispose();throw;}
                    stream=tls;
                }
                else stream=network;
                var hello=Encoding.ASCII.GetBytes(credential);
                byte tag=resume?MapFrame.ResumeV2:MapFrame.Connect;
                if(rallies)
                {
                    if(hello.Length!=44)throw new UnauthorizedAccessException("Match credential rejected");
                    Array.Resize(ref hello,46);
                    hello[44]=MapMatchWire.RallyVersion;hello[45]=MapMatchWire.RallyReplayVersion;
                    tag=resume?MapFrame.ResumeRallies:MapFrame.ConnectRallies;
                }
                MapFrame.Write(stream,tag,hello);
                var response=MapFrame.Read(stream,rallies?3:1);
                if(response.Tag!=MapFrame.Result||response.Data.Length!=(rallies?3:1)||response.Data[0]!=1||
                    rallies&&!MapMatchWire.SupportsRallies(response.Data[1],response.Data[2]))
                    throw new UnauthorizedAccessException("Match credential or profile rejected");
            }
            catch{socket.Close();throw;}
        }
        public MapMatchAuthority.SubmitStatus Send(MapInputCommand command)=>SendRaw(MapMatchWire.EncodeInput(command,rallies));
        public MapMatchAuthority.SubmitStatus SendRaw(byte[] input)
        {
            MapFrame.Write(stream,MapFrame.Input,input);
            var (tag,bytes)=MapFrame.Read(stream,1);
            if(tag!=MapFrame.Result||bytes.Length!=1||bytes[0]>(byte)MapMatchAuthority.SubmitStatus.Ended)
                throw new InvalidDataException("Input result");
            return (MapMatchAuthority.SubmitStatus)bytes[0];
        }
        public byte[] Snapshot()
        {
            MapFrame.Write(stream,MapFrame.Snapshot,Array.Empty<byte>());
            var (tag,bytes)=MapFrame.Read(stream);
            if(tag!=MapFrame.State)throw new InvalidDataException("Snapshot response");
            return bytes;
        }
        public void Dispose(){stream.Dispose();socket.Close();}
    }
}

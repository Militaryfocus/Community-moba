using System.Numerics;
using Result=Rubezh.Simulation.MapMatchAuthority.SubmitStatus;
namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    private static MapInputCommand SendRally(uint seq,uint tick,RallyAction action,int key=0,Vector2 point=default)=>
        new(seq,tick,default,action:MapCommandAction.Rally,arg:(int)action,value:key,point:point);

    private void NetworkRally()
    {
        int[] all=Enumerable.Range(0,10).ToArray();
        int[] allies=all.OrderBy(i=>Array.IndexOf(all.Select(AuthorityActionActor).ToArray(),i))
            .Where(i=>PlayerAt(i).Hero.Spec.Team==0).ToArray();
        int first=allies[0],second=allies[1],third=allies[2],observer=allies[3],legacy=allies[4];
        int enemy=all.First(i=>PlayerAt(i).Hero.Spec.Team==1);
        var host=new MapMatchAuthority(this,all,rallyProtocol:true);
        string Token(int i)=>host.InviteCredential(i);
        var connections=new Guid[PlayerCount];
        foreach(int i in all)
        {
            if(i==legacy)Check(host.TryConnect(Token(i),out connections[i]),"compatible client");
            else Check(host.TryConnectRallies(Token(i),out connections[i],6,6),"rally login");
        }
        byte[] Bytes(int i)
        {
            Check(host.TrySnapshot(connections[i],out var bytes),"snapshot");
            return bytes;
        }
        MapSnapshot State(int i)=>MapMatchWire.DecodeSnapshot(Bytes(i),true);
        Check(!host.TryConnectRallies(Token(first),out _,6,5)&&!host.TryConnectRallies(Token(first),out _,4,6)&&
            !host.TryConnectRallies(Token(first),out _,0,0)&&State(first).RallyProfile,"profile mismatch rejected");
        Check(!ConfigureLocalRallies(1,6)&&!TryLocalRally(RallyAction.Wave),"no local authority bypass");
        var legacyBytes=Bytes(legacy);
        Check(legacyBytes[0]==4&&!MapMatchWire.DecodeSnapshot(legacyBytes).RallyProfile,"legacy shape");
        byte[] proposal=MapMatchWire.EncodeInput(SendRally(11,0,RallyAction.Wave,point:Vector2.One),true);
        Check(proposal[0]==6&&!MapMatchWire.TryDecodeInput(proposal,out _)&&
            host.Submit(connections[legacy],proposal)==Result.Invalid,"legacy rejection");
        var wrong=(byte[])proposal.Clone();wrong[0]=4;
        Check(host.Submit(connections[first],wrong)==Result.Invalid,"forged v4");
        wrong[0]=5;Check(host.Submit(connections[first],wrong)==Result.Invalid,"forged v5");
        Check(host.Submit(connections[second],MapMatchWire.EncodeInput(SendRally(9,0,RallyAction.Wave),true))==Result.Accepted&&
            host.Submit(connections[first],proposal)==Result.Accepted,"race");
        var ping=new MapInputCommand(1,0,default,action:MapCommandAction.Signal,arg:(int)TacticalSignalKind.Attack);
        Check(host.Submit(connections[legacy],MapMatchWire.EncodeInput(ping))==Result.Accepted,"old signal");
        host.Step();
        var call=State(first).Rally!.Value;
        Check(call.Author==first&&call.Sequence==11&&call.Participants==1&&call.Opened==0&&call.Expires==240&&
            call.Original==Vector2.One&&rallySerial[second]==0,"author by simulation order");
        Check(State(observer).Rally?.Key==call.Key&&State(enemy).Rally==null&&
            MapMatchWire.DecodeSnapshot(Bytes(legacy)).Signals.Length==1,"projection");
        byte[] Join(uint seq)=>MapMatchWire.EncodeInput(SendRally(seq,host.Tick,RallyAction.Join,call.Key),true);
        var answer=Join(10);
        Check(host.Submit(connections[second],answer)==Result.Accepted&&host.Submit(connections[second],answer)==Result.Duplicate&&
            host.Submit(connections[third],Join(1))==Result.Accepted,"reply deduplication");
        host.Step();Check(State(observer).Rally?.Participants==3,"gather");
        Guid stale=connections[second];
        host.Disconnect(stale);
        Check(State(observer).Rally?.Participants==2&&!host.TrySnapshot(stale,out _)&&
            host.Submit(stale,answer)==Result.Unauthorized,"disconnect");
        while(host.Tick<225)host.Step();
        Check(host.Connect(Token(second),out connections[second],true,true,6,6),"resume");
        var recovered=State(second);
        Check(recovered.AcknowledgedSequence==10&&recovered.Rally is {} restored&&restored.Key==call.Key&&
            restored.Accepted==((1<<first)|(1<<third))&&restored.Remaining(recovered.Tick)==15,"restore at +225");
        var playback=new MapSnapshotPlayback();
        var packet=Bytes(second);
        Check(!playback.Accept(packet)&&!playback.Accept(legacyBytes,true),"reject unnegotiated frames");
        var corrupt=(byte[])packet.Clone();corrupt[^1]=0x80;
        Check(!playback.Accept(corrupt,true),"invalid response mask");
        corrupt=(byte[])packet.Clone();corrupt[^40]=4;
        Check(!playback.Accept(corrupt,true),"wrong replay profile");
        Check(playback.Accept(packet,true)&&playback.Current!.Rally?.Remaining(225)==15,"project restoration");
        Check(host.Submit(connections[second],answer)==Result.Duplicate&&
            host.Submit(connections[second],Join(11))==Result.Accepted,"no replay of previous join");
        host.Step();Check(State(observer).Rally?.Participants==3,"explicit rejoin");
        Damage(second,100000,1,source:enemy,pure:true);
        Check(hp[second]==0&&State(observer).Rally?.Accepted==((1<<first)|(1<<third))&&
              State(second).Rally?.Participants==2,"controlled death before the next tick");
        while(host.Tick<240)host.Step();
        Check(State(first).Rally==null&&State(first).RallyReadyAt==330&&RallyLog.Last().Tick==240&&
              RallyLog.Last().End==RallyEnd.Expired,"one expiry");
    }

    private void RallyTargetFalls(bool tower)
    {
        int author=humanIndex;
        int attacker=Enumerable.Range(0,10).First(i=>PlayerAt(i).Hero.Spec.Team!=LocalTeam);
        var host=new MapMatchAuthority(this,Enumerable.Range(0,10).ToArray(),rallyProtocol:true);
        Guid Login(int seat)
        {
            Check(host.TryConnectRallies(host.InviteCredential(seat),out var peer,6,6),"target login");
            return peer;
        }
        var caller=Login(author);var foe=Login(attacker);
        var buildings=Lanes!.Objectives;
        int id=Building(LocalTeam,1);
        Nature(tower?15000u:3600u);
        Vector2 point=tower?buildings.BuildingAt(id).Position:Neutrals!.Spirit!.Position;
        if(tower)buildings.Hit(id,1-LocalTeam,buildings.BuildingAt(id).Health-1,false,true,TickIndex);
        else Neutrals!.Spirit!.Health=1;
        At(attacker,point+Vector2.UnitX*1.6f);
        var proposal=SendRally(1,host.Tick,tower?RallyAction.Defend:RallyAction.Objective,point:point);
        var hit=new MapInputCommand(1,host.Tick,default,attack:true,target:tower?
            new CombatTarget(AttackMode.Structure,id):new CombatTarget(AttackMode.Spirit));
        Check(host.Submit(caller,MapMatchWire.EncodeInput(proposal,true))==Result.Accepted&&
              host.Submit(foe,MapMatchWire.EncodeInput(hit,true))==Result.Accepted,"target input");
        host.Step();
        Check(host.TrySnapshot(caller,out var bytes),"target snapshot");
        var frame=MapMatchWire.DecodeSnapshot(bytes,true);
        Check(!frame.Rally.HasValue&&frame.RallyReadyAt==host.Tick+90&&
            RallyLog.Count==2&&RallyLog.Last().Tick==host.Tick&&
            RallyLog.Last().End==(tower?RallyEnd.Destroyed:RallyEnd.Completed),
            $"same-tick closure tower={tower} logs={RallyLog.Count} cooldown={frame.RallyReadyAt}");
    }

    private void SignalTransport()
    {
        var host=new MapMatchAuthority(this,Enumerable.Range(0,10).ToArray(),rallyProtocol:true);
        using var wire=new MapLoopbackHost(host,0,null,manualClock:true);
        int author=humanIndex;
        int observer=Enumerable.Range(0,10).First(i=>i!=author&&PlayerAt(i).Hero.Spec.Team==LocalTeam);
        using var old=new MapLoopbackClient(wire.Port,host.InviteCredential(observer));
        using var client=new MapLoopbackClient(wire.Port,host.InviteCredential(author),rallies:true);
        Check(client.Send(SendRally(1,0,RallyAction.Wave))==Result.Accepted,"wire proposal");
        host.Step();
        Check(MapMatchWire.DecodeSnapshot(client.Snapshot(),true).Rally?.Participants==1&&
            MapMatchWire.DecodeSnapshot(old.Snapshot()).Rally==null,"simultaneous v4/v6");
        using(var current=new MapLoopbackClient(wire.Port,host.InviteCredential(observer),rallies:true))
        {
            var state=MapMatchWire.DecodeSnapshot(current.Snapshot(),true);
            Check(state.Rally.HasValue&&current.Send(SendRally(1,host.Tick,RallyAction.Join,state.Rally.GetValueOrDefault().Key))==Result.Accepted,"current login");
            host.Step();
            Check(MapMatchWire.DecodeSnapshot(client.Snapshot(),true).Rally?.Participants==2,"joined on wire");
        }
        // The socket closes asynchronously. Wait for the authoritative membership
        // change without advancing the manual clock or injecting a disconnect.
        bool gone=false;
        for(int attempt=0;attempt<30&&!gone;attempt++)
        {
            gone=MapMatchWire.DecodeSnapshot(client.Snapshot(),true).Rally?.Participants==1;
            if(!gone)Thread.Sleep(10);
        }
        Check(gone,"dropped socket");
        while(host.Tick<225)host.Step();
        using var resumed=new MapLoopbackClient(wire.Port,host.InviteCredential(observer),resume:true,rallies:true);
        var recovered=MapMatchWire.DecodeSnapshot(resumed.Snapshot(),true);
        Check(recovered.Tick==225&&recovered.Rally?.Remaining(225)==15&&
              recovered.Rally?.Participants==1&&recovered.AcknowledgedSequence==1,"loopback restoration");
        var classic=new MapMatchAuthority(Live(),new[]{author});
        using var legacyHost=new MapLoopbackHost(classic,0,null,manualClock:true);
        bool refused=false;
        try{using var incompatible=new MapLoopbackClient(legacyHost.Port,classic.InviteCredential(author),rallies:true);}
        catch(UnauthorizedAccessException){refused=true;}
        Check(refused,"old server rejects new hello");
    }

    private void PartnerGeometry()
    {
        int i=humanIndex;
        int[] enemies=Enumerable.Range(0,10).Where(n=>PlayerAt(n).Hero.Spec.Team!=LocalTeam).Take(2).ToArray();
        int victim=enemies[0],blocker=enemies[1];
        At(i,new(-2.5f,0));At(victim,new(2.5f,0));
        var skill=rosterKits[i].Spec!.skills;
        bool Clear(int slot)=>CanReachPartnerTarget(i,victim,slot,skill[slot],motion.HeroAt(victim).Position,motion.HeroAt(victim).Spec.BodyRadius);
        Check(Clear(0)&&Clear(1),"clear charge and projectile");
        At(blocker,new(-1,0));
        Check(!Clear(0)&&!Clear(1),"charge and projectile intercepted");
    }

    private void BotVote()
    {
        Check(ConfigureLocalRallies(1,6),"bot vote profile");
        tactics!.rally_vote_trial=true;
        Nature(3600);
        var pit=Neutrals!.Spirit!.Position;At(humanIndex,pit);
        var tower=Lanes!.Objectives.BuildingAt(Building(1,2)).Position;
        Wave(0,2,tower);
        for(int i=0;i<10;i++)
            if(i!=humanIndex&&PlayerAt(i).Hero.Spec.Team==LocalTeam)At(i,tower+new Vector2(1.75f,0));
        Check(TryLocalRally(RallyAction.Objective,pit),"bot vote proposal");
        MaintainRallies();
        Check(LocalRally is {} call&&call.Switched&&call.Point==tower&&call.Participants>=3&&
            !call.Includes(humanIndex)&&call.Remaining(TickIndex)==240&&
            RallyLog.Count(row=>row.Action==RallyAction.Siege)==3,"bots chose closer, covered tower unaided");
    }
}

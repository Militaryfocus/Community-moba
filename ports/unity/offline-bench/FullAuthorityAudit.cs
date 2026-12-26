using System.Numerics;
using Rubezh.Simulation;

// Two independent deterministic QA input clients; other eight are existing
// tactical bots. The client policy consumes only decoded team snapshots.
internal static class FullAuthorityAudit
{
    internal static void Run(OfflineSkirmish fight,ArenaRoute[] routes,int seed,int leg)
    {
        var auth=new MapMatchAuthority(fight,new[]{0,5});
        string[] tokens={auth.InviteCredential(0),auth.InviteCredential(5)};
        var peers=new Guid[2];var seq=new uint[2];var viewers=new[]{new MapSnapshotPlayback(),new MapSnapshotPlayback()};
        for(int i=0;i<2;i++)Require(auth.TryConnect(tokens[i],out peers[i]),"Initial authentication");
        int snapshots=0,reconnects=0,hiddenOmitted=0,seenHeroes=0,accepted=0,duplicate=0;
        long bytes=0;int maxBytes=0;
        while(!auth.Ended)
        {
            if(auth.Tick%3==0)
            {
                for(int team=0;team<2;team++)
                {
                    Require(auth.TrySnapshot(peers[team],out byte[] packet),"Snapshot available");
                    Require(viewers[team].Accept(packet),"Monotonic filtered snapshot");
                    var s=viewers[team].Current!;snapshots++;bytes+=packet.Length;maxBytes=Math.Max(maxBytes,packet.Length);
                    Require(s.Team==team&&s.Seat==team*5&&s.AcknowledgedSequence==seq[team],"Seat/tick/ack contract");
                    for(int i=0;i<fight.PlayerCount;i++)
                    {
                        var frame=fight.PlayerAt(i);
                        bool allowed=frame.Hero.Spec.Team==team||(frame.Alive?fight.CanSeeHero(team,i):fight.CanSeeCorpse(team,i));
                        var rows=s.Entities.Where(e=>e.Kind==MapEntityKind.Hero&&e.Id==i).ToArray();
                        Require(rows.Length==(allowed?1:0),"Exact serialized hero visibility");
                        if(allowed){Require(rows[0].Position==frame.Hero.Position&&rows[0].Health==frame.Health,"Visible current hero state");seenHeroes++;}
                        else hiddenOmitted++;
                    }
                    foreach(var e in s.Entities)
                        if(e.Kind==MapEntityKind.Camp||e.Kind==MapEntityKind.Turtle||
                            e.Kind==MapEntityKind.Minion&&e.Team!=team)
                            Require(fight.CanSeePoint(team,e.Position,e.Radius),"No hidden mobile neutrals or enemy waves");
                    if(auth.Tick!=0&&auth.Tick%300==0)
                    {
                        Guid prior=peers[team];
                        Require(auth.TryConnect(tokens[team],out peers[team]),"Reconnect authenticates");
                        Require(!auth.TrySnapshot(prior,out _),"Old connection revoked");
                        viewers[team].Reset();
                        Require(auth.TrySnapshot(peers[team],out var resumed)&&viewers[team].Accept(resumed)&&
                            viewers[team].Current!.AcknowledgedSequence==seq[team],"Reconnect gets complete view and sequence");
                        reconnects++;
                    }
                    var input=Control(s,routes,++seq[team]);
                    byte[] wire=MapMatchWire.EncodeInput(input);
                    Require(auth.Submit(peers[team],wire)==MapMatchAuthority.SubmitStatus.Accepted,"Accepted input");accepted++;
                    if(s.Tick%30==0)
                    {Require(auth.Submit(peers[team],wire)==MapMatchAuthority.SubmitStatus.Duplicate,"Queued duplicate rejected");duplicate++;}
                }
            }
            auth.Step();
        }
        var result=fight.FinalResult??throw new InvalidOperationException("Missing terminal result");
        for(int team=0;team<2;team++)
        {
            Require(auth.TrySnapshot(peers[team],out var final),"Final snapshot");
            var state=MapMatchWire.DecodeSnapshot(final);
            Require(state.Ended&&state.CoreDestroyed==result.CoreDestroyed&&state.Winner==(result.Winner??-1)&&
                state.FinalPlayers.Length==fight.PlayerCount&&state.FinalPlayers.Select(p=>p.Id).SequenceEqual(result.Players.Select(p=>p.Id)),
                "Terminal snapshot and final result rows");
            Require(auth.Submit(peers[team],MapMatchWire.EncodeInput(new MapInputCommand(seq[team]+1,state.Tick,Vector2.Zero,
                action:MapCommandAction.Retribution)))==MapMatchAuthority.SubmitStatus.Ended,"No post-match reward requests");
        }
        string before=fight.ReplayDigest();auth.Step();auth.Step();
        Require(before==fight.ReplayDigest(),"Terminal simulation and economy frozen");
        Console.WriteLine($"NET_QA_FULL seed={seed} leg={leg} ticks={auth.Tick} core={result.CoreDestroyed} winner={result.Winner} snapshots={snapshots} hidden={hiddenOmitted} visible={seenHeroes} reconnects={reconnects} accepted={accepted} duplicate={duplicate} meanBytes={bytes/(double)snapshots:F0} peakBytes={maxBytes}");
    }
    // A client does not inspect server state, path hints or unseen camps.
    private static MapInputCommand Control(MapSnapshot s,ArenaRoute[] routes,uint seq)
    {
        var actor=s.Entities.Single(e=>e.Kind==MapEntityKind.Hero&&e.Id==s.Seat);
        if(actor.Health<=0)return new MapInputCommand(seq,s.Tick,Vector2.Zero);
        if(actor.Health<actor.MaxHealth*.45f)return new MapInputCommand(seq,s.Tick,Vector2.Zero,recall:true);
        var target=s.Entities.Where(e=>e.Team==1-s.Team&&e.Health>0&&e.Kind is MapEntityKind.Hero or MapEntityKind.Minion)
            .OrderBy(e=>Vector2.DistanceSquared(actor.Position,e.Position)).FirstOrDefault();
        var route=routes[1];var aim=target.Id!=0||target.Kind==MapEntityKind.Hero?target.Position-actor.Position:route.Forward(s.Team,actor.Position)-actor.Position;
        float range=aim.Length();if(range>1)aim/=range;
        bool attack=target.Kind!=0&&range<3.2f;
        byte skill=0;
        if(target.Kind!=0&&range<6f)
            for(byte slot=1;slot<=3;slot++)if(s.SkillCooldowns[slot-1]==0){skill=slot;break;}
        var move=attack?Vector2.Zero:aim;
        return new MapInputCommand(seq,s.Tick,move,attack,skill,skill>0?aim:(Vector2?)null);
    }
    private static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("NET QA: "+message);}
}

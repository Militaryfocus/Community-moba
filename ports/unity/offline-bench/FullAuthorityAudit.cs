using System.Numerics;
using Rubezh.Simulation;

// Two independent deterministic QA input clients; other eight are existing
// tactical bots. The client policy consumes only decoded team snapshots.
internal static class FullAuthorityAudit
{
    internal static void Run(OfflineSkirmish fight,ArenaRoute[] routes,int seed,int leg)
    {
        // MatchMotion sorts by hero identifier. Picker identifiers interleave
        // the two teams, so seats 0 and 5 can be on the very same side.
        int[] seats=Enumerable.Range(0,2).Select(t=>Enumerable.Range(0,fight.PlayerCount)
            .First(i=>fight.PlayerAt(i).Hero.Spec.Team==t)).ToArray();
        var auth=new MapMatchAuthority(fight,seats);
        string[] tokens=seats.Select(auth.InviteCredential).ToArray();
        bool buyItems=Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_SHOP")=="1";
        int maxOwned=0,reforged=0;
        var wallet=fight.Economy??throw new InvalidOperationException("Network QA requires economy.");
        void CheckWallet(MapSnapshot view,int seat)
        {
            Require(view.Gold==wallet.Gold(seat)&&view.Items.Length==wallet.SlotCount,"Seat gold and capacity");
            for(int j=0;j<view.Items.Length;j++)
                Require(view.Items[j]==wallet.EquipmentAt(seat,j),"Equipped item and rank");
            maxOwned=Math.Max(maxOwned,view.Items.Count(id=>id>0));
            if(view.Items.Any(MatchEconomy.Upgraded))reforged|=1<<view.Team;
        }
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
                    Require(s.Team==team&&s.Seat==seats[team]&&s.Tick==auth.Tick&&s.AcknowledgedSequence==seq[team],"Seat/tick/ack contract");
                    CheckWallet(s,seats[team]);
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
                        CheckWallet(viewers[team].Current!,seats[team]);
                        reconnects++;
                    }
                    var input=Control(s,routes,++seq[team]);
                    if(buyItems&&s.CanShop)
                    {
                        // Only the public catalog, gold and own items are used.
                        int wanted=0;
                        if(wallet.CanReforge&&s.Items.Count(id=>id>0)>=3&&!s.Items.Any(MatchEconomy.Upgraded))
                        {
                            var baseItem=wallet.Items.First(it=>it.id==s.Items[0]);
                            if(s.Gold>=baseItem.reforge_cost)wanted=MatchEconomy.ReforgeId(baseItem.id);
                        }
                        else if(s.Items.Contains(0))
                            wanted=wallet.Items.Where(it=>it.price<=s.Gold&&!s.Items.Any(id=>MatchEconomy.BaseId(id)==it.id))
                                .OrderBy(it=>it.price).Select(it=>it.id).FirstOrDefault();
                        if(wanted>0)input=new MapInputCommand(seq[team],s.Tick,Vector2.Zero,action:MapCommandAction.Buy,arg:wanted);
                    }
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
            CheckWallet(state,seats[team]);
            Require(state.Ended&&state.CoreDestroyed==result.CoreDestroyed&&state.Winner==(result.Winner??-1)&&
                state.FinalPlayers.Length==fight.PlayerCount&&state.FinalPlayers.Select(p=>p.Id).SequenceEqual(result.Players.Select(p=>p.Id)),
                "Terminal snapshot and final result rows");
            Require(auth.Submit(peers[team],MapMatchWire.EncodeInput(new MapInputCommand(seq[team]+1,state.Tick,Vector2.Zero,
                action:MapCommandAction.BattleSpell)))==MapMatchAuthority.SubmitStatus.Ended,"No post-match reward requests");
        }
        string before=fight.ReplayDigest();auth.Step();auth.Step();
        Require(before==fight.ReplayDigest(),"Terminal simulation and economy frozen");
        if(buyItems)
        {
            Require(maxOwned>0,"No purchases exercised");
            Console.Error.WriteLine($"NET_QA_SHOP seed={seed} leg={leg} slots={wallet.SlotCount} max_owned={maxOwned} reforge_teams={reforged}");
        }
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
            for(byte slot=1;slot<=3;slot++)if(s.SkillUnlocked(slot)&&s.CanFund(slot)&&s.SkillCooldowns[slot-1]==0){skill=slot;break;}
        var move=attack?Vector2.Zero:aim;
        return new MapInputCommand(seq,s.Tick,move,attack,skill,skill>0?aim:(Vector2?)null);
    }
    private static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("NET QA: "+message);}
}

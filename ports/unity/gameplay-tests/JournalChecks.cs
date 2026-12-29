using System.Text.Json;

namespace Rubezh.Simulation;

// BAL-07. Runs only in the headless project. Never add a transport or file writer to the real client.
public sealed partial class OfflineSkirmish
{
    internal static void JournalChecks(string? export)
    {
        if(export==null)OpeningChecks();
        foreach(bool blocked in new[]{true,false})
        {
            int pick=Array.IndexOf(ArenaFixture.Order,"iskra");
            int[] roster=ArenaRoles.DraftMatch(ArenaFixture.Classes,Enumerable.Range(0,12).ToArray(),51000,pick,2);
            var game=new ArenaFixture(pick,0,false,roster,51000,spectate:false).Match;
            int seat=game.humanIndex;
            if(blocked)
            {
                game.Economy!.GrantGold(seat,MatchEconomy.GoldReward.Hero,5);
                game.rosterKits[seat].Ready[0]=100;
            }
            var authority=new MapMatchAuthority(game,new[]{seat});
            var decisions=new List<MapMatchAuthority.Decision>();
            authority.Decided+=decisions.Add;
            var input=new MapInputCommand(1,0,default,skill:1,aim:System.Numerics.Vector2.UnitY,action:MapCommandAction.Buy,arg:1);
            if(!authority.TryConnect(authority.InviteCredential(seat),out var connection)||
                authority.Submit(connection,MapMatchWire.EncodeInput(input))!=MapMatchAuthority.SubmitStatus.Accepted)
                throw new Exception("Mixed action admission");
            authority.Step();
            var d=decisions.Single();
            if(d.Result!=MapMatchAuthority.Resolution.Partial||d.ActionApplied!=blocked||d.SkillApplied==blocked||
                !d.SkillApplied.HasValue||d.RecallApplied.HasValue||game.Economy!.OwnedCount(seat)!=(blocked?1:0))
                throw new Exception($"NET-04 partial action {blocked} {d.Result} {d.ActionApplied}/{d.SkillApplied}");
        }
        const string key="control-51000-0";
        var lineup=Matrix.Seats(0,false);
        var match=new ArenaFixture(lineup[2],0,false,lineup,51000,spectate:false).Match;
        var entries=new List<TraceRow>();
        var victim=match.humanIndex;
        var source=Enumerable.Range(0,10).First(i=>match.PlayerAt(i).Hero.Spec.Team==1);
        var before=match.hp[victim];
        match.Resolution+=entries.Add;
        match.rosterKits[victim].Taunter=source;
        match.rosterKits[victim].Taunted=20;
        if(!match.VisualStatus(victim).HasFlag(KitVisualStatus.Taunt)||match.LocalControlTicks()!=20)
            throw new Exception("Taunt setup");
        var health=match.hp[source];match.hp[source]=0;
        if(match.VisualStatus(victim).HasFlag(KitVisualStatus.Taunt)||match.LocalControlTicks()!=0||match.VisibleControlTicks(victim)!=0)
            throw new Exception("Dead taunter blocked input");
        match.hp[source]=health;match.rosterKits[victim].Taunted=0;
        match.invisibleThrough[source]=60;
        match.forcedRevealThrough[victim]=60;
        if(match.CanSeeHero(0,source)||!match.CanSeeHero(1,victim))throw new Exception("Trace fixture visibility");
        match.Damage(victim,8,1,source:source,pure:true);
        match.Damage(victim,before+1000,1,source:source,pure:true);
        match.Resolution-=entries.Add;
        int n=entries.Count;
        match.Advance(default,false);
        if(n!=entries.Count||entries.Count(e=>e.Kind==ResolveKind.Lethal)!=1)
            throw new Exception("Trace disabled/terminal");
        var serialized=entries.Select(e=>JsonSerializer.Serialize(new{match=key,version=TraceRow.Version,e.Tick,
            e.Ordinal,e.Order,phase=e.Phase.ToString(),action=e.Kind.ToString(),e.Source,e.Target,e.Value,e.Mask,e.VictimMask})).ToArray();
        // Renumber after projecting so even a gap in the private event sequence cannot disclose an actor.
        string[] View(int team)
        {
            var rows=new List<string>();
            foreach(var e in entries)
            {
                if(e.Kind is not (ResolveKind.Hit or ResolveKind.Lethal)||(e.VictimMask&(1<<team))==0)continue;
                int? actor=(e.Mask&(1<<team))!=0?e.Source:null;
                rows.Add(JsonSerializer.Serialize(new{match=key,version=TraceRow.Version,e.Tick,sequence=rows.Count,
                    action=e.Kind.ToString(),source=actor,e.Target,e.Value}));
            }
            return rows.ToArray();
        }
        var a=View(0);var b=View(1);
        foreach(var data in new[]{serialized,a,b})
        {
            int lethal=0;double sum=0;
            foreach(string row in data)
            {
                using var doc=JsonDocument.Parse(row);
                var r=doc.RootElement;
                if(r.GetProperty("Target").GetInt32()!=victim)throw new Exception("Trace target");
                if(r.GetProperty("action").GetString()=="Lethal")lethal++;
                else sum+=r.GetProperty("Value").GetSingle();
                if(data==serialized)continue;
                if(r.TryGetProperty("Mask",out _)||r.TryGetProperty("Order",out _)||r.TryGetProperty("Ordinal",out _)
                    ||(data==a?r.GetProperty("source").ValueKind!=JsonValueKind.Null:r.GetProperty("source").GetInt32()!=source))
                    throw new Exception("Trace disclosure");
            }
            if(lethal!=1||Math.Abs(sum-before)>.001)throw new Exception("Trace aggregation");
        }
        if(export==null)return;
        if(Directory.Exists(export))throw new IOException("Use a new report directory");
        Directory.CreateDirectory(export);
        File.WriteAllLines(Path.Combine(export,"host.jsonl"),serialized);
        File.WriteAllLines(Path.Combine(export,"team0.jsonl"),a);
        File.WriteAllLines(Path.Combine(export,"team1.jsonl"),b);
    }
}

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
            var f=RiverChecks.Fixture();var sim=f.Match;
            Console.WriteLine("Candidate "+sim.FindWatchPair(RiverChecks.Rules(true),f.Routes));
            if(!sim.ConfigureWatch(RiverChecks.Rules(true),f.Routes))throw new Exception("RIV geometry");
        }
    }
}

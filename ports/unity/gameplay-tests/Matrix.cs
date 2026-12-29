using System.Numerics;
using System.Text.Json;
using System.Globalization;
using Rubezh.Simulation;

// BAL-01: every quartet shares one seed and a pair of lineups. No outcome-dependent retries.
internal static class Matrix
{
    static readonly string[][] Draft = {
        new[]{"strizh","veya"},new[]{"iskra","asteria","omela"},new[]{"mgla","klin"},
        new[]{"gorn","lada"},new[]{"granit","ratibor","tikhon"}
    };
    public static int[] Seats(int row, bool swap, bool distinct=false)
    {
        int[] a={row/3%2,row%3,row/2%2,row%2,row/4%3};
        int[] b={a[0]^1,(a[1]+1+row%2)%3,a[2]^1,a[3]^1,(a[4]+1+row/2%2)%3};
        // The old controlled role and river series are versioned by this
        // fixed order. The main matrix requires 12 distinct unordered pairs.
        if(distinct && row is 8 or 9)(a[0],b[0])=(b[0],a[0]);
        var teams=swap?b.Concat(a):a.Concat(b);
        return teams.Select((pick,index)=>Array.IndexOf(ArenaFixture.Order,Draft[index%5][pick])).ToArray();
    }
    static string Run(int id)
    {
        int row=id/4%12, seed=51000+id/48;
        bool swap=(id&1)!=0, inverse=(id&2)!=0;
        var seats=Seats(row,swap,distinct:true);
        var fixture=new ArenaFixture(seats[2],0,false,seats,seed,inverse);
        var sim=fixture.Match;
        var lanes=sim.Lanes!;
        int first=-1,objective=-1;
        var destroyed=new List<object>();
        // BuildingDestroyed fires before StructureDamaged for a lethal hit.
        // Keep the latter until the end of the tick, including simultaneous losses.
        var contacts=new List<(uint tick,int tower,int hero,int creep,float hp,float shield)>();
        lanes.StructureDamaged+=hit=>{
            if(first>=0&&hit.Tick>first)return;
            int actor=hit.HeroIndex<0?-1:sim.PlayerAt(hit.HeroIndex).Hero.Spec.Id;
            contacts.Add((hit.Tick,hit.Index,actor,hit.CreepId,hit.Hp,hit.Shield));
        };
        lanes.Objectives.BuildingDestroyed+=idx=>{
            var b=lanes.Objectives.BuildingAt(idx);
            if(!b.IsCore && first<0) first=(int)sim.TickIndex;
            var wave=lanes.Creeps.Where(c=>c.Route==b.Route&&c.Team!=b.Team&&c.Health>0&&Vector2.DistanceSquared(c.Position,b.Position)<=100)
                .Select(c=>new{c.Id,c.Kind}).ToArray();
            var nearby=Enumerable.Range(0,10).Where(i=>sim.PlayerAt(i).Alive&&Vector2.DistanceSquared(sim.PlayerAt(i).Hero.Position,b.Position)<=100)
                .Select(i=>sim.PlayerAt(i).Hero.Spec.Id).ToArray();
            destroyed.Add(new{tick=sim.TickIndex,idx,route=b.Route,tier=b.Tier,defender=b.Team,core=b.IsCore,wave,nearby});
        };
        while(!sim.Ended)
        {
            sim.Advance(Vector2.Zero,false);
            if(objective<0&&fixture.Jungle.SpiritKills(0)+fixture.Jungle.SpiritKills(1)>0)objective=(int)sim.TickIndex;
        }
        var result=sim.FinalResult??throw new InvalidOperationException("No result");
        var contributors=contacts.GroupBy(h=>(h.tower,h.hero,h.creep)).Select(group=>new{
            group.Key.tower,group.Key.hero,group.Key.creep,
            firstHit=group.Min(x=>x.tick),lastHit=group.Max(x=>x.tick),
            hp=group.Sum(x=>x.hp),shield=group.Sum(x=>x.shield)
        }).ToArray();
        return JsonSerializer.Serialize(new{
            id,row=row+1,seed,swap,inverse,objective,
            positions=Enumerable.Range(0,10).Select(i=>new{seat=i,sim.PlayerAt(i).Hero.Spec.Id,sim.PlayerAt(i).Hero.Spec.Team,
                role=sim.PositionRole(i).ToString(),audit=sim.CombatAuditAt(i)}), roster=seats.Select(s=>ArenaFixture.Order[s]),
            tick=sim.TickIndex,winner=sim.WinningTeam,core=sim.CoreDestroyed,first,destroyed,contributors,
            players=result.Players.Select(p=>new{p.Id,p.Team,p.Gold,p.Level,p.Kills,p.Deaths,p.Assists,p.Damage}),
            gold=result.GoldHistory.Select(g=>new[]{(long)g.Tick,g.Blue,g.Red})
        },new JsonSerializerOptions{IncludeFields=true});
    }
    internal static void Execute(string[] args)
    {
        int count=int.Parse(args[1],CultureInfo.InvariantCulture),workers=int.Parse(args[2],CultureInfo.InvariantCulture);
        if(count<1||count>960||workers<1)throw new ArgumentOutOfRangeException();
        using var output=new StreamWriter(new FileStream(args[3],FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        output.AutoFlush=true;
        Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=workers},id=>{
            string row=Run(id);
            lock(output)output.WriteLine(row);
        });
    }
}

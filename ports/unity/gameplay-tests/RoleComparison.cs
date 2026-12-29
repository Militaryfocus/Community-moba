using System.Numerics;
using System.Text.Json;
using System.Globalization;
using Rubezh.Simulation;

// BAL-05. One counterfactual changes a single hero, with fixed opponents,
// spawn side, position, initiative, map, seed and all nine other seats.
internal static class RoleComparison
{
    private static readonly JsonSerializerOptions Fields=new(){IncludeFields=true};
    private static readonly string[] Order=ArenaFixture.Order;
    private static readonly string[] Classes=Order.Select(key=>
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,"balance","hero_"+key+".json"))).GetProperty("role").GetString()!).ToArray();
    private sealed record Pair(string Name,ArenaRole Role,int A,int B,int Seat,int[] Choices);
    private static IEnumerable<Pair> Pairs()
    {
        int[] row=Matrix.Seats(0,false);
        for(int slot=0;slot<5;slot++)
        {
            ArenaRole role=ArenaRoles.ForClass(Classes[row[slot]]);
            int[] heroes=Enumerable.Range(0,Order.Length).Where(i=>ArenaRoles.ForClass(Classes[i])==role).ToArray();
            for(int i=0;i<heroes.Length;i++)for(int j=i+1;j<heroes.Length;j++)
            {
                int a=heroes[i],b=heroes[j];
                yield return new Pair(Order[a]+"/"+Order[b],role,a,b,slot,heroes);
            }
        }
    }

    private static int[] Seats(Pair pair,int sample,int side,int variant)
    {
        int[] lineup=Matrix.Seats(sample%12,side==1);
        int opponent=pair.Seat+5*(1-side);
        // Two legal choices make a mirror unavoidable in one of the variants.
        // Balance which variant has the mirror, never change the opponent inside a pair.
        lineup[opponent]=pair.Choices.Length==2?(sample%2==0?pair.A:pair.B):
            pair.Choices.First(id=>id!=pair.A&&id!=pair.B);
        lineup[pair.Seat+side*5]=variant==0?pair.A:pair.B;
        return lineup;
    }
    private static void Check(bool test,string message)
    {
        if(!test)throw new InvalidOperationException(message);
    }

    private static string Run(Pair pair,int sample,int side,int variant,uint until=uint.MaxValue,
        Action<string>? review=null)
    {
        int[] slots=Seats(pair,sample,side,variant);
        int seed=61000+sample;
        var fixture=new ArenaFixture(slots[2],0,false,slots,seed);
        var sim=fixture.Match;
        int target=variant==0?pair.A:pair.B;
        int me=Enumerable.Range(0,sim.PlayerCount).Single(i=>sim.PlayerAt(i).Hero.Spec.Team==side&&sim.PositionRole(i)==pair.Role);
        Check(sim.BuildHero(me)==Order[target]&&sim.BotScrimmage,"Wrong subject or mode");
        var guardian=sim.Guardian!;
        var economy=sim.Economy!;
        var jungle=fixture.Jungle;
        var rules=sim.TrialRules;
        int live=0,zone=0,income=0,chances=0,captures=0,retreats=0,escaped=0;
        bool disengaging=false;
        var peaks=new Dictionary<string,(double Amount,object Frame)>();
        int id=sim.PlayerAt(me).Hero.Spec.Id;
        bool Near(Vector2 a,Vector2 b,float radius)=>Vector2.DistanceSquared(a,b)<=radius*radius;
        bool InZone(Vector2 p)
        {
            if(sim.RoleAtFountain(me))return false;
            if(pair.Role==ArenaRole.Roam)
            {
                for(int i=0;i<sim.PlayerCount;i++)
                {
                    if(i==me)continue;
                    var ally=sim.PlayerAt(i);
                    if(ally.Alive&&ally.Hero.Spec.Team==side&&!sim.RoleAtFountain(i)&&
                        Near(p,ally.Hero.Position,rules.lane_join_dist))return true;
                }
                return false;
            }
            if(pair.Role!=ArenaRole.Jungle)
                return fixture.Routes[ArenaRoles.Route(pair.Role)].DistanceTo(p)<=rules.lane_join_dist;
            if(jungle.Spirit is {Alive:true} river&&Near(p,river.Position,rules.team_focus_radius)||
                guardian.Alive&&Near(p,guardian.Position,rules.team_focus_radius))return true;
            for(int n=0;n<jungle.CampSiteCount;n++)
                if(Near(p,jungle.CampSitePosition(n),rules.lane_join_dist))return true;
            return false;
        }
        while(!sim.Ended&&sim.TickIndex<until)
        {
            var before=sim.PlayerAt(me);
            bool inside=before.Alive&&InZone(before.Hero.Position);
            var prior=sim.CombatAuditAt(me);
            int balance=economy.TotalGold(me),kills=jungle.SpiritKills(side);
            var pit=jungle.Spirit?.Position;
            uint respawn=guardian.NextSpawn;
            sim.Advance(Vector2.Zero,false);
            var now=sim.PlayerAt(me);
            var after=sim.CombatAuditAt(me);
            var intent=sim.Intent(me);
            bool fighting=sim.RecentAlliedHeroCombat(side,me);
            int gained=economy.TotalGold(me)-balance;
            if(before.Alive){live++;income+=gained;if(inside)zone++;}
            bool river=jungle.SpiritKills(side)>kills;
            bool boss=guardian.NextSpawn!=respawn&&!guardian.Alive&&guardian.PhaseStart==sim.TickIndex&&guardian.LastWinningTeam==side;
            bool present=false;
            if(boss||river)
            {
                chances++;
                Vector2 objective=boss?guardian.Position:pit??jungle.Spirit!.Position;
                present=now.Alive&&Near(now.Hero.Position,objective,rules.team_focus_radius);
                if(present)captures++;
            }
            if(!disengaging&&fighting&&intent==OfflineSkirmish.BotIntent.Retreat)
            {retreats++;disengaging=true;}
            bool exit=disengaging&&now.Alive&&!fighting;
            if(exit)escaped++;
            if(!now.Alive||!fighting)disengaging=false;
            // Keep the first largest measured event per metric, with a precise tick
            // to replay. Sampling never changes the bot, RNG or simulation order.
            object? frame=null;
            object Frame()=>frame??=new
            {
                tick=sim.TickIndex,id,position=now.Hero.Position,hp=now.Health,hpBefore=before.Health,
                intent=intent.ToString(),inside,fighting,gained,river,boss,present,exit,
                control=after.ControlExtensionTicks-prior.ControlExtensionTicks,
                pressure=after.BuildingDamage-prior.BuildingDamage,
                prevented=after.GuardPrevented+after.ShieldAbsorbed-prior.GuardPrevented-prior.ShieldAbsorbed,
                saves=after.LifeSavingShields-prior.LifeSavingShields,
                timely=after.TimelyShields-prior.TimelyShields,
                heal=after.HealAlly-prior.HealAlly,neutral=after.NeutralDamage-prior.NeutralDamage
            };
            void Peak(string name,double value)
            {
                if(value>0&&(!peaks.TryGetValue(name,out var old)||old.Amount<value))
                    peaks[name]=(value,Frame());
            }
            Peak("zone",inside?1:0);
            Peak("income",before.Alive?gained:0);
            Peak("objectives",present?1:0);
            Peak("pressure",after.BuildingDamage-prior.BuildingDamage);
            Peak("prevented",after.GuardPrevented+after.ShieldAbsorbed-prior.GuardPrevented-prior.ShieldAbsorbed);
            Peak("control",after.ControlExtensionTicks-prior.ControlExtensionTicks);
            Peak("exits",exit?1:0);
            Peak("saves",after.LifeSavingShields-prior.LifeSavingShields);
            Peak("timely",after.TimelyShields-prior.TimelyShields);
            Peak("heal",after.HealAlly-prior.HealAlly);
            Peak("neutral",after.NeutralDamage-prior.NeutralDamage);
            if(review!=null&&sim.TickIndex+180>=until)
                review(JsonSerializer.Serialize(new{frame=Frame(),audit=after,heroes=Enumerable.Range(0,10).Select(i=>
                {
                    var p=sim.PlayerAt(i);
                    return new {p.Hero.Spec.Id,p.Hero.Spec.Team,p.Hero.Position,p.Health,p.Shield,hero=sim.BuildHero(i),intent=sim.Intent(i).ToString()};
                })},Fields));
        }
        Check(until!=uint.MaxValue||sim.Ended,"Truncated match");
        return JsonSerializer.Serialize(new
        {
            pair=pair.Name,role=pair.Role.ToString(),classes=new[]{Classes[pair.A],Classes[pair.B]},
            sample,series=sample/30+1,seed,row=sample%12+1,side,variant,slot=pair.Seat+5*side,id,
            hero=Order[target],opponent=Order[slots[pair.Seat+5*(1-side)]],roster=slots.Select(i=>Order[i]),
            tick=sim.TickIndex,complete=sim.Ended,winner=sim.WinningTeam,live,zone,income,chances,captures,retreats,escaped,
            audit=sim.CombatAuditAt(me),peaks=peaks.ToDictionary(p=>p.Key,p=>p.Value.Frame),
            laneRadius=rules.lane_join_dist,pitRadius=rules.team_focus_radius
        },Fields);
    }

    private static void Validate()
    {
        int total=0;
        foreach(var p in Pairs())
        {
            for(int sample=0;sample<60;sample++)for(int side=0;side<2;side++)
            {
                var a=Seats(p,sample,side,0);var b=Seats(p,sample,side,1);
                Check(a.Zip(b).Count(x=>x.First!=x.Second)==1&&a[p.Seat+side*5]==p.A&&b[p.Seat+side*5]==p.B,"one replacement");
                foreach(var team in new[]{a,b})
                {
                    int[] mirror=Seats(p,sample,1-side,team==a?0:1);
                    Check(team.Take(5).SequenceEqual(mirror.Skip(5))&&team.Skip(5).SequenceEqual(mirror.Take(5)),"same opponents");
                    Check(team.Take(5).Distinct().Count()==5&&team.Skip(5).Distinct().Count()==5,"duplicate");
                }
            }
            for(int side=0;side<2;side++)for(int variant=0;variant<2;variant++)
            {
                var row=JsonSerializer.Deserialize<JsonElement>(Run(p,0,side,variant,30));
                Check(row.GetProperty("live").GetInt32()==30&&!row.GetProperty("complete").GetBoolean()&&
                    row.GetProperty("audit").TryGetProperty("LifeSavingShields",out _),"telemetry");
            }
            total++;
        }
        Console.WriteLine($"BAL-05 OK {total} pairs x 60 seeds x 2 sides, 4 short 30-tick checks per pair. No completed series.");
    }
    internal static void Execute(string[] args)
    {
        if(args is ["roles-check"]){Validate();return;}
        const string usage="roles <all|heroA/heroB> <seeds:1..60> <workers> <new.jsonl> or roles-review <pair> <sample:0..59> <side> <variant> <tick> <new.jsonl>";
        if(args is not (["roles",_,_,_,_] or ["roles-review",_,_,_,_,_,_]))throw new ArgumentException(usage);
        var pairs=Pairs().Where(p=>args[1]=="all"||p.Name==args[1]||Order[p.B]+"/"+Order[p.A]==args[1]).ToArray();
        int Read(int n,int low,int high)
        {
            int value=int.Parse(args[n],CultureInfo.InvariantCulture);
            if(value<low||value>high)throw new ArgumentOutOfRangeException(usage);
            return value;
        }
        if(pairs.Length==0)throw new ArgumentException(usage);
        int count=Read(2,args[0]=="roles"?1:0,args[0]=="roles"?60:59);
        int workers=Read(3,args[0]=="roles"?1:0,args[0]=="roles"?Environment.ProcessorCount*4:1);
        if(args[0]=="roles-review")
        {
            if(pairs.Length!=1)throw new ArgumentException(usage);
            int variant=Read(4,0,1);uint tick=(uint)Read(5,1,1800*30);
            using var log=new StreamWriter(new FileStream(args[6],FileMode.CreateNew,FileAccess.Write));
            Run(pairs[0],count,workers,variant,tick+90,log.WriteLine);
            return;
        }
        using var output=new StreamWriter(new FileStream(args[4],FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        output.AutoFlush=true;
        Parallel.For(0,count*pairs.Length*4,new ParallelOptions{MaxDegreeOfParallelism=workers},index=>
        {
            string row=Run(pairs[index/4%pairs.Length],index/4/pairs.Length,index/2%2,index%2);
            lock(output)output.WriteLine(row);
        });
    }
}
namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal bool RoleAtFountain(int seat)=>AtFountain(seat);
    }
}

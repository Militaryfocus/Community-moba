using System.Numerics;
using System.Text.Json;

namespace Rubezh.Simulation;

// Use the actual roster, map and training seed. The test owns a fresh simulation
// on every attempt. No fixture state or learned command survives a retry.
internal sealed class ArenaFixture
{
    internal const int Seed=6731;
    internal readonly OfflineSkirmish Match;
    internal readonly MatchMotion World;
    internal readonly NeutralObjectives Jungle;
    internal readonly ArenaRoute[] Routes;
    internal readonly int[] Roster;
    internal readonly string Name;
    private static readonly JsonSerializerOptions Fields=new(){IncludeFields=true};
    private static JsonElement Json(string name)=>JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"balance",name+".json")));
    private static T Read<T>(string name)=>Json(name).Deserialize<T>(Fields)!;
    private static Vector2 Point(JsonElement p)=>new(p[0].GetSingle(),p[1].GetSingle());
    private static readonly JsonElement Map=Json("arena_three_lane");
    private static readonly JsonElement Progress=Json("progression");
    internal static readonly string[] Order=Read<string[]>("heroes", "order");
    private static T Read<T>(string name,string key)=>Json(name).GetProperty(key).Deserialize<T>(Fields)!;
    private static readonly JsonElement[] Kits=Order.Select(id=>Json("hero_"+id)).ToArray();
    private static readonly string[] Classes=Kits.Select(x=>x.GetProperty("role").GetString()!).ToArray();
    private static readonly int[] Seats={130,131,1,132,133,134,135,2,136,137};
    private static float Number(string key)=>Map.GetProperty(key).GetSingle();

    internal ArenaFixture(int selected,int side,bool practice=true)
    {
        Name=Order[selected];
        Roster=ArenaRoles.DraftMatch(Classes,Enumerable.Range(0,Order.Length).ToArray(),Seed,selected,2);
        var roles=new Dictionary<int,string>();
        var players=new List<MatchMotion.HeroSpec>();
        var basics=new Dictionary<int,OfflineSkirmish.BasicAttack>();
        var kits=new Dictionary<int,OfflineSkirmish.KitSpec>();
        for(int seat=0;seat<Seats.Length;seat++)
        {
            int id=Seats[seat],pick=Roster[seat];
            var entry=Kits[pick];
            float At(string key)=>entry.GetProperty(key).GetSingle();
            roles[id]=Classes[pick];
            kits[id]=entry.Deserialize<OfflineSkirmish.KitSpec>(Fields)!;
            players.Add(new MatchMotion.HeroSpec(id,(seat/5)^side,seat%5-2,At("hp_max"),At("move_speed"),At("body_radius")));
            basics[id]=new OfflineSkirmish.BasicAttack(At("attack_range"),At("attack_damage"),At("attack_cooldown"));
        }
        var bodies=new List<MapMotion.Circle>();
        void Body(JsonElement data)=>bodies.Add(new MapMotion.Circle(Point(data.GetProperty("pos")),data.GetProperty("radius").GetSingle(),
            data.TryGetProperty("rules",out var rules)?rules.Deserialize<MapMotion.ObstacleRules>(Fields):null));
        var buildings=new List<LaneObjectives.Building>();
        var radii=new List<float>();
        var tower=Read<LaneCombat.DefenseData>("tower");
        var core=Read<LaneCombat.DefenseData>("core");
        foreach(var t in Map.GetProperty("towers").EnumerateArray())
        {
            buildings.Add(new LaneObjectives.Building(t.GetProperty("team").GetInt32(),Point(t.GetProperty("pos")),
                tower.hp_max,false,t.GetProperty("inner").GetBoolean(),t.GetProperty("route").GetInt32(),t.GetProperty("tier").GetInt32()));
            radii.Add(t.GetProperty("radius").GetSingle());
            Body(t);
        }
        Body(Map.GetProperty("strazh"));
        foreach(var o in Map.GetProperty("obstacles").EnumerateArray())Body(o);
        for(int team=0;team<2;team++)
        {
            var position=new Vector2(Number("core_x"),Number("core_z"))*(team==0?-1:1);
            buildings.Add(new LaneObjectives.Building(team,position,core.hp_max,true,false));
            radii.Add(Number("core_radius"));
            bodies.Add(new MapMotion.Circle(position,Number("core_radius"),
                Map.GetProperty("core_obstacle_rules").Deserialize<MapMotion.ObstacleRules>(Fields)));
        }
        Routes=Map.GetProperty("routes").Deserialize<ArenaRoute[]>(Fields)!;
        var creeps=Read<LaneCombat.CreepData>("creep");
        if(practice)creeps.enabled=false;
        var lanes=new LaneCombat(buildings,radii,creeps,tower,core,Number("core_z"),Routes);
        World=new MatchMotion(players,bodies,new Vector2(Number("half_width"),Number("half_length")),
            Number("move_margin"),Number("hero_spawn_z"),Number("hero_spawn_spacing"),Number("hero_spawn_x"));

        var camps=Map.GetProperty("side_camps");
        var sites=camps.GetProperty("sites").EnumerateArray().Select(p=>NeutralObjectives.CampSite.FromReward(
            Point(p.GetProperty("center")),p.GetProperty("members").EnumerateArray().Select(Point).ToArray(),
            p.GetProperty("reward").GetString()!)).ToArray();
        Jungle=new NeutralObjectives(Read<NeutralObjectives.RiverData>("river_spirit"),
            Map.GetProperty("spirit_sites").EnumerateArray().Select(Point).ToArray(),
            camps.Deserialize<NeutralObjectives.CampData>(Fields)!,sites,Seed,Progress.GetProperty("xp_camp").GetSingle());
        Match=new OfflineSkirmish(World,1,basics,Progress.GetProperty("respawn_base_sec").GetSingle(),
            Progress.GetProperty("respawn_per_minute_sec").GetSingle(),Progress.GetProperty("respawn_max_sec").GetSingle(),
            Number(practice?"max_practice_sec":"max_match_sec"),kits:kits,lanes:lanes,neutrals:Jungle);
        var economy=new MatchEconomy.Config(Read<MatchEconomy.EconomyRules>("economy"),
            Progress.Deserialize<MatchEconomy.ProgressionRules>(Fields)!,Read<MatchEconomy.ItemRules>("items"));
        Match.ConfigureEconomy(economy,roles,Number("core_z"),Number("fountain_radius"),
            Read<SkillUpgradeState.Rules>("upgrades"),Seed,Number("core_x"));
        Match.ConfigureMapRoles(Number("role_opening_sec"),Number("roam_mid_sec"),Number("roam_follow_dist"),default);
        Match.ConfigureTally(Number("kill_credit_sec"),Number("assist_sec"));
        Match.ConfigureBrush(Map.GetProperty("brushes").EnumerateArray().Select(b=>new OfflineSkirmish.Brush(
            Point(b.GetProperty("pos")),Point(b.GetProperty("radii")),b.GetProperty("group").GetInt32())).ToArray(),
            Number("brush_reveal_sec"),Number("hero_sight_radius"),Number("creep_sight_radius"),Number("brush_transition_sec"));
        Match.ConfigureBotTactics(Read<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true,firstWaveOpening:true);
        if(kits[1].id!=Name||Match.LocalTeam!=side)throw new Exception("Invalid player seat");
    }
}

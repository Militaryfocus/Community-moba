using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

if (args.Length is < 3 or > 4 ||
    !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1 || count > 108 ||
    (args.Length == 4 && (!int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ||
    parsed > int.MaxValue - 108 * 37)))
    throw new ArgumentException("Expected: <data/balance path> <match count 1..108> <adapted upgrades.json> [base seed]");
int baseSeed = args.Length == 4 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 100;
var json = new JsonSerializerOptions { IncludeFields = true };
string FileBody(string f) => File.ReadAllText(Path.Combine(args[0], f + ".json"));
T Data<T>(string file) => Read<T>(FileBody(file));
T Read<T>(string body) => JsonSerializer.Deserialize<T>(body, json) ?? throw new InvalidDataException(typeof(T).Name);
var mapPath = Environment.GetEnvironmentVariable("RUBEZH_MAP_LAYOUT");
using var mapDoc = JsonDocument.Parse(mapPath == null ? FileBody("map") : File.ReadAllText(mapPath));
using var spiritDoc = JsonDocument.Parse(FileBody("river_spirit"));
using var rosterDoc = JsonDocument.Parse(FileBody("heroes"));
using var creepDoc = JsonDocument.Parse(FileBody("creep"));
var map = mapDoc.RootElement;
var routeLayout = map.TryGetProperty("routes", out var routesValue) ? Read<ArenaRoute[]>(routesValue.GetRawText()) : null;
var spirit = spiritDoc.RootElement;
var names = rosterDoc.RootElement.GetProperty("order").EnumerateArray().Select(x => x.GetString()!).ToArray();
bool legacyRoster = Environment.GetEnvironmentVariable("RUBEZH_LEGACY_ROSTER")=="1";
if (legacyRoster) names = new[]{"iskra","granit","lada","strizh","mgla","tikhon","omela","gorn","ratibor"};
var kitByName = names.ToDictionary(n => n, n => Data<OfflineSkirmish.KitSpec>("hero_" + n));
var statByName = names.ToDictionary(n => n, n => Data<HeroData>("hero_" + n));
var bodyCfg = map.GetProperty("strazh");
var creepCfg = Data<LaneCombat.CreepData>("creep");
var towerCfg = Data<LaneCombat.DefenseData>("tower");
var coreCfg = Data<LaneCombat.DefenseData>("core");
var guardianCfg = Data<GuardianEncounter.Data>("strazh");
var progression = Data<MatchEconomy.ProgressionRules>("progression");
var econ = new MatchEconomy.Config(Data<MatchEconomy.EconomyRules>("economy"), progression,
    Data<MatchEconomy.ItemRules>("items"), Data<MatchEconomy.BountyRules>("bounty"));
var control = Data<HardControlChain.Rules>("control");
var upgrades = Read<SkillUpgradeState.Rules>(File.ReadAllText(args[2]));
var bot = Data<OfflineSkirmish.KitBotPolicy>("bot");
var tactics = Data<OfflineSkirmish.TacticsRules>("bot");
// Separate dimensions: capacity does not imply new costs or passive rules.
static bool Experiment(string key,bool fallback) => Environment.GetEnvironmentVariable(key) switch
{
    null => fallback, "1" => true, "0" => false, _ => throw new ArgumentException(key+" expects 0 or 1.")
};
if(!Experiment("RUBEZH_RANKS",true))upgrades.rank_step=0;
if(!Experiment("RUBEZH_ESCORT_XP",true))econ.Economy.roam_escort_xp_per_sec=0;
bool auditLevels=Experiment("RUBEZH_LEVEL_AUDIT",false);
if(Environment.GetEnvironmentVariable("RUBEZH_LEVEL_PROFILE")!=null)
    throw new ArgumentException("Skill gates now come from the adapted rank_levels. Unset RUBEZH_LEVEL_PROFILE.");
if(Environment.GetEnvironmentVariable("RUBEZH_SLOTS") is string capacity)
    econ.Economy.item_slots = capacity switch {"3"=>3, "4"=>4, "6"=>6, _=>throw new ArgumentException("Expected 3/4/6 slots.")};
econ.Economy.equipment_v2=Experiment("RUBEZH_GEAR",econ.Economy.equipment_v2);
econ.Economy.reforge=Experiment("RUBEZH_REFORGE",econ.Economy.reforge);
econ.Economy.adaptive_shop=Experiment("RUBEZH_ADAPT_SHOP",econ.Economy.adaptive_shop);
if((econ.Economy.reforge||econ.Economy.adaptive_shop)&&!econ.Economy.equipment_v2)
    throw new ArgumentException("Reforging and counterbuilds require RUBEZH_GEAR=1.");
if(Environment.GetEnvironmentVariable("RUBEZH_TRAITS") is string selectedTraits)
{
    if(selectedTraits!="all"&&selectedTraits!=""&&!kitByName.ContainsKey(selectedTraits))
        throw new ArgumentException("Unknown trait owner");
    econ.Economy.hero_traits=selectedTraits;
}
if(Environment.GetEnvironmentVariable("RUBEZH_WARD") is string ward)
    kitByName["tikhon"].skills[1].cooldown=ward switch {"9"=>9f,"10"=>10f,_=>throw new ArgumentException("Expected 9/10 seconds.")};
if(Environment.GetEnvironmentVariable("RUBEZH_OUTER") is string outer)
    econ.Economy.strizh_outer_fraction=outer switch {"100"=>1f,"90"=>.9f,_=>throw new ArgumentException("Expected 90/100 percent.")};
tactics.team_plans=Experiment("RUBEZH_TEAM_PLANS",tactics.team_plans);
if(Environment.GetEnvironmentVariable("RUBEZH_GOLD_GUARD")!=null)
{
    if(!tactics.team_plans)throw new ArgumentException("Gold rotation requires team plans.");
    tactics.team_guard_gold=Experiment("RUBEZH_GOLD_GUARD",tactics.team_guard_gold);
}
using var purchases=Environment.GetEnvironmentVariable("RUBEZH_SHOP_LOG") is string economyFile?new StreamWriter(economyFile):null;
purchases?.WriteLine("seed,leg,tick,team,hero,role,event,item,reason,slots,owned,earned,gold,available,base_auto,max_hp,speed_bonus,skill_cd_factor,gear,reforge,adaptive,traits,ward,guard,outer");

var riverBot = Read<NeutralObjectives.RiverBot>(spirit.GetProperty("bot").GetRawText());
bool baseline = Environment.GetEnvironmentVariable("RUBEZH_BASELINE_BOTS") == "1";
// Named profiles keep the original #93 pilot reproducible by default.
var profile = Environment.GetEnvironmentVariable("RUBEZH_BOT_PILOT") ?? "original";
(bool laneCare, bool defenseFocus, bool waveSiege, bool keepMovingBeforeRiverSpawn) style = profile switch
{
    "original" => (false, false, false, false),
    "focus" => (false, true, false, false),
    "lanes" => (true, false, false, false),
    "combined" => (true, true, false, false),
    "siege-focus" => (true, true, true, false),
    "siege" or "opening" => (true, false, true, false),
    "siege-rally" => (true, false, true, true),
    _ => throw new ArgumentException($"Unknown bot pilot profile: {profile}.")
};
bool ratiborOpening = Environment.GetEnvironmentVariable("RUBEZH_RATIBOR_OPENING") == "1";
// Each pair uses the identical seed and drafts, swapped across the two
// teams. This separates map/initiative bias from roster composition.
bool pairedRosters = Environment.GetEnvironmentVariable("RUBEZH_PAIRED_ROSTERS") == "1";
if (pairedRosters && (ratiborOpening || count % 2 != 0 || count < 2))
    throw new ArgumentException("Paired roster audit requires an even match count and no Ratibor opening fixture.");
// Counterfactual audit: only a single map position differs; all four
// remaining heroes are identical, and each seed is played on both sides.
string[]? matchup=Environment.GetEnvironmentVariable("RUBEZH_MATCHUP")?.Split(':');
ArenaRole matchupRole=default;
if(matchup!=null)
{
    if(!pairedRosters||routeLayout==null||matchup.Length!=2||matchup[0]==matchup[1]||
        !statByName.ContainsKey(matchup[0])||!statByName.ContainsKey(matchup[1]))
        throw new ArgumentException("Matchup requires paired three-lane matches and two distinct known heroes.");
    matchupRole=ArenaRoles.ForClass(statByName[matchup[0]].role);
    if(matchupRole!=ArenaRoles.ForClass(statByName[matchup[1]].role))
        throw new ArgumentException("Matchup variants must occupy the same arena role.");
}
var actualRoster = new[] { "granit", "strizh", "ratibor", "tikhon", "lada", "iskra", "gorn", "omela", "mgla", "strizh" };
bool testPicker=Environment.GetEnvironmentVariable("RUBEZH_PICKER_DRAFT")=="1";
// Legacy picker sweeps start at hero 0. Seeded sweeps are invariant to worker
// batch size. Neither selection method depends on the source of the policy.
bool seededPicker = Experiment("RUBEZH_PICKER_SEEDED", false);
if (seededPicker && !testPicker) throw new ArgumentException("Seeded selection requires the picker draft.");
if(testPicker && (!pairedRosters || matchup!=null || routeLayout==null))
    throw new ArgumentException("Picker draft audit uses paired matches with a three-lane map and no matchup override.");
bool reverseInitiative=Environment.GetEnvironmentVariable("RUBEZH_INVERT_INITIATIVE")=="1";
bool siegeAudit=Environment.GetEnvironmentVariable("RUBEZH_SIEGE_AUDIT")=="1";
if ((reverseInitiative || siegeAudit) && (!pairedRosters || routeLayout==null || baseline || profile!="opening" ||
    Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_QA")=="1" ||
    Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_HOST")=="1"))
    throw new ArgumentException("Side experiments require paired, three-lane, offline opening matches.");
var pickerHeroes=legacyRoster ? actualRoster.Distinct().ToArray() : names;
var pickerClasses=pickerHeroes.Select(name=>statByName[name].role).ToArray();
var pickerIndices=Enumerable.Range(0,pickerHeroes.Length).ToArray();
bool trainBan=Experiment("RUBEZH_EXPERIMENT_BAN",false);
if(trainBan && (!seededPicker || legacyRoster)) throw new ArgumentException("Expected seeded draft");
int BanForSeed(int seed) {
    if(!trainBan) return -1;
    int preferred=seed%pickerHeroes.Length;
    var legal=pickerIndices.Where(i => ArenaRoles.CanBan(pickerClasses,pickerIndices,preferred,i)).ToArray();
    return legal[new Random(seed ^ 0x5892D76).Next(legal.Length)];
}
int[] DraftForSeed(int seed,int pairIndex) =>
    ArenaRoles.DraftMatch(pickerClasses, pickerIndices, seed,
        (seededPicker ? seed : pairIndex) % pickerHeroes.Length, 2, BanForSeed(seed));
// The trainer can reserve novel drafts before playing any match. No results,
// simulation state or model decisions enter this list.
if (Experiment("RUBEZH_SELFPLAY_PREVIEW", false))
{
    if (!seededPicker || legacyRoster || baseSeed > int.MaxValue - 4096 * 37)
        throw new ArgumentException("Draft preview requires the seeded Unity picker and a valid seed.");
    Console.WriteLine("seed,blue_roster,red_roster" + (trainBan ? ",ban" : ""));
    for (int j = 0; j < 4096; ++j)
    {
        int seed = baseSeed + 37 * j;
        var ids = DraftForSeed(seed, j).Select(h => pickerHeroes[h]).ToArray();
        Console.WriteLine($"{seed},{string.Join("|",ids.Take(5))},{string.Join("|",ids.Skip(5))}{(trainBan ? "," + pickerHeroes[BanForSeed(seed)] : "")}");
    }
    return;
}
var actualIds = new[] { 130, 131, 1, 132, 133, 134, 135, 2, 136, 137 };
var camp = map.GetProperty("side_camps");
var campCfg = Read<NeutralObjectives.CampData>(camp.GetRawText());
var spiritCfg = Data<NeutralObjectives.RiverData>("river_spirit");
var riverSites = (map.TryGetProperty("spirit_sites", out var newSites) ? newSites : spirit.GetProperty("sites")).EnumerateArray().Select(Point).ToArray();
var campSites = camp.GetProperty("sites").EnumerateArray().Select(c => NeutralObjectives.CampSite.FromReward(
    Point(c.GetProperty("center")), c.GetProperty("members").EnumerateArray().Select(Point).ToArray(),
    c.GetProperty("reward").GetString()!)).ToArray();
var brush = map.GetProperty("brushes").EnumerateArray()
    .Select(b => new OfflineSkirmish.Brush(Point(b.GetProperty("pos")), Point(b.GetProperty("radii")),b.TryGetProperty("group",out var group)?group.GetInt32():0)).ToArray();
var towers = map.GetProperty("towers");
var positions = towers.EnumerateArray().Select(t => new LaneObjectives.Building(t.GetProperty("team").GetInt32(),
    Point(t.GetProperty("pos")), towerCfg.hp_max, false, t.GetProperty("inner").GetBoolean(),
    t.TryGetProperty("route", out var route) ? route.GetInt32() : -1,
    t.TryGetProperty("tier", out var tier) ? tier.GetInt32() : 0)).ToList();
float coreZ = Number(map, "core_z"), coreRadius = Number(map, "core_radius");
float coreX = map.TryGetProperty("core_x", out var cx) ? cx.GetSingle() : 0f;
float spawnX = map.TryGetProperty("hero_spawn_x", out var sx) ? sx.GetSingle() : 0f;
positions.Add(new LaneObjectives.Building(0, new Vector2(-coreX, -coreZ), coreCfg.hp_max, true, false));
positions.Add(new LaneObjectives.Building(1, new Vector2(coreX, coreZ), coreCfg.hp_max, true, false));
var radii = towers.EnumerateArray().Select(t => Number(t, "radius")).Concat(new[] { coreRadius, coreRadius }).ToArray();
MapMotion.ObstacleRules? Rules(JsonElement e) => e.TryGetProperty("rules",out var value) ?
    Read<MapMotion.ObstacleRules>(value.GetRawText()) :
    routeLayout!=null&&e.TryGetProperty("team",out _)?new MapMotion.ObstacleRules{is_destructible=true}:null;
var coreRules=map.TryGetProperty("core_obstacle_rules",out var coreRuleValue) ?
    Read<MapMotion.ObstacleRules>(coreRuleValue.GetRawText()) : null;
// Match Unity visitation order exactly for authored layouts. Keep the
// legacy fixture order unchanged for Godot comparison runs.
var bodies = routeLayout != null ?
    towers.EnumerateArray().Append(bodyCfg).Concat(map.GetProperty("stones").EnumerateArray()) :
    towers.EnumerateArray().Concat(map.GetProperty("stones").EnumerateArray()).Append(bodyCfg);
var circles = bodies
    .Concat(map.TryGetProperty("obstacles", out var additional) ? additional.EnumerateArray() : Enumerable.Empty<JsonElement>())
    .Select(e => new MapMotion.Circle(Point(e.GetProperty("pos")), Number(e, "radius"),Rules(e)))
    .Concat(new[] { new MapMotion.Circle(new Vector2(-coreX, -coreZ), coreRadius,coreRules), new MapMotion.Circle(new Vector2(coreX, coreZ), coreRadius,coreRules) }).ToArray();
string? telemetryPath = Environment.GetEnvironmentVariable("RUBEZH_HERO_TELEMETRY");
using var telemetry = telemetryPath == null ? null : new StreamWriter(telemetryPath);
telemetry?.WriteLine("seed,pair_leg,team,hero,alive_s,fight_s,alone_fight_s,retreat_s,escort_s,engaged_s,skill1,skill2,skill3,kills,deaths,assists,hero_damage,level,gold,win,timeout,position_role,total_gold,healing,shield_absorbed,damage_taken,minion_damage,neutral_damage,building_damage,control_extension_s,map_farm_casts,escape_casts,escort_intent_s,ambush_intent_s,objective_intent_s,guard_prevented,heal_self,heal_ally,unrestored_heal,self_wards,ally_wards,timely_wards,trait_procs,ward_outcomes,ward_survivors,interrupted_casts");
// Opt-in measurements do not affect match outcomes, RNG or the CSV contract.
bool measurePerformance=Environment.GetEnvironmentVariable("RUBEZH_PERF_AUDIT")=="1";
bool paceRealtime=Environment.GetEnvironmentVariable("RUBEZH_PERF_REALTIME")=="1";
if(paceRealtime&&(!measurePerformance||Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_QA")=="1"))
    throw new ArgumentException("Real-time load soak requires PERF_AUDIT, offline simulation and no network QA.");
long perfWallTotal=0;
long minManagedBeforeCollection=long.MaxValue,maxManagedBeforeCollection=0;

long totalPerfTicks=0,totalPerfAllocated=0,totalPerfElapsed=0;
long minRetained=long.MaxValue,maxRetained=0;
var tickSamples=measurePerformance?new long[(int)Math.Ceiling(Number(map,"max_match_sec")*MatchMotion.TickRate)+1]:Array.Empty<long>();
bool policyAllowed = pairedRosters && !baseline && profile == "opening" &&
    routeLayout?.Length == 3 && !ratiborOpening && tactics.map_tactical_roles &&
    Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_QA") != "1" &&
    Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_HOST") != "1";
var policyPair = SelfPlayPair.Load(policyAllowed, count);
string? screen = Environment.GetEnvironmentVariable("RUBEZH_SCREEN");
if (screen != null && (screen is not ("A" or "B") || !seededPicker || !tactics.team_plans ||
    policyPair?.A?.schema != 2 || policyPair.B?.schema != 2))
    throw new ArgumentException("Screen requires a seeded paired comparison of two combat policies.");
var rolesIII = RolePolicy.Load(policyPair, seededPicker && tactics.team_plans && screen == null);
string? squad=Environment.GetEnvironmentVariable("RUBEZH_SQUAD");
if(squad!=null && (squad is not ("A" or "B") || !seededPicker || !tactics.team_plans ||
    screen!=null || rolesIII!=null || policyPair?.A?.schema!=2 || policyPair.B?.schema!=2))
    throw new ArgumentException("Squad requires two seeded combat policies and no other experiment.");
if (trainBan && policyPair == null)
    throw new ArgumentException("Banned drafts require paired policies.");
int[]? plannedSeeds = null;
if (Environment.GetEnvironmentVariable("RUBEZH_SELFPLAY_SEEDS") is string seedList)
{
    plannedSeeds = seedList.Split(',').Select(s => int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
    if (policyPair == null || !seededPicker || legacyRoster || plannedSeeds.Length != count / 2 ||
        plannedSeeds[0] != baseSeed || plannedSeeds.Distinct().Count() != plannedSeeds.Length)
        throw new ArgumentException("Expected one unique seed per planned self-play pair.");
}
int botMix = 0;
if (Environment.GetEnvironmentVariable("RUBEZH_BOT_MIX") is string mixText &&
    (policyPair != null || !policyAllowed ||
     !int.TryParse(mixText, NumberStyles.None, CultureInfo.InvariantCulture, out botMix) ||
     botMix < 0 || botMix > OfflineSkirmish.MaxBotPreset))
    throw new ArgumentException("Use one supported bot mix in paired offline matches.");
int timeouts = 0, ties = 0;
double durationMinutes = 0;
Console.WriteLine("seed,duration_s,winner,timeout,first_tower_s,towers,blue_kills,red_kills,spirits,camps,avg_level,items,spirit_contests,spirit_spawns,guardian_kills,first_blood_s,kills13,kills30,lane_sides13" +
    (pairedRosters ? ",pair_leg,blue_roster,red_roster" : ""));
for (int i = 0; i < count; i++)
{
    int seed = plannedSeeds?[i / 2] ?? (baseSeed + (pairedRosters ? i / 2 : i) * 37);
    var roster = new List<MatchMotion.HeroSpec>();
    var attacks = new Dictionary<int, OfflineSkirmish.BasicAttack>();
    var kits = new Dictionary<int, OfflineSkirmish.KitSpec>();
    var roles = new Dictionary<int, string>();
    // Seeded Unity comparison roster. Not a claim of Godot's RNG or draft equivalence.
    var random = new Random(seed);
    var drafts = new string[2][];
    for (int t = 0; t <= 1; t++)
    {
        var ordered = (string[])names.Clone();
        for (int j = ordered.Length - 1; j > 0; j--)
        {
            int k = random.Next(j + 1);
            (ordered[j], ordered[k]) = (ordered[k], ordered[j]);
        }
        bool useRoles = map.TryGetProperty("role_opening_sec", out var openingRoleValue) && openingRoleValue.GetSingle() > 0f;
        if (useRoles)
        {
            var classes = ordered.Select(n => statByName[n].role).ToArray();
            int preferred = ratiborOpening && t == 0 ? Array.IndexOf(ordered, "ratibor") : -1;
            var draft = ArenaRoles.Draft(classes, Enumerable.Range(0, ordered.Length).ToArray(), preferred);
            ordered = draft.Select(j => ordered[j]).ToArray();
        }
        drafts[t] = ordered.Take(MatchMotion.TeamSize).ToArray();
        if (ratiborOpening && !useRoles)
            drafts[t] = actualRoster.Skip(5 * t).Take(MatchMotion.TeamSize).ToArray();
    }
    if(testPicker)
    {
        int[] picked=DraftForSeed(seed, i / 2);
        for(int team=0;team<2;team++)
            drafts[team]=picked.Skip(5*team).Take(5).Select(h=>pickerHeroes[h]).ToArray();
    }
    if(matchup!=null)
    {
        if(Experiment("RUBEZH_HISTORIC_MATCHUP",false))
        {
            // Exact teammate grid of the archived #138 balanced.patch.
            int cell=i/2;
            var exp=new[]{"gorn","lada"};
            var mid=new[]{"iskra","omela"};
            var roam=new[]{"granit","tikhon","ratibor"};
            drafts[0]=new[]{exp[cell%2],"strizh",mid[matchupRole==ArenaRole.Exp?cell%2:(cell/2)%2],"mgla",roam[(cell/2)%3]};
        }
        drafts[1]=(string[])drafts[0].Clone();
        int slot=Array.FindIndex(drafts[0],h=>ArenaRoles.ForClass(statByName[h].role)==matchupRole);
        if(slot<0)throw new InvalidOperationException("Missing tested role in draft.");
        drafts[0][slot]=matchup[0];drafts[1][slot]=matchup[1];
    }
    if (pairedRosters && i % 2 != 0)
        (drafts[0], drafts[1]) = (drafts[1], drafts[0]);
    for (int t = 0; t <= 1; t++)
    {
        for (int j = 0; j < MatchMotion.TeamSize; j++)
        {
            string name = drafts[t][j];
            var hero = statByName[name];
            int id = ratiborOpening || testPicker ? actualIds[5 * t + j] : t * MatchMotion.TeamSize + j + 1;
            roster.Add(new MatchMotion.HeroSpec(id, t, j - 2, hero.hp_max, hero.move_speed, hero.body_radius));
            attacks[id] = new OfflineSkirmish.BasicAttack(hero.attack_range, hero.attack_damage, hero.attack_cooldown);
            kits[id] = kitByName[name]; roles[id] = hero.role;
        }
    }
    (OfflineSkirmish Fight,LaneCombat Lanes,GuardianEncounter Guardian,NeutralObjectives Neutral) BuildGame(int mix)
    {
        var motion = new MatchMotion(roster, circles, new Vector2(Number(map, "half_width"), Number(map, "half_length")),
            Number(map, "move_margin"), Number(map, "hero_spawn_z"), map.TryGetProperty("hero_spawn_spacing", out var spacing) ? spacing.GetSingle() : 1.7f, spawnX);
        var lanes = new LaneCombat(positions, radii, creepCfg, towerCfg, coreCfg, coreZ, routeLayout);
        var guardian = new GuardianEncounter(guardianCfg, Point(bodyCfg.GetProperty("pos")), Number(bodyCfg, "radius"), Number(bodyCfg, "lair_radius"));
        var neutral = new NeutralObjectives(spiritCfg, riverSites, campCfg, campSites, seed, (float)progression.xp_camp);
        var recall = Data<OfflineSkirmish.RecallData>("recall");
        recall.FountainX = coreX;
        recall.FountainZ = coreZ;
        recall.FountainRadius = Number(map, "fountain_radius");
        recall.FountainRegen = Number(map, "fountain_regen_hp");
        recall.FountainRegenFraction = map.TryGetProperty("fountain_regen_fraction", out var regenFraction) ? regenFraction.GetSingle() : 0f;
        var fight = new OfflineSkirmish(motion, 1, attacks, progression.respawn_base_sec,
            progression.respawn_per_minute_sec, progression.respawn_max_sec, Number(map, "max_match_sec"),
            lanes: lanes, guardian: guardian, recallData: recall, kits: kits, neutrals: neutral);
        if (!baseline)
        {
            neutral.RiverTactics = riverBot;
            fight.ConfigureBotTactics(tactics, style.laneCare, style.defenseFocus, style.waveSiege,
                style.keepMovingBeforeRiverSpawn, firstWaveOpening: profile == "opening", reverseInitiative: reverseInitiative);
            if(reverseInitiative && (!fight.AlternateMapCombat || !fight.AlternateMapCreepOrder))
                throw new InvalidOperationException("Inversion requires alternating hero and creep initiative.");
        }
        if (!ratiborOpening) fight.ConfigureBotScrimmage();
        policyPair?.Apply(fight, i % 2);
        fight.RolesIII = rolesIII;
        fight.RoleSideA = i % 2;
        if (screen != null) fight.ScreenTeam = (i % 2) ^ (screen == "B" ? 1 : 0);
        if (squad != null) fight.AssignSquad((i % 2) ^ (squad == "B" ? 1 : 0));
        if (mix != 0) fight.ConfigureBotMix(mix);
        fight.BotSkillPolicy = bot;
        fight.ConfigureTally(Number(map, "kill_credit_sec"), Number(map, "assist_sec"));
        fight.ConfigureBrush(brush, Number(map, "brush_reveal_sec"),
            map.TryGetProperty("hero_sight_radius", out var sightHero) ? sightHero.GetSingle() : 0f,
            map.TryGetProperty("creep_sight_radius", out var sightCreep) ? sightCreep.GetSingle() : 0f,
            map.TryGetProperty("brush_transition_sec", out var transition) ? transition.GetSingle() : 0f);
        fight.ConfigureHardControl(control);
        fight.ConfigureEconomy(econ, roles, coreZ, recall.FountainRadius, upgrades, (uint)seed, coreX);
        if (map.TryGetProperty("role_opening_sec", out var openingValue) && openingValue.GetSingle() > 0f)
            fight.ConfigureMapRoles(openingValue.GetSingle(), Number(map, "roam_mid_sec"), Number(map, "roam_follow_dist"));
        return (fight,lanes,guardian,neutral);
    }
    var (fight,lanes,guardian,neutral)=BuildGame(botMix);
    if (Experiment("RUBEZH_COMBAT_AUDIT", false)) fight.CombatChoices = new int[8];
    if(Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_QA")=="1")
    {
        if(routeLayout==null||baseline||profile!="opening")throw new InvalidOperationException("Network QA requires actual three-lane opening rules.");
        FullAuthorityAudit.Run(fight,routeLayout,seed,i%2);
        continue;
    }
    if(Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_HOST")=="1")
    {
        if(count!=1||routeLayout==null||baseline||profile!="opening")throw new InvalidOperationException("Private host requires one full three-lane opening match.");
        var hostAuthority=new MapMatchAuthority(fight,new[]{0,5});
        using var privateKey=System.Security.Cryptography.RSA.Create(2048);
        var request=new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=localhost",privateKey,
            System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san=new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder();san.AddDnsName("localhost");request.CertificateExtensions.Add(san.Build());
        using var certificate=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddHours(2));
        using var host=new MapLoopbackHost(hostAuthority,certificate:certificate);
        string pin=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(certificate.RawData));
        // Credentials are given only on the private local console, never
        // included in public reports, CI output, snapshots, or repo files.
        Console.Error.WriteLine($"PRIVATE LOOPBACK QA PORT {host.Port}");
        Console.Error.WriteLine($"TLS SHA256 PIN {pin}");
        Console.Error.WriteLine($"SEAT 0 {hostAuthority.InviteCredential(0)}");
        Console.Error.WriteLine($"SEAT 5 {hostAuthority.InviteCredential(5)}");
        Console.Error.WriteLine("Press Enter to stop private QA host.");
        Console.ReadLine();
        return;
    }
    var teamAudit=Environment.GetEnvironmentVariable("RUBEZH_TEAM_AUDIT")=="1"
        ?new TeamAudit(fight,lanes,seed,i%2,Environment.GetEnvironmentVariable("RUBEZH_TEAM_TRACE")=="1"):null;
    var siege = siegeAudit ? new SiegeAudit(fight,lanes,seed,i%2) : null;
    var opening = siegeAudit ? new OpeningAudit(fight,seed,i%2,testPicker,reverseInitiative) : null;
    if(telemetry!=null)fight.EnableCombatAudit();
    void WriteShop(int actor,int item,MatchEconomy.PurchaseReason reason)
    {
        if(purchases==null)return;
        var wallet=fight.Economy!;
        var spec=fight.PlayerAt(actor).Hero.Spec;
        int available=0;
        foreach(var offer in wallet.Items)
        {
            if(wallet.CanPurchase(actor,offer.id))available++;
            if(wallet.CanPurchase(actor,MatchEconomy.ReforgeId(offer.id)))available++;
        }
        var config=econ.Economy;
        string kind=item==0?"milestone":"purchase";
        string how=item==0?"":reason.ToString();
        purchases.WriteLine(FormattableString.Invariant(
           $"{seed},{(pairedRosters?i%2:-1)},{fight.TickIndex},{spec.Team},{kits[spec.Id].id},{fight.PositionRole(actor)},{kind},{item},{how},{wallet.SlotCount},{wallet.OwnedCount(actor)},{wallet.TotalGold(actor)},{wallet.Gold(actor)},{available},{fight.BasicPreview(actor):F2},{fight.MaxHealth(actor):F2},{fight.MoveSpeedBonus(actor):F2},{fight.ItemCooldownFactor(actor):F3},{config.equipment_v2},{config.reforge},{config.adaptive_shop},{config.hero_traits},{kitByName["tikhon"].skills[1].cooldown},{tactics.team_guard_gold},{config.strizh_outer_fraction}"));
    }
    if(purchases!=null)fight.Purchased+=WriteShop;
    bool auditReplay=Environment.GetEnvironmentVariable("RUBEZH_REPLAY_AUDIT")=="1";
    if(auditReplay&&(ratiborOpening||count>2))throw new ArgumentException("Replay audit requires at most two complete bot matches.");
    ReplayTape? tape=null;
    if(auditReplay)
    {
        tape=new ReplayTape(seed,0,Enumerable.Range(0,10).ToArray(),"headless-map-contract",true,botMix:botMix);
        fight.EnableReplayRecording(tape);
    }
    var metrics = new HeroTelemetry[fight.PlayerCount];
    for (int j = 0; j < metrics.Length; j++) metrics[j] = new HeroTelemetry();
    bool auditTowers=Environment.GetEnvironmentVariable("RUBEZH_TOWER_AUDIT")=="1";
    int[] locked=auditTowers?Enumerable.Repeat(-1,lanes.Objectives.BuildingCount).ToArray():Array.Empty<int>();
    int[] streak=new int[locked.Length];
    int focusEvents=0,exposureTicks=0,longLocks=0,peakLock=0;
    bool auditLanes=Environment.GetEnvironmentVariable("RUBEZH_LANE_AUDIT")=="1";
    int peakCreeps=0;uint maxIdle=0;
    var trackedCreeps=new Dictionary<int,(Vector2 Position,uint Since)>();
    var stationary=new HashSet<int>();
    var seenCreeps=new HashSet<int>();
    var lordAudit=new Dictionary<int,(int Team,int Route,uint Spawn,float Progress,float Health,bool Charge)>();

    bool sideAudit=Environment.GetEnvironmentVariable("RUBEZH_SIDE_AUDIT")=="1";
    int firstSide=-1,spiritSide=-1,blueLords=0,redLords=0;
    int guardians = 0;
    uint first = 0, firstBlood = 0;
    int kills13 = -1, kills30 = -1, laneSides13 = 0;
    int towersDown = 0;
    long perfStart=measurePerformance?System.Diagnostics.Stopwatch.GetTimestamp():0;
    long allocStart=measurePerformance?GC.GetAllocatedBytesForCurrentThread():0;
    int perfGc0=GC.CollectionCount(0),perfGc1=GC.CollectionCount(1),perfGc2=GC.CollectionCount(2),sampleCount=0;
    long simElapsed=0,simAllocated=0;
    int performancePeakCreeps=0;
    var levelAudit = auditLevels ? new LevelAudit(fight.PlayerCount) : null;
    string levelProfile=auditLevels?string.Concat(fight.SkillUnlockLevel(1),fight.SkillUnlockLevel(2),fight.SkillUnlockLevel(3)):"";
    while (!fight.Ended)
    {
        bool bossAlive = guardian.Alive;
        if(measurePerformance)
        {
            if(paceRealtime)
            {
                // Real 30 Hz pacing, including the final tick, without adding
                // sleep time to the measured simulation CPU duration.
                long deadline=perfStart+(long)((sampleCount+1)*(double)System.Diagnostics.Stopwatch.Frequency/MatchMotion.TickRate);
                long remaining=deadline-System.Diagnostics.Stopwatch.GetTimestamp();
                if(remaining>0)System.Threading.Thread.Sleep((int)Math.Ceiling(remaining*1000.0/System.Diagnostics.Stopwatch.Frequency));
            }
            long beforeAlloc=GC.GetAllocatedBytesForCurrentThread();
            long before=System.Diagnostics.Stopwatch.GetTimestamp();
            fight.Advance(Vector2.Zero,false);
            long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-before;
            simAllocated+=GC.GetAllocatedBytesForCurrentThread()-beforeAlloc;
            simElapsed+=elapsed;
            tickSamples[sampleCount++]=elapsed;
            performancePeakCreeps=Math.Max(performancePeakCreeps,lanes.Creeps.Count);
        }
        else fight.Advance(Vector2.Zero, false);
        if(purchases!=null&&!fight.Ended&&(fight.TickIndex==60*MatchMotion.TickRate||
            fight.TickIndex==300*MatchMotion.TickRate||fight.TickIndex==900*MatchMotion.TickRate))
            for(int j=0;j<fight.PlayerCount;j++)WriteShop(j,0,default);
        levelAudit?.Observe(fight);
        teamAudit?.Observe();
        siege?.Observe();
        if (opening!=null && fight.TickIndex==OpeningAudit.SampleTick) opening.Snapshot();
        // Count contiguous focus on a living hero, not damage or kills. At most
        // one extended event per lock, even when it lasts several seconds.
        if(auditTowers)
        {
            for(int towerIndex=0;towerIndex<locked.Length;towerIndex++)
            {
                int hero=lanes.DefenseHeroTarget(towerIndex);
                if(hero>=0&&!fight.PlayerAt(hero).Alive)hero=-1;
                if(locked[towerIndex]!=hero)
                {
                    locked[towerIndex]=hero;
                    streak[towerIndex]=0;
                    if(hero>=0)focusEvents++;
                }
                if(hero<0)continue;
                exposureTicks++;
                if(++streak[towerIndex]==2*MatchMotion.TickRate)longLocks++;
                peakLock=Math.Max(peakLock,streak[towerIndex]);
            }
        }
        if(auditLanes)
        {
            peakCreeps=Math.Max(peakCreeps,lanes.Creeps.Count);
            if(fight.TickIndex%MatchMotion.TickRate==0)
            {
                seenCreeps.Clear();
                foreach(var c in lanes.Creeps)
                {
                    if(c.Health<=0f)continue;
                    seenCreeps.Add(c.Id);
                    if(c.IsLord&&routeLayout!=null)
                    {
                        float progress=routeLayout[c.Route].TeamProgress(c.Team,c.Position);
                        if(!lordAudit.TryGetValue(c.Id,out var priorLord))
                        {
                            priorLord=(c.Team,c.Route,fight.TickIndex,0f,c.MaxHealth,false);
                            Console.Error.WriteLine($"LORD_SPAWN seed={seed} leg={i%2} id={c.Id} team={c.Team} route={c.Route} tick={fight.TickIndex}");
                        }
                        lordAudit[c.Id]=(c.Team,c.Route,priorLord.Spawn,Math.Max(progress,priorLord.Progress),c.Health,c.LordChargeUsed);
                    }
                    if(!trackedCreeps.TryGetValue(c.Id,out var prior)||
                        Vector2.DistanceSquared(prior.Position,c.Position)>.0004f||
                        c.AttackTick>prior.Since||fight.TickIndex<c.StunnedUntil)
                        trackedCreeps[c.Id]=(c.Position,fight.TickIndex);
                    else
                    {
                        uint idle=fight.TickIndex-prior.Since;maxIdle=Math.Max(maxIdle,idle);
                        if(idle>30*MatchMotion.TickRate&&stationary.Add(c.Id))
                            Console.Error.WriteLine($"LANE_IDLE id={c.Id} team={c.Team} route={c.Route} point={c.Position} tick={fight.TickIndex}");
                    }
                }
                foreach(int dead in trackedCreeps.Keys.Where(id=>!seenCreeps.Contains(id)).ToArray())trackedCreeps.Remove(dead);
                foreach(int dead in lordAudit.Keys.Where(id=>!seenCreeps.Contains(id)).ToArray())
                {
                    var q=lordAudit[dead];
                    Console.Error.WriteLine($"LORD_END seed={seed} leg={i%2} id={dead} route={q.Route} life={(fight.TickIndex-q.Spawn)/30f:F1}s progress={q.Progress:F1} charge={q.Charge}");
                    lordAudit.Remove(dead);
                }
            }
        }
        if (telemetry != null)
            for (int j = 0; j < fight.PlayerCount; j++)
            {
                var m = metrics[j];
                var f = fight.PlayerAt(j);
                for (int slot = 1; slot <= 3; slot++)
                {
                    uint cue = fight.HeroSkillCue(j, slot);
                    if (cue > m.LastCue[slot - 1]) m.Skill[slot - 1]++;
                    m.LastCue[slot - 1] = cue;
                }
                if (!f.Alive || fight.TickIndex % MatchMotion.TickRate != 0) continue;
                m.Alive++;
                var intent = fight.Intent(j);
                if (intent == OfflineSkirmish.BotIntent.Retreat) m.Retreat++;
                if(intent==OfflineSkirmish.BotIntent.Fight)m.Fight++;
                if(intent==OfflineSkirmish.BotIntent.Escort)m.EscortIntent++;
                if(intent==OfflineSkirmish.BotIntent.Ambush)m.AmbushIntent++;
                if(intent is OfflineSkirmish.BotIntent.Camp or OfflineSkirmish.BotIntent.River or OfflineSkirmish.BotIntent.Guardian or OfflineSkirmish.BotIntent.Siege)m.ObjectiveIntent++;
                bool ally = false, foe = false;
                for (int k = 0; k < fight.PlayerCount; k++)
                {
                    if (j == k) continue;
                    var other = fight.PlayerAt(k);
                    if (!other.Alive || Vector2.DistanceSquared(f.Hero.Position, other.Hero.Position) > 64f) continue;
                    if (other.Hero.Spec.Team == f.Hero.Spec.Team) ally = true;
                    else if (fight.CanSeeHero(f.Hero.Spec.Team, k)) foe = true;
                }
                if (ally) m.Escort++;
                if (foe) m.Engaged++;
                if (foe && !ally) m.AloneFight++;
            }
        if (!ratiborOpening && !baseline && fight.TickIndex == 1 && fight.PositionRole(0).HasValue)
        {
            for (int j = 0; j < fight.PlayerCount; j++)
            {
                if (fight.PositionRole(j) == ArenaRole.Jungle && fight.Intent(j) != OfflineSkirmish.BotIntent.Camp)
                    throw new InvalidOperationException("Jungler must open at an own camp.");
                if (fight.PositionRole(j) == ArenaRole.Roam && fight.Intent(j) != OfflineSkirmish.BotIntent.Opening)
                    throw new InvalidOperationException("Roamer must open escorting a laner.");
            }
        }
        if (bossAlive && !guardian.Alive)
        {
            guardians++;
            if(guardian.LastWinningTeam==0)blueLords++;
            if(guardian.LastWinningTeam==1)redLords++;
        }
        if(sideAudit&&spiritSide<0&&neutral.SpiritKills(0)+neutral.SpiritKills(1)>0)
            spiritSide=neutral.SpiritKills(0)>0?0:1;
        int kills = fight.Score(0) + fight.Score(1);
        if (firstBlood == 0 && kills > 0) firstBlood = fight.TickIndex;
        if (fight.TickIndex == 13 * MatchMotion.TickRate)
        {
            kills13 = kills;
            int occupied = 0;
            for (int j = 0; j < fight.PlayerCount; j++)
            {
                var frame = fight.PlayerAt(j);
                if (!frame.Alive || (ratiborOpening && frame.Hero.Spec.Id == 1) ||
                    Math.Abs(frame.Hero.Position.X) < tactics.lane_x - tactics.lane_width) continue;
                occupied |= 1 << (2 * frame.Hero.Spec.Team + (frame.Hero.Position.X > 0f ? 1 : 0));
            }
            if (routeLayout != null)
            {
                occupied=0;
                for(int j=0;j<fight.PlayerCount;j++)
                {
                    var frame=fight.PlayerAt(j);
                    if(!frame.Alive) continue;
                    int route=ArenaRoute.Nearest(routeLayout,frame.Hero.Position);
                    if(routeLayout[route].TeamProgress(frame.Hero.Spec.Team,frame.Hero.Position)<5f) continue;
                    occupied|=1<<(3*frame.Hero.Spec.Team+route);
                }
            }
            laneSides13 = BitOperations.PopCount((uint)occupied);
        }
        if (fight.TickIndex == 30 * MatchMotion.TickRate) kills30 = kills;
        for (int j = 0, countDown = 0; j < lanes.Objectives.BuildingCount; j++)
        {
            var tower = lanes.Objectives.BuildingAt(j);
            if (!tower.IsCore && tower.Health <= 0f)
            {
                if(first==0){first=fight.TickIndex;firstSide=1-tower.Team;}
                else if(first==fight.TickIndex&&firstSide!=1-tower.Team)firstSide=2;
                if (++countDown > towersDown) towersDown = countDown;
            }
        }
    }
    if (squad != null)
        Console.Error.WriteLine($"SQUAD {seed} {i%2} {fight.SquadTeam}");
    if (rolesIII != null)
        Console.Error.WriteLine($"ROLE3 {seed} {i%2} {fight.RoleSideA} {fight.RoleCallsA} {fight.RoleCallsB}");
    if (screen != null)
        Console.Error.WriteLine($"SCREEN seed={seed} leg={i%2} team={fight.ScreenTeam} avoid={fight.UnsafeEntries} protect={fight.ProtectedTargets}");
    if (fight.CombatChoices is { } choices)
        for (int side = 0; side < 2; side++)
        {
            int k = side * 4;
            Console.Error.WriteLine($"COMBAT_AUDIT seed={seed} leg={i%2} team={side} combo={choices[k]} dodge={choices[k+1]} ambush={choices[k+2]} teamplay={choices[k+3]}");
        }
    teamAudit?.Finish();
    siege?.Finish();
    opening?.Finish();
    if(sideAudit)
        Console.Error.WriteLine($"SIDE_AUDIT seed={seed} leg={i%2} first={firstSide} spirit={spiritSide} s0={neutral.SpiritKills(0)} s1={neutral.SpiritKills(1)} b0={blueLords} b1={redLords}");
    if(auditTowers)
        Console.Error.WriteLine($"TOWER_AUDIT seed={seed} leg={i%2} locks={focusEvents} extended={longLocks} ticks={exposureTicks} peak={peakLock}");
    if(measurePerformance)
    {
        long wall=System.Diagnostics.Stopwatch.GetTimestamp()-perfStart;
        long allocated=GC.GetAllocatedBytesForCurrentThread()-allocStart;
        Array.Sort(tickSamples,0,sampleCount);
        double millis=1000.0/System.Diagnostics.Stopwatch.Frequency;
        int gen0=GC.CollectionCount(0)-perfGc0,gen1=GC.CollectionCount(1)-perfGc1,gen2=GC.CollectionCount(2)-perfGc2;
        long managed=GC.GetTotalMemory(forceFullCollection:false);
        minManagedBeforeCollection=Math.Min(minManagedBeforeCollection,managed);
        maxManagedBeforeCollection=Math.Max(maxManagedBeforeCollection,managed);
        // Paced soak must observe the natural GC policy; no forced collections.
        long retained=paceRealtime?managed:GC.GetTotalMemory(forceFullCollection:true);
        perfWallTotal+=wall;
        // Current match objects are still rooted; this is managed memory, not Android RSS/GPU.
        minRetained=Math.Min(minRetained,retained);maxRetained=Math.Max(maxRetained,retained);
        totalPerfTicks+=sampleCount;totalPerfAllocated+=simAllocated;totalPerfElapsed+=simElapsed;
        Console.Error.WriteLine(FormattableString.Invariant($"PERF_MATCH seed={seed} leg={i%2} ticks={sampleCount} sim_seconds={sampleCount/(double)MatchMotion.TickRate:F2} wall_ms={wall*millis:F2} mean_tick_ms={simElapsed*millis/sampleCount:F4} p95_tick_ms={tickSamples[(int)Math.Ceiling(sampleCount*.95)-1]*millis:F4} p99_tick_ms={tickSamples[(int)Math.Ceiling(sampleCount*.99)-1]*millis:F4} worst_tick_ms={tickSamples[sampleCount-1]*millis:F4} sim_alloc_bytes={simAllocated} total_alloc_bytes={allocated} gen0={gen0} gen1={gen1} gen2={gen2} retained_bytes={retained} pre_gc_managed_bytes={managed} process_working_set_bytes={Environment.WorkingSet} peak_creeps={performancePeakCreeps}"));
    }
    if(auditLanes)
        Console.Error.WriteLine($"LANE_AUDIT seed={seed} leg={i%2} peak_active={peakCreeps} stationary_over_30s={stationary.Count} max_idle_s={maxIdle/(float)MatchMotion.TickRate:F1}");
    if(tape!=null)
    {
        if(!tape.Complete)throw new InvalidOperationException("Full-match replay tape was incomplete.");
        using var persisted=new MemoryStream();
        tape.Save(persisted);persisted.Position=0;
        var loaded=ReplayTape.Load(persisted);
        if (loaded.BotMix != botMix) throw new InvalidOperationException("Bot policy changed during replay.");
        var reconstructed=BuildGame(loaded.BotMix).Fight;
        var replay=new ReplayPlayer(loaded,reconstructed);
        while(replay.Step()&&!replay.Complete){}
        if(!replay.Complete||replay.Diverged||reconstructed.ReplayDigest()!=fight.ReplayDigest())
            throw new InvalidOperationException("Full-match replay diverged.");
        Console.Error.WriteLine($"REPLAY_AUDIT_OK seed={seed} leg={i%2} frames={tape.FrameCount} winner={fight.WinningTeam} SHA={tape.FinalDigest}");
    }
    bool timeout = !lanes.Objectives.Winner.HasValue;
    if (timeout) timeouts++;
    if (!fight.WinningTeam.HasValue) ties++;
    durationMinutes += fight.TickIndex / (60.0 * MatchMotion.TickRate);
    int items = 0, level = 0;
    for (int j = 0; j < fight.PlayerCount; ++j)
    {
        level += fight.Economy!.Level(j);
        if(levelAudit!=null)
        {
            var who=fight.PlayerAt(j).Hero.Spec;
            Console.Error.WriteLine($"LEVEL seed={seed} leg={i%2} team={who.Team} hero={kits[who.Id].id} role={fight.PositionRole(j)} profile={levelProfile} {levelAudit.Row(fight,j)}");
        }
        for (int slot = 0; slot < fight.Economy.SlotCount; slot++)
            if (fight.Economy.EquipmentAt(j, slot) > 0) items++;
    }
    if (telemetry != null)
        for (int j = 0; j < fight.PlayerCount; j++)
        {
            var m = metrics[j];
            var f = fight.PlayerAt(j);
            var team = f.Hero.Spec.Team;
            var hero = kits[f.Hero.Spec.Id].id;
            var result = fight.ResultRow(j);
            var audit=fight.CombatAuditAt(j);
            telemetry.WriteLine(FormattableString.Invariant(
                $"{seed},{(pairedRosters ? i % 2 : -1)},{team},{hero},{m.Alive},{m.Fight},{m.AloneFight},{m.Retreat},{m.Escort},{m.Engaged},{m.Skill[0]},{m.Skill[1]},{m.Skill[2]},{result.Kills},{result.Deaths},{result.Assists},{result.Damage},{fight.Economy!.Level(j)},{fight.Economy.Gold(j)},{(fight.WinningTeam == team ? 1 : 0)},{(timeout ? 1 : 0)},{fight.PositionRole(j)},{fight.Economy.TotalGold(j)},{audit.Heal:0.00},{audit.ShieldAbsorbed:0.00},{audit.Taken:0.00},{audit.MinionDamage:0.00},{audit.NeutralDamage:0.00},{audit.BuildingDamage:0.00},{audit.ControlExtensionTicks/(double)MatchMotion.TickRate:0.00},{audit.MapFarmCasts},{audit.EscapeCasts},{m.EscortIntent},{m.AmbushIntent},{m.ObjectiveIntent},{audit.GuardPrevented:0.00},{audit.HealSelf:0.00},{audit.HealAlly:0.00},{audit.WastedHeal:0.00},{audit.SelfWards},{audit.AllyWards},{audit.TimelyShields},{audit.TraitProcs},{audit.WardOutcomes},{audit.WardSurvivors},{audit.InterruptedCasts}"));
        }
    Console.WriteLine(FormattableString.Invariant(
        $"{seed},{fight.TickIndex / 30.0:0.00},{fight.WinningTeam ?? -1},{(timeout ? 1 : 0)},{(first == 0 ? -1 : first / 30.0):0.00},{towersDown},{fight.Score(0)},{fight.Score(1)},{neutral.SpiritKills(0) + neutral.SpiritKills(1)},{neutral.CampKills},{level / (double)fight.PlayerCount:0.0},{items},{neutral.SpiritContests},{neutral.SpiritSpawns},{guardians},{(firstBlood == 0 ? -1 : firstBlood / 30.0):0.00},{kills13},{kills30},{laneSides13}") +
        (pairedRosters ? $",{i % 2},{string.Join('|', drafts[0])},{string.Join('|', drafts[1])}" : ""));
}
if(measurePerformance&&totalPerfTicks>0)
    Console.Error.WriteLine(FormattableString.Invariant($"PERF_TOTAL matches={count} ticks={totalPerfTicks} sim_minutes={totalPerfTicks/(60.0*MatchMotion.TickRate):F2} mean_tick_ms={totalPerfElapsed*1000.0/System.Diagnostics.Stopwatch.Frequency/totalPerfTicks:F4} allocated_bytes_per_tick={totalPerfAllocated/(double)totalPerfTicks:F1} retained_min_bytes={minRetained} retained_max_bytes={maxRetained} pre_gc_managed_min_bytes={minManagedBeforeCollection} pre_gc_managed_max_bytes={maxManagedBeforeCollection} wall_minutes={perfWallTotal/(60.0*System.Diagnostics.Stopwatch.Frequency):F2} paced={paceRealtime} scope=desktop-managed-simulation"));
if(Environment.GetEnvironmentVariable("RUBEZH_AUTHORITY_QA")=="1")
    Console.Error.WriteLine($"NET_QA_COMPLETE matches={count}; private packet-driven QA only, no device or public multiplayer acceptance.");
else
    Console.Error.WriteLine(FormattableString.Invariant(
        $"Unity {(baseline ? "without tactics" : profile)}: {count} games; {durationMinutes / count:0.00} min average; {timeouts} timeouts; {ties} draws. No device or balance acceptance claim."));

static float Number(JsonElement e, string property) => e.GetProperty(property).GetSingle();
static Vector2 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle());
sealed class HeroData
{
    public string role = "";
    public float hp_max = 0, move_speed = 0, body_radius = 0, attack_range = 0, attack_damage = 0, attack_cooldown = 0;
}

sealed class HeroTelemetry
{
    public int Alive,Fight,AloneFight,Retreat,Escort,Engaged,EscortIntent,AmbushIntent,ObjectiveIntent;
    public readonly int[] Skill = new int[3];
    public readonly uint[] LastCue = new uint[3];
}

sealed class LevelAudit(int players)
{
    readonly uint[,] levels = new uint[players,5], casts = new uint[players,3];
    readonly double[] xp120 = new double[players];
    public void Observe(OfflineSkirmish game)
    {
        for(int i=0;i<game.PlayerCount;i++)
        {
            var economy=game.Economy!;
            if(game.TickIndex==120*MatchMotion.TickRate)xp120[i]=economy.Xp(i);
            for(int lv=2;lv<=4;lv++)
                if(levels[i,lv]==0&&economy.Level(i)>=lv)levels[i,lv]=game.TickIndex;
            for(int slot=0;slot<3;slot++)
            {
                if(casts[i,slot]!=0)continue;
                uint cast=game.HeroSkillCue(i,slot+1);
                if(cast==0)continue;
                int required=game.SkillUnlockLevel(slot+1);
                if(required>1&&(levels[i,required]==0||cast<levels[i,required]))
                    throw new InvalidOperationException("Cast before level threshold.");
                casts[i,slot]=cast;
            }
        }
    }

    public string Row(OfflineSkirmish game,int i) => FormattableString.Invariant(
        $"l2={levels[i,2]} l3={levels[i,3]} l4={levels[i,4]} xp120={xp120[i]:F2} s1={casts[i,0]} s2={casts[i,1]} s3={casts[i,2]} r1={game.Upgrades?.Rank(i,0)} r2={game.Upgrades?.Rank(i,1)} r3={game.Upgrades?.Rank(i,2)}");
}

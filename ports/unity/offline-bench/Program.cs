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
using var mapDoc = JsonDocument.Parse(FileBody("map"));
using var spiritDoc = JsonDocument.Parse(FileBody("river_spirit"));
using var rosterDoc = JsonDocument.Parse(FileBody("heroes"));
using var creepDoc = JsonDocument.Parse(FileBody("creep"));
var map = mapDoc.RootElement;
var spirit = spiritDoc.RootElement;
var names = rosterDoc.RootElement.GetProperty("order").EnumerateArray().Select(x => x.GetString()!).ToArray();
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
    "siege" or "opening" or "blessed" or "blessed-defend" or "blessed-window" => (true, false, true, false),
    "siege-rally" => (true, false, true, true),
    _ => throw new ArgumentException($"Unknown bot pilot profile: {profile}.")
};
bool ratiborOpening = Environment.GetEnvironmentVariable("RUBEZH_RATIBOR_OPENING") == "1";
var actualRoster = new[] { "granit", "strizh", "ratibor", "tikhon", "lada", "iskra", "gorn", "omela", "mgla", "strizh" };
var actualIds = new[] { 130, 131, 1, 132, 133, 134, 135, 2, 136, 137 };
var camp = map.GetProperty("side_camps");
var campCfg = Read<NeutralObjectives.CampData>(camp.GetRawText());
var spiritCfg = Data<NeutralObjectives.RiverData>("river_spirit");
var riverSites = spirit.GetProperty("sites").EnumerateArray().Select(Point).ToArray();
var campSites = camp.GetProperty("sites").EnumerateArray().Select(c => new NeutralObjectives.CampSite(
    Point(c.GetProperty("center")), c.GetProperty("members").EnumerateArray().Select(Point).ToArray(),
    c.GetProperty("reward").GetString() == "haste")).ToArray();
var brush = map.GetProperty("brushes").EnumerateArray()
    .Select(b => new OfflineSkirmish.Brush(Point(b.GetProperty("pos")), Point(b.GetProperty("radii")))).ToArray();
var towers = map.GetProperty("towers");
var positions = towers.EnumerateArray().Select(t => new LaneObjectives.Building(t.GetProperty("team").GetInt32(),
    Point(t.GetProperty("pos")), towerCfg.hp_max, false, t.GetProperty("inner").GetBoolean())).ToList();
float coreZ = Number(map, "core_z"), coreRadius = Number(map, "core_radius");
positions.Add(new LaneObjectives.Building(0, new Vector2(0, -coreZ), coreCfg.hp_max, true, false));
positions.Add(new LaneObjectives.Building(1, new Vector2(0, coreZ), coreCfg.hp_max, true, false));
var radii = towers.EnumerateArray().Select(t => Number(t, "radius")).Concat(new[] { coreRadius, coreRadius }).ToArray();
var circles = towers.EnumerateArray().Concat(map.GetProperty("stones").EnumerateArray()).Append(bodyCfg)
    .Select(e => new MapMotion.Circle(Point(e.GetProperty("pos")), Number(e, "radius")))
    .Concat(new[] { new MapMotion.Circle(new Vector2(0, -coreZ), coreRadius), new MapMotion.Circle(new Vector2(0, coreZ), coreRadius) }).ToArray();
int timeouts = 0, ties = 0;
double durationMinutes = 0;
Console.WriteLine("seed,duration_s,winner,timeout,first_tower_s,towers,blue_kills,red_kills,spirits,camps,avg_level,items,spirit_contests,spirit_spawns,guardian_kills,first_blood_s,kills13,kills30,lane_sides13,blessing_windows,blessing_conversions,blessed_towers,offlane_losses,escort_ticks,guard_ticks,max_escorts");
for (int i = 0; i < count; i++)
{
    int seed = baseSeed + i * 37;
    var roster = new List<MatchMotion.HeroSpec>();
    var attacks = new Dictionary<int, OfflineSkirmish.BasicAttack>();
    var kits = new Dictionary<int, OfflineSkirmish.KitSpec>();
    var roles = new Dictionary<int, string>();
    // Seeded Unity comparison roster. Not a claim of Godot's RNG or draft equivalence.
    var random = new Random(seed);
    for (int t = 0; t <= 1; t++)
    {
        var ordered = (string[])names.Clone();
        for (int j = ordered.Length - 1; j > 0; j--)
        {
            int k = random.Next(j + 1);
            (ordered[j], ordered[k]) = (ordered[k], ordered[j]);
        }
        for (int j = 0; j < MatchMotion.TeamSize; j++)
        {
            string name = ratiborOpening ? actualRoster[5 * t + j] : ordered[j];
            var hero = statByName[name];
            int id = ratiborOpening ? actualIds[5 * t + j] : t * MatchMotion.TeamSize + j + 1;
            roster.Add(new MatchMotion.HeroSpec(id, t, j - 2, hero.hp_max, hero.move_speed, hero.body_radius));
            attacks[id] = new OfflineSkirmish.BasicAttack(hero.attack_range, hero.attack_damage, hero.attack_cooldown);
            kits[id] = kitByName[name]; roles[id] = hero.role;
        }
    }
    var motion = new MatchMotion(roster, circles, new Vector2(Number(map, "half_width"), Number(map, "half_length")),
        Number(map, "move_margin"), Number(map, "hero_spawn_z"), map.TryGetProperty("hero_spawn_spacing", out var spacing) ? spacing.GetSingle() : 1.7f);
    var lanes = new LaneCombat(positions, radii, creepCfg, towerCfg, coreCfg, coreZ);
    var guardian = new GuardianEncounter(guardianCfg, Point(bodyCfg.GetProperty("pos")), Number(bodyCfg, "radius"), Number(bodyCfg, "lair_radius"));
    var neutral = new NeutralObjectives(spiritCfg, riverSites, campCfg, campSites, seed, (float)progression.xp_camp);
    var recall = Data<OfflineSkirmish.RecallData>("recall");
    recall.FountainZ = coreZ;
    recall.FountainRadius = Number(map, "fountain_radius");
    recall.FountainRegen = Number(map, "fountain_regen_hp");
    var fight = new OfflineSkirmish(motion, 1, attacks, progression.respawn_base_sec,
        progression.respawn_per_minute_sec, progression.respawn_max_sec, Number(map, "max_match_sec"),
        lanes: lanes, guardian: guardian, recallData: recall, kits: kits, neutrals: neutral);
    if (!baseline)
    {
        neutral.RiverTactics = riverBot;
        fight.ConfigureBotTactics(tactics, style.laneCare, style.defenseFocus, style.waveSiege,
            style.keepMovingBeforeRiverSpawn, firstWaveOpening: profile is "opening" or "blessed" or "blessed-defend" or "blessed-window",
            blessedEscort: profile is "blessed" or "blessed-defend" or "blessed-window",
            reserveDefense: profile is "blessed-defend" or "blessed-window", activeSiegeOnly: profile == "blessed-window");
    }
    if (!ratiborOpening) fight.ConfigureBotScrimmage();
    fight.BotSkillPolicy = bot;
    fight.ConfigureTally(Number(map, "kill_credit_sec"), Number(map, "assist_sec"));
    fight.ConfigureBrush(brush, Number(map, "brush_reveal_sec"));
    fight.ConfigureHardControl(control);
    fight.ConfigureEconomy(econ, roles, coreZ, recall.FountainRadius, upgrades, (uint)seed);
    int guardians = 0, windows = 0, converts = 0, blessedTowers = 0, offlaneLosses = 0;
    long escortTicks = 0, guardTicks = 0;
    int maxEscorts = 0;
    var route = new int[2];
    var waiting = new bool[2];
    var converted = new bool[2];
    var waveUp = new bool[2];
    var deadTower = new bool[lanes.Objectives.BuildingCount];
    uint first = 0, firstBlood = 0;
    int kills13 = -1, kills30 = -1, laneSides13 = 0;
    int towersDown = 0;
    while (!fight.Ended)
    {
        bool bossAlive = guardian.Alive;
        for (int t = 0; t < 2; t++)
            waveUp[t] = waiting[t] && lanes.BlessedAnchor(t, route[t]) != null;
        fight.Advance(Vector2.Zero, false);
        if (bossAlive && !guardian.Alive)
        {
            guardians++;
            int team = guardian.LastWinningTeam;
            route[team] = guardian.Reward(team).Route;
            waiting[team] = lanes.BlessedSiegeTower(team, route[team]) >= 0;
            converted[team] = false;
            if (waiting[team]) windows++;
        }
        for (int t = 0; t < 2; t++)
        {
            var f = fight.BlessedFormationAt(t);
            escortTicks += f.escorts;
            maxEscorts = Math.Max(maxEscorts, f.escorts);
            if (f.guard >= 0) guardTicks++;
        }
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
            laneSides13 = BitOperations.PopCount((uint)occupied);
        }
        if (fight.TickIndex == 30 * MatchMotion.TickRate) kills30 = kills;
        for (int j = 0, countDown = 0; j < lanes.Objectives.BuildingCount; j++)
        {
            var tower = lanes.Objectives.BuildingAt(j);
            if (!tower.IsCore && tower.Health <= 0f)
            {
                if (first == 0) first = fight.TickIndex;
                if (++countDown > towersDown) towersDown = countDown;
                if (!deadTower[j])
                {
                    deadTower[j] = true;
                    int att = 1 - tower.Team;
                    float side = Math.Sign(tower.Position.X);
                    if (waveUp[att] && side == Math.Sign(lanes.RouteX(route[att])))
                    {
                        blessedTowers++;
                        if (!converted[att]) { converts++; converted[att] = true; }
                    }
                    if (waveUp[tower.Team] && side != Math.Sign(lanes.RouteX(route[tower.Team]))) offlaneLosses++;
                }
            }
        }
        for (int t = 0; t < 2; t++)
            if (waiting[t] && guardian.Reward(t).Remaining == 0 && lanes.BlessedAnchor(t, route[t]) == null)
                waiting[t] = false;
    }
    bool timeout = !lanes.Objectives.Winner.HasValue;
    if (timeout) timeouts++;
    if (!fight.WinningTeam.HasValue) ties++;
    durationMinutes += fight.TickIndex / (60.0 * MatchMotion.TickRate);
    int items = 0, level = 0;
    for (int j = 0; j < fight.PlayerCount; ++j)
    {
        level += fight.Economy!.Level(j);
        for (int slot = 0; slot < fight.Economy.SlotCount; slot++)
            if (fight.Economy.EquipmentAt(j, slot) > 0) items++;
    }
    Console.WriteLine(FormattableString.Invariant(
        $"{seed},{fight.TickIndex / 30.0:0.00},{fight.WinningTeam ?? -1},{(timeout ? 1 : 0)},{(first == 0 ? -1 : first / 30.0):0.00},{towersDown},{fight.Score(0)},{fight.Score(1)},{neutral.SpiritKills(0) + neutral.SpiritKills(1)},{neutral.CampKills},{level / (double)fight.PlayerCount:0.0},{items},{neutral.SpiritContests},{neutral.SpiritSpawns},{guardians},{(firstBlood == 0 ? -1 : firstBlood / 30.0):0.00},{kills13},{kills30},{laneSides13},{windows},{converts},{blessedTowers},{offlaneLosses},{escortTicks},{guardTicks},{maxEscorts}"));
}
Console.Error.WriteLine(FormattableString.Invariant(
    $"Unity {(baseline ? "without tactics" : profile)}: {count} games; {durationMinutes / count:0.00} min average; {timeouts} timeouts; {ties} draws. No device or balance acceptance claim."));

static float Number(JsonElement e, string property) => e.GetProperty(property).GetSingle();
static Vector2 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle());
sealed class HeroData
{
    public string role = "";
    public float hp_max = 0, move_speed = 0, body_radius = 0, attack_range = 0, attack_damage = 0, attack_cooldown = 0;
}

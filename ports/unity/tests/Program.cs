using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

if (args.Length != 3)
    throw new ArgumentException("Expected: <map.json> <hero_iskra.json> <godot-oracle.json>");

static JsonDocument Read(string path) => JsonDocument.Parse(File.ReadAllBytes(path));
static Vector2 XY(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle());
static MapMotion.Circle Obstacle(JsonElement e) => new(XY(e.GetProperty("pos")), e.GetProperty("radius").GetSingle());

using var map = Read(args[0]);
using var hero = Read(args[1]);
using var oracle = Read(args[2]);
var data = map.RootElement;
var obstacles = data.GetProperty("towers").EnumerateArray().Select(Obstacle).ToList();
obstacles.Add(Obstacle(data.GetProperty("strazh")));
obstacles.AddRange(data.GetProperty("stones").EnumerateArray().Select(Obstacle));
float coreZ = data.GetProperty("core_z").GetSingle();
float coreRadius = data.GetProperty("core_radius").GetSingle();
obstacles.Add(new(new(0f, -coreZ), coreRadius));
obstacles.Add(new(new(0f, coreZ), coreRadius));
var half = new Vector2(data.GetProperty("half_width").GetSingle(), data.GetProperty("half_length").GetSingle());
float margin = data.GetProperty("move_margin").GetSingle();
float body = hero.RootElement.GetProperty("body_radius").GetSingle();

const float toleranceMeters = 0.0001f;
var samples = 0;
var worst = 0f;
var caseCount = 0;
foreach (var entry in oracle.RootElement.GetProperty("paths").EnumerateArray())
{
    caseCount++;
    var start = XY(entry.GetProperty("pos"));
    var step = XY(entry.GetProperty("step"));
    var previous = start;
    var current = start;
    int tick = 0;
    foreach (var sample in entry.GetProperty("expected").EnumerateArray())
    {
        tick++;
        // Verify both the single-step port and the resulting trajectory.
        var expected = XY(sample);
        Vector2 single = MapMotion.Move(previous, step, body, obstacles, half, margin);
        current = MapMotion.Move(current, step, body, obstacles, half, margin);
        var delta = MathF.Max(Vector2.Distance(single, expected), Vector2.Distance(current, expected));
        if (!(delta <= toleranceMeters))
            throw new InvalidOperationException($"{entry.GetProperty("name").GetString()} tick {tick}: drift {delta} m");
        worst = MathF.Max(worst, delta);
        previous = expected;
        samples++;
    }
}
if (caseCount != 8 || samples != 301)
    throw new InvalidOperationException($"Unexpected oracle coverage: {caseCount} cases, {samples} ticks.");
Console.WriteLine($"PASS: {caseCount} scenarios, {samples} Godot/C# movement ticks, maximum drift {worst:G6} m.");

var matchFixture = oracle.RootElement.GetProperty("match");
var configDirectory = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
var roster = new List<MatchMotion.HeroSpec>();
foreach (var entry in matchFixture.GetProperty("roster").EnumerateArray())
{
    using var config = Read(Path.Combine(configDirectory, $"hero_{entry[3].GetString()}.json"));
    var spec = config.RootElement;
    roster.Add(new MatchMotion.HeroSpec(entry[0].GetInt32(), entry[1].GetInt32(), entry[2].GetSingle(),
        spec.GetProperty("hp_max").GetSingle(), spec.GetProperty("move_speed").GetSingle(),
        spec.GetProperty("body_radius").GetSingle()));
}

var match = new MatchMotion(roster, obstacles, half, margin,
    data.GetProperty("hero_spawn_z").GetSingle(), matchFixture.GetProperty("spawn_spacing").GetSingle());
var frameNumber = 0;
foreach (var frame in matchFixture.GetProperty("frames").EnumerateArray())
{
    if (frameNumber > 0)
    {
        var input = new Dictionary<int, Vector2>();
        foreach (var row in frame.GetProperty("inputs").EnumerateArray().Reverse())
            input.Add(row[0].GetInt32(), new Vector2(row[1].GetSingle(), row[2].GetSingle()));
        match.Advance(input);
    }

    var snapshot = match.CopyHeroes();
    var byId = snapshot.ToDictionary(x => x.Spec.Id);
    foreach (var expected in frame.GetProperty("expected").EnumerateArray())
    {
        var id = expected[0].GetInt32();
        var state = byId[id];
        var expectedPos = new Vector2(expected[3].GetSingle(), expected[4].GetSingle());
        var delta = Vector2.Distance(state.Position, expectedPos);
        var facing = MathF.Abs(state.Facing - expected[5].GetSingle());
        if (state.Spec.Team != expected[1].GetInt32() || state.Spec.MaxHealth != expected[2].GetSingle() ||
            !(delta <= toleranceMeters) || !(facing <= 0.0001f))
            throw new InvalidOperationException($"Roster movement divergence at {frameNumber}, hero {id}: {delta}, {facing}");
    }
    if (snapshot.Length != 10 || match.TickIndex != frameNumber)
        throw new InvalidOperationException("Bad tick or roster size.");
    frameNumber++;
}

if (frameNumber != 61)
    throw new InvalidOperationException("Expected 1 initial frame and 60 authoritative ticks.");

var before = match.CopyHeroes();
var safe = match.CopyHeroes();
safe[0] = default;
match.Advance(new Dictionary<int, Vector2> { [before[0].Spec.Id] = new(float.NaN, 1f), [-1] = Vector2.One });
var after = match.CopyHeroes();
if (before[0].Spec.Id != after[0].Spec.Id || before[0].Position != after[0].Position)
    throw new InvalidOperationException("Non-finite or unknown input affected server state.");
Console.WriteLine("PASS: Godot/C# 5v5 spawn and movement, 600 hero-ticks + input and snapshot isolation checks.");

static void Check(bool predicate, string purpose)
{
    if (!predicate) throw new InvalidOperationException(purpose);
}

static OfflineSkirmish Duel(float playerRange, float opponentDamage, BoltMotion.Config? bolt = null)
{
    var heroes = new List<MatchMotion.HeroSpec>();
    var weapons = new Dictionary<int, OfflineSkirmish.BasicAttack>();
    for (var team = 0; team < 2; team++)
    for (var slot = 0; slot < 5; slot++)
    {
        var id = team * 5 + slot + 1;
        heroes.Add(new MatchMotion.HeroSpec(id, team, slot * (team == 0 ? 1f : -1f), 100f, 0f, 0.6f));
        weapons[id] = new OfflineSkirmish.BasicAttack(id == 1 ? playerRange : 1f,
            id == 6 ? opponentDamage : 50f, 1f);
    }

    var mapMotion = new MatchMotion(heroes, Array.Empty<MapMotion.Circle>(), new Vector2(30f, 30f),
        0.5f, 0.75f, 3f);
    return new OfflineSkirmish(mapMotion, 1, weapons, 5f, 0f, 30f, 12f, bolt);
}

var fight = Duel(1f, 1f);
fight.Advance(Vector2.Zero, false);
Check(fight.PlayerAt(5).Health == 100f && fight.PlayerAt(0).LastShot == 0, "Manual attack must be held.");
fight.Advance(Vector2.Zero, true);
Check(fight.PlayerAt(5).Health == 50f && fight.PlayerAt(0).ShotTarget == 6,
    "Attack must use target edge and skip allies.");
for (var i = 0; i < 29; i++) fight.Advance(Vector2.Zero, true);
Check(fight.PlayerAt(5).Health == 50f, "Attack cannot repeat before cooldown.");
fight.Advance(Vector2.Zero, true);
var killed = fight.PlayerAt(5);
Check(!killed.Alive && fight.Score(0) == 1 && killed.RespawnAt == fight.TickIndex + 150u,
    "Death, score and respawn tick must be authoritative.");
while (fight.TickIndex < killed.RespawnAt - 1) fight.Advance(Vector2.Zero, false);
Check(!fight.PlayerAt(5).Alive, "Dead player may not appear a tick early.");
fight.Advance(Vector2.Zero, false);
Check(fight.PlayerAt(5).Alive && fight.PlayerAt(5).Health == 100f &&
      fight.PlayerAt(5).Hero.Position == new Vector2(0f, 0.75f), "Server revives at spawn with full HP.");

var outside = Duel(0.85f, 1f);
outside.Advance(Vector2.Zero, true);
Check(outside.PlayerAt(5).Health == 100f, "Out-of-range attack may not hit.");
while (!outside.Ended) outside.Advance(Vector2.Zero, false);
var finishTick = outside.TickIndex;
outside.Advance(Vector2.Zero, true);
Check(outside.TickIndex == finishTick, "Closed round must not accept further input.");
Console.WriteLine("PASS: offline hero combat, attack gate/range/cooldown, score, death/respawn, end-of-round.");

var specBolt = hero.RootElement.GetProperty("skills")[0];
var boltConfig = new BoltMotion.Config(specBolt.GetProperty("range").GetSingle(),
    specBolt.GetProperty("speed").GetSingle(), specBolt.GetProperty("radius").GetSingle(),
    specBolt.GetProperty("damage").GetSingle(), specBolt.GetProperty("spawn_offset").GetSingle(),
    specBolt.GetProperty("cooldown").GetSingle());
var boltFixture = oracle.RootElement.GetProperty("bolt");
var bolt = BoltMotion.Launch(XY(boltFixture.GetProperty("origin")), MathF.PI / 2f, Vector2.UnitY, boltConfig);
var targetPosition = XY(boltFixture.GetProperty("target"));
var targetHp = hero.RootElement.GetProperty("hp_max").GetSingle();
var liveBolt = true;
var hitTick = -1;
var boltTick = 0;
foreach (var entry in boltFixture.GetProperty("frames").EnumerateArray())
{
    boltTick++;
    if (liveBolt)
    {
        bolt = BoltMotion.Advance(bolt, boltConfig);
        if (BoltMotion.Touches(bolt, boltConfig, targetPosition, body))
        {
            targetHp -= boltConfig.Damage;
            liveBolt = false;
            hitTick = boltTick;
        }
        else liveBolt = bolt.Life > 0;
    }
    var expectedBolt = entry.GetProperty("position");
    Check(liveBolt == (expectedBolt.GetArrayLength() == 2), "Bolt presence diverges from Godot.");
    if (liveBolt)
        Check(Vector2.Distance(bolt.Position, XY(expectedBolt)) < toleranceMeters, "Bolt position diverges from Godot.");
    Check(targetHp == entry.GetProperty("target_hp").GetSingle(), "Bolt damage or impact timing differs from Godot.");
}
Check(hitTick > 0, "Expected the original projectile to hit the enemy.");
var noAim = BoltMotion.Launch(Vector2.Zero, MathF.PI / 2f, new Vector2(float.NaN, 0), boltConfig);
Check(Vector2.Distance(noAim.Direction, Vector2.UnitY) < toleranceMeters, "Invalid aim must use authoritative facing.");
var spellDuel = Duel(1f, 1f, boltConfig);
spellDuel.Advance(Vector2.Zero, false, castBolt: true, boltAim: Vector2.UnitY);
Check(spellDuel.PlayerAt(5).Health == 0f && spellDuel.BoltCount == 0 && spellDuel.BoltCastTick == 1,
    "The spell must do authoritative damage without a basic attack.");
spellDuel.Advance(Vector2.Zero, false, castBolt: true);
Check(spellDuel.BoltCastTick == 1 && spellDuel.BoltCooldown > 0f, "Spell cannot be recast during cooldown.");
Console.WriteLine($"PASS: Iskra bolt matches Godot trajectory and damage, impact at tick {hitTick}; cast/cooldown and invalid aim checked.");

var specChain = hero.RootElement.GetProperty("skills")[1];
var chainConfig = new SkillTiming.TargetSpec(specChain.GetProperty("range").GetSingle(),
    specChain.GetProperty("damage").GetSingle(), specChain.GetProperty("stun_sec").GetSingle(),
    specChain.GetProperty("cooldown").GetSingle());
var specField = hero.RootElement.GetProperty("skills")[2];
var fieldConfig = new SkillTiming.FieldSpec(specField.GetProperty("range").GetSingle(),
    specField.GetProperty("place_frac").GetSingle(), specField.GetProperty("radius").GetSingle(),
    specField.GetProperty("damage").GetSingle(), specField.GetProperty("windup_sec").GetSingle(),
    specField.GetProperty("dot_sec").GetSingle(), specField.GetProperty("cooldown").GetSingle());
var entries = new List<MatchMotion.HeroSpec>();
var emptyAttacks = new Dictionary<int, OfflineSkirmish.BasicAttack>();
for (var i = 0; i < 10; i++)
{
    int slot = i % 5;
    entries.Add(new(i + 1, i / 5, i < 5 ? slot : -slot, 900f, 0f, .6f));
    emptyAttacks.Add(i + 1, new OfflineSkirmish.BasicAttack(.15f, 1f, 1f));
}
foreach (var skill in new[] {2, 3})
{
    var t = new MatchMotion(entries, Array.Empty<MapMotion.Circle>(), half, margin, 4f, 3f);
    var s = new OfflineSkirmish(t, 1, emptyAttacks, 5f, 0f, 30f, 20f, boltConfig, chainConfig, fieldConfig);
    var extra = oracle.RootElement.GetProperty("extras").GetProperty(skill.ToString());
    var tick = 0;
    foreach (var target in extra.EnumerateArray())
    {
        s.Advance(Vector2.Zero, false, extraSkill: tick++ == 0 ? skill : 0);
        Check(MathF.Abs(target.GetSingle() - s.PlayerAt(5).Health) < .008f, $"Godot/Unity HP mismatch in skill {skill}, tick {tick}.");
    }
    Check(skill == 2 ? s.ChainCastTick == 1 : s.FieldCastTick == 1, "Expected confirmed cast state.");
}
Console.WriteLine("PASS: Iskra Chain and Field match Godot target HP for 180 ticks; includes Field windup and end.");

// Aiming must select the matching target, place ground effects where shown, and never burn a rejected tap.
OfflineSkirmish AimMatch(float spawnZ) => new OfflineSkirmish(
    new MatchMotion(entries, Array.Empty<MapMotion.Circle>(), half, margin, spawnZ, 3f),
    1, emptyAttacks, 5f, 0f, 30f, 20f, boltConfig, chainConfig, fieldConfig);
var aimedChain = AimMatch(2f);
var chainAim = new Vector2(-6f, 4f);
Check(aimedChain.TryAimPreview(2, chainAim, out var chainEnd, out _) &&
    chainEnd == aimedChain.PlayerAt(7).Hero.Position, "Chain preview must follow aimed target rather than nearest.");
aimedChain.Advance(Vector2.Zero, false, extraSkill: 2, extraAim: chainAim);
Check(aimedChain.PlayerAt(7).Health == 900f - chainConfig.Damage && aimedChain.PlayerAt(5).Health == 900f,
    "Chain cast must affect only its previewed target.");
var aimedField = AimMatch(2f);
var fieldAim = new Vector2(.35f, 0);
Check(aimedField.TryAimPreview(3, fieldAim, out var fieldEnd, out var previewRadius) &&
    Vector2.Distance(fieldEnd, aimedField.PlayerAt(0).Hero.Position + Vector2.UnitX * fieldConfig.Range * .35f) < .001f &&
    previewRadius == fieldConfig.Radius, "Field preview must use the fractional drag and real radius.");
aimedField.Advance(Vector2.Zero, false, extraSkill: 3, extraAim: fieldAim);
Check(aimedField.FieldAt(0).Center == fieldEnd, "Actual field must be placed where it was previewed.");
var outOfRange = AimMatch(9f);
Check(!outOfRange.TryTapAim(1, out _) && !outOfRange.TryTapAim(2, out _) && !outOfRange.TryTapAim(3, out _),
    "Tapping must not select a target outside the spell range.");
outOfRange.Advance(Vector2.Zero, false, extraSkill: 2, extraAim: Vector2.UnitY);
Check(outOfRange.ChainCastTick == 0 && outOfRange.ChainCooldown == 0f, "Rejected target cast must not consume cooldown.");
Console.WriteLine("PASS: aimed Chain targets the previewed foe, aimed Field matches drag, out-of-range taps reject.");

// Granit abilities use the unchanged JSON balance and the same match tick as normal attacks.
using var granitData = Read(Path.Combine(configDirectory, "hero_granit.json"));
var granitSkills = granitData.RootElement.GetProperty("skills");
float GranitValue(int skill, string key) => granitSkills[skill].GetProperty(key).GetSingle();
var ram = new SkillTiming.TargetSpec(GranitValue(0, "range"), GranitValue(0, "damage"), GranitValue(0, "stun_sec"),
    GranitValue(0, "cooldown"));
var quake = new SkillTiming.FieldSpec(GranitValue(2, "range"), GranitValue(2, "place_frac"), GranitValue(2, "radius"),
    GranitValue(2, "damage"), GranitValue(2, "windup_sec"), GranitValue(2, "dot_sec"), GranitValue(2, "cooldown"));
var granit = new OfflineSkirmish.GranitSpec(ram, GranitValue(0, "radius"), GranitValue(1, "amount"),
    GranitValue(1, "duration_sec"), GranitValue(1, "cooldown"), quake, GranitValue(2, "slow_sec"), GranitValue(2, "slow_mult"));
OfflineSkirmish GranitMatch(float spawnZ, MapMotion.Circle[]? obstacles = null) => new OfflineSkirmish(
    new MatchMotion(entries, obstacles ?? Array.Empty<MapMotion.Circle>(), half, margin, spawnZ, 5f),
    1, emptyAttacks, 5f, 0f, 30f, 20f, granit: granit);
var ramMatch = GranitMatch(3.2f);
Check(ramMatch.TryAimPreview(1, Vector2.UnitY, out var ramEnd, out _), "Ram should show landing position.");
ramMatch.Advance(Vector2.Zero, false, castBolt: true, boltAim: Vector2.UnitY);
Check(ramMatch.SkillCue(1) == 1 && ramMatch.PlayerAt(5).Health == 900f - ram.Damage &&
    ramMatch.PlayerAt(5).LastShot == 0 && Vector2.Distance(ramMatch.PlayerAt(0).Hero.Position, ramEnd) < .001f,
    "Ram should land at preview, damage and interrupt the nearby enemy.");
ramMatch.Advance(Vector2.Zero, false, castBolt: true, boltAim: -Vector2.UnitY);
Check(ramMatch.SkillCue(1) == 1 && ramMatch.SkillCooldown(1) > 0f, "Ram cooldown should block a repeat cast.");
var obstacleMatch = GranitMatch(3.2f, new[] { new MapMotion.Circle(Vector2.Zero, 1.4f) });
obstacleMatch.Advance(Vector2.Zero, false, castBolt: true, boltAim: Vector2.UnitY);
Check(obstacleMatch.PlayerAt(0).Hero.Position.Y < 0 && obstacleMatch.PlayerAt(5).Health == 900f,
    "Ram must not tunnel through obstacles or hit beyond its landing radius.");
var shieldMatch = GranitMatch(.32f);
shieldMatch.Advance(Vector2.Zero, false, extraSkill: 2);
Check(shieldMatch.SkillCue(2) == 1 && shieldMatch.PlayerAt(5).LastShot == 1 &&
    shieldMatch.PlayerAt(0).Health == 900f && shieldMatch.PlayerAt(0).Shield == granit.Shield - 1f,
    "Stone Skin must absorb the incoming attack before HP is damaged.");
while (shieldMatch.TickIndex < 1 + SkillTiming.Ticks(granit.ShieldDuration)) shieldMatch.Advance(Vector2.Zero, false);
Check(shieldMatch.PlayerAt(0).Shield == 0f && shieldMatch.PlayerAt(0).Health < 900f, "Shield must expire on the exact tick.");
var quakeMatch = GranitMatch(1.3f);
quakeMatch.Advance(Vector2.Zero, false, extraSkill: 3, extraAim: Vector2.UnitX);
Check(quakeMatch.SkillCue(3) == 1 && Vector2.Distance(quakeMatch.FieldAt(0).Center, quakeMatch.PlayerAt(0).Hero.Position) < .001f &&
    quakeMatch.PlayerAt(5).Health == 900f, "Quake must stay centered on Granit even if aimed; windup does no damage.");
var quakeStart = 1 + SkillTiming.Ticks(quake.Windup);
while (quakeMatch.TickIndex < quakeStart) quakeMatch.Advance(Vector2.Zero, false);
Check(quakeMatch.PlayerAt(5).Health < 900f, "Quake first damage must land at the end of windup.");
while (quakeMatch.FieldCount > 0) quakeMatch.Advance(Vector2.Zero, false);
Check(MathF.Abs(quakeMatch.PlayerAt(5).Health - (900f - quake.Damage)) < .01f,
    "Quake must deal original total damage, then stop.");
Console.WriteLine("PASS: Granit Ram collision/stun/cooldown, Stone Skin absorption/expiration, Quake center/windup/DoT.");

// Regression against the shipped map/config: first wave and paired tower gates.
using var creepData = Read(Path.Combine(configDirectory, "creep.json"));
using var towerData = Read(Path.Combine(configDirectory, "tower.json"));
using var coreData = Read(Path.Combine(configDirectory, "core.json"));
var creep = creepData.RootElement;
var tower = towerData.RootElement;
var core = coreData.RootElement;
static float N(JsonElement obj, string key) => obj.GetProperty(key).GetSingle();
var firstWave = (uint)Math.Round(N(creep, "first_wave_sec") * MatchMotion.TickRate);
var interval = N(creep, "wave_interval_sec");
if (LaneObjectives.IsWaveTick(firstWave - 1, N(creep, "first_wave_sec"), interval) ||
    !LaneObjectives.IsWaveTick(firstWave, N(creep, "first_wave_sec"), interval) ||
    !LaneObjectives.IsWaveTick(firstWave + (uint)(interval * MatchMotion.TickRate), N(creep, "first_wave_sec"), interval) ||
    LaneObjectives.IsWaveTick(firstWave + 1, N(creep, "first_wave_sec"), interval))
    throw new InvalidOperationException("Bad wave cadence.");
var spawns = new List<LaneObjectives.WaveSpawn>();
LaneObjectives.FillWave(spawns, creep.GetProperty("lanes").EnumerateArray().Select(x => x.GetSingle()).ToArray(),
    (int)N(creep, "per_wave"), N(creep, "wave_gap_x"), N(creep, "spawn_offset"), N(creep, "lane_spawn_frac"),
    coreZ, half, margin, N(creep, "hp_max"), firstWave, N(creep, "late_start_sec"), N(creep, "late_per_min_frac"), N(creep, "late_max_mult"));
if (spawns.Count != 12 || spawns.Take(6).Any(s => s.Team != 0 || s.Health != 300) ||
    spawns.Take(6).Zip(spawns.Skip(6)).Any(pair => pair.Second.Team != 1 || pair.First.Lane != pair.Second.Lane ||
        pair.First.Position.X != pair.Second.Position.X || pair.First.Position.Y != -pair.Second.Position.Y))
    throw new InvalidOperationException("Wave spawns must mirror both teams.");
var buildings = data.GetProperty("towers").EnumerateArray().Select(t =>
    new LaneObjectives.Building(t.GetProperty("team").GetInt32(), XY(t.GetProperty("pos")), N(tower, "hp_max"),
        false, t.GetProperty("inner").GetBoolean())).ToList();
buildings.Add(new(0, new(0, -coreZ), N(core, "hp_max"), true, false));
buildings.Add(new(1, new(0, coreZ), N(core, "hp_max"), true, false));
var objectives = new LaneObjectives(buildings, tower.GetProperty("gates").GetBoolean(),
    N(tower, "hero_damage_mult_without_creeps"), N(tower, "creep_damage_mult"),
    N(core, "creep_damage_mult"), N(tower, "early_guard_sec"), N(tower, "early_guard_mult"));
if (objectives.Hit(6, 0, 100, false, true, 1) != 0 ||
    objectives.Hit(9, 0, 100, true, true, 1) != 0 ||
    MathF.Abs(objectives.Hit(4, 0, 100, false, false, 1) - 20) > .001f ||
    MathF.Abs(objectives.Hit(5, 0, 100, true, true, 1) - 30) > .001f)
    throw new InvalidOperationException("Protection, early protection or wave fortification mismatch.");
objectives.Hit(4, 0, 10000, false, true, 1);
if (!objectives.IsProtected(6)) throw new InvalidOperationException("Both outer towers must fall.");
objectives.Hit(5, 0, 10000, false, true, 1);
objectives.Hit(6, 0, 10000, false, true, 1);
if (objectives.IsProtected(6) || !objectives.IsProtected(9)) throw new InvalidOperationException("Tier gates mismatch.");
objectives.Hit(7, 0, 10000, false, true, 1);
objectives.Hit(9, 0, 10000, false, true, 1);
if (objectives.Winner != 0 || objectives.Hit(0, 1, 10000, false, true, 2) != 0)
    throw new InvalidOperationException("Destroying an exposed core ends the match.");
Console.WriteLine("PASS: mirrored 12-creep wave, cadence, fortification, paired tower protection and core victory.");

// Exercise the whole offline tick path, not only the isolated helpers.
var laneCfg = new LaneCombat.CreepData
{
    enabled = true, per_wave = (int)N(creep, "per_wave"),
    lanes = creep.GetProperty("lanes").EnumerateArray().Select(x => x.GetSingle()).ToArray(),
    first_wave_sec = N(creep, "first_wave_sec"), wave_interval_sec = interval,
    wave_gap_x = N(creep, "wave_gap_x"), spawn_offset = N(creep, "spawn_offset"),
    lane_spawn_frac = N(creep, "lane_spawn_frac"), hp_max = N(creep, "hp_max"),
    move_speed = N(creep, "move_speed"), body_radius = N(creep, "body_radius"),
    attack_range = N(creep, "attack_range"), attack_damage = N(creep, "attack_damage"),
    attack_cooldown = N(creep, "attack_cooldown"), aggro_range = N(creep, "aggro_range"),
    late_start_sec = N(creep, "late_start_sec"), late_per_min_frac = N(creep, "late_per_min_frac"),
    late_max_mult = N(creep, "late_max_mult")
};
static LaneCombat.DefenseData Defense(JsonElement d) => new()
{
    hp_max = N(d, "hp_max"), attack_range = N(d, "attack_range"), attack_damage = N(d, "attack_damage"),
    attack_cooldown = N(d, "attack_cooldown"), creep_damage_mult = N(d, "creep_damage_mult")
};
var td = Defense(tower);
td.gates = true;
td.fortify_radius = N(tower, "fortify_radius");
td.hero_damage_mult_without_creeps = N(tower, "hero_damage_mult_without_creeps");
td.early_guard_sec = N(tower, "early_guard_sec");
td.early_guard_mult = N(tower, "early_guard_mult");
td.hero_ramp_per_hit = N(tower, "hero_ramp_per_hit");
td.hero_ramp_max = N(tower, "hero_ramp_max");
var cd = Defense(core);
var laneBattle = new LaneCombat(buildings,
    data.GetProperty("towers").EnumerateArray().Select(t => N(t, "radius")).Concat(new[] { coreRadius, coreRadius }).ToArray(),
    laneCfg, td, cd, coreZ);
var blueApproach = new Vector2(-5f, 4.5f);
Check(OfflineSkirmish.JoinLane(Vector2.Zero, new Vector2(-5f, 12.5f), Vector2.UnitY, -5f, 6f, 1.2f) ==
    new Vector2(-5f, 2f), "Bot joins its assigned lane on a long approach");
Check(OfflineSkirmish.JoinLane(new Vector2(-5f, 0f), new Vector2(-5f, 12.5f), Vector2.UnitY, -5f, 6f, 1.2f) ==
    Vector2.UnitY, "Bot already in lane keeps its attack approach");
Check(laneBattle.TryBotSiegeGoal(0, Vector2.Zero, -5f, 12f, out var siegeGoal, out _) &&
    siegeGoal == new Vector2(-5f, 12.5f), "Bot chooses a live outer tower on its lane, not a gated tower");
Check(laneBattle.BotRespectTowers(0, blueApproach, Vector2.UnitY, 7f, .15f) == Vector2.Zero &&
    laneBattle.BotRespectTowers(0, new Vector2(-5f, 6.5f), Vector2.UnitY, 7f, .15f).Y < 0f,
    "Unsupported bot stops at enemy tower edge and withdraws if already inside");
Check(laneBattle.BotNearThreatenedTower(0, Vector2.Zero, new Vector2(-5f, -9f), 18f, 7f) &&
    !laneBattle.BotNearThreatenedTower(0, Vector2.Zero, new Vector2(-5f, 12f), 18f, 7f),
    "Defensive focus only extends toward a nearby friendly tower under threat");
Check(!laneBattle.TryBotWaveSiege(0, blueApproach, -5f, 7f, 6f, out _), "Unsupported tower cannot be scheduled for wave siege");
Check(laneBattle.BotWaitForFirstWave(0, -5f, 6.5f, SkillTiming.Ticks(laneCfg.first_wave_sec) - 1) &&
    laneBattle.BotWaitForFirstWave(1, 5f, 6.5f, SkillTiming.Ticks(laneCfg.first_wave_sec) - 1),
    "Both teams stage on their assigned lane before their first wave");
Check(!laneBattle.BotWaitForFirstWave(0, 0f, 6.5f, 1) &&
    !laneBattle.BotWaitForFirstWave(0, -5f, 6.5f, SkillTiming.Ticks(laneCfg.first_wave_sec + laneCfg.wave_interval_sec)),
    "Lane opening never traps bots on a missing route or with an intercepted wave");
var played = new OfflineSkirmish(new MatchMotion(roster, obstacles, half, margin,
    N(data, "hero_spawn_z"), matchFixture.GetProperty("spawn_spacing").GetSingle()),
    roster.First(h => h.Team == 0).Id, roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(3f, 85f, 0.9f)),
    7f, 0.8f, 30f, 600f, lanes: laneBattle);
for (var i = 0u; i < firstWave - 1; i++) played.Advance(Vector2.Zero, false);
if (laneBattle.Creeps.Count != 0) throw new InvalidOperationException("Wave appeared before schedule in match.");
played.Advance(Vector2.Zero, false);
if (laneBattle.Creeps.Count != 12) throw new InvalidOperationException("First wave was not injected into live match.");
if (laneBattle.Creeps.Select(c => c.Id).Distinct().Count() != 12 ||
    laneBattle.Creeps.Any(c => !(MathF.Abs(c.Facing.LengthSquared() - 1f) <= .0001f)))
    throw new InvalidOperationException("Bad render identities or spawn facing.");
var startLane = laneBattle.Creeps[0].Position;
for (var i = 0; i < 30; i++) played.Advance(Vector2.Zero, false);
if (laneBattle.Creeps[0].Position.Y <= startLane.Y) throw new InvalidOperationException("Live creep did not advance.");
bool sawAttackCue = false;
for (var i = 0; i < 1300 && !played.Ended; i++)
{
    played.Advance(Vector2.Zero, false);
    sawAttackCue |= laneBattle.Creeps.Any(c => c.AttackTick == played.TickIndex);
}
if (!sawAttackCue) throw new InvalidOperationException("No attack cue available for creep animation.");
bool buildingDamaged = Enumerable.Range(0, laneBattle.Objectives.BuildingCount).Any(i =>
    laneBattle.Objectives.BuildingAt(i).Health < laneBattle.Objectives.BuildingAt(i).MaxHealth);
if (!buildingDamaged) throw new InvalidOperationException("No structure damage in simulated offline opening.");

var siegePractice = new LaneCombat(buildings,
    data.GetProperty("towers").EnumerateArray().Select(t => N(t, "radius")).Concat(new[] { coreRadius, coreRadius }).ToArray(),
    laneCfg, td, cd, coreZ);
var siegeMatch = new OfflineSkirmish(new MatchMotion(roster, obstacles, half, margin,
    N(data, "hero_spawn_z"), matchFixture.GetProperty("spawn_spacing").GetSingle()),
    roster.First(h => h.Team == 0).Id, roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(3f, 85f, .9f)),
    7f, .8f, 30f, 600f, lanes: siegePractice);
for (uint i = 0; i < firstWave; i++) siegeMatch.Advance(Vector2.Zero, false);
var waveCover = siegePractice.Creeps.First(c => c.Team == 0 && c.Route == 0);
Check(siegePractice.BotWaitForFirstWave(0, -5f, 6.5f, firstWave),
    "Spawn alone does not release an opening bot before the allied creep reaches staging");
waveCover.Position = new Vector2(-5f, 6.5f);
Check(!siegePractice.BotWaitForFirstWave(0, -5f, 6.5f, firstWave) &&
    siegePractice.BotWaitForFirstWave(0, 5f, 6.5f, firstWave) &&
    siegePractice.BotWaitForFirstWave(1, -5f, 6.5f, firstWave),
    "Only a live allied creep on that lane releases its opening bots");
Check(siegePractice.BotRespectTowers(0, blueApproach, Vector2.UnitY, 7f, .15f) == Vector2.UnitY &&
    siegePractice.TryBotWaveSiege(0, blueApproach, -5f, 7f, 6f, out int pushIndex) && pushIndex == 4,
    "A live friendly wave makes its exposed left tower a valid siege target");
var blueHitter = new MatchMotion.HeroState(roster.First(h => h.Team == 0), new Vector2(-5f, 9.5f), 0f);
Check(siegePractice.TryBotWaveHit(blueHitter, 4, 3f, 85f, firstWave, 7f), "Supported siege actually deals tower damage");
waveCover.Health = 0f;
Check(!siegePractice.TryBotWaveHit(blueHitter, 4, 3f, 85f, firstWave, 7f) &&
    !siegePractice.TryBotWaveSiege(0, blueApproach, -5f, 7f, 6f, out _), "Siege stops if its last friendly creep dies");
Console.WriteLine("PASS: assigned lanes, defensive focus, tower caution and wave siege revalidation.");

// Test a core end through the actual hero-input path on a small, exposed fixture.
var openCore = new LaneCombat(new[] { new LaneObjectives.Building(1, new(0, -23f), 1f, true, false) },
    new[] { coreRadius }, new LaneCombat.CreepData(), td, cd, coreZ);
var finish = new OfflineSkirmish(new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), half, margin,
    N(data, "hero_spawn_z"), matchFixture.GetProperty("spawn_spacing").GetSingle()),
    roster.First(h => h.Team == 0).Id, roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(10f, 85f, .9f)),
    7f, .8f, 30f, 600f, lanes: openCore);
finish.Advance(Vector2.Zero, true);
if (!finish.Ended || finish.WinningTeam != 0) throw new InvalidOperationException("Exposed core kill did not end live match.");
uint finalTick = finish.TickIndex;
finish.Advance(Vector2.One, true);
if (finish.TickIndex != finalTick) throw new InvalidOperationException("Sim advanced after core defeat.");
Console.WriteLine("PASS: live offline tick spawns and moves wave, structures take damage, and a core kill ends the round.");

// Guardian boss timings and rewards use unchanged original balance.
using var guardianConfig = Read(Path.Combine(configDirectory, "strazh.json"));
GuardianEncounter.Data BossData() => JsonSerializer.Deserialize<GuardianEncounter.Data>(
    guardianConfig.RootElement.GetRawText(), new JsonSerializerOptions { IncludeFields = true })!;
var guardianData = BossData();
Check(guardianData.spawn_sec == 300 && guardianData.respawn_sec == 180, "Unexpected Guardian balance data.");
var guardianBody = data.GetProperty("strazh");
var exactBoss = new GuardianEncounter(guardianData, Vector2.Zero, N(guardianBody, "radius"), N(guardianBody, "lair_radius"));
var originalBossMatch = new OfflineSkirmish(new MatchMotion(entries, Array.Empty<MapMotion.Circle>(), half, margin, 5f, 5f),
    1, emptyAttacks, 5f, 0f, 30f, 600f, guardian: exactBoss);
var birth = exactBoss.NextSpawn;
while (originalBossMatch.TickIndex < birth - 1) originalBossMatch.Advance(Vector2.Zero, false);
Check(!exactBoss.Alive && !exactBoss.ReceiveHit(originalBossMatch, originalBossMatch.PlayerAt(0).Hero, 9999f),
    "Guardian cannot be damaged before 5:00.");
originalBossMatch.Advance(Vector2.Zero, false);
Check(exactBoss.Health == guardianData.hp_max && exactBoss.Phase == GuardianEncounter.Stance.Windup,
    "Guardian should spawn on tick 9000 and wake on a nearby hero.");
var strike = exactBoss.PhaseEnd;
while (originalBossMatch.TickIndex < strike - 1) originalBossMatch.Advance(Vector2.Zero, false);
Check(originalBossMatch.PlayerAt(0).Health == 900f, "Guardian must telegraph before applying damage.");
originalBossMatch.Advance(Vector2.Zero, false);
Check(originalBossMatch.PlayerAt(0).Health == 900f - guardianData.attack_damage &&
    originalBossMatch.PlayerAt(5).Health == 900f && exactBoss.Phase == GuardianEncounter.Stance.Impact,
    "Sector must hit the facing side only and only at impact.");
originalBossMatch.Advance(Vector2.Zero, false);
Check(originalBossMatch.PlayerAt(0).Health == 900f - guardianData.attack_damage, "Impact must not apply twice.");
var distant = new MatchMotion.HeroState(originalBossMatch.PlayerAt(0).Hero.Spec, new Vector2(30f, 0), 0);
Check(!exactBoss.ReceiveHit(originalBossMatch, distant, 9999f), "Guardian must reject damage from outside retaliation reach.");

var dodgeCfg = BossData();
dodgeCfg.spawn_sec = 0;
var dodgeBoss = new GuardianEncounter(dodgeCfg, Vector2.Zero, N(guardianBody, "radius"), N(guardianBody, "lair_radius"));
var dodger = entries.Select(h => h.Id == 1
    ? new MatchMotion.HeroSpec(h.Id, h.Team, h.Slot, h.MaxHealth, 18f, h.BodyRadius) : h).ToList();
var dodge = new OfflineSkirmish(new MatchMotion(dodger, Array.Empty<MapMotion.Circle>(), half, margin, 5f, 5f),
    1, emptyAttacks, 5f, 0f, 30f, 20f, guardian: dodgeBoss);
dodge.Advance(Vector2.Zero, false);
float lockedHeading = dodgeBoss.Facing;
while (dodge.TickIndex < dodgeBoss.PhaseEnd && dodgeBoss.Phase == GuardianEncounter.Stance.Windup)
    dodge.Advance(Vector2.UnitX, false);
Check(dodge.PlayerAt(0).Health == 900f && dodgeBoss.Facing == lockedHeading &&
    dodgeBoss.Phase == GuardianEncounter.Stance.Impact, "Leaving the locked sector during windup must dodge the strike.");

var blessingCfg = BossData();
blessingCfg.spawn_sec = 0;
var blessingBoss = new GuardianEncounter(blessingCfg, Vector2.Zero, N(guardianBody, "radius"), N(guardianBody, "lair_radius"));
laneCfg.first_wave_sec = 1f;
laneCfg.wave_interval_sec = 1f;
var blessingLanes = new LaneCombat(buildings,
    data.GetProperty("towers").EnumerateArray().Select(t => N(t, "radius")).Concat(new[] { coreRadius, coreRadius }).ToArray(),
    laneCfg, td, cd, coreZ);
var blessingMatch = new OfflineSkirmish(new MatchMotion(entries, Array.Empty<MapMotion.Circle>(), half, margin, 5f, 5f),
    1, emptyAttacks, 5f, 0f, 30f, 20f, lanes: blessingLanes, guardian: blessingBoss);
using var escortBotJson = Read(Path.Combine(configDirectory, "bot.json"));
var escortTactics = JsonSerializer.Deserialize<OfflineSkirmish.TacticsRules>(
    escortBotJson.RootElement.GetRawText(), new JsonSerializerOptions { IncludeFields = true })!;
blessingMatch.ConfigureBotTactics(escortTactics, laneCare: true, waveSiege: true, blessedEscort: true);
blessingMatch.Advance(Vector2.Zero, false);
Check(blessingBoss.ReceiveHit(blessingMatch, blessingMatch.PlayerAt(0).Hero, blessingBoss.MaxHealth),
    "A valid hit must defeat the Guardian.");
Check(!blessingBoss.Alive && blessingBoss.NextSpawn == blessingMatch.TickIndex + SkillTiming.Ticks(blessingCfg.respawn_sec) &&
    blessingBoss.LastWinningTeam == 0 && blessingBoss.Reward(0).Selecting &&
    blessingBoss.Reward(1).Remaining == 0, "Only the last hitter's team receives blessing and the boss waits three minutes.");
Check(!blessingMatch.ChooseBlessingRoute(-1) && blessingMatch.ChooseBlessingRoute(1) &&
    !blessingMatch.ChooseBlessingRoute(0), "Lane choice validates range and cannot be changed after confirmation.");
while (blessingMatch.TickIndex < 4 * MatchMotion.TickRate) blessingMatch.Advance(Vector2.Zero, false);
var blessed = blessingLanes.Creeps.Where(c => c.Empowered).ToList();
Check(blessed.Count == blessingCfg.blessing_waves * laneCfg.per_wave && blessed.All(c => c.Team == 0 && c.Lane == 1) &&
    blessed.Count(c => c.Banner) == 1 && blessed.Last().Banner && blessingBoss.Reward(0).Remaining == 0 &&
    blessingLanes.Objectives.IsProtected(6), "Exactly three waves, last creep a Banner, no bypass to tower gates.");
var escortLead = blessingLanes.BlessedAnchor(0, 1);
Check(escortLead is {Banner: true} && blessingLanes.BlessedAnchor(0, 0) == null &&
    blessingLanes.BlessedAnchor(1, 1) == null, "Escort picks its live Banner and does not borrow another route or team.");
escortLead!.Position = new Vector2(5f, -4f);
blessingMatch.Advance(Vector2.Zero, false);
Check(blessingMatch.BlessedFormationAt(0).escorts is > 0 and <= 3 &&
    blessingMatch.Intent(0) != OfflineSkirmish.BotIntent.Escort, "At most three bots escort without commandeering the human.");
int escortTower = blessingLanes.BlessedSiegeTower(0, 1);
Check(escortTower >= 0 && !blessingLanes.Objectives.IsProtected(escortTower), "Escort targets the next ungated tower on its route.");
var escortAt = blessingLanes.Objectives.BuildingAt(escortTower).Position;
escortLead.Position = escortAt;
var escortHitter = new MatchMotion.HeroState(entries[1], escortAt - new Vector2(0f, 2f), 0f);
Check(blessingLanes.TryBlessedSiegeHit(escortHitter, escortTower, 2f, 20f, blessingMatch.TickIndex, 1, 7.5f, 7f),
    "Live friendly blessed cover allows a siege attack.");
blessingMatch.Advance(Vector2.Zero, false);
Check(blessingMatch.BlessedFormationAt(1).guard >= 0 && blessingMatch.BlessedFormationAt(1).escorts == 0,
    "The other team reserves a defender against the incoming blessed wave even without its own blessing.");
escortLead.Health = 0f;
Check(!blessingLanes.TryBlessedSiegeHit(escortHitter, escortTower, 2f, 20f, blessingMatch.TickIndex, 1, 7.5f, 7f),
    "A fallen Banner leaves no siege cover if no other empowered creep is nearby.");
Console.WriteLine("PASS: bounded escort, Banner preference, guarded defense and immediate cover revalidation.");


while (originalBossMatch.TickIndex < 10000) originalBossMatch.Advance(Vector2.Zero, false);
Check(exactBoss.ReceiveHit(originalBossMatch, originalBossMatch.PlayerAt(0).Hero, exactBoss.MaxHealth),
    "Guardian can be killed after initial combat.");
var nextBirth = exactBoss.NextSpawn;
while (originalBossMatch.TickIndex < nextBirth - 1) originalBossMatch.Advance(Vector2.Zero, false);
Check(!exactBoss.Alive, "Guardian must wait before respawn.");
originalBossMatch.Advance(Vector2.Zero, false);
Check(exactBoss.Alive && exactBoss.MaxHealth > guardianData.hp_max, "Later respawn should scale with match time.");
Console.WriteLine("PASS: live Guardian 5:00 spawn, locked dodgeable sector, range protection, last-hit team, respawn, three blessed waves and Banner.");

var manualCfg = BossData();
manualCfg.spawn_sec = 0;
manualCfg.hp_max = 100f; // Fixture only; actual JSON remains unchanged.
var manualBoss = new GuardianEncounter(manualCfg, Vector2.Zero, N(guardianBody, "radius"), N(guardianBody, "lair_radius"));
var testWeapons = new Dictionary<int, OfflineSkirmish.BasicAttack>(emptyAttacks) { [1] = new(4f, 60f, 1f) };
var manual = new OfflineSkirmish(new MatchMotion(entries, Array.Empty<MapMotion.Circle>(), half, margin, 5f, 5f),
    1, testWeapons, 5f, 0f, 30f, 20f, guardian: manualBoss);
manual.Advance(Vector2.Zero, true);
Check(MathF.Abs(manualBoss.Health - (manualBoss.MaxHealth - 60f)) < .001f && manual.PlayerAt(0).LastShot == 1, "Manual attack must find the awakened Guardian.");
while (manual.TickIndex < 31) manual.Advance(Vector2.Zero, true);
Check(!manualBoss.Alive && manualBoss.LastWinningTeam == 0 && manual.Score(0) == 0,
    "The basic attack must defeat the Guardian without inflating the hero kill score.");
while (!manual.Ended) manual.Advance(Vector2.Zero, false);
Check(manualBoss.Reward(0).Remaining == 0, "Blessing expires at match end even when unspent.");
Console.WriteLine("PASS: live player-input autoattack, last hit separate from hero K/D/A, blessing expires correctly.");

using (var recallJson = Read(Path.Combine(configDirectory, "recall.json")))
{
    var config = recallJson.RootElement;
    var rules = new OfflineSkirmish.RecallData
    {
        enabled = config.GetProperty("enabled").GetBoolean(),
        channel_sec = config.GetProperty("channel_sec").GetSingle(),
        cooldown_sec = config.GetProperty("cooldown_sec").GetSingle(),
        regen_delay_sec = config.GetProperty("regen_delay_sec").GetSingle(),
        regen_hp_fraction_per_sec = config.GetProperty("regen_hp_fraction_per_sec").GetSingle(),
        FountainZ = coreZ, FountainRadius = data.GetProperty("fountain_radius").GetSingle(),
        FountainRegen = data.GetProperty("fountain_regen_hp").GetSingle()
    };
    var isolated = roster.Select(h => new MatchMotion.HeroSpec(h.Id, h.Team, h.Slot, 100f,
        h.Team == 0 ? 2f : 0f, .5f)).ToArray();
    var recallMotion = new MatchMotion(isolated, Array.Empty<MapMotion.Circle>(), half, margin, 6f, 1.7f);
    var recallMatch = new OfflineSkirmish(recallMotion, isolated[0].Id,
        isolated.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(.1f, 1f, 1f)),
        5f, 0f, 30f, 60f, recallData: rules);
    var i = Array.FindIndex(recallMotion.CopyHeroes(), h => h.Spec.Id == isolated[0].Id);
    var start = recallMatch.PlayerAt(i).Hero.Position;
    recallMatch.Advance(Vector2.UnitY, false);
    recallMatch.Advance(Vector2.Zero, false, requestRecall:true);
    var status = recallMatch.RecallStatus(i);
    Check(status.End == recallMatch.TickIndex + status.Duration && status.Duration == 210, "Recall uses actual game config.");
    while (recallMatch.TickIndex < status.End - 1) recallMatch.Advance(Vector2.Zero, false);
    Check(recallMatch.PlayerAt(i).Hero.Position != start, "Recall cannot complete early.");
    recallMatch.Advance(Vector2.Zero, false);
    Check(recallMatch.PlayerAt(i).Hero.Position == start && recallMatch.RecallStatus(i).End == 0,
        "Recall completion returns hero to its exact spawn.");
    recallMatch.Advance(Vector2.Zero, false, requestRecall:true);
    Check(recallMatch.RecallStatus(i).End == 0, "Recall stays on cooldown even after completion.");
    while (recallMatch.TickIndex < status.Ready) recallMatch.Advance(Vector2.Zero, false);
    recallMatch.Advance(Vector2.Zero, false, requestRecall:true);
    recallMatch.Advance(Vector2.UnitY, false);
    Check(recallMatch.RecallStatus(i).End == 0 && recallMatch.RecallStatus(i).Ready > recallMatch.TickIndex,
        "Movement interrupts without refunding cooldown.");

    var channel = new RecallMotion(rules, 1);
    channel.Input(0, 1, true, false, true);
    Check(!channel.Active(0), "Cannot start recall inside the fountain.");
    channel.Input(0, 2, true, false, false);
    var deadline = channel.Status(0).End;
    channel.Damaged(0, deadline);
    Check(!channel.Complete(0, deadline, false), "Even shield damage on deadline interrupts the recall.");
    Check(channel.Regeneration(0, deadline + 1, false, 100) == 0 &&
          Math.Abs(channel.Regeneration(0, deadline + 270, false, 100) - .1f / 30f) < 1e-6f &&
          Math.Abs(channel.Regeneration(0, deadline + 1, true, 100) - rules.FountainRegen / 30f) < 1e-6f,
          "Out-of-combat recovery and fountain timing must use the original rules.");
    Console.WriteLine("PASS: human recall and cooldown, movement and deadline damage interruption, fountain and passive regeneration.");
}

KitChecks.Run(configDirectory);

var tally = new MatchTally(new[] {0, 0, 1}, 10, 10);
tally.HitHero(2, 0, 12.5f, 20, 5);
tally.HitHero(2, 1, 0, 8, 10);
var credit = tally.Death(2, -1, 15);
Check(credit.Killer == 1 && credit.Helpers.SequenceEqual(new[] {0}) &&
    tally.Snapshot(0).Assists == 1 && tally.Snapshot(0).Damage == 13 && tally.Snapshot(2).Deaths == 1,
    "Neutral last hit should credit recent attacker and inclusive assist window.");
Check(tally.Death(2, -1, 16).Killer == -1, "Previous life credit must clear.");
Console.WriteLine("PASS: results tally and assist/neutral kill credit windows.");

NeutralObjectivesTests.Run(args[0]);
AcademyChecks.Run(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);

var brushRoster = Enumerable.Range(1, 10).Select(i =>
    new MatchMotion.HeroSpec(i, i <= 5 ? 0 : 1, (i - 1) % 5, 100f, i == 1 ? 30f : 0f, .5f)).ToArray();
var brushMotion = new MatchMotion(brushRoster, Array.Empty<MapMotion.Circle>(), new Vector2(30f, 30f), .5f, 2f, 4f);
var brushFight = new OfflineSkirmish(brushMotion, 1, brushRoster.ToDictionary(h => h.Id,
    h => new OfflineSkirmish.BasicAttack(h.Id == 1 ? 5f : .1f, 10f, 1f)), 5f, 0f, 30f, 20f);
brushFight.ConfigureBrush(new[] { new OfflineSkirmish.Brush(new Vector2(0, 2), new Vector2(1f, 1f)) }, 1.5f);
Check(!brushFight.CanSeeHero(0, 5) && brushFight.CanSeeHero(1, 5), "Brush conceals live enemies, not allies.");
brushFight.Advance(Vector2.Zero, true);
Check(brushFight.PlayerAt(5).Health == 100f && brushFight.PlayerAt(0).LastShot == 0,
    "Autoattack cannot target an unseen enemy in brush.");
for (int i = 0; i < 3; i++) brushFight.Advance(Vector2.UnitY, false);
Check(brushFight.CanSeeHero(0, 5) && brushFight.CanSeePoint(0, new Vector2(0, 2)),
    "Scout entering inclusive ellipse reveals that brush.");
brushFight.Advance(Vector2.Zero, true);
Check(brushFight.PlayerAt(5).Health == 90f, "Attack lands once target is visible.");
for (int i = 0; i < 3; i++) brushFight.Advance(-Vector2.UnitY, false);
Check(!brushFight.CanSeeHero(0, 5), "Enemy is concealed again after last scout leaves.");
brushFight.ApplyLaneDamage(5, 1000f, 0);
Check(brushFight.CanSeeHero(0, 5), "Dead hero displays in brush.");
Console.WriteLine("PASS: brush concealment, shared scout vision, basic attack gating and dead bodies.");

var hidingMotion = new MatchMotion(brushRoster, Array.Empty<MapMotion.Circle>(), new Vector2(30f, 30f), .5f, 2f, 4f);
var hidingMatch = new OfflineSkirmish(hidingMotion, 1, brushRoster.ToDictionary(h => h.Id,
    h => new OfflineSkirmish.BasicAttack(h.Id == 1 ? 5f : .1f, 10f, 1f)), 5f, 0f, 30f, 20f);
hidingMatch.ConfigureBrush(new[] { new OfflineSkirmish.Brush(new Vector2(0, -2), new Vector2(1f, 1f)) }, 1.5f);
Check(!hidingMatch.CanSeeHero(1, 0), "Human starts hidden from enemy.");
hidingMatch.Advance(Vector2.Zero, true);
Check(hidingMatch.CanSeeHero(1, 0), "Landed basic attack reveals its owner.");
for (int tick = 0; tick < 44; ++tick) hidingMatch.Advance(Vector2.Zero, false);
Check(hidingMatch.CanSeeHero(1, 0), "Reveal cannot expire early.");
hidingMatch.Advance(Vector2.Zero, false);
Check(!hidingMatch.CanSeeHero(1, 0), "Reveal expires at the original 1.5 second boundary.");
Console.WriteLine("PASS: landed attack reveals brush occupant and expires on the exact tick.");

var mapCamera = new MinimapCamera(new Vector2(17, 32), new[] {-5f, 5f});
var pixelSize = new Vector2(104, 196);
var aimOnMap = new Vector2(.25f, .15f);
Check(Vector2.Distance(mapCamera.Project(mapCamera.Unproject(aimOnMap)), aimOnMap) < .00001f &&
    mapCamera.Unproject(new Vector2(0, 0)) == new Vector2(-17, 32),
    "Minimap must match source map orientation and transform both ways.");
Check(mapCamera.Begin(3, aimOnMap, 0) && mapCamera.Focus.HasValue && !mapCamera.Begin(4, Vector2.One, 0),
    "Only the first finger owns the minimap.");
mapCamera.Move(3, new Vector2(-2, 7), pixelSize, 12);
Check(mapCamera.Focus == new Vector2(-17, -32), "Dragging past map edges clamps the camera to field bounds.");
mapCamera.FollowHero();
mapCamera.Move(3, aimOnMap, pixelSize, 12);
Check(!mapCamera.Focus.HasValue && mapCamera.End(3, aimOnMap, pixelSize, 12, 0, false) == -1 &&
    !mapCamera.Focus.HasValue, "A prior map gesture cannot steal camera follow from the joystick.");
Check(mapCamera.Begin(4, aimOnMap, 60) && mapCamera.End(4, aimOnMap, pixelSize, 12, 60, false) == 0 &&
    !mapCamera.Focus.HasValue, "Blessing tap selects nearest lane without panning.");
Check(mapCamera.Begin(4, new Vector2(.75f, .5f), 60) &&
    mapCamera.End(4, new Vector2(.75f, .5f), pixelSize, 12, 60, false) == 1, "Right lane must be selectable.");
Check(mapCamera.Begin(4, aimOnMap, 60) && mapCamera.End(4, aimOnMap, pixelSize, 12, 90, false) == -1,
    "Touch from a previous guardian reward must not select the current one.");
Check(mapCamera.Begin(4, aimOnMap, 60) &&
    mapCamera.End(4, new Vector2(.75f, .5f), pixelSize, 12, 60, false) == -1,
    "Dragging must never submit a blessing as a tap.");
Check(mapCamera.Begin(4, aimOnMap, 60) && mapCamera.End(4, aimOnMap, pixelSize, 12, 60, true) == -1,
    "Canceled touch must never submit a blessing.");
Console.WriteLine("PASS: minimap projection, pointer capture, drag clamps, joystick release and safe blessing choices.");

var controlConfig = JsonSerializer.Deserialize<HardControlChain.Rules>(
    File.ReadAllText(Path.Combine(configDirectory, "control.json")), new JsonSerializerOptions { IncludeFields = true })!;
var control = new HardControlChain(controlConfig, 2);
Check(control.Impact(0, 1) == 1f && control.Impact(0, 30) == .7f && control.Impact(0, 60) == .5f &&
    control.Impact(0, 70) == .5f && control.Impact(1, 71) == 1f, "Hard control tiers only affect the victim and saturate.");
Check(control.Impact(0, 280) == 1f, "Control chain resets at the exact original window boundary.");
Check(control.Duration(.3f, .5f) == .2f && control.Duration(.1f, .5f) == .1f &&
    control.Duration(1f, .5f) == .5f, "Reduced duration has a floor but may not be increased above original.");
control.Clear(0);
Check(control.Impact(0, 281) == 1f, "A dead hero clears control history.");
Console.WriteLine("PASS: escalating hard-control duration, isolation, expiry, minimum and life reset.");

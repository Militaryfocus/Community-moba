using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using Rubezh.Simulation;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;

if (args.Length != 2 || args[1] is not ("--write" or "--check"))
    throw new ArgumentException("SkillLab data/balance --write|--check");
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var balance = Path.GetFullPath(args[0]);
string port = Path.GetFullPath(Path.Combine(balance, "../../ports/unity"));
var read = new JsonSerializerOptions { IncludeFields = true };
T Load<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(balance, file + ".json")), read)
    ?? throw new InvalidDataException(file);

var order = Load<JsonElement>("heroes").GetProperty("order").EnumerateArray().Select(e => e.GetString()!).ToArray();
var heroes = order.ToDictionary(id => id, id => Load<Hero>("hero_" + id));
var kits = order.ToDictionary(id => id, id => Load<Kit>("hero_" + id));
var map = Load<JsonElement>(Path.Combine(port, "Art/Map/arena_three_lane"));
float Map(string field) => map.GetProperty(field).GetSingle();
var routes = map.GetProperty("routes").Deserialize<ArenaRoute[]>(read)!;
var core = new Vector2(Map("core_x"), Map("core_z"));
var buildings = map.GetProperty("towers").EnumerateArray().Select(t =>
{
    var p = t.GetProperty("pos");
    return new LaneObjectives.Building(t.GetProperty("team").GetInt32(), new(p[0].GetSingle(), p[1].GetSingle()),
        10000, false, t.GetProperty("inner").GetBoolean(), t.GetProperty("route").GetInt32(), t.GetProperty("tier").GetInt32());
}).ToList();
buildings.Add(new(0, -core, 10000, true, false));
buildings.Add(new(1, core, 10000, true, false));
var creeps = Load<LaneCombat.CreepData>("creep");
creeps.enabled = false;
var idle = new LaneCombat.DefenseData { hero_damage_mult_without_creeps = 1, creep_damage_mult = 1 };
var economy = new MatchEconomy.Config(Load<MatchEconomy.EconomyRules>("economy"),
    Load<MatchEconomy.ProgressionRules>("progression"), Load<MatchEconomy.ItemRules>("items"));
var control = Load<HardControlChain.Rules>("control");
var bot = Load<OfflineSkirmish.TacticsRules>("bot");
const int hz = MatchMotion.TickRate;
Require(hz == 30 && heroes.Count == 12 && order.All(id => kits[id].id == id && kits[id].skills.Length == 3),
    "Check the roster, slots and timing grid when adding heroes or changing the tick rate.");

static void Require(bool ok, string detail)
{
    if (!ok) throw new InvalidOperationException(detail);
}

// A new in-game training session per input. The only other actors in the
// practice area are the target and (for protective skills) a wounded ally.
Observation Cast(string id, int slot, int team, int angle = 0, float offset = 0, int delay = 0)
{
    var skill = kits[id].skills[slot - 1];
    int me = team * 5;
    var specs = new List<MatchMotion.HeroSpec>();
    var attacks = new Dictionary<int, OfflineSkirmish.BasicAttack>();
    var roster = new Dictionary<int, Kit>();
    var roles = new Dictionary<int, string>();
    for (int i = 0; i < 10; ++i)
    {
        string key = i == me ? id : "mgla";
        var h = heroes[key];
        specs.Add(new(i + 1, i / 5, i % 5 - 2, h.hp_max, h.move_speed, h.body_radius));
        attacks[i + 1] = new(h.attack_range, h.attack_damage, h.attack_cooldown);
        roster[i + 1] = kits[key];
        roles[i + 1] = h.role;
    }
    var motion = new MatchMotion(specs, Array.Empty<MapMotion.Circle>(),
        new(Map("half_width"), Map("half_length")), Map("move_margin"), 20, 4);
    var lane = new LaneCombat(buildings, Enumerable.Repeat(.5f, buildings.Count).ToArray(),
        creeps, idle, idle, core.Y, routes);
    var sim = new OfflineSkirmish(motion, me + 1, attacks, 6, 0, 30, 120, lanes:lane, kits:roster);
    sim.ConfigureEconomy(economy, roles, core.Y, Map("fountain_radius"), coreX:core.X);
    sim.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(), Map("brush_reveal_sec"),
        Map("hero_sight_radius"), Map("creep_sight_radius"));
    sim.ConfigureHardControl(control);
    sim.ConfigureBotTactics(bot);
    sim.BeginPractice(OfflineSkirmish.Exercise.Dummy, 1);
    var drill = sim.Training!;
    bool assist = skill.kind == "heal" || skill.target == "ally";
    int target = assist ? drill.Ally : drill.Enemy;
    int holder = skill.target == "ally" ? drill.Ally : me;
    var forward = team == 0 ? Vector2.UnitY : -Vector2.UnitY;
    float distance = skill.kind switch
    {
        "target" or "shield" when skill.range > 0 => Math.Min(6f, .8f * skill.range),
        "heal" or "warcry" => .8f * skill.radius,
        "aoe" when skill.place_frac == 0 => .8f * skill.radius,
        "dash" when skill.map_dash_stop_on_hero => .8f * skill.range,
        "dash" => skill.range,
        _ => 6f
    };
    if (assist)
    {
        motion.PracticePlace(drill.Enemy, forward * 16f, -forward);
        sim.ApplyLaneDamage(drill.Ally, 400, 1 - team);
    }
    motion.PracticePlace(target, forward * (distance + offset), -forward);
    // Keep the intended point fixed while the target moves sideways, then
    // release on the old aim. The target stops at release, even for bolts.
    sim.SetAuthorityInput(target, new(Math.Sign(delay) * Vector2.UnitX, false));
    for (int t = 0; t < Math.Abs(delay); t++) sim.Advance(Vector2.Zero, false);
    sim.SetAuthorityInput(target, default);
    var expected = forward * (distance + offset) + Vector2.UnitX * (delay * heroes["mgla"].move_speed / hz);
    Require(Vector2.Distance(motion.HeroAt(target).Position, expected) < .001f,
        $"Target failed to reach the intended position for {id} S{slot}.");
    float rad = angle * MathF.PI / 180;
    Vector2? aim = sim.SkillNeedsDirection(slot) ? forward * MathF.Cos(rad) + Vector2.UnitX * MathF.Sin(rad) : null;
    if (skill.kind == "aoe") aim *= distance / skill.range;
    float speed = sim.CombatAttributes(me).Speed;
    float enemyHp = sim.PlayerAt(drill.Enemy).Health;
    sim.Advance(Vector2.Zero, false, extraSkill:slot, extraAim:aim);
    float dash = motion.HeroAt(me).Position.Length();
    float haste = 100f * (sim.CombatAttributes(me).Speed / speed - 1f);
    float shield = sim.PlayerAt(holder).Shield;
    float gap = Vector2.Distance(motion.HeroAt(me).Position, motion.HeroAt(target).Position);
    int slow = 0, first = -1;
    for (int tick = 0; tick < 6 * hz; tick++)
    {
        if (tick != 0) sim.Advance(Vector2.Zero, false);
        if ((sim.VisualStatus(drill.Enemy) & Status.Slow) != 0) ++slow;
        bool applied = skill.kind switch
        {
            "heal" => drill.HealedAlly > 0,
            "shield" => shield > 0,
            "warcry" => drill.ControlTicks > 0,
            "haste" => haste > .01f,
            "dash" when skill.damage == 0 => dash > 0 && gap <= specs[me].BodyRadius + specs[target].BodyRadius,
            _ => drill.Damage > 0
        };
        if (applied && first < 0) first = tick;
    }
    Require(!sim.Ended && sim.Economy!.Level(me) == 1 && sim.Economy.OwnedCount(me) == 0 &&
        drill.Casts + drill.Rejected == 1 && (first < 0 || drill.Casts == 1),
        $"Broken practice scenario {id} S{slot} side {team}.");
    Require(Math.Abs(enemyHp - sim.PlayerAt(drill.Enemy).Health - drill.Damage) < .02,
        $"Unexpected damage source {id} S{slot} side {team}.");
    static float Round(double value) => (float)Math.Round(value, 2, MidpointRounding.AwayFromZero);
    return new(Round(drill.Damage), Round(drill.HealedAlly), Round(shield), (int)drill.ControlTicks,
        slow, skill.kind == "dash" ? Round(dash) : 0, skill.kind == "haste" ? Round(haste) : 0, first);
}

var results = new List<HeroResult>();
foreach (string id in order)
{
    var skills = new List<SkillResult>();
    for (int slot = 1; slot <= 3; slot++)
    {
        var baseline = Cast(id, slot, 0);
        var s = kits[id].skills[slot - 1];
        Require(baseline == Cast(id, slot, 1) && baseline.FirstTick >= 0,
            $"Baseline missing or asymmetric: {id} S{slot} {baseline}.");
        Require((s.damage <= 0 || baseline.Damage > 0) && (s.slow_sec <= 0 || baseline.SlowTicks > 0)
            && (s.stun_sec + s.root_sec + s.taunt_sec <= 0 || baseline.ControlTicks > 0),
            $"Missing authored effect: {id} S{slot} {baseline}.");
        int angle = 0, position = 0, timing = 0, attempts = 0;
        int Mirrored(int degrees = 0, float offset = 0, int delay = 0)
        {
            // Rotate the input and target trajectory with the spawn side.
            // Compare each cast, so asymmetries cannot cancel across trials.
            var blue = Cast(id, slot, 0, degrees, offset, delay);
            var red = Cast(id, slot, 1, -degrees, offset, -delay);
            Require(blue == red,
                $"Asymmetry {id} S{slot} at {degrees}/{offset}/{delay}: {blue} vs {red}");
            attempts += 2;
            return blue.FirstTick >= 0 ? 2 : 0;
        }
        for (int step = -4; step <= 4; step++)
        {
            if (step == 0) continue;
            angle += Mirrored(degrees:5 * step);
            position += Mirrored(offset:.5f * step);
            timing += Mirrored(delay:3 * step);
        }
        skills.Add(new(slot, angle + position + timing, attempts, angle, position, timing, baseline.Damage,
            baseline.Heal, baseline.Shield, baseline.ControlTicks, baseline.SlowTicks,
            baseline.Distance, baseline.Haste, baseline.FirstTick));
    }
    var result = new HeroResult(id, skills.Sum(s => s.Success), skills.Sum(s => s.Attempts),
        skills.Sum(s => s.ControlTicks), skills.Sum(s => s.SlowTicks), skills);
    results.Add(result);
    Console.WriteLine($"{id,-10} {result.Success,3}/{result.Attempts}    hard {result.ControlTicks,3}    slow {result.SlowTicks,3}");
}
Require(results.Sum(h => h.Attempts) == 1728 && results.SelectMany(h => h.Skills)
    .Any(s => s.AngleSuccess < 16 && s.TimingSuccess < 16) &&
    results.SelectMany(h => h.Skills).Any(s => s.PositionSuccess < 16), "Incomplete perturbation coverage.");
var format = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
void Verify(string name, string content)
{
    string output = Path.Combine(port, "skill-lab", name);
    content = content.Replace("\r\n", "\n");
    if (args[1] == "--write") File.WriteAllText(output, content);
    else Require(File.ReadAllText(output).Replace("\r\n", "\n") == content,
        $"Stale {name}, run skill-lab --write and review the diff.");
}

// Keep human-readable names out of the runtime data; the client uses its own locale.
var names = new Dictionary<string, string>();
foreach (string path in new[] { Path.Combine(balance, "../translations/texts.csv"), Path.Combine(port, "Art/Map/lobby.csv") })
{
    using var csv = new TextFieldParser(path);
    csv.SetDelimiters(",");
    while (!csv.EndOfData)
        if (csv.ReadFields() is { Length: 6 } row) names[row[0]] = row[1];
}
string Name(HeroResult h) => names[heroes[h.Id].name_key];
string Number(double n) => n.ToString("0.##").Replace('.', ',');
string Seconds(int ticks) => Number((double)ticks / hz);
var md = new StringBuilder("""
# Испытания умений на Мгле

Первый уровень, без экипировки. По 48 испытаний на каждый вид ошибки у героя. Чем чаще срабатывает основной эффект, тем легче герой переносит заданные ошибки. [Методика и ограничения](README.md).

| Герой | Угол / 48 | Дистанция / 48 | Задержка / 48 | Успехи / 144 | Потери эффекта | Контроль, с | Замедление, с |
|---|---:|---:|---:|---:|---:|---:|---:|
""").AppendLine();
foreach (var h in results)
    md.AppendLine($"| {Name(h)} | {h.Skills.Sum(s => s.AngleSuccess)} | {h.Skills.Sum(s => s.PositionSuccess)} | {h.Skills.Sum(s => s.TimingSuccess)} | {h.Success} | {Number(100d * (h.Attempts - h.Success) / h.Attempts)}% | {Seconds(h.ControlTicks)} | {Seconds(h.SlowTicks)} |");
md.AppendLine().AppendLine("""
## Отдельные применения

Успехи относятся к испытаниям с отклонениями. В остальных столбцах показано одно точное применение. Первый эффект отсчитывается от нажатия. У Стрижа в третьем умении учтён урон призванного существа.

| Герой | Умение | Успехи / 48 | Первый эффект, с | Урон | Лечение союзника | Щит | Рывок, м | Бонус скорости | Контроль, с | Замедление, с |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
""");
foreach (var h in results)
foreach (var s in h.Skills)
{
    string skill = names[kits[h.Id].skills[s.Slot - 1].name_key];
    md.AppendLine($"| {Name(h)} | {s.Slot}. {skill} | {s.Success} | {Seconds(s.FirstTick)} | {Number(s.Damage)} | {Number(s.Heal)} | {Number(s.Shield)} | {Number(s.Distance)} | {Number(s.Haste)}% | {Seconds(s.ControlTicks)} | {Seconds(s.SlowTicks)} |");
}
Verify("results.json", JsonSerializer.Serialize(new { heroes = results }, format) + "\n");
Verify("RESULTS.md", md.ToString());
Console.WriteLine("PASS 72 baseline casts and 1728 independent perturbations in practice.");

record Hero(string name_key, string role, float hp_max, float move_speed, float body_radius, float attack_range, float attack_damage, float attack_cooldown);
record Observation(float Damage, float Heal, float Shield, int ControlTicks, int SlowTicks, float Distance, float Haste, int FirstTick);
record SkillResult(int Slot, int Success, int Attempts, int AngleSuccess, int PositionSuccess, int TimingSuccess,
    float Damage, float Heal, float Shield, int ControlTicks, int SlowTicks, float Distance, float Haste, int FirstTick);
record HeroResult(string Id, int Success, int Attempts, int ControlTicks, int SlowTicks, List<SkillResult> Skills);

using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

if (args.Length is < 1 or > 2) throw new ArgumentException("Pass data/balance and optionally the adapted upgrades JSON.");
T Balance<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(args[0], file + ".json")),
    new JsonSerializerOptions { IncludeFields = true }) ?? throw new InvalidDataException(file);

int checks = 0;
void Check(bool assertion, string description)
{
    if (!assertion) throw new Exception(description);
    checks++;
}
bool Near(double a, double b) => Math.Abs(a - b) < 0.0001;
var economy = Balance<MatchEconomy.EconomyRules>("economy");
var progression = Balance<MatchEconomy.ProgressionRules>("progression");
var items = Balance<MatchEconomy.ItemRules>("items");
var bounty = Balance<MatchEconomy.BountyRules>("bounty");

var match = new MatchEconomy(new MatchEconomy.Config(economy, progression, items, bounty), 4);
for (var i = 0; i < 4; i++) match.Open(i, i == 0 ? "tank" : "mage", i / 2);
Check(match.Gold(0) == 160, "Original starting wallet.");
Check(!match.TryBuy(0, 7, true, Vector2.Zero, Vector2.Zero, 4), "Insufficient gold.");
for (uint tick = 1; tick <= 900; tick++) match.Advance(tick);
Check(match.Gold(0) == 211 && Near(match.Xp(0), 24), "Thirty seconds of income and passive XP.");
match.Advance(900);
Check(match.Gold(0) == 211 && Near(match.Xp(0), 24), "Duplicate tick cannot produce income.");
match.GrantCreepXp(new[] { 0, 1 });
Check(Near(match.Xp(0), 38.4) && Near(match.Xp(1), 38.4) && Near(match.Xp(2), 24), "Creep XP split without giving it to outsiders.");
match.GrantGold(0, MatchEconomy.GoldReward.Creep);
Check(match.Gold(0) == 225 && match.Gold(1) == 211, "Last-hit gold is personal.");
match.GrantGold(0, MatchEconomy.GoldReward.Guardian);
match.GrantXp(0, MatchEconomy.XpReward.Guardian);
Check(match.Gold(0) == 285 && Near(match.Xp(0), 188.4), "Guardian reward values.");
match.GrantXp(0, 40);
Check(match.Level(0) == 2 && match.LevelUpTick(0) == 900 && Near(match.MaxHealth(0, 900), 963)
    && Near(match.DamageFactor(0), 1.06) && Near(match.RespawnSeconds(0, 900), 6.8), "Level 2 bonuses and timer.");
for (var i = 0; i < 100; i++) match.GrantGold(0, MatchEconomy.GoldReward.Creep);
Check(match.BotItem(0) == 7, "Tank role first purchase.");
Check(!match.TryBuy(0, 7, true, new Vector2(4.01f, 0), Vector2.Zero, 4), "Fountain radius is authoritative.");
Check(!match.TryBuy(0, 7, false, Vector2.Zero, Vector2.Zero, 4), "Dead can't purchase.");
Check(!match.TryBuy(0, 7, true, Vector2.Zero, Vector2.Zero, 4, true), "Ended match can't purchase.");
Check(!match.TryBuy(0, 255, true, Vector2.Zero, Vector2.Zero, 4), "Unknown item can't purchase.");
var prePurchase = match.Gold(0);
Check(match.TryBuy(0, 7, true, new Vector2(4, 0), Vector2.Zero, 4) &&
    match.Gold(0) == prePurchase - 430 && match.EquipmentAt(0, 0) == 7 && Near(match.MaxHealth(0, 900), 987),
    "Item purchases work on the fountain boundary and enhance HP.");
Check(!match.TryBuy(0, 7, true, Vector2.Zero, Vector2.Zero, 4), "Duplicates rejected.");
Check(match.TryBuy(0, 4, true, Vector2.Zero, Vector2.Zero, 4) && Near(match.CooldownFactor(0), 0.991), "Cooldown reduction.");
Check(match.TryBuy(0, 8, true, Vector2.Zero, Vector2.Zero, 4) && Near(match.Bonus(0).AttackDamage, 1)
    && Near(match.Bonus(0).MoveSpeed, 0.02), "Bow bonuses.");
Check(!match.TryBuy(0, 9, true, Vector2.Zero, Vector2.Zero, 4) && match.BotItem(0) == 0, "Maximum item slots.");
var startKillXp = match.Xp(0);
var startAssistXp = match.Xp(1);
match.GrantHeroKill(0, 2, new[] { 1 });
Check(Near(match.Xp(0) - startKillXp, 100) && Near(match.Xp(1) - startAssistXp, 50), "Kill and assist XP.");
match.GrantHeroKill(0, 2);
match.GrantHeroKill(0, 2);
Check(match.Wanted(0), "Three-kill streak flags bounty.");
match.GrantXp(0, 10000);
Check(match.Level(0) == 12 && double.IsPositiveInfinity(match.XpForLevel(13)) && Near(match.RespawnSeconds(0, 360000), 30),
    "Max hero level and capped respawn timer.");
var victimBounty = match.Xp(2);
match.GrantHeroKill(2, 0);
Check(!match.Wanted(0) && Near(match.Xp(2) - victimBounty, 1344), "Wanted multiplier, level catchup, and team-wide comeback bonus.");
Console.WriteLine($"PASS: {checks} offline economy, XP, bounty and equipment assertions");
if (args.Length == 2)
{
    var rules = JsonSerializer.Deserialize<SkillUpgradeState.Rules>(File.ReadAllText(args[1]),
        new JsonSerializerOptions { IncludeFields = true }) ?? throw new InvalidDataException(args[1]);
    var skills = new SkillUpgradeState(rules, 2, 100);
    skills.Advance(0, 2, 10, "mage", false);
    Check(skills.Pending(0) == null, "No upgrade before level 3.");
    skills.Advance(0, 3, 10, "mage", false);
    Check(skills.Pending(0) is { Level: 3, Slot: 0, Until: 370, BotReady: 115 }, "Level 3 offer and tick window.");
    Check(!skills.Choose(0, 6, SkillUpgradeState.Choice.Potency, 11), "Wrong level rejected.");
    Check(skills.Choose(0, 3, SkillUpgradeState.Choice.Tempo, 11) &&
        Near(skills.Cooldown(0, 0), 0.99) && !skills.Choose(0, 3, SkillUpgradeState.Choice.Potency, 11),
        "Tempo applies to slot and commits once.");
    skills.Advance(0, 6, 12, "mage", false);
    Check(skills.Pending(0) is { Level: 6, Slot: 1, Until: 372 }, "Level 6 offer.");
    Check(!skills.Choose(0, 6, SkillUpgradeState.Choice.Tempo, 372), "Selection is rejected at deadline.");
    skills.Advance(0, 9, 372, "mage", false);
    Check(skills.Chosen(0, 1) == SkillUpgradeState.Choice.Potency && Near(skills.Power(0, 1, ""), 1.025) &&
        skills.Pending(0) is { Level: 9, Slot: 2 }, "Timeout uses role default and opens the next tier.");
    Check(skills.Choose(0, 9, SkillUpgradeState.Choice.Potency, 373)
        && Near(skills.Power(0, 2, "SKILL_OMELA_POOL_NAME"), 1.055)
        && Near(skills.Power(0, 2, ""), 1.04), "Skill override and slot fallback use unchanged balance.");
    var sameSeed = new SkillUpgradeState(rules, 2, 100);
    skills.Advance(1, 3, 1000, "tank", true);
    sameSeed.Advance(1, 3, 1000, "tank", true);
    Check(skills.Chosen(1, 0) == SkillUpgradeState.Choice.None, "Bot waits.");
    skills.Advance(1, 3, 1105, "tank", true);
    sameSeed.Advance(1, 3, 1105, "tank", true);
    Check(skills.Pending(1) == null && skills.Chosen(1, 0) == sameSeed.Chosen(1, 0), "Deterministic bot choice.");
}
Console.WriteLine($"PASS: {checks} total assertions");

var roster = new List<MatchMotion.HeroSpec>();
var roles = new Dictionary<int, string>();
var strikes = new Dictionary<int, OfflineSkirmish.BasicAttack>();
for (int i = 0; i < 10; i++)
{
    int id = i + 1, team = i / 5;
    roster.Add(new MatchMotion.HeroSpec(id, team, i % 5 - 2, 900f, 0f, .5f));
    roles[id] = "tank";
    strikes[id] = new OfflineSkirmish.BasicAttack(.01f, 1f, 1f);
}
var motion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(17, 32), 0, 24, 1);
var buildings = new[]
{
    new LaneObjectives.Building(0, new Vector2(0, -27), 10, true, false),
    new LaneObjectives.Building(1, new Vector2(0, 27), 10, true, false),
    new LaneObjectives.Building(1, new Vector2(8, 24), 10, false, false)
};
var lane = new LaneCombat(buildings, new[] { .5f, .5f, .5f },
    new LaneCombat.CreepData
    {
        enabled = true, per_wave = 1, lanes = new[] { 1f }, first_wave_sec = 1f / MatchMotion.TickRate,
        wave_interval_sec = 20, wave_gap_x = 1, spawn_offset = 3, lane_spawn_frac = 1, hp_max = 10, body_radius = .2f
    },
    new LaneCombat.DefenseData { hero_damage_mult_without_creeps = 1 }, new LaneCombat.DefenseData(), 27);
var skirmish = new OfflineSkirmish(motion, 1, strikes, 5, 0, 30, 1200, lanes: lane);
skirmish.ConfigureEconomy(new MatchEconomy.Config(economy, progression, items), roles, 27, 4);
MatchEconomy integrated = skirmish.Economy ?? throw new Exception("No sim economy.");
skirmish.Advance(Vector2.Zero, false);
Check(lane.Creeps.Count == 2, "Two creeps spawn before testing callbacks.");
var redCreep = lane.Creeps[0].Team == 1 ? lane.Creeps[0] : lane.Creeps[1];
var blueCreep = lane.Creeps[0].Team == 0 ? lane.Creeps[0] : lane.Creeps[1];
lane.DamageCreep(redCreep, 100, 0);
lane.DamageCreep(blueCreep, 100);
Check(lane.KitHitBuilding(2, 0, 100, skirmish.TickIndex), "Tower takes lethal hit.");
lane.FlushEconomy(skirmish);
Check(integrated.Gold(0) == 206 && integrated.Gold(1) == 192 && integrated.Gold(5) == 160 &&
    Near(integrated.Xp(0), 80) && Near(integrated.Xp(5), 0), "Only the hero finisher earns creep gold; tower pays allied team once.");
lane.FlushEconomy(skirmish);
Check(integrated.Gold(0) == 206, "Reconciliation doesn't pay dead creeps or towers twice.");
skirmish.CreditEconomyRiver(0, 36);
Check(integrated.Gold(0) == 234 && integrated.Gold(1) == 220 && Near(integrated.Xp(0), 116), "River rewards route through match economy.");
skirmish.CreditEconomyGuardian(0);
Check(integrated.Level(0) == 2 && Near(skirmish.MaxHealth(0), 963) && Near(skirmish.PlayerAt(0).Health, 963),
    "Live level-up raises current health and maximum health by the same increment.");
for (var i = 0; i < 10; i++) skirmish.CreditEconomyCamp(0);
Check(skirmish.TryBuyItem(0, 7) && integrated.EquipmentAt(0, 0) == 7 &&
    Near(skirmish.MaxHealth(0), 1050) && Near(skirmish.PlayerAt(0).Health, 1050),
    "In-match purchase at the real fountain updates the authoritative health.");
Console.WriteLine($"PASS: {checks} total assertions including economy callbacks in the match");

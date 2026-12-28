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

// Retain the original three-slot compatibility checks on a separate ruleset.
var classic = Balance<MatchEconomy.EconomyRules>("economy");
classic.item_slots=3;
classic.equipment_v2=classic.adaptive_shop=classic.reforge=false;
var match = new MatchEconomy(new MatchEconomy.Config(classic, progression, items, bounty), 4);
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
    Check(Near(rules.rank_step,.015), "Adapted rank step matches the shipping profile.");
    var ranked = new SkillUpgradeState(rules,3,100,ranked:true);
    for(int h=0;h<3;h++)
    for(int slot=0;slot<3;slot++)
        Check(ranked.Rank(h,slot)==1 && Near(ranked.Power(h,slot,""),1) && Near(ranked.Cooldown(h,slot),1),
            "All three skills start at playable rank I.");

    // Manual, deadline and bot paths all use the same level, even when
    // several tiers became available while the player was deciding.
    ranked.Advance(0,3,1,"mage",false);
    Check(ranked.Choose(0,3,SkillUpgradeState.Choice.Tempo,2)&&ranked.Rank(0,0)==2&&
        Near(ranked.Cooldown(0,0),.99),"Immediate rank II.");
    ranked.Advance(0,4,3,"mage",false);
    Check(ranked.Rank(0,0)==3&&Near(ranked.Cooldown(0,0),.975)&&Near(ranked.Power(0,0,""),1),
        "Rank III only improves the selected branch.");
    ranked.Advance(0,6,4,"mage",false);
    Check(ranked.Rank(0,0)==4&&Near(ranked.Cooldown(0,0),.96)&&ranked.Rank(0,1)==1,
        "S1 capped, S2 pending.");
    ranked.Advance(0,10,364,"mage",false);
    Check(ranked.Rank(0,1)==4&&Near(ranked.Power(0,1,""),1.055)&&
        ranked.Pending(0) is {Slot:2,Level:9},"Deadline grants earned ranks and queues the next tier.");
    ranked.Advance(1,12,1,"tank",true);
    for(int slot=0;slot<3;slot++)
    {
        ranked.Advance(1,12,(uint)(1+(slot+1)*105),"tank",true);
        Check(ranked.Rank(1,slot)==4&&
            (ranked.Chosen(1,slot)==SkillUpgradeState.Choice.Tempo
                ? Near(ranked.Cooldown(1,slot),ranked.TempoPreview(slot,4))
                : Near(ranked.Power(1,slot,""),ranked.PowerPreview(slot,"",4))),
            "Late bot choice matches preview and grants rank IV.");
    }
    foreach(string id in Balance<Dictionary<string,JsonElement>>("heroes")["order"].EnumerateArray().Select(v=>v.GetString()!))
    foreach(var branch in new[]{SkillUpgradeState.Choice.Potency,SkillUpgradeState.Choice.Tempo})
    {
        var kit=Balance<OfflineSkirmish.KitSpec>("hero_"+id);
        var selection=new SkillUpgradeState(rules,1,100,ranked:true);
        for(int slot=0;slot<3;slot++)
        {
            string key=kit.skills[slot].name_key;
            int lv=rules.tiers[slot].level;
            selection.Advance(0,lv,(uint)lv,kit.id,false);
            Check(selection.Choose(0,lv,branch,(uint)lv),"Choice accepted "+id);
            for(int step=0;step<3;step++)
            {
                selection.Advance(0,lv+step,(uint)(lv+step),kit.id,false);
                int rank=selection.OfferedRank(slot,lv+step);
                float power=selection.PowerPreview(slot,key,rank),tempo=selection.TempoPreview(slot,rank);
                float remaining=selection.RemainingGrowth(rank);
                Check(rank==2+step && Near(power+remaining,selection.PowerPreview(slot,key,4)) &&
                    Near(tempo-remaining,selection.TempoPreview(slot,4)) &&
                    Near(selection.Power(0,slot,key),branch==SkillUpgradeState.Choice.Potency?power:1) &&
                    Near(selection.Cooldown(0,slot),branch==SkillUpgradeState.Choice.Tempo?tempo:1),
                    "Rank preview and applied modifiers agree for "+id+" S"+(slot+1));
            }
        }
    }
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
var escort=new MatchEconomy(new MatchEconomy.Config(economy,progression,items),3);
for(int h=0;h<3;h++)
{
    escort.Open(h,"tank",0);
    escort.AssignMapRole(h,h==2?ArenaRole.Mid:ArenaRole.Roam);
}
escort.GrantEscortXp(0,.25,30);
escort.GrantEscortXp(1,500,3630);
escort.GrantEscortXp(2,500,30);
Check(Near(escort.Xp(0),.25)&&escort.Xp(1)==0&&escort.Xp(2)==0,
    "Escort catch-up cannot pass the partner, timeout or apply to other roles.");
escort.GrantXp(0,219.5);
escort.GrantEscortXp(0,500,3570);
escort.GrantEscortXp(0,500,3600);
Check(escort.Level(0)==2&&escort.Xp(0)==220&&escort.Gold(0)==economy.starting_gold,
    "Escort catch-up caps at L2 without additional gold.");

LaneCombat ThreeLaneFixture()
{
    var routes=ArenaRoute.ValidateThree(new[]{-1f,0f,1f}.Select(n=>new ArenaRoute
    {
        id=n.ToString(),lane=n,width=3,points=new[]{new ArenaRoute.Point{y=-27},new ArenaRoute.Point{x=12*n},new ArenaRoute.Point{y=27}}
    }).ToArray());
    var forts=new List<LaneObjectives.Building>();
    for(int team=0;team<2;team++)
    {
        int side=team==0?-1:1;
        forts.Add(new LaneObjectives.Building(team,new(0,side*27),100000,true,false));
        for(int route=0;route<3;route++)
        for(int tier=0;tier<3;tier++)
            forts.Add(new LaneObjectives.Building(team,new(8*(route-1),side*(10+tier*5)),10000,false,tier>0,route,tier));
    }
    return new LaneCombat(forts,Enumerable.Repeat(.5f,forts.Count).ToArray(),
        new LaneCombat.CreepData{lanes=new[]{-1f,0f,1f}},Balance<LaneCombat.DefenseData>("tower"),
        Balance<LaneCombat.DefenseData>("core"),27,routes);
}

// 1.2f leaves a positive countdown after 36 ticks. Measure two consecutive
// shots instead of trusting an idealized 1 / interval or rounded tick count.
var timedStrikes=new Dictionary<int,OfflineSkirmish.BasicAttack>(strikes) { [1]=new(5f,1f,1.2f) };
var timed=new OfflineSkirmish(new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new(30,35),0,2,1),
    1,timedStrikes,5,0,30,1200);
timed.Advance(Vector2.Zero,true);
uint firstShot=timed.PlayerAt(0).LastShot;
while(timed.TickIndex<60 && timed.PlayerAt(0).LastShot==firstShot) timed.Advance(Vector2.Zero,true);
uint shotGap=timed.PlayerAt(0).LastShot-firstShot;
Check(firstShot==1 && shotGap==37 && Near(OfflineSkirmish.AttacksPerSecond(1.2f),MatchMotion.TickRate/(float)shotGap),
    "1.2 s attacks match the real countdown at 30 Hz.");

// Compare the lobby projection to actual purchases, XP, and incoming hits.
// Opponent seats 5 and 6 have no penetration and deal physical and magic damage.
var attributeConfig=new MatchEconomy.Config(economy,progression,items);
var heroOrder=Balance<JsonElement>("heroes").GetProperty("order").EnumerateArray().Select(v=>v.GetString()!).ToArray();
Check(heroOrder.Length==12 && heroOrder.Distinct().Count()==12 && progression.MaxLevel==12,"Shipping roster and level count.");
var profiles = Balance<JsonElement>("progression").GetProperty("hero_growth").EnumerateArray()
    .ToDictionary(x => x.GetProperty("id").GetString()!);
Check(profiles.Keys.Order().SequenceEqual(heroOrder.Order()), "One growth profile per hero.");
int attributeCases=0;
foreach(string id in heroOrder)
{
    var data=Balance<JsonElement>("hero_"+id);
    var kit=Balance<OfflineSkirmish.KitSpec>("hero_"+id);
    Check(kit.id==id && (kit.map_group_guard_reduction>0)==(id is "granit" or "ratibor"),"Group guard profile for "+id);
    string role=data.GetProperty("role").GetString()!;
    float Stat(string key)=>data.GetProperty(key).GetSingle();
    float hp=Stat("hp_max"), damage=Stat("attack_damage"), interval=Stat("attack_cooldown");
    float range=Stat("attack_range"), speed=Stat("move_speed");
    var lineup=roster.ToArray();
    lineup[0]=new(1,0,-2,hp,speed,Stat("body_radius"));
    var attacks=new Dictionary<int,OfflineSkirmish.BasicAttack>(strikes) { [1]=new(range,damage,interval) };
    var classes=new Dictionary<int,string>(roles) { [1]=role,[6]="fighter",[7]="mage" };
    var profile=profiles[id];
    float Growth(string field)=>profile.GetProperty(field).GetSingle();
    var classPlan=items.plans_v2.ForRole(role);
    var build=MatchEconomy.ClassBuild(attributeConfig,role);
    Check(build.Frozen && build.OwnedCount(0)==6 && Enumerable.Range(0,6).Select(i=>build.EquipmentAt(0,i)).SequenceEqual(classPlan)
        && build.ReforgedItem(0)==0,"Exact unreforged class plan for "+id);

    for(int level=1;level<=progression.MaxLevel;level++)
    {
        var world=new MatchMotion(lineup,Array.Empty<MapMotion.Circle>(),new(30,35),0,27,1);
        var sim=new OfflineSkirmish(world,1,attacks,5,0,30,1200,lanes:ThreeLaneFixture(),
            kits:new Dictionary<int,OfflineSkirmish.KitSpec>{{1,kit}});
        sim.ConfigureEconomy(attributeConfig,classes,27,4);
        var wallet=sim.Economy!;
        sim.CreditEconomyRiver(0,(float)progression.xp_to_level[level-1]);
        wallet.GrantMapGold(0,5000);
        for(int i=1;i<5;i++)world.PracticePlace(i,new Vector2(i*3,0),Vector2.UnitY);
        Check(wallet.Level(0)==level && Near(sim.LevelPower(0),1f+(level-1)*progression.damage_per_level_frac)
            && Near(wallet.AttackFactor(0),1f+(level-1)*Growth("attack_per_level_frac")),
            "Basic attacks and spells use independent growth "+id+" "+level);
        float naturalHealth=hp*(1f+(level-1)*Growth("hp_per_level_frac"));
        Check(Near(sim.MaxHealth(0),naturalHealth) && Near(sim.PlayerAt(0).Health,naturalHealth),
            $"Level-up must update both health values {id} {level} {sim.MaxHealth(0):R} {sim.PlayerAt(0).Health:R} {naturalHealth:R}");
        foreach(bool equipped in new[]{false,true})
        {
            if(equipped)foreach(int itemId in classPlan)Check(sim.TryBuyItem(0,itemId),"Buy "+id+" item "+itemId);
            var gear=wallet.CombatTraits(0);
            var effects=wallet.Traits(0);
            float armor=Growth("armor")+(level-1)*Growth("armor_per_level")+effects.armor;
            float resist=Growth("magic_resist")+(level-1)*Growth("magic_resist_per_level")+effects.magic_resist;
            Check(Near(gear.armor,armor) && Near(gear.magic_resist,resist), "Combine armor with gear once "+id);
            Check(Near(gear.Taken(40,sim.MaxHealth(0),false,new MatchEconomy.Effects {percent_pierce=.2f,flat_pierce=3f}),
                4000f/(100f+Math.Max(0,armor*.8f-3f))),"Penetrate the combined stat "+id);
            foreach(bool nearby in new[]{false,true})
            {
                string scenario=$"{id} L{level} equipped={equipped} nearby={nearby}";
                world.PracticePlace(1,nearby?world.HeroAt(0).Position+Vector2.UnitY*2:new Vector2(3,0),Vector2.UnitY);
                float guard=nearby?kit.map_group_guard_reduction:0f;
                var card=new HeroAttributes(progression,level,hp,damage,interval,range,speed,guard,equipped?build:null,id);
                string before=sim.ReplayDigest();
                var live=sim.CombatAttributes(0);
                Check(before==sim.ReplayDigest() && Near(card.Guard,guard) && sim.TeamGuardActive(0)==(guard>0),
                    "Read-only live state "+scenario);
                Check(Near(card.Health,sim.MaxHealth(0)) && Near(card.Health,naturalHealth+wallet.Bonus(0).Hp)
                    && Near(card.Attack,sim.BasicPreview(0))
                    && Near(card.Attack,(damage+wallet.Bonus(0).AttackDamage)*(1f+(level-1)*Growth("attack_per_level_frac"))) &&
                    Near(card.Attack,live.Attack) && Near(card.Range,range) && Near(card.Range,live.Range) &&
                    Near(card.Speed,speed+wallet.Bonus(0).MoveSpeed) && Near(card.Speed,live.Speed),"Basic stats "+scenario);
                Check(Near(card.Armor,gear.armor) && Near(card.MagicResist,gear.magic_resist) &&
                    Near(card.CooldownReduction,1f-sim.ItemCooldownFactor(0)) && Near(card.Rate,live.Rate) &&
                    Near(card.Rate,OfflineSkirmish.AttacksPerSecond(interval/(1f+gear.attack_speed))) &&
                    Near(card.Dps,live.Rate*live.Attack),"Equipment and sustained attacks "+scenario);
                float cycle = kit.basic_enhance is {every: >0} boost ? (boost.every-1+boost.mult)/boost.every : 1f;
                Check(Near(sim.SustainedBasicDps(0),live.Attack*live.Rate*cycle),
                    "Estimate full attack cycle for a siege "+scenario);
                foreach(bool magic in new[]{false,true})
                {
                    float taken=(1f-guard)*100f/(100f+(magic?gear.magic_resist:gear.armor));
                    float prior=sim.PlayerAt(0).Health;
                    sim.ApplySummonDamage(0,40f,1,magic?6:5);
                    Check(Near((prior-sim.PlayerAt(0).Health)/40f,taken) &&
                        Near(magic?live.MagicReduction:live.PhysicalReduction,1f-taken) &&
                        Near(card.Health/(magic?card.MagicHealth:card.PhysicalHealth),taken),
                        $"Small hit magic={magic} {scenario}");
                }
                float beforeLane=sim.PlayerAt(0).Health;
                sim.ApplyLaneDamage(0,12f,1);
                Check(Near(beforeLane-sim.PlayerAt(0).Health,12f),"Lane damage keeps PvE rules "+scenario);
                attributeCases++;
            }
        }
    }
}
// Both tanks share a role. Their natural stats must follow the kit even when
// the draft swaps them, and reforging must affect only the purchased armor.
var swapCheck=new MatchEconomy(attributeConfig,2);
foreach (int seat in new[] {0,1})
{
    string key=seat==0?"ratibor":"granit";
    swapCheck.Open(seat,"tank",seat,key);
    swapCheck.GrantMapGold(seat,5000);
    swapCheck.GrantXp(seat,10000);
    float natural=swapCheck.CombatTraits(seat).armor;
    Check(Near(natural,profiles[key].GetProperty("armor").GetSingle()+
        (progression.MaxLevel-1)*profiles[key].GetProperty("armor_per_level").GetSingle()),"Growth follows kit "+key);
    foreach(int item in new[]{5,2,7,MatchEconomy.ReforgeId(5)})
        Check(swapCheck.TryBuy(seat,item,true,Vector2.Zero,Vector2.Zero,1f),"Equip "+key);
    Check(Near(swapCheck.CombatTraits(seat).armor,natural+12f) && Near(swapCheck.Traits(seat).armor,12f),
        "Refine only the item "+key);
}
Console.WriteLine($"PASS: {attributeCases} hero attribute comparisons across levels, equipment and ally proximity.");

if(args.Length==2)
{
    var upgradedRules=JsonSerializer.Deserialize<SkillUpgradeState.Rules>(File.ReadAllText(args[1]),
        new JsonSerializerOptions{IncludeFields=true})!;
    var practiceLane=ThreeLaneFixture();
    var kitIds=new[]{"omela","lada","strizh","mgla","granit","iskra","gorn","veya","klin","tikhon"};
    var kitRoles=new[]{"mage","fighter","marksman","assassin","tank"};
    var practiceKits=roster.ToDictionary(h=>h.Id,h=>Balance<OfflineSkirmish.KitSpec>("hero_"+kitIds[h.Id-1]));
    var practiceMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,35),0,27,1);
    var practice=new OfflineSkirmish(practiceMotion,1,strikes,5,0,30,1200,lanes:practiceLane,kits:practiceKits);
    practice.ConfigureEconomy(new MatchEconomy.Config(economy,progression,items),roster.ToDictionary(h=>h.Id,
        h=>kitRoles[(h.Id-1)%5]),27,4,upgradedRules,123);
    practice.ConfigureMapRoles(120,60,3);
    practice.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,8,7);
    practice.ConfigureBotTactics(Balance<OfflineSkirmish.TacticsRules>("bot"));
    practice.BeginPractice(OfflineSkirmish.Exercise.Dummy,12);
    var projected=new SkillUpgradeState(upgradedRules,1,0,ranked:true);
    for(int slot=0;slot<3;slot++)
    {
        practice.Advance(Vector2.Zero,false);
        string key=practiceKits[1].skills[slot].name_key;
        int rank=projected.OfferedRank(slot,practice.Economy!.Level(0));
        var branch=slot==1?SkillUpgradeState.Choice.Tempo:SkillUpgradeState.Choice.Potency;
        Check(rank==4 && Near(practice.UpgradePreview(0,slot,SkillUpgradeState.Choice.Potency),projected.PowerPreview(slot,key,rank)) &&
            Near(practice.UpgradePreview(0,slot,SkillUpgradeState.Choice.Tempo),projected.TempoPreview(slot,rank)) &&
            practice.ChooseUpgrade(0,(slot+1)*3,branch)&&practice.Upgrades!.Rank(0,slot)==4,
            "Level 12 practice picks each offer once, matching the network preview.");
    }
    Check(Near(practice.SkillPowerFactor(0,2,"SKILL_OMELA_POOL_NAME"),1.085)&&Near(practice.SkillCooldownFactor(0,1),.945),
        "Full ranks retain Omela's override and tempo in combat.");

    // Two nearby laners still confer only one escort payment. Moving the
    // support next to a jungler alone must stop it on the next second.
    int Seat(ArenaRole role)=>Enumerable.Range(0,practice.PlayerCount)
        .First(i=>practice.PlayerAt(i).Hero.Spec.Team==0&&practice.PositionRole(i)==role);
    int roam=Seat(ArenaRole.Roam),gold=Seat(ArenaRole.Gold),jungle=Seat(ArenaRole.Jungle);
    var wallet=practice.Economy!;
    wallet.GrantXp(gold,100);
    wallet.GrantXp(jungle,100);
    practiceMotion.PracticePlace(gold,new Vector2(3,0),Vector2.UnitY);
    practiceMotion.PracticePlace(roam,new Vector2(5,0),Vector2.UnitY);
    while(practice.TickIndex<30)practice.Advance(Vector2.Zero,false);
    Check(Near(wallet.Xp(roam),1.8)&&Near(wallet.Xp(gold),100.8)&&Near(wallet.Xp(jungle),100.8),
        "Only the escort gets additional XP, once even with two laners.");
    practiceMotion.PracticePlace(roam,new Vector2(17,0),Vector2.UnitY);
    practiceMotion.PracticePlace(jungle,new Vector2(19,0),Vector2.UnitY);
    while(practice.TickIndex<60)practice.Advance(Vector2.Zero,false);
    Check(Near(wallet.Xp(roam),2.6)&&wallet.Gold(roam)==wallet.Gold(gold),
        "No escort payout outside laner range or additional gold.");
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
int originalGold=integrated.Gold(0);double originalXp=integrated.Xp(0);
skirmish.CreditEconomyCreep(1,skirmish.PlayerAt(0).Hero.Position,0,1.6f,1.3f);
Check(integrated.Gold(0)-originalGold==18&&integrated.Xp(0)>originalXp,
    "Lane bonus reaches actual hero wallet and XP callback");
int afterGold=integrated.Gold(0);
skirmish.CreditEconomyCreep(0,skirmish.PlayerAt(0).Hero.Position,0,1f,1.3f);
Check(integrated.Gold(0)==afterGold,"Allied minion never yields enemy gold");
int friendBefore=integrated.Gold(1),enemyBefore=integrated.Gold(5);
skirmish.CreditEconomyCreep(1,skirmish.PlayerAt(1).Hero.Position,-1,1f,1f,.65f,.2f);
Check(integrated.Gold(1)>friendBefore&&integrated.Gold(5)==enemyBefore,
    "Minion killed by nonhero grants nearby allied gold only when typed wave is enabled");
Console.WriteLine($"PASS: {checks} total assertions including economy callbacks in the match");

// Exercise the shipping profile, independent of the historical three-slot fixture.
Check(economy.item_slots==6 && economy.equipment_v2 && economy.reforge && economy.adaptive_shop &&
    economy.hero_traits=="all" && !economy.allow_duplicates, "Production gear and hero profile.");
MatchEconomy Shop(string role,int gold)
{
    var wallet=new MatchEconomy(new MatchEconomy.Config(economy,progression,items),1);
    wallet.Open(0,role);
    wallet.GrantMapGold(0,gold-economy.starting_gold);
    return wallet;
}
bool Buy(MatchEconomy wallet,int request)=>wallet.TryBuy(0,request,true,Vector2.Zero,Vector2.Zero,1);
foreach(var role in new[]{"mage","tank","fighter","marksman","assassin","support"})
for(int threats=0;threats<8;threats++)
{
    var wallet=Shop(role,5000);
    int expected=5000;
    for(int n=0;n<7;n++)
    {
        int wanted=wallet.BotItem(0,(threats&1)!=0,(threats&2)!=0,(threats&4)!=0,out var reason);
        var offer=wallet.Offer(0,MatchEconomy.BaseId(wanted));
        Check(offer.Request==wanted&&offer.Missing==0&&offer.Reason==MatchEconomy.Refusal.None,
            "The shop can fulfill the recommended request.");
        Check(n!=0||reason==MatchEconomy.PurchaseReason.Plan,"Visible opponents cannot displace the opening item.");
        Check((n==3)==(reason==MatchEconomy.PurchaseReason.Upgrade),"One reforge after three base purchases.");
        Check(Buy(wallet,wanted),"Bot plan can fill each slot with or without threats.");
        expected-=offer.Cost;
        Check(wallet.Gold(0)==expected&&wallet.TotalGold(0)==5000,"Exact charge, unaffected lifetime earnings.");
    }
    var inventory=Enumerable.Range(0,6).Select(i=>wallet.EquipmentAt(0,i)).ToArray();
    Check(wallet.OwnedCount(0)==6&&inventory.Count(MatchEconomy.Upgraded)==1&&
        inventory.Select(MatchEconomy.BaseId).Distinct().Count()==6&&wallet.BotItem(0)==0,
        "All six unique items and one reforge.");
    Check(items.items.All(item=>!Buy(wallet,item.id)&&!Buy(wallet,MatchEconomy.ReforgeId(item.id)))&&
        wallet.Gold(0)==expected,"A full build cannot be billed again.");
}

var low=Shop("tank",429);
Check(low.Offer(0,7)==(7,430,1,MatchEconomy.Refusal.Gold)&&!Buy(low,7)&&low.Gold(0)==429,"Exact missing gold.");
low.GrantMapGold(0,1);
Check(Buy(low,7)&&low.Offer(0,7).Reason==MatchEconomy.Refusal.Duplicate,"No premature reforge quote.");
low.GrantMapGold(0,495+560+419);
Check(Buy(low,2)&&Buy(low,5)&&low.Offer(0,7)==(263,420,1,MatchEconomy.Refusal.Gold)&&!Buy(low,263),
    "Reforge prices use the same balance and refusal path as a purchase.");
low.GrantMapGold(0,1);
Check(Buy(low,263)&&low.Gold(0)==0&&low.OwnedCount(0)==3&&low.EquipmentAt(0,0)==263,
    "A reforge replaces its original slot at the exact cost.");

bool Effect(int id,MatchEconomy.Effects e,int rank)=>id switch
{
    1=>Near(e.life_steal,.04*rank),
    2=>Near(e.magic_resist,6*rank),
    3=>Near(e.shield_break,.14*rank)&&Near(e.flat_pierce,3*rank),
    4=>Near(e.magic_power,5*rank)&&Near(e.percent_pierce,.04*rank),
    5=>Near(e.armor,6*rank),
    6=>Near(e.anti_heal,.2*rank)&&Near(e.anti_heal_sec,2),
    7=>Near(e.burst_resist,.06*rank),
    8=>Near(e.attack_speed,.04*rank)&&Near(e.crit,.04*rank),
    9=>Near(e.tenacity,.05*rank),
    _=>false
};
foreach(int id in Enumerable.Range(1,9))
{
    var wallet=Shop("mage",5000);
    Check(Buy(wallet,id)&&Effect(id,wallet.Traits(0),1),"Base passive "+id);
    foreach(var item in items.items.Where(it=>it.id!=id).Take(5))Check(Buy(wallet,item.id),"Fill before upgrade.");
    var baseline=wallet.Bonus(0);
    int request=MatchEconomy.ReforgeId(id);
    var packet=MapMatchWire.EncodeInput(new MapInputCommand(1,0,Vector2.Zero,action:MapCommandAction.Buy,arg:request));
    Check(MapMatchWire.TryDecodeInput(packet,out var decoded)&&decoded.Arg==request&&decoded.Action==MapCommandAction.Buy,
        "A reforge ID survives the ordinary purchase packet.");
    Check(Buy(wallet,decoded.Arg)&&wallet.Bonus(0).Equals(baseline)&&Effect(id,wallet.Traits(0),2)&&
        !Buy(wallet,id)&&!Buy(wallet,request),"Upgraded effect without duplicate base bonus "+id);
}
var defense=Shop("tank",5000);
Check(Buy(defense,2)&&Buy(defense,5)&&Buy(defense,7),"Both defenses and helmet.");
var penetration=Shop("mage",5000);
Check(Buy(penetration,3)&&Buy(penetration,4),"Both kinds of penetration.");
foreach(bool magic in new[]{true,false})
{
    double factor=100/(100+6*.96-3);
    var traits=defense.Traits(0);
    Check(Near(traits.Taken(99,1000,magic,penetration.Traits(0)),99*factor)&&
        Near(traits.Taken(100,1000,magic,penetration.Traits(0)),100*factor*.94),
        "Apply percentage, flat pierce, then burst mitigation at the inclusive threshold.");
}

// The same unmutated match supplies recommendations to the HUD and to bots.
// A visible healer takes precedence, a concealed one cannot change the plan.
var display=new OfflineSkirmish(new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,40),1,2,1),
    1,strikes,5,0,30,1200,kits:new Dictionary<int,OfflineSkirmish.KitSpec>
    {{1,Balance<OfflineSkirmish.KitSpec>("hero_strizh")},{6,Balance<OfflineSkirmish.KitSpec>("hero_tikhon")}});
display.ConfigureEconomy(new MatchEconomy.Config(economy,progression,items),
    new Dictionary<int,string>{{1,"marksman"},{6,"support"},{7,"mage"},{8,"assassin"}},2,5);
display.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1,15,15);
display.Economy!.GrantMapGold(0,5000);
Check(display.ShopDecision(0,out var plan)==8&&plan==MatchEconomy.PurchaseReason.Plan&&display.TryBuyItem(0,8),
    "Opening recommendation.");
foreach(var (seat,item,reason) in new[]{(5,6,MatchEconomy.PurchaseReason.VisibleHealing),
    (6,2,MatchEconomy.PurchaseReason.VisibleMagic),(7,5,MatchEconomy.PurchaseReason.VisibleAttack)})
{
    string before=display.ReplayDigest();
    Check(display.ShopDecision(0,out var why)==item&&why==reason&&before==display.ReplayDigest(),
        "Visible counter, no purchase or simulation side effects.");
    display.GrantInvisibility(seat,5);
}
Check(display.ShopDecision(0,out plan)==1&&plan==MatchEconomy.PurchaseReason.Plan,
    "Hidden attackers, mage and healer do not affect player advice.");
display.RevealToTeam(0,5,1);
Check(display.ShopDecision(0,out plan)==6&&plan==MatchEconomy.PurchaseReason.VisibleHealing,
    "Confirmed reveal can restore the counter recommendation.");
Console.WriteLine($"PASS: {checks} assertions with 48 six-slot builds, nine item effects and reforges, team visibility and purchase packets.");

// A real human-side command tape: purchases, upgrade, blessing, ping,
// movement, cast, recall and attack at their original match ticks.
if(args.Length==2)
{
    OfflineSkirmish MakeReplayFixture()
    {
        var specs=Enumerable.Range(1,10).Select(id=>new MatchMotion.HeroSpec(id,id<=5?0:1,(id-1)%5-2,1000,5,.5f)).ToArray();
        var replayMotion=new MatchMotion(specs,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,2f,1f);
        var replayAttacks=specs.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(h.Id==1?3f:.01f,h.Id==1?180f:1f,.2f));
        var replayRoles=specs.ToDictionary(h=>h.Id,h=>"tank");
        var replayKits=new Dictionary<int,OfflineSkirmish.KitSpec>{{1,Balance<OfflineSkirmish.KitSpec>("hero_iskra")}};
        var replayLane=new LaneCombat(new[]{new LaneObjectives.Building(0,new Vector2(0,-24),100000,true,false),
            new LaneObjectives.Building(1,new Vector2(0,24),100000,true,false)},new[]{1f,1f},
            new LaneCombat.CreepData{lanes=new[]{-2f,2f}},new LaneCombat.DefenseData(),new LaneCombat.DefenseData(),24f);
        var replayBossRules=Balance<GuardianEncounter.Data>("strazh");
        replayBossRules.hp_max=100;replayBossRules.spawn_sec=0;
        var replayBoss=new GuardianEncounter(replayBossRules,Vector2.Zero,1.6f,8f);
        var replayRecall=new OfflineSkirmish.RecallData{enabled=true,channel_sec=.2f,cooldown_sec=1f,
            FountainZ=2f,FountainRadius=3f,regen_delay_sec=1f,regen_hp_fraction_per_sec=.01f};
        var fixture=new OfflineSkirmish(replayMotion,1,replayAttacks,5,0,30,45,lanes:replayLane,guardian:replayBoss,recallData:replayRecall,kits:replayKits);
        var replayEconomy=Balance<MatchEconomy.EconomyRules>("economy");replayEconomy.starting_gold=1000;
        var replayUpgrades=JsonSerializer.Deserialize<SkillUpgradeState.Rules>(File.ReadAllText(args[1]),
            new JsonSerializerOptions{IncludeFields=true})!;
        fixture.ConfigureEconomy(new MatchEconomy.Config(replayEconomy,progression,items,bounty),replayRoles,2f,3f,replayUpgrades,123);
        fixture.Economy!.GrantXp(0,1000);
        fixture.Economy.GrantMapGold(0,3000);
        fixture.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,1.5f,1.5f);
        fixture.ConfigureTally(10,6);
        return fixture;
    }
    var recorded=MakeReplayFixture();
    var tape=new ReplayTape(123,0,Enumerable.Range(0,10).ToArray(),"fixture-config",false);
    recorded.EnableReplayRecording(tape);
    Check(recorded.TryBuyItem(0,7),"Replay accepts actual local purchase");
    Check(!recorded.TryBuyItem(0,7),"Rejected duplicate not recorded");
    int[] loadout={7,2,5,6,9,3};
    foreach(int item in loadout.Skip(1))Check(recorded.TryBuyItem(0,item),"Player fills the next equipment slot.");
    loadout[5]=MatchEconomy.ReforgeId(3);
    Check(recorded.TryBuyItem(0,loadout[5])&&!recorded.TryBuyItem(0,1)&&!recorded.TryBuyItem(0,263),
        "A single full-inventory reforge is accepted and recorded.");
    Check(recorded.TrySendTacticalSignal(0,TacticalSignalKind.Attention,new Vector2(4,4)),"Replay records local ping");
    recorded.Advance(Vector2.Zero,true);
    Check(recorded.Guardian!.LastWinningTeam==0&&recorded.Guardian.Reward(0).Selecting,"Actual attack secures blessing");
    Check(recorded.ChooseBlessingRoute(1),"Replay records real blessing selection");
    var upgrade=recorded.Upgrades!.Pending(0);
    Check(upgrade.HasValue&&recorded.ChooseUpgrade(0,upgrade.Value.Level,SkillUpgradeState.Choice.Tempo),"Replay records accepted upgrade");
    recorded.Advance(Vector2.Zero,false,extraSkill:1,extraAim:Vector2.UnitY);
    for(int k=0;k<33;k++)recorded.Advance(-Vector2.UnitX,false);
    recorded.Advance(Vector2.Zero,false,requestRecall:true);
    uint recallEnd=recorded.RecallStatus(0).End;
    Check(recallEnd>recorded.TickIndex,"Replay records actual recall");
    while(recorded.TickIndex<recallEnd)recorded.Advance(Vector2.Zero,false);
    Check(Vector2.Distance(recorded.PlayerAt(0).Hero.Position,new Vector2(-2,-2))<.1f,"Recall really returns to spawn");
    while(!recorded.Ended)recorded.Advance(Vector2.Zero,false);
    Check(tape.Complete&&tape.ActionCount==10&&tape.FrameCount==recorded.TickIndex,"Only accepted player actions are recorded in original order");
    Check(recorded.FinalResult is { CoreDestroyed:false }&&recorded.Economy!.Frozen&&
        recorded.FinalResult.Tick==recorded.TickIndex,"Timeout is separately labelled, captured once and economy freezes");
    using var stored=new MemoryStream();
    tape.Save(stored);
    byte[] bytes=stored.ToArray();
    stored.Position=0;
    var loaded=ReplayTape.Load(stored);
    Check(loaded.Complete&&loaded.FrameCount==tape.FrameCount&&loaded.ActionCount==tape.ActionCount&&
        loaded.FinalDigest==tape.FinalDigest&&loaded.BuildFingerprint==tape.BuildFingerprint&&
        loaded.CopyRoster().SequenceEqual(tape.CopyRoster()),"Persisted tape preserves exact descriptor and commands");
    bool Reject(byte[] invalid)
    {
        try{ReplayTape.Load(new MemoryStream(invalid));return false;}
        catch(InvalidDataException){return true;}catch(EndOfStreamException){return true;}
    }
    var corrupt=(byte[])bytes.Clone();corrupt[16]^=1;
    Check(Reject(corrupt)&&Reject(bytes[..^1])&&Reject(new byte[ReplayTape.MaxFileBytes+1]),
        "Replay storage rejects corrupt, truncated and oversized files");
    var reconstructed=MakeReplayFixture();
    var replay=new ReplayPlayer(loaded,reconstructed);
    while(replay.Step()&&!replay.Complete){}
    Check(replay.Complete&&!replay.Diverged&&recorded.ReplayDigest()==reconstructed.ReplayDigest(),"Human replay reconstructs exact final authoritative state");
    Check(Enumerable.Range(0,6).Select(i=>reconstructed.Economy!.EquipmentAt(0,i)).SequenceEqual(loadout)&&
        reconstructed.Guardian!.LastWinningTeam==0,"Replay preserves actual economy/objective outcomes");
    var mismatched=MakeReplayFixture();
    mismatched.Economy!.GrantGold(0,MatchEconomy.GoldReward.Tower);
    var invalidReplay=new ReplayPlayer(tape,mismatched);
    while(invalidReplay.Step()&&!invalidReplay.Complete){}
    Check(invalidReplay.Diverged&&!invalidReplay.Complete,"Replay rejects divergent authoritative checkpoint");
    Console.WriteLine($"PASS: actual human input replay {tape.FrameCount} ticks, {tape.ActionCount} accepted side commands, exact state and divergence detection.");
}

using System.Numerics;
using System.Text.Json;
using Rubezh.Preview;
using Rubezh.Simulation;

static void Check(bool success, string test)
{
    if (!success) throw new InvalidOperationException(test);
    Console.WriteLine("PASS: " + test);
}
var root = args.Single();
T From<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(root, file + ".json")),
    new JsonSerializerOptions { IncludeFields = true })!;
var heroIds = Enumerable.Repeat("iskra", 10).ToArray();
var roster = Enumerable.Range(1, 10).Select(i =>
    new MatchMotion.HeroSpec(i, i <= 5 ? 0 : 1, (i - 1) % 5, 100f, 0f, .5f)).ToArray();
var attacks = roster.ToDictionary(x => x.Id, x => x.Id == 1
    ? new OfflineSkirmish.BasicAttack(4.5f, 60f, .1f)
    : new OfflineSkirmish.BasicAttack(.1f, 1f, 1f));
MatchMotion Motion(float spawn = 2f, float spacing = 5f) =>
    new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30f, 30f), .5f, spawn, spacing);
OfflineSkirmish Fight(float spawn = 2f, GuardianEncounter? boss = null, LaneCombat? lanes = null,
    Dictionary<int, OfflineSkirmish.KitSpec>? kits = null) =>
    new OfflineSkirmish(Motion(spawn), 1, attacks, 5f, 0f, 30f, 60f, lanes: lanes, guardian: boss, kits: kits);
var heard = new List<(string, bool)>();
void Cue(string key, bool notice) => heard.Add((key, notice));
bool Has(string key, bool notice = false) => heard.Contains((key, notice));

var clash = Fight();
clash.ConfigureTally(8f, 8f);
var audio = new CombatSoundEvents(clash, 0, heroIds, 3f, 17f);
audio.AfterTick(Cue);
clash.Advance(Vector2.Zero, false);
audio.AfterTick(Cue);
Check(heard.Count == 0, "starting or holding position produces no phantom cues");
clash.Advance(Vector2.Zero, true);
audio.AfterTick(Cue);
Check(Has("attack") && Has("hit") && !Has("death"), "actual shot and applied damage play distinct cues");
int before = heard.Count;
audio.AfterTick(Cue);
Check(heard.Count == before, "repeated renderer read does not replay a tick");
heard.Clear();
for (int i = 0; i < 10 && clash.Score(0) == 0; i++)
{
    clash.Advance(Vector2.Zero, true);
    audio.AfterTick(Cue);
}
Check(clash.Score(0) == 1 && Has("death") && Has("BATTLE_FIRST_BLOOD", true), "credited first kill plays death and first blood");
heard.Clear();
for (int i = 0; i < 9; i++) { clash.Advance(Vector2.Zero, false); audio.AfterTick(Cue); }
Check(!Has("BATTLE_FIRST_BLOOD", true) && !Has("death"), "a dead hero and unchanged score are silent on later ticks");

heard.Clear();
var far = Fight(12f);
var outOfRange = new CombatSoundEvents(far, 0, heroIds, 3f, 17f);
far.Advance(Vector2.Zero, true);
outOfRange.AfterTick(Cue);
Check(!Has("attack") && !Has("hit"), "out-of-range input alone creates no sound");

heard.Clear();
var skill = Fight(8f, kits: new() {{1, From<OfflineSkirmish.KitSpec>("hero_iskra")}});
var audible = new CombatSoundEvents(skill, 0, heroIds, 3f, 17f);
skill.Advance(Vector2.Zero, false, extraSkill:1, extraAim:Vector2.UnitY);
audible.AfterTick(Cue);
Check(Has("iskra_skill_1"), "confirmed original hero skill uses the correct clip");
heard.Clear();
skill.Advance(Vector2.Zero, false, extraSkill:1, extraAim:Vector2.UnitY);
audible.AfterTick(Cue);
Check(!Has("iskra_skill_1"), "rejected recast while on cooldown has no sound");

heard.Clear();
var b = From<GuardianEncounter.Data>("strazh");
b.spawn_sec = 0f;
var guardian = new GuardianEncounter(b, Vector2.Zero, 1.6f, 8f);
var encounter = Fight(boss: guardian);
var objectiveSound = new CombatSoundEvents(encounter, 0, heroIds, 3f, 17f);
for (int i = 0; i < 150 && !Has("guardian_impact"); i++)
{
    encounter.Advance(Vector2.Zero, false);
    objectiveSound.AfterTick(Cue);
}
Check(Has("guardian_windup") && Has("guardian_impact"), "Guardian sound follows confirmed wind-up and impact");

heard.Clear();
var hiddenGuardian = new GuardianEncounter(b,Vector2.Zero,1.6f,8f);
var hiddenEncounter=Fight(boss:hiddenGuardian);
hiddenEncounter.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,.1f,.1f);
var hiddenAudio=new CombatSoundEvents(hiddenEncounter,0,heroIds,3f,17f);
bool hiddenImpact=false,hiddenWindup=false;
for(int k=0;k<150;k++)
{
    hiddenEncounter.Advance(Vector2.Zero,true);
    hiddenAudio.AfterTick(Cue);
    if(hiddenGuardian.Phase==GuardianEncounter.Stance.Windup)
    {
        hiddenWindup=true;
        if(hiddenEncounter.GuardianDangerFor(0))throw new InvalidOperationException("Unseen windup appears in HUD");
    }
    if(hiddenGuardian.Phase==GuardianEncounter.Stance.Impact)hiddenImpact=true;
}
Check(hiddenImpact && hiddenWindup && hiddenGuardian.Alive && !hiddenEncounter.CanSeeGuardian(0) &&
    hiddenGuardian.Health==hiddenGuardian.MaxHealth && !Has("guardian_windup") && !Has("guardian_impact"),
    "Public alive state remains, hidden boss cannot be auto-attacked or leak spatial audio");

heard.Clear();
var visibleGuardian=new GuardianEncounter(b,Vector2.Zero,1.6f,8f);
var visibleEncounter=Fight(boss:visibleGuardian);
visibleEncounter.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,2.4f,2.4f);
var visibleAudio=new CombatSoundEvents(visibleEncounter,0,heroIds,3f,17f);
bool visibleDanger=false,visibleSeen=false;
for(int k=0;k<120;k++)
{
    visibleEncounter.Advance(Vector2.Zero,true);
    visibleAudio.AfterTick(Cue);
    visibleDanger |= visibleEncounter.GuardianDangerFor(0);
    visibleSeen |= visibleEncounter.CanSeeGuardian(0);
    if(visibleDanger && visibleGuardian.Health<visibleGuardian.MaxHealth)break;
}
Check(visibleSeen&&visibleDanger&&visibleGuardian.Health<visibleGuardian.MaxHealth,
    "Visible boss permits danger warning and legitimate autoattack");

heard.Clear();
var buildings = new[] {new LaneObjectives.Building(1, new Vector2(0f, -23f), 1f, true, false)};
var lane = new LaneCombat(buildings, new[] {1f}, new LaneCombat.CreepData(),
    From<LaneCombat.DefenseData>("tower"), From<LaneCombat.DefenseData>("core"), 27f);
var ending = Fight(25f, lanes:lane);
var resultSound = new CombatSoundEvents(ending, 0, heroIds, 3f, 17f);
ending.Advance(Vector2.Zero, true);
resultSound.AfterTick(Cue);
resultSound.AfterTick(Cue);
Check(ending.Ended && heard.SequenceEqual(new[]{("RESULT_WIN", true)}), "destroying the core plays a single victory cue");

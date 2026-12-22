using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

internal static class NeutralObjectivesTests
{
    internal static void Run(string mapFile)
    {
        static void Check(bool success, string why)
        {
            if (!success) throw new InvalidOperationException(why);
        }
        static Vector2 XY(JsonElement e) => new(e[0].GetSingle(), e[1].GetSingle());
        var balance = Path.GetDirectoryName(mapFile)!;
        var options = new JsonSerializerOptions { IncludeFields = true };
        using var map = JsonDocument.Parse(File.ReadAllText(mapFile));
        using var riverJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(balance, "river_spirit.json")));
        using var progression = JsonDocument.Parse(File.ReadAllText(Path.Combine(balance, "progression.json")));
        var river = riverJson.RootElement.Deserialize<NeutralObjectives.RiverData>(options)!;
        var sites = riverJson.RootElement.GetProperty("sites").EnumerateArray().Select(XY).ToArray();
        var campJson = map.RootElement.GetProperty("side_camps");
        var camps = campJson.Deserialize<NeutralObjectives.CampData>(options)!;
        var campSites = campJson.GetProperty("sites").EnumerateArray().Select(s => new NeutralObjectives.CampSite(
            XY(s.GetProperty("center")), s.GetProperty("members").EnumerateArray().Select(XY).ToArray(),
            s.GetProperty("reward").GetString() == "haste")).ToArray();
        var xp = progression.RootElement.GetProperty("xp_camp").GetSingle();
        NeutralObjectives Create(int seed, bool separateCamps = false)
        {
            var a = separateCamps ? campSites.Select(c => new NeutralObjectives.CampSite(
                c.Center + new Vector2(0, 20f), c.Members.Select(v => v + new Vector2(0, 20f)).ToArray(), c.Haste)).ToArray() : campSites;
            return new NeutralObjectives(river, sites, camps, a, seed, xp);
        }
        OfflineSkirmish Match(NeutralObjectives n, float spawnZ = 1.6f, float speed = 0f)
        {
            var heroes = Enumerable.Range(0, 10).Select(i =>
                new MatchMotion.HeroSpec(i + 1, i / 5, i % 5 - 2, 1000f, i == 0 ? speed : 0f, 0.6f)).ToArray();
            var attacks = heroes.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(0.01f, 1f, 10f));
            var motion = new MatchMotion(heroes, Array.Empty<MapMotion.Circle>(), new Vector2(30, 30), 0.1f, spawnZ, 6.5f);
            return new OfflineSkirmish(motion, 1, attacks, 6f, 0.45f, 25f, 800f, neutrals: n);
        }
        var n = Create(100, true);
        var match = Match(n);
        var startTick = SkillTiming.Ticks(river.first_sec);
        while (match.TickIndex < startTick - 1) match.Advance(Vector2.Zero, false);
        Check(n.Spirit == null, "Spirit exists before original first spawn.");
        match.Advance(Vector2.Zero, false);
        Check(n.Spirit is { Alive: true } spirit && spirit.Position == sites[0] && spirit.Health == river.hp,
            "Original first Spirit spawn has wrong shore or health.");
        var h = match.PlayerAt(0).Hero;
        var hp = match.PlayerAt(0).Health;
        Check(n.TryAutoAttack(match, h, 5f, 1f), "In-range hit did not select live Spirit.");
        Check(n.SpiritBlinkUntil > match.TickIndex, "Spirit did not signal that it was hit.");
        match.Advance(Vector2.Zero, false);
        Check(match.PlayerAt(0).Health == hp - river.damage, "Spirit did not retaliate against its last attacker.");
        var awards = new List<(int, float)>();
        var gold = new List<(int, string)>();
        n.AwardXp = (index, amount) => awards.Add((index, amount));
        n.AwardGold = (index, key) => gold.Add((index, key));
        Check(n.TryAutoAttack(match, h, 5f, river.hp), "Killing blow did not hit Spirit.");
        Check(n.Spirit is { Alive: false } && n.SpiritKills(0) == 1 && match.Score(0) == 0 &&
              n.SpiritContests == 1 && awards.Count == 5 && awards.All(e => e.Item1 < 5 && e.Item2 == river.reward_xp) &&
              gold.SequenceEqual(new[] { (0, "river_spirit_team_gold") }) &&
              match.PlayerAt(0).Shield == river.shield && match.PlayerAt(4).Shield == 0 && match.PlayerAt(5).Shield == 0,
            "Spirit death, team reward, contest or shield radius is wrong.");
        uint shieldEnd = match.TickIndex + SkillTiming.Ticks(river.shield_sec);
        while (match.TickIndex < shieldEnd) match.Advance(Vector2.Zero, false);
        Check(match.PlayerAt(0).Shield == 0, "Spirit shield persisted after expiry.");
        int seen = 1;
        foreach (var seconds in new[] { river.first_sec + river.interval_sec, river.first_sec + 2 * river.interval_sec, river.last_sec })
        {
            uint tick = SkillTiming.Ticks(seconds);
            while (match.TickIndex < tick - 1) match.Advance(Vector2.Zero, false);
            Check(n.SpiritSpawns == seen, "Spirit spawned an extra interval.");
            match.Advance(Vector2.Zero, false);
            seen++;
            Check(n.SpiritSpawns == seen && n.Spirit is { Alive: true } r && r.Position == sites[(seen - 1) % sites.Length] && r.Health == river.hp,
                "Spirit schedule or alternating shore is wrong.");
        }

        n = Create(101);
        match = Match(n, 3f);
        var monster = n.Monsters[0];
        Check(n.ClosestActiveCamp(monster.Position, 1f) == 0 &&
              n.ClosestActiveCamp(monster.Position + new Vector2(100, 100), 9f) == -1 &&
              n.ClosestActiveCamp(monster.Position, float.NaN) == -1 &&
              !n.IsHasteCamp(0) && n.IsHasteCamp(n.Monsters.Count - 1),
            "Camp captions must use local proximity and distinguish heal from haste.");
        match.Advance(Vector2.Zero, false);
        Check(monster.Phase == NeutralObjectives.CampPhase.Windup, "Camp missed a hero at its guard location.");
        while (match.TickIndex < monster.ImpactAt - 1) match.Advance(Vector2.Zero, false);
        Check(match.PlayerAt(0).Health == 1000f, "Camp bite struck before its cue.");
        match.Advance(Vector2.Zero, false);
        Check(match.PlayerAt(0).Health == 1000f - camps.damage, "Camp bite should damage its locked stationary target.");
        var a = match.PlayerAt(0).Hero;
        Check(n.TryAutoAttack(match, a, 1f, camps.hp) && !monster.Alive && monster.RespawnAt == 0 &&
              MathF.Abs(match.PlayerAt(0).Health - Math.Min(1000f, 1000f - camps.damage + 1000f * camps.heal_ratio)) < .001f,
            "Camp heal or paired respawn gating is wrong.");
        Check(n.ClosestActiveCamp(monster.Position, .001f) == -1, "Dead monster still offered a camp caption.");
        var b = match.PlayerAt(5).Hero;
        Check(n.TryAutoAttack(match, b, 12f, camps.hp) && monster.RespawnAt != 0 &&
            monster.RespawnAt == n.Monsters[1].RespawnAt && n.CampKills == 2, "Camp pair did not schedule joint respawn.");
        while (match.TickIndex < monster.RespawnAt - 1) match.Advance(Vector2.Zero, false);
        Check(!monster.Alive, "Camp respawned early.");
        match.Advance(Vector2.Zero, false);
        Check(monster.Alive && n.Monsters[1].Alive && monster.Health == camps.hp, "Camp pair did not respawn at full health.");

        n = Create(100);
        match = Match(n, 3f);
        int eastHero = 4;
        var east = match.PlayerAt(eastHero).Hero;
        Check(n.TryAutoAttack(match, east, 1f, camps.hp) && n.MovementMultiplier(eastHero, match.TickIndex) == camps.haste_mult &&
            n.MovementMultiplier(eastHero, match.TickIndex + SkillTiming.Ticks(camps.haste_sec)) == 1f &&
            n.MovementMultiplier(0, match.TickIndex) == 1f, "Camp haste applies to the wrong hero or duration.");

        n = Create(100);
        match = Match(n, 3f, 18f);
        match.Advance(Vector2.Zero, false);
        uint impact = n.Monsters[0].ImpactAt;
        while (match.TickIndex < impact) match.Advance(Vector2.UnitX, false);
        Check(match.PlayerAt(0).Health == 1000f, "Moving out during camp windup should dodge the bite.");
        Console.WriteLine("PASS: original River Spirit schedule/shores, retaliation, contest, team reward, shield expiry; camp windup/dodge, heal/haste, paired respawn.");
    }
}

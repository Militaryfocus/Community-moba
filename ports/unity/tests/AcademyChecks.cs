using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Lesson = Rubezh.Simulation.AcademySession.Lesson;
using Outcome = Rubezh.Simulation.AcademySession.Outcome;
using Impact = Rubezh.Simulation.AcademySession.Impact;

internal static class AcademyChecks
{
    internal static void Run(string balance)
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
            Console.WriteLine("PASS: " + message);
        }
        var layout = JsonSerializer.Deserialize<AcademySession.Layout>(File.ReadAllText(Path.Combine(balance, "training.json")),
            new JsonSerializerOptions { IncludeFields = true })!;
        using var hero = JsonDocument.Parse(File.ReadAllText(Path.Combine(balance, "hero_iskra.json")));
        static float N(JsonElement obj, string name) => obj.GetProperty(name).GetSingle();
        var h = hero.RootElement;
        var b = h.GetProperty("skills")[0];
        var spec = new MatchMotion.HeroSpec(1, 0, 0, N(h, "hp_max"), N(h, "move_speed"), N(h, "body_radius"));
        var attack = new OfflineSkirmish.BasicAttack(N(h, "attack_range"), N(h, "attack_damage"), N(h, "attack_cooldown"));
        var bolt = new BoltMotion.Config(N(b, "range"), N(b, "speed"), N(b, "radius"),
            N(b, "damage"), N(b, "spawn_offset"), N(b, "cooldown"));
        var lesson = new AcademySession(layout, spec, attack, bolt, Array.Empty<MapMotion.Circle>(), new Vector2(30), 0.1f);

        lesson.Advance(Vector2.Zero, true, Vector2.UnitX);
        Check(lesson.Current == Lesson.Move && lesson.LastImpact == Impact.None, "wrong input cannot complete movement");
        for (int i = 0; i < 30 && lesson.Current == Lesson.Move; i++) lesson.Advance(Vector2.UnitX, false, null);
        Check(lesson.Current == Lesson.Attack && lesson.Result(Lesson.Move) == Outcome.Completed, "reaching the original ring completes movement");
        for (int i = 0; i < 65; i++) lesson.Advance(Vector2.UnitY, i == 64, null);
        Check(lesson.Current == Lesson.Attack && lesson.LastImpact == Impact.None, "out-of-range basic attack does not count");
        for (int i = 0; i < 65; i++) lesson.Advance(-Vector2.UnitY, false, null);
        lesson.Advance(Vector2.Zero, true, null);
        Check(lesson.Current == Lesson.Bolt && lesson.Result(Lesson.Attack) == Outcome.Completed &&
            lesson.LastImpact == Impact.Attack && lesson.LastDamage == attack.Damage, "only an in-range basic hit advances the second lesson");
        var dummy = lesson.Dummy;
        lesson.Advance(Vector2.Zero, true, -Vector2.UnitY);
        for (int i = 0; i < 120; i++) lesson.Advance(Vector2.Zero, true, null);
        Check(lesson.Current == Lesson.Bolt && lesson.Dummy != dummy && lesson.LastImpact == Impact.Attack,
            "a missed bolt and basic input do not pass the patrol lesson");
        lesson.Advance(Vector2.Zero, false, lesson.Dummy - lesson.Position);
        for (int i = 0; i < 30 && lesson.Current == Lesson.Bolt; i++) lesson.Advance(Vector2.Zero, false, null);
        Check(lesson.Current == Lesson.Summary && lesson.Result(Lesson.Bolt) == Outcome.Completed &&
            lesson.LastImpact == Impact.Bolt && lesson.LastDamage == bolt.Damage, "confirmed collision with moving dummy completes the third lesson");
        lesson.Repeat();
        Check(lesson.Result(Lesson.Move) == Outcome.Pending && lesson.Current == Lesson.Move &&
            lesson.LastImpact == Impact.None && lesson.Projectile == null, "restart clears results and stale combat state");
        lesson.Skip(); lesson.Skip();
        lesson.Advance(Vector2.Zero, false, -Vector2.UnitY);
        lesson.Repeat();
        Check(lesson.Current == Lesson.Bolt && lesson.Result(Lesson.Attack) == Outcome.Skipped &&
            lesson.Projectile == null && lesson.LastImpact == Impact.None, "repeat clears an in-flight bolt without erasing skipped results");
        Check(lesson.Skip() && !lesson.Skip() && lesson.Result(Lesson.Bolt) == Outcome.Skipped,
            "skip is recorded separately and summary is stable");

        using var map = JsonDocument.Parse(File.ReadAllText(Path.Combine(balance, "map.json")));
        var m = map.RootElement;
        var stones = m.GetProperty("stones").EnumerateArray().Select(stone =>
        {
            var pos = stone.GetProperty("pos");
            return new MapMotion.Circle(new Vector2(pos[0].GetSingle(), pos[1].GetSingle()), N(stone, "radius"));
        }).ToArray();
        lesson = new AcademySession(layout, spec, attack, bolt, stones,
            new Vector2(N(m, "half_width"), N(m, "half_length")), N(m, "move_margin"));
        for (int i = 0; i < 30 && lesson.Current == Lesson.Move; i++) lesson.Advance(Vector2.UnitX, false, null);
        lesson.Advance(Vector2.Zero, true, null);
        lesson.Advance(Vector2.Zero, false, lesson.Dummy - lesson.Position);
        for (int i = 0; i < 30 && lesson.Current == Lesson.Bolt; i++) lesson.Advance(Vector2.Zero, false, null);
        Check(lesson.Current == Lesson.Summary && lesson.Result(Lesson.Move) == Outcome.Completed &&
              lesson.Result(Lesson.Attack) == Outcome.Completed && lesson.Result(Lesson.Bolt) == Outcome.Completed,
            "all three lessons complete with the canonical practice map obstacles");
    }
}

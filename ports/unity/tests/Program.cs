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
foreach (var entry in oracle.RootElement.EnumerateArray())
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

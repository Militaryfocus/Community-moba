using System.Text.Json;
using Rubezh.Simulation;
using Model = Rubezh.Simulation.OfflineSkirmish.BotModel;

internal sealed record SelfPlayPair(Model? A, Model? B)
{
    internal static SelfPlayPair? Load(bool compatible, int matchCount)
    {
        string? a = Environment.GetEnvironmentVariable("RUBEZH_POLICY_A");
        string? b = Environment.GetEnvironmentVariable("RUBEZH_POLICY_B");
        if (a == null && b == null) return null;
        if (a == null || b == null || !compatible)
            throw new ArgumentException("Self-play requires A and B in paired, offline, three-lane opening matches.");
        var pair = new SelfPlayPair(Read(a), Read(b));
        Console.Error.WriteLine($"SELFPLAY_V1 pairs={matchCount / 2}");
        return pair;
    }

    private static Model? Read(string path)
    {
        if (path == "baseline") return null;
        if (new FileInfo(path).Length > 16384) throw new InvalidDataException("Policy too large.");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var json = doc.RootElement;
        if (json.ValueKind != JsonValueKind.Object || json.EnumerateObject().Count() != 2 ||
            !json.TryGetProperty("schema", out var schema) || !json.TryGetProperty("weights", out var weights))
            throw new InvalidDataException("Expected schema and weights.");
        var model = new Model { schema = schema.GetInt32(),
            weights = weights.EnumerateArray().Select(x => x.GetSingle()).ToArray() };
        model.Freeze();
        return model;
    }

    internal void Apply(OfflineSkirmish match, int leg)
    {
        // Follow the draft across the map, including when rebuilding for replay.
        if (leg == 0) match.ConfigureBotModels(A, B);
        else match.ConfigureBotModels(B, A);
    }
}

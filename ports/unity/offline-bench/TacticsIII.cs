// Offline-only residual on the legal targets from PickFight. No Unity asset or
// network protocol accepts this separate experimental vector.
namespace Rubezh.Simulation;

internal sealed record RolePolicy(float[] A, float[] B)
{
    internal static RolePolicy? Load(SelfPlayPair? pair, bool eligible)
    {
        string? path = Environment.GetEnvironmentVariable("RUBEZH_ROLE_POLICY");
        if (path == null) return null;
        if (!eligible || pair?.A?.schema != 2 || pair.B?.schema != 2 ||
            new FileInfo(path).Length > 4096)
            throw new ArgumentException("Expected a seeded offline combat pair.");
        var weights = System.Text.Json.JsonSerializer.Deserialize<float[][]>(File.ReadAllBytes(path));
        if (weights == null || weights.Length != 2 || weights.Any(v => v == null ||
            v.Length != 20 || v.Any(x => !float.IsFinite(x) || Math.Abs(x) > 3)))
            throw new ArgumentException("Expected two bounded role vectors.");
        return new RolePolicy(weights[0], weights[1]);
    }
}

public sealed partial class OfflineSkirmish
{
    internal void AssignSquad(int team) => squadMask = 1 << team;
    internal int SquadTeam => squadMask switch { 1 => 0, 2 => 1, _ => -1 };
    internal RolePolicy? RolesIII;
    internal int RoleSideA, RoleCallsA, RoleCallsB;

    private void RankTeamTarget(int team, int front, int guard, int foe, int threats,
        int ready, TacticsRules rules, ref bool unsafeEntry, ref float score)
    {
        if (RolesIII == null || !HasCombatModel(front)) return;
        bool a = team == RoleSideA;
        if (a) RoleCallsA++; else RoleCallsB++;
        var w = a ? RolesIII.A : RolesIII.B;
        int n = 4 * (int)mapRoles[front]; // Exp, Gold, Mid, Jungle, Roam
        float health = hp[front] / MaxHealth(front);
        float lead = Math.Clamp((ready - threats) * .5f, -1f, 1f);
        float urgency = guard >= 0 ? 1f - hp[guard] / MaxHealth(guard) : 0f;
        float finish = 1f - hp[foe] / MaxHealth(foe);
        // Only a voluntary chase can be vetoed. A zero vector is exactly II.
        if (guard < 0 && lead <= 0f &&
            health < rules.retreat_hp_frac + .5f * (1f - rules.retreat_hp_frac) * MathF.Tanh(w[n]))
        {
            unsafeEntry = true;
            return;
        }
        float priority = w[n + 1] * lead + w[n + 2] * finish + w[n + 3] * urgency;
        score -= rules.team_follow_weight * MathF.Tanh(priority);
    }
}

#nullable enable
using System;

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        // Immutable during a match. Only training or an explicitly enabled balance
        // profile can install a policy. No weights are fitted on the device.
        [Serializable] internal sealed class BotModel
        {
            public int schema = 0;
            public float[] weights = Array.Empty<float>();

            internal float[] Freeze()
            {
                if (weights == null || !((schema == 1 && weights.Length == 32) ||
                    (schema == 2 && weights.Length == 64)))
                    throw new ArgumentException("Expected 32 weights for schema 1 or 64 for schema 2.");
                foreach (float w in weights)
                    if (!(w >= -3f && w <= 3f))
                        throw new ArgumentException("Invalid self-play weight.");
                return (float[])weights.Clone();
            }
        }

        private float[]? blueModel, redModel;
        internal const int MaxBotMix = 5;
        internal const int CombatPreset = MaxBotMix + 1;
        // These IDs are part of the replay format. Never reuse one for different weights.
        internal const int Trial2000Preset = CombatPreset + 1;
        internal const int SquadPreset = Trial2000Preset + 1;
        internal const int MaxBotPreset = SquadPreset;
        internal int BotMix { get; private set; }
        private float modelInfluence;

        internal void ConfigureBotMix(int mix)
        {
            if (mix < 0 || mix > MaxBotPreset) throw new ArgumentOutOfRangeException(nameof(mix));
            if (mix == 0) { ConfigureBotModels(null, null); return; }
            bool combat = mix >= CombatPreset;
            var model = mix switch
            {
                Trial2000Preset => tactics?.self_play_trial_2000,
                CombatPreset or SquadPreset => tactics?.self_play_combat,
                _ => tactics?.self_play
            };
            if (model == null || model.schema != (combat ? 2 : 1))
                throw new ArgumentException("Missing trained bot policy.");
            ConfigureBotModels(model, model);
            modelInfluence = combat ? 1f : mix / (float)MaxBotMix;
            BotMix = mix;
            if (mix == SquadPreset) squadMask = 3;
        }

        internal void ConfigureBotModels(BotModel? blue, BotModel? red)
        {
            if (TickIndex != 0 || IsRecordingReplay || tactics == null || !tactics.map_tactical_roles ||
                Lanes?.HasThreeRoutes != true)
                throw new InvalidOperationException("Set up policies on the three-lane map before tick one.");
            var left = blue?.Freeze();
            var right = red?.Freeze();
            blueModel = left;
            redModel = right;
            BotMix = 0;
            squadMask = 0;
            modelInfluence = 1f;
        }

        // Second stage keeps the four tactical units frozen. Only the last
        // four units are learned here. Neither inference nor counters use RNG.
        private bool HasCombatModel(int i) =>
            (blueModel?.Length == 64 || redModel?.Length == 64) &&
            UsesTeamVision && UsesTactics(i) && PositionRole(i).HasValue &&
            (motion.HeroAt(i).Spec.Team == 0 ? blueModel : redModel)?.Length == 64;

        private float LearnedCombat(int i, int output, float contextA, float contextB)
        {
            if (!HasCombatModel(i)) return 0f;
            float[] w = (motion.HeroAt(i).Spec.Team == 0 ? blueModel : redModel)!;
            int n = 32 + 8 * output;
            var (friends, threats) = LocalTacticalCounts(i, tactics!.tactical_group_radius);
            float hpInput = 2f * hp[i] / MaxHealth(i) - 1f;
            return modelInfluence * (float)Math.Tanh(w[n] + w[n+1] * hpInput +
                w[n+2] * ((threats - friends) / 5f) + w[n+3] * ((friends - 1) / 4f) +
                w[n+4] * Math.Min(1f, attacks[i].Range / 10f) +
                w[n+5] * (mapRoles[i] == ArenaRole.Roam || mapRoles[i] == ArenaRole.Jungle ? 1f : 0f) +
                w[n+6] * Math.Clamp(contextA, -1f, 1f) + w[n+7] * Math.Clamp(contextB, -1f, 1f));
        }

        // Opt-in diagnostics measure changed decisions, not casts, hits or rewards.
        internal int[]? CombatChoices { get; set; }
        private void RecordCombatChoice(int i, int output)
        {
            if (CombatChoices != null) CombatChoices[motion.HeroAt(i).Spec.Team * 4 + output]++;
        }

        // Four independent tanh units. Their bounded residuals can change a decision,
        // never the range of an actual attack, fog of war, damage or cooldown.
        private readonly struct BotAdjustment
        {
            internal readonly float Pursuit, Retreat, Objective, Spacing;

            internal BotAdjustment(float[] w, float health, int allies, int enemies,
                float basicRange, ArenaRole role, bool opening, float influence)
            {
                float hpInput = 2f * health - 1f;
                float pressure = (enemies - allies) / 5f;
                float support = (allies - 1) / 4f;
                float reach = Math.Min(1f, basicRange / 10f);
                float jungle = role == ArenaRole.Jungle ? 1f : 0f;
                float roam = role == ArenaRole.Roam ? 1f : 0f;
                float early = opening ? 1f : 0f;
                float Unit(int n) => influence * (float)Math.Tanh(w[n] + w[n+1] * hpInput +
                    w[n+2] * pressure + w[n+3] * support + w[n+4] * reach +
                    w[n+5] * jungle + w[n+6] * roam + w[n+7] * early);
                Pursuit = Unit(0);
                Retreat = Unit(8);
                Objective = Unit(16);
                Spacing = Unit(24);
            }
        }
    }
}

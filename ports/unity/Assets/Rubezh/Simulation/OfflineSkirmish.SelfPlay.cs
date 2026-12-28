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
                if (schema != 1 || weights == null || weights.Length != 32)
                    throw new ArgumentException("Expected 32 weights for self-play schema 1.");
                foreach (float w in weights)
                    if (!(w >= -3f && w <= 3f))
                        throw new ArgumentException("Invalid self-play weight.");
                return (float[])weights.Clone();
            }
        }

        private float[]? blueModel, redModel;
        internal const int MaxBotMix = 5;
        internal int BotMix { get; private set; }
        private float modelInfluence;

        internal void ConfigureBotMix(int mix)
        {
            if (mix < 0 || mix > MaxBotMix) throw new ArgumentOutOfRangeException(nameof(mix));
            if (mix == 0) { ConfigureBotModels(null, null); return; }
            var model = tactics?.self_play ?? throw new ArgumentException("Missing trained bot policy.");
            ConfigureBotModels(model, model);
            modelInfluence = mix / (float)MaxBotMix;
            BotMix = mix;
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
            modelInfluence = 1f;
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

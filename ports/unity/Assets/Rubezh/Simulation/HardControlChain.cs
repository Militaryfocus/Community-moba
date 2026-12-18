using System;

namespace Rubezh.Simulation
{
    internal sealed class HardControlChain
    {
        [Serializable]
        internal sealed class Rules
        {
            public bool enabled = false;
            public float window_sec = 0f, min_duration_sec = 0f;
            public float[] duration_factors = Array.Empty<float>();
        }

        private readonly uint[] expires;
        private readonly int[] tier;
        private readonly float[] factors;
        private readonly uint window;
        private readonly float minimum;

        public HardControlChain(Rules rules, int count)
        {
            expires = new uint[count]; tier = new int[count];
            factors = rules.enabled && rules.window_sec > 0f && !float.IsInfinity(rules.window_sec)
                ? (float[])rules.duration_factors.Clone() : Array.Empty<float>();
            window = factors.Length == 0 ? 0 : SkillTiming.Ticks(rules.window_sec);
            minimum = Math.Max(1f / MatchMotion.TickRate, rules.min_duration_sec);
            var previous = 1f;
            for (int i = 0; i < factors.Length; i++)
            {
                previous = float.IsNaN(factors[i]) ? previous : Math.Clamp(factors[i], 0f, previous);
                factors[i] = previous;
            }
        }

        public float Impact(int index, uint tick)
        {
            if (window == 0) return 1f;
            int applied = tick < expires[index] ? tier[index] : 0;
            tier[index] = Math.Min(applied + 1, factors.Length - 1);
            expires[index] = tick + window;
            return factors[applied];
        }

        public float Duration(float seconds, float factor) =>
            factor >= 1f || seconds <= 0f ? seconds : Math.Min(seconds, Math.Max(minimum, seconds * factor));

        public void Clear(int index) { expires[index] = 0; tier[index] = 0; }
    }
}

using System;

namespace Rubezh.Preview
{
    // Pure resolution policy, independent of Unity so it can be regression-tested.
    internal static class MobileRenderBudget
    {
        internal const int ShortEdgeCap = 720;
        private static readonly int[] Caps = {540,600,720,900,1080};
        internal static int Available(int request,int native)
        {
            int best=Caps[0];
            if (Array.IndexOf(Caps,request)<0) request=ShortEdgeCap;
            foreach (int cap in Caps)
                if (cap<=request && cap<=native) best=cap;
            return best;
        }

        // 540 is reserved for automatic fallback. Normal devices keep their
        // original default, and the menu never offers super-sampling.
        internal static int Next(int current,int native)
        {
            foreach(int cap in Caps)
                if (cap>=600 && cap>current && cap<=native) return cap;
            return Available(600,native);
        }

        internal static (int Width, int Height) CappedResolution(int width, int height, int cap = ShortEdgeCap)
        {
            if (width <= 0 || height <= 0 || cap <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            int shortEdge = Math.Min(width, height);
            if (shortEdge <= cap) return (width, height);
            double scale = (double)cap / shortEdge;
            return ((int)Math.Round(width*scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(height*scale, MidpointRounding.AwayFromZero));
        }
        // A stable one-way quality fallback for a single battle. Slow
        // motion during a sustained window requests a lower render tier;
        // input-active frames defer applying any resolution change.
        internal sealed class Governor
        {
            private int frames, windowTarget;
            private double seconds;
            private float worstFrame;
            private bool pending;
            // Each tier lasts until the scene is reloaded. Avoid toggling
            // expensive shader variants when a phone is close to budget.
            internal bool ReducedSurface { get; private set; }
            internal bool Pending => pending || pressureLevel>Level;
            internal int Level { get; private set; }
            private readonly int initialTier;
            internal Governor(int requestedCap=ShortEdgeCap)
            {
                initialTier=Array.IndexOf(Caps,Available(requestedCap,int.MaxValue));
            }
            internal int Cap => Caps[initialTier-Level];

            private void ClearSamples() { frames = 0; seconds = 0; worstFrame = 0; }
            internal void ResetWindow() { ClearSamples(); pending = false; }

            // Reduce extra passes immediately. Even under OS pressure,
            // reconfigure touch coordinates only between gestures.
            private int pressureLevel;
            internal bool RespondToPressure(int thermal,bool memoryWarning,bool safeToChange)
            {
                if(memoryWarning || thermal>=3)
                {
                    ReducedSurface=true;
                    int desired=thermal>=4?initialTier:Math.Max(0,initialTier-1);
                    pressureLevel=Math.Max(pressureLevel,desired);
                }
                if(!safeToChange || pressureLevel<=Level)return false;
                ResetWindow();
                Level=pressureLevel;
                return true;
            }

            internal bool Observe(float delta, bool safeToChange, int targetFps = 30)
            {
                // A native 540p display starts at the floor and still needs
                // cheaper terrain and shadows if frames consistently arrive late.
                if (Level >= initialTier && ReducedSurface) return false;
                if (!(delta > 0) || delta > .25f)
                { ResetWindow(); return false; }
                int target = targetFps > 0 ? Math.Min(targetFps, 120) : 30;
                if (windowTarget != target) { ResetWindow(); windowTarget = target; }
                frames++;
                seconds += delta;
                worstFrame = Math.Max(delta, worstFrame);
                if (seconds >= 3)
                {
                    // Ignore the single slowest frame (e.g. asset upload).
                    // The caller supplies the sustainable display cadence,
                    // including the current refresh divisor.
                    double fps = (frames - 1) / (seconds - worstFrame);
                    double floor = target <= 30 ? target * (29.0 / 30.0) : target * .88;
                    bool slow = fps < floor;
                    // At higher caps, let cheaper materials and shadows
                    // work for a whole window before dropping resolution.
                    // Severe stalls below 29 FPS retain the fast fallback.
                    pending = Level < initialTier && slow && (ReducedSurface || fps < 29);
                    ReducedSurface |= slow;
                    ClearSamples();
                }
                if (!pending || !safeToChange) return false;
                ResetWindow();
                Level++;
                return true;
            }
        }
    }
}

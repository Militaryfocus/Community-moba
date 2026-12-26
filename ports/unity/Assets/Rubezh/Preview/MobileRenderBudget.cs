using System;

namespace Rubezh.Preview
{
    // Pure resolution policy, independent of Unity so it can be regression-tested.
    internal static class MobileRenderBudget
    {
        internal const int ShortEdgeCap = 720;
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
            private int frames;
            private float seconds;
            private bool pending;
            // Surface/shadow quality can react during a touch; only a screen
            // resize changes pointer geometry and must wait for release.
            internal bool Pending => pending;
            internal int Level { get; private set; }
            internal int Cap => Level == 0 ? ShortEdgeCap : Level == 1 ? 600 : 540;

            internal void ResetWindow() { frames = 0; seconds = 0; pending = false; }

            internal bool Observe(float delta, bool safeToChange)
            {
                if (Level >= 2) return false;
                if (!(delta > 0) || float.IsInfinity(delta) || delta > .25f)
                { ResetWindow(); return false; }
                frames++;
                seconds += delta;
                if (seconds >= 3f)
                {
                    // Re-evaluate even while a touch gesture defers switching:
                    // a recovered frame rate cancels an obsolete request.
                    pending = frames / seconds < 29f;
                    frames = 0; seconds = 0;
                }
                if (!pending || !safeToChange) return false;
                ResetWindow();
                Level++;
                return true;
            }
        }
    }
}

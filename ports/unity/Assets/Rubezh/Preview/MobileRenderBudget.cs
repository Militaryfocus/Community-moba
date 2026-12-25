using System;

namespace Rubezh.Preview
{
    // Pure resolution policy, independent of Unity so it can be regression-tested.
    internal static class MobileRenderBudget
    {
        internal const int ShortEdgeCap = 720;
        internal static (int Width, int Height) CappedResolution(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            int shortEdge = Math.Min(width, height);
            if (shortEdge <= ShortEdgeCap) return (width, height);
            double scale = (double)ShortEdgeCap / shortEdge;
            return ((int)Math.Round(width*scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(height*scale, MidpointRounding.AwayFromZero));
        }
    }
}

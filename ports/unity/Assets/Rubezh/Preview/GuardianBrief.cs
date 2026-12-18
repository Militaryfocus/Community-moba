namespace Rubezh.Preview
{
    // Match simulation remains authoritative. This only selects the one current objective instruction.
    internal static class GuardianBrief
    {
        internal const int LeadSeconds = 30;
        internal const int CaptureNoticeSeconds = 8;
        internal enum Phase { Countdown, Soon, Available, Danger, Choose, Push, Banner, Rival }
        internal static Phase Resolve(bool alive, int secondsToSpawn, bool inThreat, bool selecting,
            int wavesRemaining, bool hasFriendlyWave, bool hasBanner, bool enemyJustCaptured)
        {
            if (alive && inThreat) return Phase.Danger;
            if (selecting) return Phase.Choose;
            if (hasBanner) return Phase.Banner;
            if (wavesRemaining > 0 || hasFriendlyWave) return Phase.Push;
            if (enemyJustCaptured) return Phase.Rival;
            if (alive) return Phase.Available;
            return VisibleOnMap(false, secondsToSpawn) ? Phase.Soon : Phase.Countdown;
        }
        internal static bool VisibleOnMap(bool alive, int secondsToSpawn) =>
            alive || secondsToSpawn <= LeadSeconds;
        internal static string RouteKey(int route, int count) =>
            count <= 1 || (route > 0 && route < count - 1) ? "UNITY_GUARDIAN_ROUTE_CENTER" :
            route == 0 ? "UNITY_GUARDIAN_ROUTE_LEFT" : "UNITY_GUARDIAN_ROUTE_RIGHT";
    }
}

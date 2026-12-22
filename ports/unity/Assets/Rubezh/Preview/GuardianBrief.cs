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

        internal sealed class RouteTap
        {
            private int route = -1;
            private uint offer;
            internal int? Pointer { get; private set; }

            internal bool Begin(int pointer, int requestedRoute, uint deadline)
            {
                if (Pointer.HasValue || requestedRoute < 0 || deadline == 0) return false;
                Pointer = pointer;
                route = requestedRoute;
                offer = deadline;
                return true;
            }

            internal int End(int pointer, int releasedRoute, uint deadline, bool canceled)
            {
                if (Pointer != pointer) return -1;
                int choice = !canceled && deadline != 0 && deadline == offer && releasedRoute == route ? route : -1;
                Cancel();
                return choice;
            }

            internal void Cancel()
            {
                Pointer = null;
                offer = 0;
                route = -1;
            }
        }
    }
}

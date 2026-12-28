namespace Rubezh.Preview
{
    // One instance per match. A release left over from combat must never
    // click the play-again button that appears under the attack thumb.
    internal sealed class MatchConclusion
    {
        private bool started, ready;
        private double unlockAt;

        public bool AcceptInput(double now, bool pressed)
        {
            if (ready) return true;
            if (!started)
            {
                started = true;
                unlockAt = now + .32;
            }
            if (pressed) unlockAt = System.Math.Max(unlockAt, now + .12);
            ready = !pressed && now >= unlockAt;
            return ready;
        }

        public static string Outcome(int? winner, int localTeam, bool watching)
        {
            if (!winner.HasValue) return "RESULT_DRAW";
            if (watching) return winner == 0 ? "UNITY_VIEW_BLUE_WIN" : "UNITY_VIEW_RED_WIN";
            return winner == localTeam ? "RESULT_WIN" : "RESULT_LOSE";
        }

        public static string Next(bool playback, bool spectator) =>
            playback ? "UNITY_END_RESTART" : spectator ? "UNITY_END_WATCH" : "RESULT_BTN_AGAIN";
    }
}

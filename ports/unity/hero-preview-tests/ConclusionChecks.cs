using Rubezh.Preview;

internal static class ConclusionChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var gate = new MatchConclusion();
        check(!gate.AcceptInput(500, false), "Last attack cannot open a rematch");
        check(!gate.AcceptInput(500.31, false), "Reject a second tap immediately after combat");
        check(!gate.AcceptInput(501, true) && !gate.AcceptInput(505, true), "Wait for a long press to finish");
        check(!gate.AcceptInput(505.01, false) && gate.AcceptInput(505.2, false), "Wait for release, then allow input");
        check(gate.AcceptInput(505.3, true), "A fresh press reaches the results");
        gate = new MatchConclusion();
        check(!gate.AcceptInput(60, false) && gate.AcceptInput(60.4, false), "No tap needed to enable results");
        foreach (int side in new[]{0,1})
        {
            check(MatchConclusion.Outcome(side, side, false)=="RESULT_WIN", "Local victory");
            check(MatchConclusion.Outcome(1-side, side, false)=="RESULT_LOSE", "Local defeat");
            check(MatchConclusion.Outcome(null, side, false)=="RESULT_DRAW", "Local draw");
            check(MatchConclusion.Outcome(null, side, true)=="RESULT_DRAW", "Observed draw");
            check(MatchConclusion.Outcome(0, side, true)=="UNITY_VIEW_BLUE_WIN", "Observed blue victory");
            check(MatchConclusion.Outcome(1, side, true)=="UNITY_VIEW_RED_WIN", "Observed red victory");
        }
        check(MatchConclusion.Next(true, false)=="UNITY_END_RESTART", "Playback restarts a recording");
        check(MatchConclusion.Next(false, true)=="UNITY_END_WATCH", "Observers stay observers");
        check(MatchConclusion.Next(false, false)=="RESULT_BTN_AGAIN", "Player gets a new match");
    }
}

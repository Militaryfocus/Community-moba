namespace Rubezh.Preview
{
    // One instance per explicitly chosen story match. Canonical narrative keys;
    // no fabricated outcome and no persisted first-run state.
    internal static class MatchStory
    {
        internal const int IntroSeconds = 6;
        internal static bool ShowOpening(bool story, uint tick, int tickRate, bool ended) =>
            story && !ended && tick < (uint)(IntroSeconds * tickRate);

        internal static string OutcomeKey(bool story, bool ended, int? winner, int localTeam)
        {
            if (!story || !ended || localTeam != 0 && localTeam != 1) return "";
            return winner switch
            {
                null => "STORY_MATCH_DRAW",
                0 or 1 => winner == localTeam ? "STORY_MATCH_WIN" : "STORY_MATCH_LOSE",
                _ => ""
            };
        }
    }
}

namespace Rubezh.Preview
{
    // The lobby scene is recreated on exit, rematch and replay. Only a new
    // app session or an explicit regular selection should clear the trial.
    internal static class BotProfileSession
    {
        private static bool trialActive;

        internal static void Reset() => trialActive = false;

        internal static int Restore(int saved, int lastRegular, int? trial)
        {
            if (trialActive && trial.HasValue) return trial.Value;
            return saved >= 0 && saved <= lastRegular ? saved : 0;
        }

        internal static void Apply(int selected, int trial, System.Action<int> saveRegular)
        {
            trialActive = selected == trial;
            if (!trialActive) saveRegular(selected);
        }
    }
}

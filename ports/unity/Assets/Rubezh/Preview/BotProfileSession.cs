namespace Rubezh.Preview
{
    // The lobby scene is recreated on exit, rematch and replay. Only a new
    // app session or an explicit regular selection should clear the trial.
    internal static class BotProfileSession
    {
        private static int sessionPreset;

        internal static void Reset() => sessionPreset = 0;

        internal static int Restore(int saved, int lastRegular, int lastAvailable)
        {
            if (sessionPreset > lastRegular && sessionPreset <= lastAvailable) return sessionPreset;
            return saved >= 0 && saved <= lastRegular ? saved : 0;
        }

        internal static void Apply(int selected, int lastRegular, System.Action<int> saveRegular)
        {
            sessionPreset = selected > lastRegular ? selected : 0;
            if (sessionPreset == 0) saveRegular(selected);
        }
    }
}

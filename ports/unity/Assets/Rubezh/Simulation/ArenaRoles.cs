using System;
using System.Collections.Generic;

namespace Rubezh.Simulation
{
    public enum ArenaRole { Exp, Gold, Mid, Jungle, Roam }

    // Class and map position are distinct concepts. This first authored draft
    // assigns one appropriate class to each of five positions, without duplicates.
    public static class ArenaRoles
    {
        public static ArenaRole ForClass(string heroClass) => heroClass switch
        {
            "fighter" => ArenaRole.Exp,
            "marksman" => ArenaRole.Gold,
            "mage" => ArenaRole.Mid,
            "assassin" => ArenaRole.Jungle,
            "tank" or "support" => ArenaRole.Roam,
            _ => throw new ArgumentException("Unknown hero class: " + heroClass, nameof(heroClass))
        };

        // For each role choose the first eligible candidate, except the selected
        // human hero always owns its eligible position. Output is by roster slot.
        public static int[] Draft(IReadOnlyList<string> classes, IReadOnlyList<int> candidates,
            int preferred = -1, int preferredSlot = 2)
        {
            if (preferredSlot < 0 || preferredSlot >= 5 || preferred >= classes.Count || preferred < -1)
                throw new ArgumentOutOfRangeException(nameof(preferred));
            var selected = new int[5];
            Array.Fill(selected, -1);
            if (preferred >= 0) selected[(int)ForClass(classes[preferred])] = preferred;
            foreach (int candidate in candidates)
            {
                if (candidate < 0 || candidate >= classes.Count) throw new ArgumentOutOfRangeException(nameof(candidates));
                var role = (int)ForClass(classes[candidate]);
                if (selected[role] < 0) selected[role] = candidate;
            }
            foreach (int value in selected)
                if (value < 0) throw new ArgumentException("Draft lacks a required map role.", nameof(candidates));
            if (preferred >= 0)
            {
                int from = (int)ForClass(classes[preferred]);
                (selected[from], selected[preferredSlot]) = (selected[preferredSlot], selected[from]);
            }
            return selected;
        }

        // Lanes are world-relative: both factions contest the same XP and
        // gold routes. The two other roles can rotate instead of owning a wave.
        internal static int Route(ArenaRole role) => role switch
        {
            ArenaRole.Exp => 0,
            ArenaRole.Gold => 2,
            _ => 1,
        };
    }
}

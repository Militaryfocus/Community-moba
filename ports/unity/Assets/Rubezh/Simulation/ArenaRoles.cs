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

        // Build a new offline draft from this match's seed. Keep the player's
        // choice and avoid mirror picks whenever a second hero fills the role.
        // The simulation still receives a concrete roster, also stored on tape.
        public static int[] DraftMatch(IReadOnlyList<string> classes, IReadOnlyList<int> candidates,
            int seed, int preferred, int preferredSlot)
        {
            var order = new int[candidates.Count];
            for (int i=0; i<order.Length; i++) order[i]=candidates[i];
            var random = new Random(seed);
            for (int i=order.Length-1; i>0; i--)
            {
                int j=random.Next(i+1);
                (order[i],order[j])=(order[j],order[i]);
            }
            int[] allies=Draft(classes,order,preferred,preferredSlot);
            var opponents=new int[order.Length];
            int next=0;
            foreach (int id in order)
                if (Array.IndexOf(allies,id)<0) opponents[next++]=id;
            foreach (int id in order)
                if (Array.IndexOf(allies,id)>=0) opponents[next++]=id;
            int[] foes=Draft(classes,opponents);
            var result=new int[allies.Length+foes.Length];
            allies.CopyTo(result,0);
            foes.CopyTo(result,allies.Length);
            return result;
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

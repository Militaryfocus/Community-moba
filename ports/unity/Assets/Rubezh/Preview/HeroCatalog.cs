using System;
using System.Collections.Generic;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    // Entries are indices into selectorSlots, never simulation seats or avatar slots.
    // Build the two views once. Filtering cannot change the pool used by DraftMatch.
    internal sealed class HeroCatalog
    {
        internal const int PageSize = 12;
        private static readonly string[] Classes = { "tank", "fighter", "assassin", "mage", "marksman", "support" };
        private static readonly ArenaRole[] Positions =
            { ArenaRole.Exp, ArenaRole.Gold, ArenaRole.Mid, ArenaRole.Jungle, ArenaRole.Roam };

        // Portrait IDs describe the artwork, independent of JSON order or active filter.
        private static readonly string[] Portraits =
        {
            "iskra", "granit", "lada", "strizh",
            "mgla", "tikhon", "omela", "gorn",
            "ratibor", "veya", "klin", "asteria"
        };
        internal static int Portrait(string id) => Array.IndexOf(Portraits, id);

        internal enum Vista { Dawn, Moon, Lotus, Forge }
        internal static Vista Court(string id) => id switch
        {
            "mgla" or "asteria" or "iskra" or "klin" => Vista.Moon,
            "strizh" or "lada" or "omela" => Vista.Lotus,
            "granit" or "gorn" => Vista.Forge,
            _ => Vista.Dawn
        };

        // Keep only the filter for each entry point. Back discards the preview,
        // and training is free to reuse the list without changing these filters.
        internal enum View { Gallery, Match, Story }
        private readonly (bool positions, int group)[] filters = new (bool, int)[3];

        internal void Remember(View view) => filters[(int)view] = (ByPosition, Group);

        internal int Reopen(View view, int preferred)
        {
            var filter = filters[(int)view];
            return Filter(filter.positions, filter.group, preferred);
        }

        // Presentation bands for basic attack reach, independent of skill range.
        internal static string RangeKey(float reach) => reach <= 3f ? "UNITY_PICK_MELEE" :
            reach < 6f ? "UNITY_PICK_MID" : "UNITY_PICK_LONG";

        private readonly int[][] classes, positions;
        private int[][] Groups => ByPosition ? positions : classes;
        internal bool ByPosition { get; private set; }
        internal int Selected { get; private set; }
        internal int Group { get; private set; }
        internal int Page { get; private set; }
        internal int GroupCount => Groups.Length;
        internal int Count(int group) => Groups[group].Length;
        internal int PageCount => (Count(Group) + PageSize - 1) / PageSize;
        internal int VisibleCount => Math.Min(PageSize, Count(Group) - Page * PageSize);
        internal int Choice(int cell) => Groups[Group][Page * PageSize + cell];
        internal void SelectCell(int cell) => Selected = Choice(cell);

        internal static string LabelKey(bool byPosition, int group)
        {
            if (group == 0) return "UNITY_LOBBY_ALL";
            return byPosition ? "UNITY_POSITION_" + Positions[group - 1].ToString().ToUpperInvariant()
                              : "ROLE_" + Classes[group - 1].ToUpperInvariant();
        }

        internal HeroCatalog(IReadOnlyList<string> roles)
        {
            if (roles.Count == 0) throw new ArgumentException("Empty hero roster", nameof(roles));
            classes = Build(Classes.Length, i => Array.IndexOf(Classes, roles[i]));
            positions = Build(Positions.Length, i => Array.IndexOf(Positions, ArenaRoles.ForClass(roles[i])));

            int[][] Build(int count, Func<int,int> category)
            {
                var groups = new int[count + 1][];
                var all = new List<int>(roles.Count);
                var members = new List<int>();
                for (int group = 0; group < count; group++)
                {
                    members.Clear();
                    for (int i = 0; i < roles.Count; i++)
                        if (category(i) == group) members.Add(i);
                    groups[group + 1] = members.ToArray();
                    all.AddRange(members);
                }
                if (all.Count != roles.Count) throw new ArgumentException("Unknown hero category", nameof(roles));
                groups[0] = all.ToArray();
                return groups;
            }
        }

        // Retain a visible hero, or select the first match. An empty tab is inert.
        internal int Filter(bool byPosition, int group, int current)
        {
            int[] entries = (byPosition ? positions : classes)[group];
            if (entries.Length == 0) return current;
            ByPosition = byPosition;
            Group = group;
            int index = Array.IndexOf(entries, current);
            Page = Math.Max(0, index) / PageSize;
            Selected = index < 0 ? entries[0] : current;
            return Selected;
        }

        internal int TurnPage(int direction)
        {
            Page = Math.Clamp(Page + direction, 0, PageCount - 1);
            SelectCell(0);
            return Selected;
        }
    }
}

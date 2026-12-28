using System.Text.Json;
using Rubezh.Preview;
using Rubezh.Simulation;

internal static class HeroCatalogChecks
{
    internal static void Run(Action<bool,string> check)
    {
        JsonElement Data(string name) =>
            JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "balance", name+".json")));
        var ids = Data("heroes").GetProperty("order").EnumerateArray().Select(e => e.GetString()!).ToArray();
        // Non-identity selector order catches confusion between a grid cell and a hero slot.
        int[] slots = Enumerable.Range(0, ids.Length).Reverse().ToArray();
        string[] classes = ids.Select(id => Data("hero_"+id).GetProperty("role").GetString()!).ToArray();
        var catalog = new HeroCatalog(slots.Select(slot => classes[slot]).ToArray());
        var tiles = new HashSet<int>();
        foreach (string id in ids)
        {
            int tile = HeroCatalog.Portrait(id);
            check(tile is >= 0 and < 12 && tiles.Add(tile), "Unique portrait for "+id);
        }
        check(HeroCatalog.Portrait("future") == -1, "An unmapped hero must use the sigil fallback");

        var expected = new[]
        {
            "ROLE_TANK", "ROLE_FIGHTER", "ROLE_ASSASSIN", "ROLE_MAGE", "ROLE_MARKSMAN", "ROLE_SUPPORT"
        };
        foreach (bool positions in new[]{ false, true })
        {
            int pick = catalog.Filter(positions, 0, 0);
            check(pick == 0 && catalog.Count(0) == ids.Length, "Switching views preserves the current hero");
            check(catalog.GroupCount == (positions ? 6 : 7), "All + every role or position");
            var grouped = new List<int>();
            for (int group = 1; group < catalog.GroupCount; group++)
            {
                string key = HeroCatalog.LabelKey(positions, group);
                if (!positions) check(key == expected[group-1], "Role tab order");
                int selected = catalog.Filter(positions, group, pick);
                check(catalog.Group == group && catalog.VisibleCount > 0, "Roster covers "+key);
                var choices = Enumerable.Range(0,catalog.VisibleCount).Select(catalog.Choice).ToList();
                check(selected == (choices.Contains(pick) ? pick : choices[0]), "No stale preview after switching tabs");
                for (int cell = 0; cell < choices.Count; cell++)
                {
                    int i = choices[cell];
                    catalog.SelectCell(cell);
                    check(catalog.Selected == i, "Card selects the source index");
                    int slot = slots[i];
                    string label = positions ? "UNITY_POSITION_"+ArenaRoles.ForClass(classes[slot]).ToString().ToUpperInvariant()
                                             : "ROLE_"+classes[slot].ToUpperInvariant();
                    check(key == label, "Correct category for "+ids[slot]);
                    check(catalog.Filter(positions,group,i) == i, "Keep selection on the same tab");
                    check(ArenaRoles.DraftMatch(classes,slots,100,slot,2)[2] == slot, "Offline draft keeps "+ids[slot]);
                    check(ArenaRoles.Draft(classes,slots,slot,2)[2] == slot, "Story draft keeps "+ids[slot]);
                }
                grouped.AddRange(choices);
                pick = selected;
            }
            check(catalog.Filter(positions,0,pick)==pick, "Clearing a filter keeps the hero");
            check(grouped.Order().SequenceEqual(Enumerable.Range(0,ids.Length)), "All heroes appear exactly once");
            check(grouped.SequenceEqual(Enumerable.Range(0,catalog.VisibleCount).Select(catalog.Choice)), "All groups in tab order");
        }

        var large = new HeroCatalog(Enumerable.Repeat("tank",25).ToArray());
        check(large.Filter(false,1,24)==24 && large.Page==2 && large.VisibleCount==1, "Page of saved hero");
        check(large.Filter(false,6,24)==24 && large.Group==1 && large.Page==2, "Empty tabs cannot invalidate a pick");
        check(large.TurnPage(-1)==12 && large.VisibleCount==12 && large.Choice(11)==23, "Previous page");
        check(large.TurnPage(1)==24 && large.Choice(0)==24, "Last partial page");
        Console.WriteLine($"HERO_CATALOG_OK heroes={ids.Length} classes=6 positions=5");
    }
}

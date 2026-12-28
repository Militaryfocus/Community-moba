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
        foreach(var first in Enum.GetValues<ArenaRole>())
        foreach(var second in Enum.GetValues<ArenaRole>())
        {
            int[] used=new int[5];
            check(ArenaRoles.SeatFor(first,second,used)==first,"Ties keep the primary preference");
            used[(int)first]=2;
            check(ArenaRoles.SeatFor(first,second,used)==second,"Suggest the less played position");
        }
        foreach(int pick in slots)
        foreach(int ban in slots.Append(-1))
        {
            if(ban==pick){check(!ArenaRoles.CanBan(classes,slots,pick,ban),"Cannot ban own hero");continue;}
            if(ban>=0&&!ArenaRoles.CanBan(classes,slots,pick,ban))continue;
            var draft=new ArenaRoles.DraftTable(classes,slots,91,pick,2,ban);
            for(int turn=0;turn<5;turn++)
            {
                check(draft.Pick(turn,true)==-1&&!draft.Complete,"Enemy answer hidden until lock");
                int candidate=draft.Pick(turn,false);
                var role=ArenaRoles.ForClass(classes[candidate]);
                if(turn==0)check(candidate==pick&&!draft.Choose(pick),"Player choice is reserved");
                else
                {
                    check(!draft.Choose(pick)&&!draft.Choose(ban),"No off-role swap or denied pick");
                    int next=slots.First(i=>i!=ban&&ArenaRoles.ForClass(classes[i])==role);
                    check(draft.Choose(next)&&draft.Pick(turn,false)==next,"Counterpick for reserved position");
                }
                draft.Confirm();
                check(ArenaRoles.ForClass(classes[draft.Pick(turn,true)])==role,"One answer on the same position");
            }
            int[] team=draft.Roster();
            check(draft.Complete&&team[2]==pick&&!team.Contains(ban)&&!draft.Choose(pick),"Locked roster is final");
            check(team.Take(5).Distinct().Count()==5&&team.Skip(5).Distinct().Count()==5,"No teammate duplicates");
            team[2]=-1;
            check(draft.Roster()[2]==pick,"Roster is a defensive copy");
        }
        string journal="corrupted";
        for(int i=0;i<11;i++)
            journal=new MatchSummary(ids[i],(ArenaRole)(i%5),i%3,i*100,i,1,7,82,i*1234).Prepend(journal);
        var recent=MatchSummary.Read(journal);
        check(recent.Count==8&&recent[0].Hero==ids[10]&&recent[7].Hero==ids[3],"Newest eight completed games, stable hero ids");
        for(int i=0;i<8;i++)
        {
            var item=recent[i];
            int n=10-i;
            check(item.Position==(ArenaRole)(n%5)&&item.Outcome==n%3&&item.Kills==n&&item.Deaths==1&&item.Assists==7&&
                item.Plan==n*1234&&item.Gold==82&&item.Seconds==n*100,"Restore the role, result and loadout");
        }
        check(MatchSummary.Read("bad|6|1|0|0|0|0|0|0\nbad|3|1|-5|0|0|0|0|0\n"+journal).Count==8&&
            MatchSummary.Read(new string('a',4097)).Count==0,"Ignore invalid history");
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

        int ratibor = Array.IndexOf(slots, Array.IndexOf(ids, "ratibor"));
        int granit = Array.IndexOf(slots, Array.IndexOf(ids, "granit"));
        int iskra = Array.IndexOf(slots, Array.IndexOf(ids, "iskra"));
        catalog.Filter(true, 5, granit);
        catalog.Remember(HeroCatalog.View.Gallery);
        check(catalog.Reopen(HeroCatalog.View.Match, iskra)==iskra && catalog.Group==0 && !catalog.ByPosition,
            "Match starts independently of gallery");
        catalog.Filter(false, 4, iskra);
        catalog.Remember(HeroCatalog.View.Match);
        catalog.Filter(false, 6, granit); // Simulate borrowing the roster for practice.
        check(catalog.Reopen(HeroCatalog.View.Gallery, ratibor)==ratibor && catalog.ByPosition && catalog.Group==5,
            "Restore roam filter but discard an unconfirmed portrait");
        check(catalog.Reopen(HeroCatalog.View.Story, ratibor)==ratibor && catalog.Group==0 && !catalog.ByPosition,
            "Story starts independently of gallery and match");
        int preview=catalog.Reopen(HeroCatalog.View.Match, ratibor);
        check(!catalog.ByPosition && catalog.Group==4 && preview==catalog.Choice(0) && classes[slots[preview]]=="mage",
            "A filtered-out preferred hero falls back to the first visible preview");
        check(HeroCatalog.RangeKey(3)=="UNITY_PICK_MELEE" && HeroCatalog.RangeKey(5)=="UNITY_PICK_MID" &&
              HeroCatalog.RangeKey(6)=="UNITY_PICK_LONG", "Basic attack distance bands");
        var large = new HeroCatalog(Enumerable.Repeat("tank",25).ToArray());
        check(large.Filter(false,1,24)==24 && large.Page==2 && large.VisibleCount==1, "Page of saved hero");
        check(large.Filter(false,6,24)==24 && large.Group==1 && large.Page==2, "Empty tabs cannot invalidate a pick");
        check(large.TurnPage(-1)==12 && large.VisibleCount==12 && large.Choice(11)==23, "Previous page");
        check(large.TurnPage(1)==24 && large.Choice(0)==24, "Last partial page");
        Console.WriteLine($"HERO_CATALOG_OK heroes={ids.Length} classes=6 positions=5");
    }
}

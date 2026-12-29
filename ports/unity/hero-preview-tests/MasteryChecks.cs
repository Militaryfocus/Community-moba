using Rubezh.Preview;
using System.Text.Json;

internal static class MasteryChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var journal=new MasteryJournal();
        int day=MasteryJournal.Day(new DateTime(2026,12,29));
        var queue=Enumerable.Range(day,36).Select(MasteryJournal.Daily).ToArray();
        check(queue.Distinct().Count()==36&&MasteryJournal.Daily(day+36)==queue[0],"cyclic full daily rotation");
        check(journal.Valid()&&journal.Badges==0,"empty local mastery save");
        var first=queue[0];
        check(journal.Trial(first.hero,first.trial,1,0,85,day)==0&&journal.Days==0,"no daily XP for unfinished trial");
        check(journal.Trial(first.hero,first.trial,1,2,85,day)==36&&journal.Days==1,"star XP and daily bonus");
        check(journal.Trial(first.hero,first.trial,1,1,65,day)==0&&journal.Days==1,"retries cannot farm XP");
        int entry=first.trial*3+1;
        var card=journal.For(first.hero);
        check(card.BestTicks[entry]==65&&card.Stars[entry]==2&&card.Rank==2,"record and stars independent");
        check(journal.Trial(first.hero,first.trial,1,3,68,day)==8,"only improvement earns XP");
        var saved=new JsonSerializerOptions{IncludeFields=true};
        var restored=JsonSerializer.Deserialize<MasteryJournal>(JsonSerializer.Serialize(journal,saved),saved)!;
        check(restored.Valid()&&restored.For(first.hero).Xp==44&&restored.LastDay==day,"local progress roundtrip");
        restored.For(first.hero).Stars=Array.Empty<int>();
        check(!restored.Valid(),"reject malformed records");
        for(int i=1;i<queue.Length;i++)
            journal.Trial(queue[i].hero,queue[i].trial,0,1,80,day+i);
        check(journal.Global(0)&&journal.Global(3),"daily and training achievements");
        foreach(string hero in MasteryJournal.Roster)
        {
            for(int trial=0;trial<3;trial++)
                for(int tier=0;tier<3;tier++)
                    journal.Trial(hero,trial,tier,3,101,0);
            for(int game=0;game<12;game++)
                journal.Match(new MasteryJournal.Score{Hero=hero,Seconds=20+game,Won=1,Kills=4,Assists=3,Deaths=0,Gold=2000,TeamKills=10,Draw=0,Position=1,
                    Healing=3000,Shields=500,Control=50,Damage=6500,Buildings=1200,Received=8000});
            check(journal.For(hero).Rank==7&&journal.For(hero).StarCount==27,"max rank and all trials "+hero);
        }
        check(journal.Badges==100&&journal.Valid(),"entire collection obtainable");
        check(journal.Recent.Count==100&&journal.Recent[0].Seconds==28&&journal.Recent[99].Seconds==31,
            "bounded personal history");
        check(journal.For(first.hero).Games==12,"rolling history does not remove lifetime totals");
        check(!MasteryJournal.RolePlay(new MasteryJournal.Score{Hero="tikhon",Healing=3499}),"support threshold");
    }
}

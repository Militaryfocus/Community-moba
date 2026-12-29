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
        check(journal.Trial(first.hero,first.trial,1,0,85)==0&&journal.Days==0,"no daily XP for unfinished trial");
        check(journal.CompleteDaily(first.hero,(first.trial+1)%3,day)==0,"another exercise is not the daily");
        check(journal.CompleteDaily(first.hero,first.trial,day)==20&&journal.Days==1,"daily bonus");
        check(journal.For(first.hero).StarCount==0&&journal.For(first.hero).BestTicks.All(t=>t==0),
            "daily missions never set training records");
        check(journal.CompleteDaily(first.hero,first.trial,day)==0,"single daily reward");
        var prior=MasteryJournal.Daily(day-1);
        check(journal.CompleteDaily(prior.hero,prior.trial,day-1)==0,"do not repeat earlier days");
        check(journal.Trial(first.hero,first.trial,1,2,85)==16,"standard star XP");
        check(journal.Trial(first.hero,first.trial,1,1,65)==0&&journal.Days==1,"retries cannot farm XP");
        int entry=first.trial*3+1;
        var card=journal.For(first.hero);
        check(card.BestTicks[entry]==65&&card.Stars[entry]==2&&card.Rank==2,"record and stars independent");
        check(journal.Trial(first.hero,first.trial,1,3,68)==8,"only improvement earns XP");
        var saved=new JsonSerializerOptions{IncludeFields=true};
        var restored=JsonSerializer.Deserialize<MasteryJournal>(JsonSerializer.Serialize(journal,saved),saved)!;
        check(restored.Valid()&&restored.For(first.hero).Xp==44&&restored.LastDay==day,"local progress roundtrip");
        restored.For(first.hero).Stars=Array.Empty<int>();
        check(!restored.Valid(),"reject malformed records");
        journal.Trial(first.hero,first.trial,0,1,80);
        for(int i=1;i<queue.Length;i++)
        {
            journal.CompleteDaily(queue[i].hero,queue[i].trial,day+i);
            journal.Trial(queue[i].hero,queue[i].trial,0,1,80);
        }
        check(journal.Global(0)&&journal.Global(3),"daily and training achievements");
        foreach(string hero in MasteryJournal.Roster)
        {
            for(int trial=0;trial<3;trial++)
                for(int tier=0;tier<3;tier++)
                    journal.Trial(hero,trial,tier,3,101);
            for(int game=0;game<12;game++)
                journal.Match(new MasteryJournal.Score{Hero=hero,Seconds=20+game,Won=1,Kills=4,Assists=3,Deaths=0,Gold=2000,TeamKills=10,Draw=0,Position=1,
                    Healing=3000,Shields=500,Control=50,Damage=6500,Buildings=1200,Received=8000});
            check(journal.For(hero).Rank==7&&journal.For(hero).StarCount==27,"max rank and all trials "+hero);
        }
        check(journal.Badges==100&&journal.Valid(),"entire collection obtainable");
        check(journal.Recent.Count==100&&journal.Recent[0].Seconds==28&&journal.Recent[99].Seconds==31,
            "bounded personal history");
        check(journal.For(first.hero).Games==12,"rolling history does not remove lifetime totals");
        check(journal.BadgeMask(journal.For("granit"))==4095,"all eight hero and four global badges");
        var local=new MasteryJournal();
        var heroCard=local.For("omela");
        local.Match(new MasteryJournal.Score{Hero="omela",Seconds=60,Won=1,Draw=1});
        check(local.Recent.Count==0&&heroCard.Xp==0,"reject contradictory outcomes before mutation");
        local.Match(new MasteryJournal.Score{Hero="omela",Seconds=60,Won=1,Damage=6500});
        int badgeMask=local.BadgeMask(heroCard);
        check(badgeMask==15,"credit first game, win, flawless and role badges");
        local.Match(new MasteryJournal.Score{Hero="omela",Seconds=60,Won=1,Damage=6500});
        check((local.BadgeMask(heroCard)&~badgeMask)==0,"no duplicate badges on repeat win");
        check(local.Style(3,10).samples==0,"skip undefined participation");
        local.Recent[0].TeamKills=4;
        local.Recent[0].Kills=2;
        local.Recent[0].Deaths=1;
        check(local.Style(0,1)==(0d,2d,1)&&local.Style(0,10)==(1d,2d,2),"style average and personal peak");
        check(local.Style(3,10)==(50d,50d,1)&&local.Style(1,10)==(45d,60d,2),"participation and survival");
        local.Recent[0].Seconds=0;
        check(!local.Valid(),"reject zero-length match in local history");
        local.Recent[0].Seconds=60;
        heroCard.Stars[1]=1;
        check(!local.Valid(),"reject stars without a record");
        heroCard.Stars[1]=0;
        heroCard.RolePlays=heroCard.Games+1;
        check(!local.Valid(),"reject impossible counts");
        journal.Match(new MasteryJournal.Score{Hero="granit",Seconds=900,Won=1,Assists=12,TeamKills=15,
            Coaching=1,MissedWaves=2,DashDeaths=1,ControlOverlap=3,ShopWait=45,
            Feats=4095,Combos=4,Rescues=2,Camps=9,TowerAssists=4,Damage=12345});
        check(journal.Badges==MasteryJournal.TotalBadges&&journal.HasFeat(11)&&!journal.HasFeat(-1),"all feats coexist with legacy medals");
        check(journal.Recent[^1].NewRecord&&journal.For("granit").BestDamage==12345,"personal record for hero");
        var migrated=JsonSerializer.Deserialize<MasteryJournal>("{\"Version\":1,\"Heroes\":[{\"Hero\":\"granit\",\"Xp\":240,\"Games\":3,\"Wins\":1}],\"Recent\":[]}",saved)!;
        check(migrated.Valid()&&migrated.For("granit").Xp==240&&migrated.Badges==2,"legacy mastery compatible");
        migrated.Trial("granit",1,1,3,155);
        check(migrated.Trial("granit",1,1,3,143)==4&&migrated.Trial("granit",1,1,3,139)==0,"record bonus at most once");
        var trail=new ShadowTrail("granit-8-fingerprint");
        check(!trail.Push(1,float.NaN,0,0,1,0)&&!trail.Push(2,0,0,0,0,0),"reject invalid pose and skipped ticks");
        for(int tick=1;tick<=ShadowTrail.MaxTicks;tick++)
            check(trail.Push(tick,-17.32f,9.25f,123.4f,5,tick/(ShadowTrail.MaxTicks/3)),"shadow frame");
        check(!trail.Push(ShadowTrail.MaxTicks+1,0,0,0,0,3),"bounded recording");
        byte[] raw=trail.Encode();
        var copy=ShadowTrail.Decode(raw,trail.Context,3)!;
        check(raw.Length<=ShadowTrail.MaxBytes&&copy.Ticks==trail.Ticks&&copy.Split(1)==3600&&
            copy.At(copy.Ticks).X==-1732&&copy.At(1).Action==5,"bounded shadow roundtrip");
        check(!trail.FasterThan(copy,3)&&ShadowTrail.Decode(raw,"another-version",3)==null&&
            ShadowTrail.Decode(raw,trail.Context,2)==null,"no replacement on ties and incompatible conditions rejected");
        check(ShadowTrail.Decode(raw[..^1],trail.Context,3)==null&&
            ShadowTrail.Decode(new byte[ShadowTrail.MaxBytes+1],trail.Context,3)==null,"truncated and oversized routes");
        raw[^1]=255;
        check(ShadowTrail.Decode(raw,trail.Context,3)==null,"invalid action rejected");
        var fast=new ShadowTrail(trail.Context);
        fast.Push(1,0,0,0,0,1);fast.Push(2,0,0,0,0,2);
        check(!fast.FasterThan(copy,3),"incomplete attempt cannot win");
        fast.Push(3,0,0,0,0,3);
        check(fast.FasterThan(copy,3),"valid improved split wins");
        check(!MasteryJournal.RolePlay(new MasteryJournal.Score{Hero="tikhon",Healing=3499}),"support threshold");
    }
}

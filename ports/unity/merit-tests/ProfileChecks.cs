using System.Text.Json;
using Rubezh.Preview;

namespace Rubezh.Simulation;

internal static class ProfileChecks
{
    internal static void Run()
    {
        void Require(bool expected){if(!expected)throw new Exception("Practice persistence mismatch");}
        var profile=new MasteryJournal();
        int day=MasteryJournal.Day(new DateTime(2026,1,1));
        var daily=MasteryJournal.Daily(day);
        Require(profile.AcceptDay(day,2)==day&&profile.AcceptDay(day-1,0)==day&&profile.DailyTier==2);
        Require(profile.CompleteDaily(daily.hero,daily.trial,day)==20);
        Require(profile.CompleteDaily(daily.hero,daily.trial,day)==0);
        Require(profile.AcceptDay(day+3,1)==day+3&&profile.DailyTier==1&&profile.Days==1);
        profile.CreditField("iskra");
        int medal=profile.FieldWins;profile.CreditField("iskra");Require(profile.FieldWins==medal);
        var options=new JsonSerializerOptions{IncludeFields=true};
        string Encode()=>JsonSerializer.Serialize(profile,options);
        MasteryJournal Decode(string json)
        {
            try{return JsonSerializer.Deserialize<MasteryJournal>(json,options)!;}
            catch(JsonException){return null!;}
        }
        var dir=Directory.CreateTempSubdirectory("mastery-");
        string path=Path.Combine(dir.FullName,"journal.json");
        try
        {
            bool Save()=>MasteryFiles.Store(path,Encode(),Decode);
            Require(Save()&&MasteryFiles.Load(path,Decode)!.Recent.Count==0);
            for(int i=1;i<=101;i++)
            {
                profile.Match(new MasteryJournal.Score{Hero="iskra",Position=2,Seconds=i,TeamKills=3,Kills=1});
                if(i==99||i==100)Require(Save()&&MasteryFiles.Load(path,Decode)!.Recent.Count==i);
            }
            for(int cut=1;cut<=3;cut++)
            {
                Require(!MasteryFiles.Store(path,Encode(),Decode,n=>{if(n==cut)throw new IOException();}));
                var restored=MasteryFiles.Load(path,Decode)!;
                Require(restored.For("iskra").Games==100&&restored.Recent[0].Seconds==1);
            }
            Require(Save()&&!MasteryFiles.Store(path,"{",Decode));
            var final=MasteryFiles.Load(path,Decode)!;
            Require(final.Recent.Count==100&&final.Recent[0].Seconds==2&&final.For("iskra").Games==101&&final.FieldWins==medal);
            Require(MasteryFiles.Load(path+".bak",Decode)!.For("iskra").Games==100);
            File.WriteAllText(path,"?");
            Require(MasteryFiles.Load(path,Decode)==null&&Save()&&MasteryFiles.Load(path+".bak",Decode)!.For("iskra").Games==100);
            final.Heroes.Add(final.For("iskra"));Require(!final.Valid());
            Console.WriteLine("PROFILE_RECOVERY_OK saves=0,99,100,101 failures=3");
        }
        finally{dir.Delete(true);}
    }
}

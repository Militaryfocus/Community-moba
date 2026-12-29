using System;
using System.Collections.Generic;
using System.IO;

namespace Rubezh.Preview
{
    // One small versioned local save. Hero ids, not catalog indices, are the keys.
    // The rolling window is bounded independently of lifetime totals.
    [Serializable]
    internal sealed class MasteryJournal
    {
        internal static readonly string[] Roster=
            {"granit","veya","omela","strizh","ratibor","asteria","lada","klin","gorn","iskra","tikhon","mgla"};
        public int Version=1, LastDay, Days;
        internal const int DailyVersion=1;
        public int DailySet,DailyStart,DailyTier;
        public int FieldWins;
        internal int ScheduledDay(int localDay)=>Math.Max(Math.Max(localDay,LastDay),DailyStart);
        internal int AcceptDay(int localDay,int tier)
        {
            int day=ScheduledDay(localDay);
            if(day!=DailyStart)
            {DailySet=DailyVersion;DailyStart=day;DailyTier=Math.Clamp(tier,0,2);}
            return day;
        }
        internal void CreditField(string hero)
        {
            int bit=Array.IndexOf(Roster,hero);
            if(bit>=0)FieldWins|=1<<bit;
        }
        // Added fields default to zero in version 1 saves. Never re-award
        // earlier badges or rebuild lifetime totals from the rolling window.
        public int Feats;
        internal const int FeatCount=12,TotalBadges=100+FeatCount;
        internal bool HasFeat(int index)=>(uint)index<FeatCount&&(Feats&(1<<index))!=0;
        public List<Card> Heroes=new List<Card>();
        public List<Score> Recent=new List<Score>();
        // Keep only the identity after a score leaves the display window.
        // Old v1 files omit this optional list. Scores still in Recent stay
        // protected on the first load, before any migration can be saved.
        public List<string> RetiredMatchIds=new List<string>();

        [Serializable]
        internal sealed class Score
        {
            public string Hero="", MatchId="";
            public int Coaching,MissedWaves,DashDeaths,ControlOverlap,ShopWait;
            public int OpeningsUsed=0,Openings=0,LearningVersion=0;
            public int Feats,Combos,Rescues,Camps,TowerAssists;
            public bool NewRecord;
            public int Kills,Deaths,Assists,Seconds,TeamKills,Gold,Won,Draw,Position;
            public long Damage,Buildings,Healing,Shields,Control,Received;

            internal bool Valid()=>(string.IsNullOrEmpty(MatchId)||Guid.TryParseExact(MatchId,"N",out _))&&Array.IndexOf(Roster,Hero)>=0&&Seconds>0&&(uint)Position<5&&
                (uint)LearningVersion<=1&&Openings>=0&&Openings<=54000&&OpeningsUsed>=0&&OpeningsUsed<=Openings&&
                (uint)Coaching<=1&&MissedWaves>=0&&DashDeaths>=0&&ControlOverlap>=0&&ShopWait>=0&&
                (uint)Feats<(1<<FeatCount)&&Combos>=0&&Rescues>=0&&Camps>=0&&TowerAssists>=0&&
                (uint)Won<=1&&(uint)Draw<=1&&Won+Draw<=1&&Kills>=0&&Deaths>=0&&Assists>=0&&
                TeamKills>=Kills&&Gold>=0&&Damage>=0&&Buildings>=0&&Healing>=0&&Shields>=0&&Control>=0&&Received>=0;
        }

        [Serializable]
        internal sealed class Card
        {
            internal static readonly int[] Ranks={0,25,60,115,180,270,380};
            public string Hero="";
            public int Xp,Games,Wins,Perfect,RolePlays;
            public long BestDamage;
            public int BestKills,BestAssists,Combos,Rescues,RecordRewards;
            public int[] Stars=new int[9],BestTicks=new int[9];
            public int Rank
            {
                get { int i=1;while(i<Ranks.Length&&Xp>=Ranks[i])i++;return i; }
            }
            public int StarCount=>ArraySum(Stars);
            public bool Achievement(int index)=>index switch
            {
                0=>Games>0,1=>Wins>0,2=>Perfect>0,3=>RolePlays>0,
                4=>Stars[0]+Stars[1]+Stars[2]>0 && Stars[3]+Stars[4]+Stars[5]>0 && Stars[6]+Stars[7]+Stars[8]>0,
                5=>Stars[2]==3 && Stars[5]==3 && Stars[8]==3,6=>StarCount==27,7=>Rank==7,_=>false
            };
        }

        private static int ArraySum(int[] array){int total=0;foreach(int i in array)total+=i;return total;}
        internal bool Valid()
        {
            if((uint)DailySet>DailyVersion||(uint)DailyTier>2||DailyStart<0||
               (uint)FieldWins>=(1u<<Roster.Length))return false;
            if(Version!=1||(uint)Feats>=(1<<FeatCount)||LastDay<0||Days<0||Days>LastDay||Heroes==null||Recent==null||Heroes.Count>Roster.Length||Recent.Count>100)return false;
            var ids=new HashSet<string>();
            foreach(var h in Heroes)
            {
                if(h==null||Array.IndexOf(Roster,h.Hero)<0||!ids.Add(h.Hero)||h.Stars?.Length!=9||
                   h.BestTicks?.Length!=9||h.Xp<0||h.Games<0||h.Wins<0||h.Wins>h.Games||
                   h.BestDamage<0||h.BestKills<0||h.BestAssists<0||h.Rescues<0||h.Combos<0||(uint)h.RecordRewards>=512||
                   h.Perfect<0||h.Perfect>h.Wins||h.RolePlays<0||h.RolePlays>h.Games)return false;
                for(int i=0;i<9;i++)
                    if((uint)h.Stars[i]>3||h.BestTicks[i]<0||(h.Stars[i]>0)!=(h.BestTicks[i]>0))return false;
            }
            var matches=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(RetiredMatchIds!=null)
                foreach(var key in RetiredMatchIds)
                    if(!Guid.TryParseExact(key,"N",out _)||!matches.Add(key))return false;
            foreach(var s in Recent)
                if(s==null||!ids.Contains(s.Hero)||!s.Valid()||
                    !string.IsNullOrEmpty(s.MatchId)&&!matches.Add(s.MatchId))return false;
            return true;
        }

        internal Card For(string id)
        {
            foreach(var h in Heroes)if(h.Hero==id)return h;
            var added=new Card{Hero=id};
            if(Array.IndexOf(Roster,id)>=0)Heroes.Add(added);
            return added;
        }
        internal static int Day(DateTime date)=>(int)(date.Date.Ticks/TimeSpan.TicksPerDay);
        internal static (string hero,int trial) Daily(int day)
        {
            // 36-day cycle. Each hero gets all three combinations before repeating.
            int stamp=(day%36+(DailyVersion-1)*7)%36;
            return (Roster[stamp%12],(stamp+stamp/12)%3);
        }

        // Daily encounters have a different timer and a tactical objective. Their
        // results must never overwrite a standard trial's stars or best time.
        internal int CompleteDaily(string hero,int index,int day)
        {
            if(day<=LastDay||Daily(day)!=(hero,index))return 0;
            LastDay=day;
            Days++;
            For(hero).Xp+=20;
            return 20;
        }

        internal int Trial(string hero,int index,int tier,int stars,int ticks)
        {
            if((uint)index>=3||(uint)tier>=3||stars<1||stars>3||ticks<1||Array.IndexOf(Roster,hero)<0)return 0;
            var card=For(hero);
            int i=index*3+tier;
            int earned=Math.Max(0,stars-card.Stars[i])*(tier+1)*4;
            // Only the first clean three-star improvement at each station
            // gets a record bonus. Millisecond shaving cannot farm XP.
            if(card.Stars[i]==3&&stars==3&&ticks<card.BestTicks[i]&&(card.RecordRewards&(1<<i))==0)
            {card.RecordRewards|=1<<i;earned+=4;}
            if(card.BestTicks[i]==0||ticks<card.BestTicks[i])card.BestTicks[i]=ticks;
            card.Stars[i]=Math.Max(stars,card.Stars[i]);
            card.Xp+=earned;
            return earned;
        }

        // Applied control is counted in tenths of a second, not ticks, in the save.
        internal (int Before,int After,double? Delta) ExitHistory(string hero,int role)
        {
            int matches=0,first=0,last=0,a=0,b=0;
            for(int i=Recent.Count-1;i>=0&&matches<10;i--)
            {
                var game=Recent[i];
                if(game.Hero!=hero||game.Position!=role||game.LearningVersion!=1)continue;
                if(matches++<5){last+=game.Openings;b+=game.OpeningsUsed;}
                else{first+=game.Openings;a+=game.OpeningsUsed;}
            }
            double? result=null;
            if(matches==10&&first>=10&&last>=10)result=100d*b/last-100d*a/first;
            return (first,last,result);
        }
        internal static bool RolePlay(Score r)=>r.Hero switch
        {
            "granit" or "ratibor"=>r.Control>=50,
            "mgla" or "klin"=>r.Kills>=4,
            "omela" or "iskra" or "asteria"=>r.Damage>=6500,
            "tikhon"=>r.Healing+r.Shields>=3500,
            "strizh" or "veya"=>r.Buildings>=1200,
            _=>r.Received>=8000 && r.Assists>=3
        };
        internal void Match(Score r)
        {
            if(r==null||!r.Valid())return;
            if(!string.IsNullOrEmpty(r.MatchId)&&
                (Recent.Exists(s=>string.Equals(s.MatchId,r.MatchId,StringComparison.OrdinalIgnoreCase))||
                 RetiredMatchIds?.Exists(key=>string.Equals(key,r.MatchId,StringComparison.OrdinalIgnoreCase))==true))return;
            var hero=For(r.Hero);
            r.NewRecord=hero.Games>0&&(r.Damage>hero.BestDamage||r.Assists>hero.BestAssists||r.Kills>hero.BestKills);
            hero.BestDamage=Math.Max(hero.BestDamage,r.Damage);
            hero.BestAssists=Math.Max(hero.BestAssists,r.Assists);
            hero.BestKills=Math.Max(hero.BestKills,r.Kills);
            hero.Combos+=r.Combos;
            hero.Rescues+=r.Rescues;
            bool medal=(r.Feats&~Feats)!=0;
            Feats|=r.Feats;
            hero.Games++;
            hero.Wins+=r.Won;
            if(r.Won>0&&r.Deaths==0)hero.Perfect++;
            bool role=RolePlay(r);
            if(role)hero.RolePlays++;
            hero.Xp+=12+8*r.Won+(role?8:0)+Math.Min(6,r.Assists)+Math.Min(3,r.Combos)*2+
                Math.Min(4,r.Rescues)*2+(r.NewRecord?4:0)+(medal?6:0);
            if(Recent.Count>=100)
            {
                string key=Recent[0].MatchId;
                if(!string.IsNullOrEmpty(key))(RetiredMatchIds??=new List<string>()).Add(key);
                Recent.RemoveAt(0);
            }
            Recent.Add(r);
        }

        internal bool Global(int index)
        {
            if((uint)index>=4)return false;
            if(index==0)return Days>=7;
            int count=0;
            foreach(var h in Heroes)
                if(index==1?h.Games>0:index==2?h.Wins>0:h.Achievement(4))count++;
            return count==Roster.Length;
        }

        // Each bar uses the player's own peak in the bounded history.
        // Exclude games with no team kills from the participation average.
        internal (double average,double peak,int samples) Style(int axis,int games)
        {
            int samples=0;
            double sum=0,peak=0;
            for(int i=Recent.Count-1;i>=0;i--)
            {
                var r=Recent[i];
                if(axis==3&&r.TeamKills==0)continue;
                double value=axis switch
                {
                    0=>r.Kills,1=>r.Seconds/(1d+r.Deaths),2=>60d*r.Gold/r.Seconds,
                    3=>100d*(r.Kills+(double)r.Assists)/r.TeamKills,
                    4=>r.Control/10d,5=>r.Buildings,_=>0
                };
                peak=Math.Max(peak,value);
                if(i>=Recent.Count-games){sum+=value;samples++;}
            }
            return (samples>0?sum/samples:0,peak,samples);
        }

        internal int BadgeMask(Card card)
        {
            int mask=0;
            for(int i=0;i<8;i++)if(card.Achievement(i))mask|=1<<i;
            for(int i=0;i<4;i++)if(Global(i))mask|=1<<(8+i);
            return mask|(Feats<<12);
        }

        internal int Badges
        {
            get
            {
                int count=0;
                foreach(var h in Heroes)for(int i=0;i<8;i++)if(h.Achievement(i))count++;
                for(int i=0;i<4;i++)if(Global(i))count++;
                for(int i=0;i<FeatCount;i++)if(HasFeat(i))count++;
                return count;
            }
        }
    }

    // PlayerPrefs v1 remains untouched for one-way migration. Persisting a
    // new journal first verifies the exact bytes and parses the candidate.
    // Atomic replacement retains the last valid file even after an interrupted
    // write. A damaged primary must never become the only backup.
#nullable enable
    internal static class MasteryFiles
    {
        private const int ByteLimit=1024*1024;
        internal static MasteryJournal? Load(string path,Func<string,MasteryJournal> decode)
        {
            try
            {
                if(!File.Exists(path)||new FileInfo(path).Length>ByteLimit)return null;
                var saved=decode(File.ReadAllText(path));
                return saved!=null&&saved.Valid()?saved:null;
            }
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
            {return null;}
        }

        internal static bool Store(string path,string next,Func<string,MasteryJournal> decode,Action<int>? stage=null)
        {
            string pending=path+".pending";
            try
            {
                File.WriteAllText(pending,next);
                stage?.Invoke(1);
                if(Load(pending,decode)==null||File.ReadAllText(pending)!=next)return false;
                stage?.Invoke(2);
                if(File.Exists(path))
                {
                    bool valid=Load(path,decode)!=null;
                    string backup=valid?path+".bak":path+".invalid";
                    if(File.Exists(backup))File.Delete(backup);
                    stage?.Invoke(3);
                    File.Replace(pending,path,backup);
                }
                else File.Move(pending,path);
                return true;
            }
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {return false;}
        }
    }

    // Keep the accepted event in memory, retry only its persistence, and
    // survive scene reloads without replaying XP, streaks or badge effects.
    internal sealed class PendingMastery
    {
        internal MasteryJournal? Journal {get;private set;}
        internal void Schedule(MasteryJournal journal)=>Journal=journal;
        internal bool Flush(string path,Func<MasteryJournal,string> encode,Func<string,MasteryJournal> decode)
        {
            if(Journal is not {} snapshot)return true;
            if(!snapshot.Valid()||!MasteryFiles.Store(path,encode(snapshot),decode))return false;
            Journal=null;
            return true;
        }
    }

}

using System;
using System.Collections.Generic;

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
        public List<Card> Heroes=new List<Card>();
        public List<Score> Recent=new List<Score>();

        [Serializable]
        internal sealed class Score
        {
            public string Hero="";
            public int Kills,Deaths,Assists,Seconds,TeamKills,Gold,Won,Draw,Position;
            public long Damage,Buildings,Healing,Shields,Control,Received;

            internal bool Valid()=>Array.IndexOf(Roster,Hero)>=0&&Seconds>0&&(uint)Position<5&&
                (uint)Won<=1&&(uint)Draw<=1&&Won+Draw<=1&&Kills>=0&&Deaths>=0&&Assists>=0&&
                TeamKills>=Kills&&Gold>=0&&Damage>=0&&Buildings>=0&&Healing>=0&&Shields>=0&&Control>=0&&Received>=0;
        }

        [Serializable]
        internal sealed class Card
        {
            internal static readonly int[] Ranks={0,25,60,115,180,270,380};
            public string Hero="";
            public int Xp,Games,Wins,Perfect,RolePlays;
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
            if(Version!=1||LastDay<0||Days<0||Days>LastDay||Heroes==null||Recent==null||Heroes.Count>Roster.Length||Recent.Count>100)return false;
            var ids=new HashSet<string>();
            foreach(var h in Heroes)
            {
                if(h==null||Array.IndexOf(Roster,h.Hero)<0||!ids.Add(h.Hero)||h.Stars?.Length!=9||
                   h.BestTicks?.Length!=9||h.Xp<0||h.Games<0||h.Wins<0||h.Wins>h.Games||
                   h.Perfect<0||h.Perfect>h.Wins||h.RolePlays<0||h.RolePlays>h.Games)return false;
                for(int i=0;i<9;i++)
                    if((uint)h.Stars[i]>3||h.BestTicks[i]<0||(h.Stars[i]>0)!=(h.BestTicks[i]>0))return false;
            }
            foreach(var s in Recent)
                if(s==null||!ids.Contains(s.Hero)||!s.Valid())return false;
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
            int stamp=day%36;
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
            if(card.BestTicks[i]==0||ticks<card.BestTicks[i])card.BestTicks[i]=ticks;
            card.Stars[i]=Math.Max(stars,card.Stars[i]);
            card.Xp+=earned;
            return earned;
        }

        // Applied control is counted in tenths of a second, not ticks, in the save.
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
            var hero=For(r.Hero);
            hero.Games++;
            hero.Wins+=r.Won;
            if(r.Won>0&&r.Deaths==0)hero.Perfect++;
            bool role=RolePlay(r);
            if(role)hero.RolePlays++;
            hero.Xp+=12+8*r.Won+(role?8:0)+Math.Min(6,r.Assists);
            if(Recent.Count>=100)Recent.RemoveAt(0);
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
            return mask;
        }

        internal int Badges
        {
            get
            {
                int count=0;
                foreach(var h in Heroes)for(int i=0;i<8;i++)if(h.Achievement(i))count++;
                for(int i=0;i<4;i++)if(Global(i))count++;
                return count;
            }
        }
    }
}

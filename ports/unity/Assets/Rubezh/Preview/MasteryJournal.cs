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
            if(Version!=1||Heroes==null||Recent==null||Heroes.Count>Roster.Length||Recent.Count>100)return false;
            var ids=new HashSet<string>();
            foreach(var h in Heroes)
            {
                if(h==null||Array.IndexOf(Roster,h.Hero)<0||!ids.Add(h.Hero)||h.Stars?.Length!=9||
                   h.BestTicks?.Length!=9||h.Xp<0||h.Games<0||h.Wins<0||h.Wins>h.Games)return false;
                for(int i=0;i<9;i++)
                    if((uint)h.Stars[i]>3||h.BestTicks[i]<0)return false;
            }
            foreach(var s in Recent)
                if(s==null||!ids.Contains(s.Hero)||s.Seconds<=0||s.Position<0||s.Position>=5)return false;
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

        internal int Trial(string hero,int index,int tier,int stars,int ticks,int day)
        {
            if((uint)index>=3||(uint)tier>=3||stars<1||stars>3||ticks<1||Array.IndexOf(Roster,hero)<0)return 0;
            var card=For(hero);
            int i=index*3+tier;
            int earned=Math.Max(0,stars-card.Stars[i])*(tier+1)*4;
            if(card.BestTicks[i]==0||ticks<card.BestTicks[i])card.BestTicks[i]=ticks;
            card.Stars[i]=Math.Max(stars,card.Stars[i]);
            if(day>LastDay&&Daily(day)==(hero,index))
            { LastDay=day;Days++;earned+=20; }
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
            if(r.Seconds<=0||Array.IndexOf(Roster,r.Hero)<0)return;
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
            if(index==0)return Days>=7;
            int count=0;
            foreach(var h in Heroes)
                if(index==1?h.Games>0:index==2?h.Wins>0:h.Achievement(4))count++;
            return count==Roster.Length;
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

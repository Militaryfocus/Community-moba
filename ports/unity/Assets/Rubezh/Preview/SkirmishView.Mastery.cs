using System;
using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private const string JournalKey="arena.mastery.1";
        private MasteryJournal ledger;
        private OfflineSkirmish creditedMatch;
        private int journalPage,journalHero=-1,journalTrial,journalTier,journalSpan,journalRecent;
        private int matchGain;
        private static readonly int[] JournalWindows={10,30,100};

        private MasteryJournal Journal
        {
            get
            {
                if(ledger!=null)return ledger;
                try
                {
                    if(PlayerPrefs.HasKey(JournalKey))
                    {
                        var saved=JsonUtility.FromJson<MasteryJournal>(PlayerPrefs.GetString(JournalKey));
                        if(saved!=null&&saved.Valid())return ledger=saved;
                    }
                }
                catch(ArgumentException) { /* Ignore malformed local data. */ }
                return ledger=new MasteryJournal();
            }
        }
        private void SaveJournal()
        {
            PlayerPrefs.SetString(JournalKey,JsonUtility.ToJson(Journal));
            PlayerPrefs.Save();
        }
        private int EpochLevel(string heroId)=>Journal.For(heroId).Rank;
        private void RecordEpochMatch()
        {
            if(sim==null||secondChanceActive||creditedMatch==sim||practice!=null||qaStressScene||ReadOnlyView||
                storyMatch||sim.FinalResult is not {} result||result.Tick==0)return;
            creditedMatch=sim;
            var p=result.Players[playerIndex];
            var audit=sim.CombatAuditAt(playerIndex);
            int teamKills=0;
            foreach(var row in result.Players)if(row.Team==sim.LocalTeam)teamKills+=row.Kills;
            int prior=Journal.For(heroKits[activeHeroSlot].id).Xp;
            Journal.Match(new MasteryJournal.Score{
                Hero=heroKits[activeHeroSlot].id, Won=result.Winner==sim.LocalTeam?1:0,Draw=result.Winner.HasValue?0:1,
                Kills=p.Kills,Deaths=p.Deaths,Assists=p.Assists,Damage=p.Damage,TeamKills=teamKills,
                Received=(long)audit.Taken,Healing=(long)audit.HealAlly,Shields=(long)audit.ShieldAbsorbed,
                Buildings=(long)audit.BuildingDamage,Control=audit.ControlExtensionTicks*10/MatchMotion.TickRate,
                Position=(int)(sim.PositionRole(playerIndex)??ArenaRoles.ForClass(heroStats[activeHeroSlot].role)), Gold=Math.Max(0,p.Gold-(sim.Economy?.RoleRules.starting_gold??0)),
                Seconds=Math.Max(1,(int)(result.Tick/MatchMotion.TickRate))
            });
            matchGain=Journal.For(heroKits[activeHeroSlot].id).Xp-prior;
            SaveJournal();
        }

        private void DrawEpochStamp(Rect rect,string id,float s)
        {
            if(Event.current.type!=EventType.Repaint)return;
            int rank=EpochLevel(id);
            BattleHud.Fill(rect,new Color(.025f,.075f,.125f,.89f));
            BattleHud.Fill(new Rect(rect.x,rect.yMax-2*s,rect.width*rank/7f,2*s),Sunlight);
            bool full=rect.width>104*s;
            bool earned=matchGain>0&&sim==creditedMatch&&heroKits[activeHeroSlot].id==id;
            string label=full?Label("EP_RANK_"+rank)+"  "+rank:rank.ToString();
            if(full&&earned)label+="   +"+matchGain+" XP";
            PickerText(rect,label,18,s,rank>=5?Sunlight:SeaGlass,TextAnchor.MiddleCenter);
        }

        private string MasterText(string suffix)=>EpochText("MT_"+suffix);
        private static string TrialTime(int ticks)=>ticks==0?"—":(ticks/(float)MatchMotion.TickRate).ToString("0.00")+" s";
        private int MasterSlot(string id)
        {
            foreach(int slot in selectorSlots)if(heroKits[slot].id==id)return slot;
            return -1;
        }
        private string TrialCaption(int slot,int index)
        {
            string code=OfflineSkirmish.TrialCode(heroKits[slot].id,index);
            string result="";
            foreach(char step in code)
            {
                int button=OfflineSkirmish.Trial.Button(step);
                string name=Label(heroKits[slot].skills[button-1].short_key);
                result+=(result.Length>0?"  →  ":"")+button+" "+name+(step is 'b' or 'c'?" ×2":"");
            }
            return result;
        }
        private string TrialHint(int slot,char step)
        {
            if(step is 'b' or 'c')return MasterText("PAIR");
            var skill=heroKits[slot].skills[OfflineSkirmish.Trial.Button(step)-1];
            return MasterText(skill.kind switch
            {
                "heal"=>"HEAL","shield" when skill.target=="ally"=>"WARD","shield"=>"ARMOR","warcry"=>"TAUNT",
                "haste" when skill.invisibility_sec>0=>"VEIL","haste"=>"HASTE","dash" when skill.damage<=0=>"ROLL",
                "dash"=>"DASH","aoe" when skill.place_frac<=0=>"NEAR","aoe"=>"FIELD","projectile"=>"AIM",_=>"LOCK"
            });
        }
        private void DrawMasterStars(Rect rect,int count)
        {
            float space=rect.width/3f;
            for(int i=0;i<3;i++)
            {
                float side=Mathf.Min(space*.84f,rect.height);
                var gem=new Rect(rect.x+(i+.5f)*space-side*.5f,rect.center.y-side*.5f,side,side);
                if(homeArt!=null&&i<count)Emblem(gem,HomeIcon.Diamond);
                else PickerText(gem,i<count?"◆":"◇",24,Scale,i<count?Sunlight:LobbyQuiet,TextAnchor.MiddleCenter);
            }
        }

        private bool DrawEpochMastery(int slot)
        {
            float s=Scale;
            var panel=ResultPanel(1000,676);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            if(HomeButton(R(29,22,148,57),Label("HERO_SELECT_BACK"),20,s))
            {journalHero=-1;return true;}
            if(journalHero<0)journalHero=Math.Max(0,Array.IndexOf(selectorSlots,slot));
            bool today=journalPage==1;
            var daily=MasteryJournal.Daily(MasteryJournal.Day(DateTime.Today));
            slot=today?MasterSlot(daily.hero):selectorSlots[journalHero];
            if(slot<0)return true;
            string id=heroKits[slot].id;
            var card=Journal.For(id);
            if(!today)
            {
                if(HomeButton(R(198,22,70,57),"‹",27,s))
                {journalHero=(journalHero+selectorSlots.Length-1)%selectorSlots.Length;return false;}
                if(HomeButton(R(622,22,70,57),"›",27,s))
                {journalHero=(journalHero+1)%selectorSlots.Length;return false;}
            }
            DrawHeroPortrait(R(278,15,73,71),slot,Sunlight);
            PickerText(R(364,19,250,59),Label(heroStats[slot].name_key),25,s,Sunlight);
            string progress=card.Rank==7?card.Xp+" XP":card.Xp+" / "+MasteryJournal.Card.Ranks[card.Rank]+" XP";
            PickerText(R(713,14,253,34),card.Rank+"   "+Label("EP_RANK_"+card.Rank),20,s,Sunlight,TextAnchor.MiddleRight);
            PickerText(R(713,44,253,32),progress,18,s,SeaGlass,TextAnchor.MiddleRight);
            BattleHud.Fill(R(715,78,251,4),LobbyQuiet);
            BattleHud.Fill(R(715,78,251*(card.Rank==7?1f:(float)card.Xp/MasteryJournal.Card.Ranks[card.Rank]),4),Sunlight);
            for(int i=0;i<4;i++)
            {
                string tab=MasterText("TAB"+i);
                if(i==3)tab+=" · "+Journal.Badges+"/100";
                if(PickerTab(R(30+i*236,101,230,57),tab,s,journalPage==i))
                {journalPage=i;return false;}
            }
            if(journalPage==2){DrawMasterStats(panel,card);return false;}
            if(journalPage==3){DrawMasterBadges(panel,card,slot);return false;}

            int task=today?daily.trial:journalTrial;
            if(today)
            {
                var dailyDone=Journal.LastDay==MasteryJournal.Day(DateTime.Today);
                PickerText(R(44,175,910,52),MasterText(dailyDone?"DAILY_DONE":"DAILY_GOAL"),24,s,Sunlight);
                PickerText(R(44,224,908,43),TrialCaption(slot,task),22,s,LobbyCream);
                PickerText(R(44,275,908,40),MasterText("DAYS")+"   "+Journal.Days,20,s,SeaGlass);
            }
            else
            {
                for(int i=0;i<3;i++)
                {
                    int n=i*3+journalTier;
                    float top=175+i*59;
                    if(PickerTab(R(31,top,650,53),TrialCaption(slot,i),s,task==i))journalTrial=i;
                    DrawMasterStars(R(705,top+9,120,33),card.Stars[n]);
                    PickerText(R(839,top,125,53),TrialTime(card.BestTicks[n]),21,s,SeaGlass,TextAnchor.MiddleRight);
                }
            }
            for(int i=0;i<3;i++)
            {
                string level=MasterText("TIER"+i)+"  ·  "+OfflineSkirmish.Trial.Seconds(i)+" s";
                if(PickerTab(R(32+315*i,364,303,57),level,s,i==journalTier))journalTier=i;
            }

            var steps=OfflineSkirmish.TrialCode(id,task);
            for(int i=0;i<steps.Length;i++)
            {
                int button=OfflineSkirmish.Trial.Button(steps[i]);
                float x=42+i*312;
                DrawSigil(R(x,445,55,55),ArenaPresentation.SkillIcon(id,button),Sunlight,false,
                    fallback:heroKits[slot].skills[button-1].kind);
                PickerText(R(x+62,437,231,32),button+"  "+Label(heroKits[slot].skills[button-1].short_key),18,s,Sunlight);
                PickerText(R(x+62,470,231,42),TrialHint(slot,steps[i]),17,s,LobbyCream);
            }
            ResultLine(panel,517,42,MasterText("RULES"),19,SeaGlass);
            bool show=HomeButton(R(31,577,376,72),MasterText("DEMO"),21,s,HomeIcon.Practice);
            if(show||HomeButton(R(420,577,548,72),Label("UX_NAV_START"),23,s,HomeIcon.Swords,true))
            {
                int day=today?MasteryJournal.Day(DateTime.Today):0;
                StartPractice(new PracticeOptions{Slot=slot,Level=8,Mode=OfflineSkirmish.TrialMode(id,task),
                    Started=true,Personal=false,Trial=task,Tier=journalTier,Demo=show,Day=day});
                journalHero=-1;
                return true;
            }
            return false;
        }

        private void DrawMasterBadges(Rect panel,MasteryJournal.Card card,int slot)
        {
            float s=Scale;
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            PickerText(R(43,165,910,47),Label(heroStats[slot].name_key)+"   ·   "+card.StarCount+" / 27   ·   "+
                MasterText("MATCHES")+" "+card.Games+"   ·   "+MasterText("WINS")+" "+card.Wins,20,s,Sunlight);
            for(int i=0;i<12;i++)
            {
                bool got=i<8?card.Achievement(i):Journal.Global(i-8);
                float y=215+(i/2)*67+(i>=8?26:0),x=35+i%2*472;
                BattleHud.Fill(R(x,y,457,57),got?new Color(.12f,.29f,.30f):new Color(.03f,.084f,.12f));
                string text=MasterText(i==3?"ROLE_"+heroStats[slot].role.ToUpperInvariant():"BADGE"+i);
                if(got&&homeArt!=null)Emblem(R(x+10,y+9,39,39),HomeIcon.Diamond);
                else PickerText(R(x+8,y,42,57),got?"◆":"◇",22,s,LobbyQuiet,TextAnchor.MiddleCenter);
                PickerText(R(x+54,y,392,57),text,19,s,got?Sunlight:LobbyCream);
            }
            PickerText(R(42,469,915,35),MasterText("ALL"),16,s,SeaGlass);
        }

        private void DrawMasterStats(Rect panel,MasteryJournal.Card card)
        {
            float s=Scale;
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            for(int i=0;i<3;i++)
                if(PickerTab(R(33+i*108,179,98,51),JournalWindows[i].ToString(),s,journalSpan==i))
                {journalSpan=i;journalRecent=0;}
            int n=Math.Min(JournalWindows[journalSpan],Journal.Recent.Count);
            PickerText(R(382,179,578,51),MasterText("LOCAL")+"  ·  "+n,21,s,SeaGlass,TextAnchor.MiddleRight);
            if(n==0){ResultLine(panel,307,80,MasterText("EMPTY"),22,LobbyCream);return;}
            var heroes=new int[12];
            var roles=new int[5];
            int k=0,d=0,a=0,w=0,seconds=0,gold=0,kills=0;
            long dmg=0,building=0,heal=0,shield=0,control=0;
            for(int i=0;i<n;i++)
            {
                var row=Journal.Recent[Journal.Recent.Count-1-i];
                heroes[Array.IndexOf(MasteryJournal.Roster,row.Hero)]++;roles[row.Position]++;
                k+=row.Kills;d+=row.Deaths;a+=row.Assists;w+=row.Won;seconds+=row.Seconds;
                gold+=row.Gold;kills+=row.TeamKills;dmg+=row.Damage;building+=row.Buildings;
                heal+=row.Healing;shield+=row.Shields;control+=row.Control;
            }
            int Top(int[] values)
            {
                int at=0;
                for(int i=1;i<values.Length;i++)if(values[i]>values[at])at=i;
                return at;
            }
            void Row(int index,string title,string value)
            {
                float x=40+index%2*470,y=248+index/2*47;
                BattleHud.Fill(R(x,y,451,43),new Color(.03f,.11f,.155f,.83f));
                PickerText(R(x+12,y,240,43),title,18,s,LobbyCream);
                PickerText(R(x+259,y,179,43),value,20,s,Sunlight,TextAnchor.MiddleRight);
            }
            int most=MasterSlot(MasteryJournal.Roster[Top(heroes)]);
            Row(0,MasterText("FAVORITE"),most<0?"—":Label(heroStats[most].name_key));
            Row(1,MasterText("POSITION"),PositionLabel((ArenaRole)Top(roles)));
            Row(2,MasterText("WINS"),(100f*w/n).ToString("0.#")+" %");
            Row(3,"KDA",((k+a)/(float)Math.Max(1,d)).ToString("0.00"));
            Row(4,MasterText("PARTICIPATE"),kills==0?"—":(100f*(k+a)/kills).ToString("0.#")+" %");
            Row(5,MasterText("GOLD"),(gold*60.0/seconds).ToString("0"));
            Row(6,MasterText("DAMAGE"),(dmg/n).ToString());
            Row(7,MasterText("STRUCTURE"),(building/n).ToString());
            Row(8,MasterText("SUPPORT"),heal/n+" / "+shield/n);
            Row(9,MasterText("CONTROL"),(control/(n*10f)).ToString("0.#")+" s");
            // Keep the result strip in chronological order across all three windows.
            if(Event.current.type==EventType.Repaint)
            {
                float width=913f/n;
                for(int i=0;i<n;i++)
                {
                    var game=Journal.Recent[Journal.Recent.Count-n+i];
                    bool selected=i==n-1-journalRecent;
                    var bar=R(42+i*width,592,width-2,selected?13:7);
                    BattleHud.Fill(bar,game.Won>0?SeaGlass:game.Draw>0?LobbyQuiet:new Color(.94f,.48f,.36f));
                    if(selected)BattleHud.Fill(R(42+i*width,588,width-2,3),Sunlight);
                }
            }
            var recent=Journal.Recent[Journal.Recent.Count-1-journalRecent];
            int last=MasterSlot(recent.Hero);
            if(HomeButton(R(34,512,81,69),"‹",28,s))journalRecent=(journalRecent+1)%n;
            if(HomeButton(R(886,512,81,69),"›",28,s))journalRecent=(journalRecent+n-1)%n;
            if(last>=0)DrawHeroPortrait(R(140,506,75,77),last,Sunlight);
            PickerText(R(232,500,630,43),(journalRecent+1)+" / "+n+"    "+(last<0?"—":Label(heroStats[last].name_key))+
                "   ·   "+Label(recent.Won>0?"RESULT_WIN":recent.Draw>0?"RESULT_DRAW":"RESULT_LOSE")+"   ·   "+
                (recent.Seconds/60)+":"+(recent.Seconds%60).ToString("00"),21,s,Sunlight);
            PickerText(R(232,542,630,45),recent.Kills+" / "+recent.Deaths+" / "+recent.Assists+
                "    ·    "+Label("UNITY_END_DAMAGE")+" "+recent.Damage+"    ·    "+PositionLabel((ArenaRole)recent.Position),19,s,LobbyCream);
            ResultLine(panel,608,46,Label(heroStats[MasterSlot(card.Hero)].name_key)+"   ·   "+
                MasterText("MATCHES")+" "+card.Games+"   ·   "+MasterText("WINS")+" "+card.Wins,19,SeaGlass);
        }
    }
}

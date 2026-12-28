using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using Exercise=Rubezh.Simulation.OfflineSkirmish.Exercise;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        // Only exercise settings and an inert result line survive a retry.
        // Match actors, waves, VFX, gestures, awards and replay data never do.
        private sealed class PracticeOptions
        {
            public int Slot,Level=1;
            public Exercise Mode;
            public bool Normal;
            public string First="";
            public readonly List<int> Purchases=new List<int>(8);
        }
        private PracticeOptions practice;
        private static PracticeOptions pendingPractice;
        private bool practicePanel,practiceReload,practicePicking;
        private int practicePage;
        private Rect PracticeButton=>new Rect(BattleHud.SafeArea.xMax-324*Scale,
            BattleHud.SafeArea.y+9*Scale,150*Scale,50*Scale);

        private void StartPractice(PracticeOptions options)
        {
            practice=options;storyMatch=false;
            EndLobbyPreview();
            BeginMatch(options.Slot);
        }
        private void SetupPractice()
        {
            if(practice.Normal)return;
            sim.BeginPractice(practice.Mode,practice.Level);
            int me=sim.Training.Me;
            foreach(int id in practice.Purchases)sim.TryBuyItem(me,id);
            sim.Purchased+=(seat,id,_)=>{if(seat==me&&practice.Purchases.Count<8)practice.Purchases.Add(id);};
        }
        private void RestartPractice(bool compare)
        {
            if(practiceReload)return;
            if(compare&&sim.Training is {} d&&practice.First.Length==0)practice.First=PracticeTotals(d);
            else if(!compare)practice.First="";
            ResetCombatTouch();
            pendingPractice=practice;
            practiceReload=true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
        private void ClosePractice()
        {
            if(practiceReload)return;
            practiceReload=true;ResetCombatTouch();
            pendingPractice=null;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
        private void OpenPracticePanel(bool open)
        {
            practicePanel=open;practicePicking=false;ResetCombatTouch();timeBank=0;
            practicePage=0;
        }
        private bool PracticePaused()
        {
            if(practice==null)return false;
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                if(practicePicking) practicePicking=false;
                else OpenPracticePanel(!practicePanel);
            }
            if(!practicePanel&&!practiceReload&&!sim.Ended)return false;
            timeBank=0;return true;
        }

        private string PracticeTotals(OfflineSkirmish.Drill d)
        {
            return Label("DRILL_DAMAGE")+" "+(d.Damage+d.SecondaryDamage).ToString("0")+
                "   "+Label("DRILL_HITS")+" "+d.Hits+" / "+d.SecondHits+
                "   "+Label("DRILL_CASTS")+" "+d.Casts+"   "+Label("DRILL_MISSES")+" "+d.Misses+
                (d.ConnectedZones>0?"   "+Label("DRILL_ZONES")+" "+d.ConnectedZones:"");
        }
        private string PracticeMetrics(OfflineSkirmish.Drill d)
        {
            string Seconds(uint ticks)=>(ticks/(float)MatchMotion.TickRate).ToString("0.00")+" s";
            return d.Mode switch
            {
                Exercise.Rescue=>Label("DRILL_HEAL")+" "+d.HealedSelf.ToString("0")+" / "+d.HealedAlly.ToString("0")+
                    "   "+Label("DRILL_SHIELD")+" "+d.Absorbed.ToString("0")+
                    "   "+Label("DRILL_PREVENT")+" "+(d.Preventive>0?Seconds(d.Preventive):"—")+
                    "   "+Label("DRILL_RESPONSE")+" "+(d.FirstResponse>0?Seconds(d.FirstResponse-MatchMotion.TickRate-1):"—"),
                Exercise.Siege=>Label("DRILL_TOWER")+" "+d.SiegeDamage.ToString("0")+(d.StructureReady?" +":" –")+
                    "   "+Label("DRILL_FOLLOW")+" "+d.FollowUps+"   "+Label("DRILL_OVERLAP")+" "+Seconds(d.OverlapTicks),
                Exercise.Wave=>Label("DRILL_WAVE")+" "+d.CreepDamage.ToString("0")+"   "+Label("DRILL_CANCEL")+" "+d.Cancels+
                    "   "+Label("DRILL_REJECT")+" "+d.Rejected,
                Exercise.Moving=>Label("DRILL_TARGETS")+" "+d.Damage.ToString("0")+" / "+d.SecondaryDamage.ToString("0")+
                    "   "+Label("DRILL_CONTROL")+" "+Seconds(d.ControlTicks),
                _=>Label(d.Visible?"DRILL_VISIBLE":"DRILL_HIDE")+"   "+Label("DRILL_RANGE")+" "+d.LastRange.ToString("0.00")+
                    " m   Δ "+(d.LastError<0?"—":d.LastError.ToString("0.00")+" m")+"   "+Label("DRILL_COOLDOWN")+" "+d.Cooldown.ToString("0.0")+" s"
            };
        }
        private string PracticeEntry((uint Tick,OfflineSkirmish.DrillEvent Kind,int Value) e)=>
            (e.Tick/(float)MatchMotion.TickRate).ToString("0.00")+" s   "+
            Label("DRILL_"+e.Kind.ToString().ToUpperInvariant())+(e.Value==0?"":"  "+e.Value);
        // Filter locally while the drill is paused. Only a confirmed hero change
        // clears the loadout and restarts; browsing never writes the lobby preference.
        private void OpenPracticePicker()
        {
            heroCatalog.Filter(false,0,Array.IndexOf(selectorSlots,practice.Slot));
            practicePicking=true;
        }

        private void DrawPracticeCatalog(Rect safe, float s)
        {
            float w = Mathf.Min(768*s,safe.width-30*s), h = 604*s;
            var panel = new Rect(safe.center.x-w*.5f,safe.center.y-h*.5f,w,h);
            BattleHud.Fill(safe,new Color(.01f,.025f,.045f,.8f));
            BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.98f));
            if (!DrawHeroCatalog(panel,panel.x+18*s,w-36*s,s,true))
            { practicePicking=false; return; }
            int choice = heroCatalog.Selected;
            PickerText(new Rect(panel.x+18*s,panel.yMax-77*s,w-272*s,58*s),
                selectorNames[choice]+" · "+heroDetails[choice],20,s,LobbyCream);
            var confirm = new Rect(panel.xMax-240*s,panel.yMax-77*s,222*s,58*s);
            if (!HomeButton(confirm,Label("UNITY_LOBBY_SELECT"),19,s,HomeIcon.None,true)) return;
            practicePicking=false;
            int slot=selectorSlots[choice];
            if (slot==practice.Slot) return;
            practice.Slot=slot;
            practice.Purchases.Clear();
            RestartPractice(false);
        }

        private void DrawPractice()
        {
            if(practice==null||practiceReload)return;
            var safe=BattleHud.SafeArea;
            float s=Scale;
            if(practicePicking){DrawPracticeCatalog(safe,s);return;}
            var d=sim.Training;
            if(!practicePanel&&!sim.Ended)
            {
                if(HomeButton(PracticeButton,Label("DRILL_TITLE"),16,s,HomeIcon.Practice))
                {OpenPracticePanel(true);return;}
                if(d!=null&&Event.current.type==EventType.Repaint)
                {
                    var info=new Rect(safe.center.x-200*s,safe.yMax-164*s,400*s,46*s);
                    BattleHud.Fill(info,new Color(.015f,.04f,.068f,.86f));
                    string totals=Label("DRILL_DAMAGE")+" "+(d.Damage+d.SecondaryDamage).ToString("0")+
                        "    "+Label("DRILL_HITS")+" "+d.Hits+" / "+d.SecondHits;
                    PickerText(new Rect(info.x,info.y,info.width,21*s),totals,14,s,
                        LobbyCream,TextAnchor.MiddleCenter);
                    PickerText(new Rect(info.x,info.y+21*s,info.width,22*s),
                        d.Events.Count>0?PracticeEntry(d.Events[d.Events.Count-1]):Label("DRILL_MODE_"+(int)d.Mode),
                        15,s,Sunlight,TextAnchor.MiddleCenter);
                }
                return;
            }

            // Keep the journal and comparison visible when changing settings.
            var panel=new Rect(safe.center.x-475*s,safe.center.y-333*s,950*s,666*s);
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.01f,.025f,.045f,.8f));
            if(homeArt!=null)HomeImage(panel,512,256,512,256);
            else BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.99f));
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            Rect Cell(int column,float y)=>R(31+column*299,y,290,51);
            bool Option(int column,float y,string value,bool selected=false)=>
                HomeButton(Cell(column,y),value,18,s,HomeIcon.None,selected);
            void Line(float y,string value,Color color)=>PickerText(R(43,y,864,28),value,17,s,color);
            string hero=Label(heroStats[practice.Slot].name_key);
            PickerText(R(36,20,530,48),Label("DRILL_TITLE")+"   ·   "+hero,28,s,Sunlight);
            if(HomeButton(R(641,21,278,48),Label(academyLeft?"UNITY_LEARN_LEFT":"UNITY_LEARN_RIGHT"),18,s))
            {SetLeftHanded(!academyLeft);ResetCombatTouch();return;}

            PickerText(R(36,70,878,30),Label("UNITY_LEARN_DRILLS"),17,s,SeaGlass);
            for(int i=0;i<6;i++)
            {
                bool active=!practice.Normal&&(int)practice.Mode==i;
                if(Option(i%3,104+(i/3)*55,Label("DRILL_MODE_"+i),active))
                {
                    if(!active){practice.Mode=(Exercise)i;practice.Normal=false;RestartPractice(false);}
                    return;
                }
            }
            if(Option(0,218,Label("UNITY_LOBBY_HEROES")+" · "+hero)){OpenPracticePicker();return;}
            if(practice.Normal)
                PickerText(Cell(1,218),Label("DRILL_LEVEL")+"   —",18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            else if(Option(1,218,Label("DRILL_LEVEL")+"   "+practice.Level+"  +"))
            {practice.Level=practice.Level%MatchEconomy.LevelCap+1;RestartPractice(false);return;}
            if(Option(2,218,Label("DRILL_RULES"),practice.Normal))
            {practice.Normal=!practice.Normal;RestartPractice(false);return;}

            BattleHud.Fill(R(32,282,886,146),new Color(.01f,.045f,.075f,.77f));
            if(d!=null)
            {
                Line(285,Label("DRILL_NOW")+"   "+PracticeTotals(d),Sunlight);
                Line(313,practice.First.Length==0 ? Label("UNITY_LEARN_COMPARE") : Label("DRILL_FIRST")+"   "+practice.First,LobbyCream);
                Line(341,PracticeMetrics(d),SeaGlass);
                string control=d.Mode==Exercise.Moving ? "" :
                    Label("DRILL_CONTROL")+" "+(d.ControlTicks/(float)MatchMotion.TickRate).ToString("0.00")+" s    ";
                Line(369,control+Label("DRILL_TRAIT")+" "+d.Traits+"    "+Label("DRILL_SHOP"),LobbyCream);
                Line(397,Label("DRILL_INPUT"),LobbyQuiet);
                const int entries=4;
                int pages=Math.Max(1,(d.Events.Count+entries-1)/entries);
                PickerText(R(41,436,320,43),Label("UNITY_LEARN_JOURNAL")+"   "+(practicePage+1)+" / "+pages,18,s,SeaGlass);
                if(practicePage>0&&HomeButton(R(370,434,62,47),"‹",26,s)){practicePage--;return;}
                if(practicePage+1<pages&&HomeButton(R(439,434,62,47),"›",26,s)){practicePage++;return;}
                if(d.Events.Count==0)PickerText(R(42,486,500,40),Label("UNITY_LEARN_WAIT"),17,s,LobbyQuiet);
                for(int i=0;i<entries;i++)
                {
                    int index=d.Events.Count-1-practicePage*entries-i;
                    if(index<0)break;
                    PickerText(R(42,481+25*i,531,25),PracticeEntry(d.Events[index]),16,s,index==d.Events.Count-1?Sunlight:LobbyCream);
                }
                if(!sim.Ended&&Option(2,457,Label("DRILL_RESTORE")))
                {sim.PracticeRestore();OpenPracticePanel(false);return;}
                if(Option(2,515,Label("DRILL_CLEAR")))
                {practice.Purchases.Clear();RestartPractice(false);return;}
            }
            else Line(337,Label("DRILL_STANDARD"),LobbyCream);
            if(Option(0,590,Label("HERO_SELECT_BACK"))){ClosePractice();return;}
            if(Option(1,590,Label("DRILL_RETRY"),sim.Ended)){RestartPractice(true);return;}
            if(!sim.Ended&&Option(2,590,Label("DRILL_RESUME"),true))OpenPracticePanel(false);
        }
    }
}

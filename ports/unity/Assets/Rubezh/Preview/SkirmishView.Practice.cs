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
        private Vector2 practiceScroll;
        private Rect PracticeButton=>new Rect(BattleHud.SafeArea.center.x+180*Scale,
            BattleHud.SafeArea.y+7*Scale,Mathf.Min(152*Scale,BattleHud.SafeArea.width*.14f),43*Scale);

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
            practiceScroll=Vector2.zero;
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
            if (!LobbyButton(confirm,Label("UNITY_LOBBY_SELECT"),19,s,true)) return;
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
            var safe=BattleHud.SafeArea;float s=Scale;
            if(practicePicking){DrawPracticeCatalog(safe,Mathf.Min(s,safe.width/840f));return;}
            var d=sim.Training;
            if(!practicePanel&&!sim.Ended)
            {
                if(LobbyButton(PracticeButton,Label("DRILL_TITLE"),16,s))
                {OpenPracticePanel(true);return;}
                if(d!=null&&Event.current.type==EventType.Repaint)
                {
                    float w=Mathf.Min(420*s,safe.width*.37f);
                    var info=new Rect(safe.center.x-w*.5f,safe.yMax-164*s,w,46*s);
                    BattleHud.Fill(info,new Color(.015f,.04f,.068f,.86f));
                    BattleHud.Text(new Rect(info.x,info.y,w,21*s),PracticeTotals(d),Mathf.RoundToInt(13*s),Color.white);
                    if(d.Events.Count>0)BattleHud.Text(new Rect(info.x,info.y+21*s,w,22*s),
                        PracticeEntry(d.Events[d.Events.Count-1]),Mathf.RoundToInt(14*s),BattleHud.Amber);
                }
                return;
            }
            float width=Mathf.Min(845*s,safe.width-30*s),height=628*s;
            var panel=new Rect(safe.center.x-width*.5f,safe.center.y-height*.5f,width,height);
            BattleHud.Fill(safe,new Color(.01f,.025f,.045f,.8f));
            BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.99f));
            GUI.BeginGroup(panel);
            float col=(width-64*s)/3;
            Rect R(int i,float y,float h=44)=>new Rect(24*s+i*(col+8*s),y*s,col,h*s);
            void Line(float y,string value,Color color)=>
                LobbyText(new Rect(24*s,y*s,width-48*s,29*s),value,16,s,color);
            bool B(int i,float y,string value,bool selected=false)=>
                LobbyButton(R(i,y),value,16,s,chosen:selected);
            Line(12,Label("DRILL_TITLE")+"   ·   "+Label(heroStats[practice.Slot].name_key),BattleHud.Amber);
            for(int i=0;i<6;i++)
            {
                if(B(i%3,48+(i/3)*51,Label("DRILL_MODE_"+i),!practice.Normal&&(int)practice.Mode==i))
                {
                    practice.Mode=(Exercise)i;practice.Normal=false;RestartPractice(false);
                }
            }
            if(B(0,151,Label("UNITY_LOBBY_HEROES")+" · "+Label(heroStats[practice.Slot].name_key)))
            {
                heroCatalog.Filter(false,0,Array.IndexOf(selectorSlots,practice.Slot));
                practicePicking=true;
                GUI.EndGroup();
                return;
            }
            if(B(1,151,Label("DRILL_LEVEL")+"   "+practice.Level+"  +")&&!practice.Normal)
            {practice.Level=practice.Level%12+1;RestartPractice(false);}
            if(B(2,151,Label("DRILL_RULES"),practice.Normal))
            {practice.Normal=!practice.Normal;RestartPractice(false);}
            if(d!=null)
            {
                if(B(0,202,Label("DRILL_RESTORE"))&&!sim.Ended)
                {sim.PracticeRestore();OpenPracticePanel(false);}
                if(B(1,202,Label("DRILL_CLEAR")))
                {practice.Purchases.Clear();RestartPractice(false);}
                if(B(2,202,Label("MENU_LEFT_HANDED"),academyLeft))
                {SetLeftHanded(!academyLeft);ResetCombatTouch();}
                Line(253,Label("DRILL_NOW")+"   "+PracticeTotals(d),LobbyCream);
                Line(283,Label("DRILL_FIRST")+"   "+(practice.First.Length==0?"—":practice.First),LobbyQuiet);
                Line(313,PracticeMetrics(d),BattleHud.Cyan);
                Line(343,Label("DRILL_CONTROL")+" "+(d.ControlTicks/(float)MatchMotion.TickRate).ToString("0.00")+
                    " s    "+Label("DRILL_TRAIT")+" "+d.Traits+"    "+Label("DRILL_SHOP"),BattleHud.Amber);
                Line(373,Label("DRILL_INPUT"),LobbyCream);
                var area=new Rect(24*s,410*s,width-48*s,137*s);
                practiceScroll=GUI.BeginScrollView(area,practiceScroll,new Rect(0,0,area.width-22*s,
                    Mathf.Max(area.height,27*s*d.Events.Count)));
                for(int i=0;i<d.Events.Count;i++)
                    LobbyText(new Rect(0,i*27*s,area.width-26*s,26*s),PracticeEntry(d.Events[d.Events.Count-1-i]),
                        15,s,i==0?BattleHud.Amber:LobbyQuiet);
                GUI.EndScrollView();
            }
            else Line(253,Label("DRILL_STANDARD"),LobbyCream);
            if(B(0,562,Label("DRILL_RETRY")))RestartPractice(true);
            if(B(1,562,Label("HERO_SELECT_BACK")))ClosePractice();
            if(B(2,562,Label("DRILL_RESUME"),true)&&!sim.Ended)OpenPracticePanel(false);
            GUI.EndGroup();
        }
    }
}

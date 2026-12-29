using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool trialResolved;
        private int trialGain,trialBadges;
        private bool EndTrial(OfflineSkirmish.Trial lesson)
        {
            if(trialResolved)return true;
            if(!lesson.Failed&&lesson.Finished==0&&sim.TickIndex<lesson.Limit&&!sim.Ended)return false;
            trialResolved=true;
            OpenPracticePanel(true);
            if(lesson.Stars>0)
            {
                int before=Journal.Badges;
                // The daily ticket is granted only for the chosen day in local time.
                int day=practice.Day==MasteryJournal.Day(System.DateTime.Today)?practice.Day:0;
                string id=heroKits[practice.Slot].id;
                trialGain=lesson.Goal!=OfflineSkirmish.Mission.None?
                    Journal.CompleteDaily(id,practice.Trial,day):
                    Journal.Trial(id,practice.Trial,practice.Tier,lesson.Stars,(int)lesson.Finished);
                trialBadges=Journal.Badges-before;
                SaveJournal();
            }
            return true;
        }

        private void DrawTrial(OfflineSkirmish.Trial lesson)
        {
            float s=Scale;
            int slot=practice.Slot;
            string id=heroKits[slot].id;
            var d=sim.Training;
            bool done=lesson.Finished!=0;
            bool daily=lesson.Goal!=OfflineSkirmish.Mission.None;
            string title=lesson.Demo?MasterText("DEMO"):MasterText(daily?"TAB1":"TAB0");
            string progress=lesson.Progress+" / "+lesson.Steps.Length;
            string timer=(Mathf.Max(0,(float)lesson.Limit-sim.TickIndex)/MatchMotion.TickRate).ToString("0.0")+" s";
            if(!practicePanel&&!sim.Ended)
            {
                if(HomeButton(PracticeButton,title,17,s,HomeIcon.Practice))
                {OpenPracticePanel(true);return;}
                if(done||lesson.Failed||Event.current.type!=EventType.Repaint)return;
                int button=lesson.Slot;
                var safe=BattleHud.SafeArea;
                var strip=new Rect(safe.center.x-207*s,safe.yMax-192*s,414*s,68*s);
                BattleHud.Fill(strip,new Color(.014f,.04f,.068f,.92f));
                if(lesson.Objective)
                {
                    string status=lesson.Goal==OfflineSkirmish.Mission.Pursuit?lesson.Strikes+" / 3":
                        lesson.Goal==OfflineSkirmish.Mission.Rescue?
                            Mathf.Max(0,4f-(sim.TickIndex-lesson.ComboAt)/(float)MatchMotion.TickRate).ToString("0.0")+" s":progress;
                    PickerText(new Rect(strip.x,strip.y,strip.width,32*s),status+"   ·   "+timer,19,s,Sunlight,TextAnchor.MiddleCenter);
                    PickerText(new Rect(strip.x,strip.y+32*s,strip.width,33*s),MissionLabel(lesson.Goal),17,s,LobbyCream,TextAnchor.MiddleCenter);
                    return;
                }
                DrawSigil(new Rect(strip.x+8*s,strip.y+7*s,54*s,54*s),ArenaPresentation.SkillIcon(id,button),
                    Sunlight,false,fallback:heroKits[slot].skills[button-1].kind);
                if(priorRun!=null)
                {
                    var split=new Rect(strip.x,strip.y-32*s,strip.width,32*s);
                    BattleHud.Fill(split,new Color(.014f,.04f,.068f,.92f));
                    PickerText(split,SplitLabel(lesson.Progress),17,s,SeaGlass,TextAnchor.MiddleCenter);
                }
                string now=button+"  "+Label(heroKits[slot].skills[button-1].short_key);
                PickerText(new Rect(strip.x+73*s,strip.y,strip.width-85*s,34*s),
                    now+"     ·     "+progress+"     ·     "+timer,19,s,Sunlight);
                string note=TrialHint(slot,lesson.Current);
                if(d.Events.Count>0)
                {
                    var last=d.Events[d.Events.Count-1];
                    if(sim.TickIndex-last.Tick<27&&last.Kind is OfflineSkirmish.DrillEvent.Miss or OfflineSkirmish.DrillEvent.Reject)
                        note=PracticeEntry(last);
                }
                PickerText(new Rect(strip.x+73*s,strip.y+32*s,strip.width-84*s,30*s),note,18,s,LobbyCream);
                return;
            }
            var panel=ResultPanel(915,582);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            DrawHeroPortrait(R(36,31,104,97),slot,Sunlight);
            PickerText(R(166,33,708,58),title+"    ·    "+Label(heroStats[slot].name_key),27,s,Sunlight);
            PickerText(R(166,87,708,41),TrialCaption(slot,practice.Trial),19,s,LobbyCream);
            string outcome=!trialResolved?Label("UNITY_VIEW_PAUSE"):done?MasterText("SUCCESS"):
                MasterText(lesson.Failed?"LOST":"AGAIN");
            ResultLine(panel,146,60,outcome+"    ·    "+progress+"    ·    "+(done?TrialTime((int)lesson.Finished):timer),26,Sunlight);
            if(done&&!lesson.Demo&&trialResolved)
            {
                if(daily)ResultLine(panel,211,45,MissionLabel(lesson.Goal),22,Sunlight);
                else DrawMasterStars(R(358,209,196,51),lesson.Stars);
                var card=Journal.For(id);
                string record=daily?MasterText("DAYS")+"  "+Journal.Days:MasterText("BEST")+"  "+
                    TrialTime(card.BestTicks[practice.Trial*3+practice.Tier]);
                ResultLine(panel,271,45,"+"+trialGain+" XP    ·    "+Label("EP_RANK_"+card.Rank)+"   ·    "+
                    MasterText("TAB3")+"  +"+trialBadges+"    ·    "+record,20,SeaGlass);
            }
            else
            {
                ResultLine(panel,211,45,done?MasterText("YOUR_TURN"):lesson.Objective||lesson.Failed?MissionLabel(lesson.Goal):TrialHint(slot,lesson.Current),24,SeaGlass);
                if(!done&&!lesson.Objective&&!lesson.Failed)ResultLine(panel,269,43,lesson.Slot+"    "+Label(heroKits[slot].skills[lesson.Slot-1].name_key),21,LobbyCream);
            }
            string feedback=MasterText("ORDER")+"  "+lesson.Wrong+"    ·    "+Label("DRILL_MISSES")+"  "+d.Misses+
                (daily?"":"    ·    "+MasterText("SPEED")+"  "+TrialTime((int)lesson.Limit*3/4));
            ResultLine(panel,326,44,feedback,19,LobbyCream);
            ResultLine(panel,373,40,!daily&&!lesson.Demo&&done?SplitLabel(lesson.Progress):
                MasterText(daily?"SEPARATE":"RULES"),18,SeaGlass);
            if(HomeButton(R(29,438,261,64),Label("UNITY_VIEW_MENU"),21,s))
            {ClosePractice();return;}
            if(HomeButton(R(302,438,264,64),lesson.Demo?Label("DRILL_RETRY"):MasterText("DEMO"),21,s))
            {practice.Demo=true;ReloadPractice(practice);return;}
            if(HomeButton(R(578,438,306,64),lesson.Demo?Label("UX_NAV_START"):Label("DRILL_RETRY"),21,s,gold:true))
            {practice.Demo=false;ReloadPractice(practice);return;}
            if(!trialResolved&&HomeButton(R(302,514,264,51),Label("DRILL_RESUME"),19,s))
                OpenPracticePanel(false);
            if(trialResolved&&!lesson.Demo&&done&&practice.Day==0&&practice.Trial<2&&
                HomeButton(R(302,514,264,51),MasterText("NEXT"),19,s))
            {
                practice.Trial++;
                practice.Mode=OfflineSkirmish.TrialMode(id,practice.Trial);
                ReloadPractice(practice);
            }
        }
    }
}

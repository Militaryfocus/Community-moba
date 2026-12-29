using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool pickStory, storyMatch;
        private Rect ScoutTag(System.Numerics.Vector2 center)
        {
            var p=AimScreen(center);
            float s=Scale;
            return new Rect(p.x-37*s,p.y-30*s,74*s,60*s);
        }
        private bool ScoutControlsContain(Vector2 point)
        {
            if(sim.Training?.Scout is not {} lesson)return false;
            if(lesson.Done||PracticeButton.Contains(point))return true;
            return lesson.Pass==0&&(ScoutTag(lesson.Left).Contains(point)||ScoutTag(lesson.Right).Contains(point));
        }

        private void DrawScouting(OfflineSkirmish.Scouting lesson)
        {
            var safe=BattleHud.SafeArea;
            float s=FallenScale;
            bool done=lesson.Done||sim.Ended;
            if(!done)
            {
                void Mark(int side,System.Numerics.Vector2 center)
                {
                    bool looked=(lesson.Inspected&(1<<side))!=0;
                    if(Event.current.type==EventType.Repaint)SkillRing(center,1.35f,looked?SeaGlass:Sunlight);
                    string name=side==0?"A":"B";
                    var tag=ScoutTag(center);
                    if(lesson.Pass==0)
                    {
                        if(HomeButton(tag,name,22,s,gold:looked))sim.ScoutLook(side);
                    }
                    else
                    {
                        tag.y-=44*s;
                        PickerText(tag,name,21,s,Sunlight,TextAnchor.MiddleCenter);
                    }
                }
                Mark(0,lesson.Left);Mark(1,lesson.Right);
                var strip=new Rect(safe.center.x-289*s,safe.y+91*s,578*s,78*s);
                BattleHud.Fill(strip,new Color(.016f,.038f,.069f,.94f));
                PickerText(new Rect(strip.x,strip.y,strip.width,38*s),(lesson.Pass+1)+"/3 · "+
                    Label(lesson.Pass==0?"SC_LOOK":lesson.Pass==1?"SC_ENTER":"SC_FIRE"),17,s,Sunlight,TextAnchor.MiddleCenter);
                PickerText(new Rect(strip.x,strip.y+36*s,strip.width,35*s),
                    Label(lesson.Pass==1?(lesson.Covered?"SC_NEAR":"SC_WAIT"):lesson.Pass==2&&
                        !lesson.Reveals?"SC_UNSUPPORTED":"SC_LAYOUT"),15,s,SeaGlass,TextAnchor.MiddleCenter);
                if(HomeButton(PracticeButton,Label("UX_NAV_DRILL_EXIT"),14,s))ClosePractice();
                return;
            }
            var panel=new Rect(safe.center.x-360*s,safe.center.y-114*s,720*s,228*s);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            BattleHud.Fill(panel,new Color(.016f,.038f,.069f,.975f));
            BattleHud.Fill(R(0,0,720,3),lesson.Contact?SeaGlass:Sunlight);
            PickerText(R(15,9,690,39),Label("SC_TITLE")+" · "+(lesson.Pass+1)+"/3",22,s,Sunlight,TextAnchor.MiddleCenter);
            PickerText(R(15,53,690,43),Label("SC_RESULT_"+(int)lesson.Result),18,s,lesson.Contact?SeaGlass:LobbyCream,
                TextAnchor.MiddleCenter);
            PickerText(R(15,98,690,37),Label("SC_CAUTION"),16,s,LobbyCream,TextAnchor.MiddleCenter);
            void Load(int pass)
            {
                practice.ScoutPass=pass;
                practice.ScoutSpot=Random.Range(0,3);
                ReloadPractice(practice);
            }
            if(HomeButton(R(15,150,216,60),Label("UX_NAV_DRILL_EXIT"),17,s)){ClosePractice();return;}
            if(HomeButton(R(241,150,213,60),Label("DRILL_RETRY"),17,s)){Load(lesson.Pass);return;}
            if(lesson.Done&&HomeButton(R(464,150,241,60),Label(lesson.Pass<2?"SC_NEXT":"SC_FINISH"),18,s,gold:true))
            {
                if(lesson.Pass<2)Load(lesson.Pass+1);
                else ClosePractice();
            }
        }

        private void DrawStoryOpening()
        {
            if (Event.current.type != EventType.Repaint ||
                !MatchStory.ShowOpening(storyMatch, sim.TickIndex, MatchMotion.TickRate, sim.Ended)) return;
            var safe = BattleHud.SafeArea;
            float s = Scale;
            float clearance = Mathf.Max(Fight.MapTool(0).Right-safe.x, 280*s)+12*s;
            float w = Mathf.Min(safe.width-2*clearance, 660*s);
            var area = new Rect(safe.center.x-w*.5f, safe.y+114*s, w, 90*s);
            BattleHud.Fill(area,new Color(.01f,.044f,.078f,.88f));
            BattleHud.Fill(new Rect(area.x,area.y,area.width,2*s),Sunlight);
            PickerText(new Rect(area.x+8*s,area.y+6*s,w-16*s,30*s),
                Label("STORY_MATCH_CHAPTER"),20,s,Sunlight,TextAnchor.MiddleCenter);
            LobbyText(new Rect(area.x+10*s,area.y+37*s,w-20*s,48*s),Label("STORY_MATCH_INTRO"),16,s,LobbyCream);
        }
    }
}

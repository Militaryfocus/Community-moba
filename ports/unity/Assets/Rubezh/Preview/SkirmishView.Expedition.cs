using System;
using UnityEngine;
using Rubezh.Simulation;
using Kind = Rubezh.Simulation.OfflineSkirmish.CourseKind;
using Attack = Rubezh.Simulation.OfflineSkirmish.StoneAttack;
using N2 = System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool launchCourse, courseIntro, courseRecorded, leaveCourseScene;
        private Kind courseKind;
        private int courseOpponent=1,courseDifficulty;
        private float courseStarted;
        private Vector3 courseView;
        private Quaternion courseRotation;
        private float courseLens;
        private const float ChapterDuration=7.8f;

        private string CourseId => sim==null?heroKits[selectorSlots[lobbyChoice]].id:sim.Expedition.Hero;
        private string CourseTitle => courseKind==Kind.Chapter?Label("EX_N_"+CourseId):Label("EX_MODE"+(int)courseKind);
        private string CourseTask => courseKind==Kind.Chapter?Label("EX_Q_"+CourseId):Label("EX_RULE"+(int)courseKind);
        private string BestCourseKey => "arena.course.v1."+CourseId+"."+(int)courseKind+"."+courseDifficulty+
            (courseKind==Kind.Duel?"."+heroKits[selectorSlots[courseOpponent]].id:"");
        private static string CourseTime(int ticks)
        {
            int value=ticks/MatchMotion.TickRate;
            return $"{value/60:00}:{value%60:00}.{ticks%MatchMotion.TickRate*10/MatchMotion.TickRate}";
        }
        private string BestCourse()
        {
            int best=PlayerPrefs.GetInt(BestCourseKey,0);
            string info=Label("EX_RECORD")+"   "+(best>0?CourseTime(best):"—");
            if(courseKind==Kind.Fortress)info+="    ·    "+Label("EX_WAVE")+" "+PlayerPrefs.GetInt(BestCourseKey+".wave")+"/20";
            return info;
        }
        private void SaveCourseResult()
        {
            if(!sim.Ended||courseRecorded)return;
            courseRecorded=true;
            var key=BestCourseKey;
            int ticks=(int)sim.TickIndex, best=PlayerPrefs.GetInt(key);
            if(sim.WinningTeam==sim.LocalTeam&&(best==0||ticks<best))PlayerPrefs.SetInt(key,ticks);
            if(courseKind==Kind.Fortress && sim.Expedition.Clear>PlayerPrefs.GetInt(key+".wave"))
                PlayerPrefs.SetInt(key+".wave",sim.Expedition.Clear);
            PlayerPrefs.Save();
        }
        private void DrawCourseMenu(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,946*s,650*s,s,Label("EX_PLAY"))){BackHomePanel();return;}
            Rect A(float x,float y,float w,float h)=>new Rect(safe.center.x+(x-473)*s,safe.center.y+(y-325)*s,w*s,h*s);
            void Text(Rect area,string value,int size,Color ink)=>PickerText(area,value,size,s,ink,TextAnchor.MiddleCenter);
            for(int i=0;i<4;i++)
                if(HomeButton(A(38+219*i,99,212,69),Label("EX_TAB"+i),20,s,gold:(int)courseKind==i))
                    courseKind=(Kind)i;
            Text(A(36,173,874,53),CourseTitle,27,Sunlight);
            Text(A(34,224,878,52),CourseTask,18,LobbyCream);
            void Seat(int x,bool rival)
            {
                int choice=rival?courseOpponent:lobbyChoice;
                int change=0;
                if(HomeButton(A(x,310,64,78),"‹",32,s))change=-1;
                if(HomeButton(A(x+336,310,64,78),"›",32,s))change=1;
                if(change!=0)
                {
                    choice=(choice+selectorSlots.Length+change)%selectorSlots.Length;
                    if(rival)courseOpponent=choice;
                    else {PickLobbyHero(choice);OpenPanel(HomePanel.Expeditions);}
                }
                DrawHeroPortrait(A(x+137,277,125,125),selectorSlots[choice],rival?Red:Sunlight);
                Text(A(x+20,402,360,40),selectorNames[choice],22,LobbyCream);
            }
            Seat(courseKind==Kind.Duel?49:273,false);
            if(courseKind==Kind.Duel)
            {
                Text(A(450,321,46,54),"×",25,Sunlight);
                Seat(498,true);
            }
            for(int i=0;i<3;i++)
                if(HomeButton(A(74+269*i,452,259,59),Label("EX_RANK"+i),19,s,gold:courseDifficulty==i))
                    courseDifficulty=i;
            Text(A(36,526,450,75),BestCourse(),18,SeaGlass);
            if(HomeButton(A(499,529,408,79),Label("EX_ENTER"),23,s,HomeIcon.Swords,true))
            {
                lobbyModes=false;launchCourse=true;storyMatch=false;
                EndLobbyPreview();
                BeginMatch(selectorSlots[lobbyChoice]);
            }
        }

        private void StartCourseScene()
        {
            if(sim.Expedition==null)return;
            PresentColossus();
            courseIntro=courseKind==Kind.Chapter;
            if(!courseIntro)return;
            courseView=battleCamera.transform.position;
            courseRotation=battleCamera.transform.rotation;
            courseLens=battleCamera.orthographicSize;
            courseStarted=Time.unscaledTime;
            ResetCombatTouch();
        }
        private bool UpdateCourseScene()
        {
            if(!courseIntro)return false;
            float age=Time.unscaledTime-courseStarted;
            if(Input.GetKeyDown(KeyCode.Escape)||age>=ChapterDuration)leaveCourseScene=true;
            if(leaveCourseScene)
            {
                if(Input.touchCount!=0 || Input.GetMouseButton(0))return true;
                battleCamera.transform.SetPositionAndRotation(courseView,courseRotation);
                battleCamera.orthographicSize=courseLens;
                timeBank=0;ResetCombatTouch();
                courseIntro=false;
                return true;
            }
            var c=sim.Expedition;
            var own=proxies[c.Me].transform.position;
            int focus=c.AllyActive?c.Ally:c.Rival;
            var other=sim.CanSeeHero(sim.LocalTeam,focus)?proxies[focus].transform.position:own;
            if(showFilms&&ArtMotion)
            {
                float t=age/ChapterDuration;
                var point=Vector3.Lerp(other,own,Mathf.SmoothStep(0,1,(t-.22f)*2.1f))+Vector3.up;
                var look=Quaternion.Euler(24f+10*t,120-32*t,0);
                float settle=Mathf.SmoothStep(0,1,(t-.85f)/.15f);
                battleCamera.transform.SetPositionAndRotation(Vector3.Lerp(point-look*Vector3.forward*6.8f,courseView,settle),
                    Quaternion.Slerp(look,courseRotation,settle));
                battleCamera.orthographicSize=Mathf.Lerp(3.35f,courseLens,settle);
            }
            return true;
        }
        private void DrawCourseScene()
        {
            var a=BattleHud.SafeArea;
            float s=Mathf.Min(Scale,a.width/1000f,a.height/620f);
            float x=a.center.x,y=courseIntro?a.yMax-164*s:a.center.y-149*s;
            var card=new Rect(x-477*s,y,954*s,(courseIntro?153:301)*s);
            BattleHud.Fill(card,new Color(.016f,.065f,.10f,.94f));
            BattleHud.Fill(new Rect(card.x,card.y,card.width,3*s),Sunlight);
            if(courseIntro)
            {
                bool answer=Time.unscaledTime-courseStarted>ChapterDuration*.49f;
                PickerText(new Rect(x-435*s,y+12*s,676*s,52*s),answer?selectorNames[lobbyChoice]:CourseTitle,24,s,Sunlight);
                PickerText(new Rect(x-435*s,y+68*s,870*s,65*s),Label((answer?"EX_B_":"EX_A_")+CourseId),21,s,LobbyCream);
                if(HomeButton(new Rect(x+272*s,y+13*s,180*s,51*s),Label("ACADEMY_SKIP"),17,s))leaveCourseScene=true;
                return;
            }
            var outcome=Label(MatchConclusion.Outcome(sim.WinningTeam,sim.LocalTeam,false));
            void Line(float top,string value,int size,Color ink)=>
                PickerText(new Rect(x-457*s,y+top*s,914*s,50*s),value,size,s,ink,TextAnchor.MiddleCenter);
            Line(14,CourseTitle+"    ·    "+outcome,28,Sunlight);
            Line(71,sim.WinningTeam==sim.LocalTeam&&courseKind==Kind.Chapter?Label("EX_END_"+CourseId):CourseTask,19,LobbyCream);
            Line(132,CourseTime((int)sim.TickIndex)+"    ·    "+BestCourse(),21,SeaGlass);
            if(HomeButton(new Rect(x-157*s,y+201*s,314*s,70*s),Label("HERO_SELECT_BACK"),21,s,gold:true))LeaveArena();
        }
        private void DrawCourseHud(Rect score)
        {
            if(minimap.Expanded)return;
            var c=sim.Expedition;
            var remaining=Math.Max(0,(int)c.Limit-(int)sim.TickIndex);
            string text=courseKind==Kind.Duel?Label("EX_TAB0")+"   ·   "+CourseTime(remaining):
                c.Defence?Label("EX_WAVE")+" "+c.Wave+"/20"+(c.InBreak?"    "+Label("EX_TRADE")+" "+(c.PrepareUntil-sim.TickIndex+MatchMotion.TickRate-1)/MatchMotion.TickRate:""):
                courseKind==Kind.Chapter?CourseTask:Label("EX_TAB2");
            if(c.Giant&&sim.PlayerAt(c.Rival).Alive&&sim.CanSeeHero(sim.LocalTeam,c.Rival))
                text+="   ·   "+Label("EX_PHASE")+" "+c.Phase+"/3    "+Mathf.CeilToInt(sim.PlayerAt(c.Rival).Health);
            var area=new Rect(score.center.x-289*Scale,score.yMax+3*Scale,578*Scale,33*Scale);
            BattleHud.Fill(area,new Color(.016f,.052f,.085f,.81f));
            PickerText(area,text,15,Scale,Sunlight,TextAnchor.MiddleCenter);
        }
        private void DrawStoneWarning()
        {
            var c=sim.Expedition;
            if(!c.Giant||Event.current.type!=EventType.Repaint||!sim.PlayerAt(c.Rival).Alive||
                !sim.CanSeeHero(sim.LocalTeam,c.Rival))return;
            bool hit=c.Warning==Attack.Rest;
            if(hit&&(c.LastImpact==0||sim.TickIndex-c.LastImpact>10))return;
            var kind=hit?c.Impact:c.Warning;
            float radius=OfflineSkirmish.HazardRadius(kind);
            var old=GUI.color;
            var color=hit?new Color(.5f,1f,.88f,.95f):new Color(1f,.32f,.11f,.95f);
            GUI.color=color;
            float lead=hit?1f:(sim.TickIndex-c.WarningAt)/(float)(c.StrikeAt-c.WarningAt);
            if(kind==Attack.Wave||kind==Attack.Cleave)
            {
                var wing=new N2(-c.Heading.Y,c.Heading.X)*radius;
                var end=c.Origin+c.Heading*9;
                for(int sign=-1;sign<=1;sign+=2)DrawAimLine(AimScreen(c.Origin+wing*sign),AimScreen(end+wing*sign));
                void Edge(N2 at)=>DrawAimLine(AimScreen(at+wing),AimScreen(at-wing));
                Edge(c.Origin);Edge(end);Edge(N2.Lerp(c.Origin,end,lead));
            }
            else
            {
                void Ring(N2 pos){SkillRing(pos,radius,color);SkillRing(pos,radius*lead,color);}
                if(kind==Attack.Barrage){for(int i=0;i<c.Marks;i++)Ring(c.Stones[i]);}
                else Ring(c.Origin);
            }
            GUI.color=old;
        }
    }
}

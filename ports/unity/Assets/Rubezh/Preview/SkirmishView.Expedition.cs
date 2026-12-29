using System;
using UnityEngine;
using Rubezh.Simulation;
using Kind = Rubezh.Simulation.OfflineSkirmish.CourseKind;
using Attack = Rubezh.Simulation.OfflineSkirmish.StoneAttack;
using End = Rubezh.Simulation.OfflineSkirmish.CourseEnd;
using Course = Rubezh.Simulation.OfflineSkirmish.Course;
using N2 = System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool launchCourse, courseIntro, courseRecorded, leaveCourseScene;
        private bool guardSelection;
        private bool GuardChapter=>courseKind==Kind.Chapter&&CourseId=="granit";
        private Kind courseKind;
        private int courseOpponent=1,courseDifficulty;
        private float courseStarted;
        private Vector3 courseView;
        private Quaternion courseRotation;
        private float courseLens;
        private const float ChapterDuration=7.8f;
        private bool waitCourseRelease,mirrorDuel,duelSeries,hideForecast;
        private int seriesPoints;
        private const string SeriesKey="arena.duel.series.v1.";
        private OfflineSkirmish.CourseRules menuRules;
        private static (string hero,string rival,int difficulty,bool select,bool series,bool mirror,int points,bool hide)? pendingDuel;
        private bool LongChallenge=>courseKind==Kind.Colossus&&courseDifficulty==2&&menuRules?.giant_long_warning==true;

        private bool ResumeDuel()
        {
            if(!pendingDuel.HasValue)return false;
            var next=pendingDuel.Value;pendingDuel=null;
            int Seat(string key)=>Array.FindIndex(selectorSlots,slot=>heroKits[slot].id==key);
            int own=Seat(next.hero),other=Seat(next.rival);
            if(own<0||other<0)return false;
            courseKind=Kind.Duel;courseOpponent=other;courseDifficulty=next.difficulty;
            hideForecast=next.hide;
            if(next.select)
            {
                PickLobbyHero(own);OpenPanel(HomePanel.Expeditions);
                return true;
            }
            lobbyChoice=own;
            duelSeries=next.series;mirrorDuel=next.mirror;seriesPoints=next.points;
            waitCourseRelease=true;
            EnterCourse();
            return true;
        }
        private void EnterCourse()
        {
            lobbyModes=false;launchCourse=true;storyMatch=false;
            EndLobbyPreview();BeginMatch(selectorSlots[lobbyChoice]);
        }
        private void QueueDuel(bool select)
        {
            if(flowLeaving||pendingDuel.HasValue||!sim.Ended)return;
            SaveCourseResult();
            bool second=duelSeries&&!mirrorDuel&&!select;
            pendingDuel=(CourseId,heroKits[selectorSlots[courseOpponent]].id,courseDifficulty,select,second,second,
                second?seriesPoints:0,hideForecast);
            ResetCombatTouch();LeaveArena();
        }

        private string CourseId => sim==null?heroKits[selectorSlots[lobbyChoice]].id:sim.Expedition.Hero;
        private string CourseTitle => courseKind==Kind.Chapter?Label("EX_N_"+CourseId):Label("EX_MODE"+(int)courseKind);
        private string CourseTask => courseKind==Kind.Chapter?Label("EX3_Q_"+CourseId):Label("EX_RULE"+(int)courseKind);
        private string BestCourseKey => (courseKind==Kind.Chapter?"arena.course.v2.":LongChallenge?"arena.course.long.":"arena.course.v1.")+CourseId+"."+(int)courseKind+"."+courseDifficulty+
            (courseKind==Kind.Duel?"."+heroKits[selectorSlots[courseOpponent]].id:
                GuardChapter&&guardSelection?".guard":"");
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
            if(GuardChapter&&guardSelection&&PlayerPrefs.GetInt(BestCourseKey+".star")==1)info+="    ★";
            return info;
        }
        private void SaveCourseResult()
        {
            if(!sim.Ended||courseRecorded)return;
            courseRecorded=true;
            if(duelSeries)
            {
                seriesPoints+=OfflineSkirmish.SeriesPoints(sim.WinningTeam,sim.LocalTeam);
                PlayerPrefs.SetInt(SeriesKey+"pending",mirrorDuel?0:1);
                if(mirrorDuel&&PlayerPrefs.GetInt(SeriesKey+"sample")!=0)
                    PlayerPrefs.SetInt(SeriesKey+"completed",PlayerPrefs.GetInt(SeriesKey+"completed")+1);
                PlayerPrefs.Save();
                return;
            }
            var key=BestCourseKey;
            int ticks=(int)sim.TickIndex, best=PlayerPrefs.GetInt(key);
            if(sim.Expedition.FasterWin(sim.LocalTeam,best,ticks))PlayerPrefs.SetInt(key,ticks);
            if(sim.Expedition.GuardAwarded(sim.LocalTeam))PlayerPrefs.SetInt(key+".star",1);
            if(courseKind==Kind.Fortress && sim.Expedition.Clear>PlayerPrefs.GetInt(key+".wave"))
                PlayerPrefs.SetInt(key+".wave",sim.Expedition.Clear);
            PlayerPrefs.Save();
        }
        private void DrawCourseMenu(Rect safe,float s)
        {
            if(CloseHomeWindow(safe,946*s,650*s,s,Label("EX_PLAY"))){BackHomePanel();return;}
            menuRules??=JsonUtility.FromJson<Map>(mapJson.text).chronicles;
            Rect A(float x,float y,float w,float h)=>new Rect(safe.center.x+(x-473)*s,safe.center.y+(y-325)*s,w*s,h*s);
            void Text(Rect area,string value,int size,Color ink)=>PickerText(area,value,size,s,ink,TextAnchor.MiddleCenter);
            for(int i=0;i<4;i++)
                if(HomeButton(A(38+219*i,99,212,69),Label("EX_TAB"+i),20,s,gold:(int)courseKind==i))
                {
                    courseKind=(Kind)i;
                    if(courseKind!=Kind.Duel)duelSeries=false;
                    if(courseKind!=Kind.Chapter)guardSelection=false;
                }
            Text(A(36,173,874,53),CourseTitle,27,Sunlight);
            Text(A(34,224,878,52),GuardChapter&&guardSelection?Label("GRACH_RULE"):CourseTask,18,LobbyCream);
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
                    else {guardSelection=false;PickLobbyHero(choice);OpenPanel(HomePanel.Expeditions);}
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
            bool experiment=courseKind==Kind.Duel&&menuRules.duel_series;
            if(experiment)
            {
                if(HomeButton(A(55,527,430,45),Label("EX3_SERIES")+(duelSeries?" ✓":""),18,s,gold:duelSeries))
                    duelSeries=!duelSeries;
                int starts=PlayerPrefs.GetInt(SeriesKey+"starts");
                string state=PlayerPrefs.GetInt(SeriesKey+"pending")==1?Label("EX3_ABORT"):Label("EX3_COMPLETE");
                Text(A(36,576,450,38),state+"   "+PlayerPrefs.GetInt(SeriesKey+"completed")+"/"+starts,16,SeaGlass);
            }
            else if(GuardChapter)
            {
                if(HomeButton(A(55,521,430,50),Label("GRACH_MODE")+(guardSelection?" ✓":""),18,s,gold:guardSelection))
                    guardSelection=!guardSelection;
                Text(A(36,575,450,39),BestCourse(),17,SeaGlass);
            }
            else Text(A(36,526,450,75),BestCourse()+(LongChallenge?"  ·  "+menuRules.giant_test_windup+" "+Label("EX3_TICKS"):""),18,SeaGlass);
            if(HomeButton(A(499,529,408,79),Label("EX_ENTER"),23,s,HomeIcon.Swords,true))
            {
                duelSeries&=experiment;
                if(duelSeries)
                {
                    int count=PlayerPrefs.GetInt(SeriesKey+"starts");
                    PlayerPrefs.SetInt(SeriesKey+"sample",count<50?1:0);
                    PlayerPrefs.SetInt(SeriesKey+"starts",Math.Min(50,count+1));
                    PlayerPrefs.SetInt(SeriesKey+"pending",0);PlayerPrefs.Save();
                }
                EnterCourse();
            }
        }

        private void StartCourseScene()
        {
            if(sim.Expedition==null)return;
            if(GuardChapter&&guardSelection&&!sim.EnableGuardAssessment())
            {
                guardSelection=false;
                Debug.LogWarning("Guard assessment unavailable for this chapter start");
            }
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
            if(waitCourseRelease)
            {
                timeBank=0;ResetCombatTouch();
                if(Input.touchCount==0&&!Input.GetMouseButton(0)&&!Input.GetKey(KeyCode.Space))waitCourseRelease=false;
                return true;
            }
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
            if(flowLeaving)return;
            SaveCourseResult();
            var c=sim.Expedition;
            var outcome=Label(MatchConclusion.Outcome(sim.WinningTeam,sim.LocalTeam,false));
            void Line(float top,string value,int size,Color ink)=>
                PickerText(new Rect(x-457*s,y+top*s,914*s,43*s),value,size,s,ink,TextAnchor.MiddleCenter);
            Line(12,CourseTitle+"    ·    "+outcome,27,Sunlight);
            string reason=Label("EX3_END_"+c.Reason),detail="";
            if(courseKind==Kind.Duel)
            {
                if(c.Reason==End.Tower)reason+="    ·    "+DuelLead(c);
                else if(c.Reason!=End.Draw)reason=DuelLead(c);
                if(duelSeries)
                {
                    int theirs=(mirrorDuel?4:2)-seriesPoints;
                    detail=Label("EX3_SERIES")+"   "+seriesPoints+" – "+theirs;
                    if(mirrorDuel)
                    {
                        int? team=seriesPoints==theirs?(int?)null:seriesPoints>theirs?sim.LocalTeam:1-sim.LocalTeam;
                        detail+="    ·    "+Label(MatchConclusion.Outcome(team,sim.LocalTeam,false));
                    }
                }
            }
            else if(c.Defence)
            {
                reason+="    ·    "+Label("EX3_CLEARED")+" "+c.Clear+"/20";
                if(c.Reason==End.Time)reason+="   ·   "+Label("EX3_LEFT")+" "+c.Required;
                if(c.LastSource>=0)
                    reason+="   ·   "+Label("EX3_LAST")+" "+Label("EX3_UNIT"+c.LastSource)+" −"+c.LastDamage.ToString("0.#");
                for(int i=0;i<c.CoreLoss.Length;i++)
                    if(c.CoreLoss[i]>0)detail+=Label("EX3_UNIT"+i)+" −"+c.CoreLoss[i].ToString("0.#")+"   ";
                if(c.Recovered>0)detail+=Label("EX3_REPAIR")+" +"+c.Recovered.ToString("0.#");
            }
            else if(courseKind==Kind.Colossus)
            {
                if(c.Impact!=Attack.Rest)reason+="    ·    "+Label("EX3_ATTACK"+(int)c.Impact);
                detail=Label("EX3_DODGE")+"  "+string.Join(" / ",c.Dodged)+"    ·    "+
                    Label("EX3_HITS")+" "+c.HitsTaken+"    ·    "+Label("EX3_BLOCK")+" "+c.Blocked.ToString("0.#")+
                    "    ·    "+Label("EX3_SAFE")+" "+c.SafeStarts;
            }
            else
            {
                if(c.Reason==End.Chapter)reason=Label("EX_END_"+CourseId);
                if(c.Reason==End.Ally&&c.Goal)reason+="   ·   "+Label("EX3_LEFT")+" "+CourseTime((int)c.HoldLeft(sim.TickIndex));
                detail=c.Guard!=null?GuardFeedback(c):c.Hint.Length==0?CourseTask:Label(c.Hint);
            }
            Line(55,reason,20,LobbyCream);
            Line(99,detail,18,LobbyCream);
            Line(146,CourseTime((int)sim.TickIndex)+(duelSeries?"":"    ·    "+BestCourse()),20,SeaGlass);
            if(courseKind==Kind.Duel)
            {
                Rect Button(int i)=>new Rect(x+(-453+306*i)*s,y+201*s,294*s,70*s);
                if(HomeButton(Button(0),Label("HERO_SELECT_BACK"),19,s)){LeaveArena();return;}
                if(HomeButton(Button(1),Label("EX3_CHOOSE"),19,s)){QueueDuel(true);return;}
                if(HomeButton(Button(2),Label(duelSeries&&!mirrorDuel?"EX3_MIRROR":"EX3_REMATCH"),20,s,gold:true))
                    QueueDuel(false);
            }
            else if(HomeButton(new Rect(x-157*s,y+201*s,314*s,70*s),Label("HERO_SELECT_BACK"),21,s,gold:true))LeaveArena();
        }

        private string DuelLead(Course c)
        {
            var lead=sim.DuelForecast(c);
            if(lead.leader==0)return Label("EX3_TIED");
            string gap=lead.gap<1?Label("EX3_LESS"):Mathf.FloorToInt(lead.gap).ToString();
            return Label(lead.leader>0?"EX3_YOU":"EX3_RIVAL")+(lead.why==End.Tower?"":"  +"+gap+"   "+Label("EX3_END_"+lead.why));
        }

        private string FortressStatus(Course c)
        {
            int wave=c.InBreak?c.Wave+1:c.Wave;
            string text=Label("EX_WAVE")+" "+wave+"/20";
            if(c.InBreak)
            {
                text+="  ·  "+Course.Fighters(wave)+" × "+Label("EX3_UNITS");
                if(wave%4==0)text+="  ("+Label("EX3_UNIT3")+")";
                if(wave%5==0)text+="  +  "+Label(wave==20?"EX_TAB2":"EX3_UNIT4");
                text+="  ·  "+Label("EX_TRADE")+" "+CourseTime((int)(c.PrepareUntil-sim.TickIndex));
            }
            else text+="  ·  "+Label("EX3_LEFT")+" "+c.Required;
            var me=sim.PlayerAt(c.Me);
            if(!me.Alive&&me.RespawnAt>sim.TickIndex)
                text+="  ·  "+Label("EX3_REVIVE")+" "+CourseTime((int)(me.RespawnAt-sim.TickIndex));
            return text;
        }

        private string GuardFeedback(Course c)
        {
            var grade=c.Guard;
            if(grade.Result==OfflineSkirmish.GuardResult.Hooked)
            {
                int ticks=(int)OfflineSkirmish.GuardAssessment.Window-(int)(sim.TickIndex-grade.HookAt);
                return Label("GRACH_WARD")+(sim.TeamGuardActive(c.Me)?" ✓":" –")+"    ·    "+
                    Label("GRACH_HOOKED")+"   "+Math.Max(0,ticks)+" "+Label("EX3_TICKS");
            }
            if(grade.Result==OfflineSkirmish.GuardResult.Passed)
                return c.Finished&&!c.GuardAwarded(sim.LocalTeam)?Label("GRACH_FALLEN"):"★  "+Label("GRACH_PASSED");
            return Label("GRACH_"+grade.Result.ToString().ToUpperInvariant());
        }

        private string ChapterStatus(Course c)
        {
            if(c.Goal)
            {
                if(c.Hero=="mgla")return Label("EX3_BACK");
                return Label(c.AllyActive?"EX3_GUARD":"EX3_HOLD")+"  "+CourseTime((int)c.HoldLeft(sim.TickIndex));
            }
            string text=CourseTask;
            if(c.Hero=="tikhon")
            {
                int slot=c.StepCount==0?0:c.Steps[0].Slot;
                text=(slot==1?"✓ ":"○ ")+Label("EX3_HEAL")+"   "+(slot==2?"✓ ":"○ ")+Label("EX3_ABSORB");
            }
            else if(c.Hero=="asteria"||c.Hero=="veya"&&c.PendingCast!=0)
                text+="    "+(c.Victims==0?"○ ○   0/2":"● ○   1/2");
            else if(c.StepCount>0)
                text=c.Hero=="klin"&&c.StepCount==1?
                    Label("EX3_NEXT")+" "+(3-c.Steps[0].Slot):Label("EX3_NEXT_"+c.Hero);
            return c.Hint.Length>0?Label(c.Hint)+"  ·  "+text:text;
        }

        private void DrawChapterMarks(Course c)
        {
            if(Event.current.type!=EventType.Repaint)return;
            if(c.Guard is {Result:OfflineSkirmish.GuardResult.Hooked} guard&&
                sim.CanSeeHero(sim.LocalTeam,guard.Target)&&sim.PlayerAt(guard.Target).Alive)
            {
                var target=sim.PlayerAt(guard.Target).Hero;
                SkillRing(target.Position,target.Spec.BodyRadius+.2f,Sunlight);
            }
            if(c.Hero=="mgla")
            {
                var old=GUI.color;
                GUI.color=c.Goal?SeaGlass:Sunlight;
                var mid=OfflineSkirmish.CourseAxis*(sim.LocalTeam==0?1:-1)*c.Rules.retreat_line;
                var wing=OfflineSkirmish.CourseCross*5.8f;
                DrawAimLine(AimScreen(mid-wing),AimScreen(mid+wing));
                GUI.color=old;
            }
            if(c.AllyActive&&c.Goal)
            {
                var point=AimScreen(sim.PlayerAt(c.Ally).Hero.Position);
                var bar=new Rect(point.x-55*Scale,point.y-103*Scale,110*Scale,7*Scale);
                BattleHud.Fill(bar,Color.black);
                bar.width*=c.HoldLeft(sim.TickIndex)/(float)c.Hold;
                BattleHud.Fill(bar,SeaGlass);
            }
            if(c.Hero=="omela"&&!c.Goal&&c.StepCount==1&&sim.CanSeeHero(sim.LocalTeam,c.Rival))
            {
                var point=AimScreen(sim.PlayerAt(c.Rival).Hero.Position);
                BattleHud.Text(new Rect(point.x-42*Scale,point.y+6*Scale,84*Scale,32*Scale),
                    CourseTime((int)sim.ChapterRootLeft(c)),Mathf.RoundToInt(16*Scale),SeaGlass);
            }
        }

        private void DrawCourseHud(Rect score)
        {
            if(minimap.Expanded)return;
            var c=sim.Expedition;
            var remaining=Math.Max(0,(int)c.Limit-(int)sim.TickIndex);
            string text=courseKind==Kind.Duel?Label("EX_TAB0")+"   ·   "+CourseTime(remaining):
                c.Defence?FortressStatus(c):
                courseKind==Kind.Chapter?ChapterStatus(c):Label("EX_TAB2");
            if(c.Giant&&sim.PlayerAt(c.Rival).Alive&&sim.CanSeeHero(sim.LocalTeam,c.Rival))
                text+="   ·   "+Label("EX_PHASE")+" "+c.Phase+"/3    "+Mathf.CeilToInt(sim.PlayerAt(c.Rival).Health)+
                    "   ·   "+c.AnnouncedWindup+" "+Label("EX3_TICKS");
            var area=new Rect(score.center.x-289*Scale,score.yMax+3*Scale,578*Scale,33*Scale);
            void Strip(string label,Color ink)
            {
                BattleHud.Fill(area,new Color(.016f,.052f,.085f,.86f));
                PickerText(area,label,16,Scale,ink,TextAnchor.MiddleCenter);
            }
            Strip(text,Sunlight);
            if(c.Guard!=null)
            {
                area.y+=area.height;
                Strip(GuardFeedback(c),c.Guard.Result==OfflineSkirmish.GuardResult.Passed?Sunlight:SeaGlass);
            }
            if(c.Mode==Kind.Chapter&&c.Hero=="iskra"&&Event.current.type==EventType.Repaint)
            {
                for(int bell=0;bell<2;bell++)
                {
                    float x=area.center.x+(bell*35-17)*Scale,y=area.yMax+3*Scale;
                    var tint=c.StepCount>bell?Sunlight:LobbyQuiet;
                    void Band(float top,float width,float height)=>BattleHud.Fill(
                        new Rect(x-width*.5f*Scale,y+top*Scale,width*Scale,height*Scale),tint);
                    Band(0,4,4);Band(4,12,4);Band(8,16,8);Band(16,22,3);Band(20,5,3);
                }
            }
            if(courseKind==Kind.Duel&&remaining<=c.Rules.duel_forecast_ticks)
            {
                area.y+=area.height;
                if(HomeHit(area))hideForecast=!hideForecast;
                Strip(hideForecast?"＋":DuelLead(c)+"    ×",SeaGlass);
            }
            if(courseKind==Kind.Chapter)DrawChapterMarks(c);
        }
        private void DrawStoneWarning()
        {
            var c=sim.Expedition;
            if(Event.current.type!=EventType.Repaint)return;
            var kind=c.ObservedContour(sim.TickIndex);
            if(kind==Attack.Rest)return;
            bool hit=c.Warning==Attack.Rest;
            float radius=c.Rules.giant_radius[(int)kind];
            var old=GUI.color;
            var color=hit?new Color(.5f,1f,.88f,.95f):new Color(1f,.32f,.11f,.95f);
            GUI.color=color;
            float lead=hit?1f:c.WindupFraction(sim.TickIndex);
            if(kind==Attack.Wave||kind==Attack.Cleave)
            {
                var wing=new N2(-c.Heading.Y,c.Heading.X)*radius;
                var end=c.Origin+c.Heading*c.Rules.giant_reach;
                for(int sign=-1;sign<=1;sign+=2)DrawAimLine(AimScreen(c.Origin+wing*sign),AimScreen(end+wing*sign));
                void Edge(N2 at)=>DrawAimLine(AimScreen(at+wing),AimScreen(at-wing));
                Edge(c.Origin);Edge(end);Edge(N2.Lerp(c.Origin,end,lead));
            }
            else
            {
                void Ring(N2 pos){SkillRing(pos,radius,color);SkillRing(pos,radius*lead,color);}
                if(kind==Attack.Barrage){for(int i=0;i<c.Marks;i++)Ring(c.Stones[i]);}
                else Ring(c.Origin);
                if(kind==Attack.Quake)
                {
                    for(int i=0;i<12;i++)
                    {
                        float angle=i*Mathf.PI/6;
                        var n=new N2(Mathf.Cos(angle),Mathf.Sin(angle));
                        float length=ArtMotion?.18f+.36f*lead:.36f;
                        DrawAimLine(AimScreen(c.Origin+n*radius),AimScreen(c.Origin+n*(radius+length)));
                    }
                }
            }
            GUI.color=old;
        }

        #region River watch
        private bool? watchPermission;
        private bool WatchAllowed=>(watchPermission??=JsonUtility.FromJson<Map>(mapJson.text).river_watch?.enabled==true);
        private const int WatchIdle=-3,WatchMouse=-2;
        private int watchPointer=WatchIdle;
        private bool watchMapError;
        private uint watchRevealConfirm;
        private Rect WatchButton
        {
            get
            {
                var safe=BattleHud.SafeArea;
                return new Rect(safe.center.x-128*Scale,safe.yMax-205*Scale,256*Scale,68*Scale);
            }
        }
        private void ReleaseWatch()
        {
            if(watchPointer!=WatchIdle&&sim?.Watch!=null&&!ReadOnlyView)
                sim.ApplyWatchInput(playerIndex,-1,false);
            watchPointer=WatchIdle;
        }
        private void ReadWatchInput(bool playing)
        {
            if(!playing||minimap.Expanded){ReleaseWatch();return;}
            var rect=WatchButton;
            int post=sim.NearbyPost(playerIndex);
            if(post<0){ReleaseWatch();return;}
            bool pressed=false;
            void Touch(int key,Vector2 screen,bool down,bool held)
            {
                if(!rect.Contains(screen))return;
                if(down&&watchPointer==WatchIdle)
                {
                    watchPointer=key;
                    bool hidden=sim.Veil(playerIndex)>0;
                    if(hidden&&watchRevealConfirm<=sim.TickIndex)
                        watchRevealConfirm=sim.TickIndex+MatchMotion.TickRate*3;
                    else
                    {
                        sim.ApplyWatchInput(playerIndex,post,hidden);
                        watchRevealConfirm=0;
                    }
                }
                if(watchPointer==key&&held)pressed=true;
            }
            if(Input.touchCount==0&&!Application.isMobilePlatform)
                Touch(WatchMouse,new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y),
                    Input.GetMouseButtonDown(0),Input.GetMouseButton(0));
            for(int i=0;i<Input.touchCount;i++)
            {
                var touch=Input.GetTouch(i);
                Touch(touch.fingerId,new Vector2(touch.position.x,Screen.height-touch.position.y),
                    touch.phase==TouchPhase.Began,touch.phase!=TouchPhase.Ended&&touch.phase!=TouchPhase.Canceled);
            }
            if(!pressed)ReleaseWatch();
        }
        private void DrawRiverWatch(Rect score)
        {
            if(Event.current.type!=EventType.Repaint||minimap.Expanded)return;
            var textArea=new Rect(score.center.x-260*Scale,score.yMax+52*Scale,520*Scale,31*Scale);
            if(watchMapError)
            {
                PickerText(textArea,Label("RIV_INVALID"),17,Scale,Sunlight,TextAnchor.MiddleCenter);
                return;
            }
            var w=sim.Watch;
            uint now=sim.TickIndex;
            bool open=w.Open(now);
            if(!open&&!w.Live(0,now)&&!w.Live(1,now))return;
            for(int j=0;j<2;j++)
            {
                bool active=w.Live(j,now);
                if(!active&&!open)continue;
                uint remaining=active?w.Until[j]-now:w.Cycle(now)+w.Window-now;
                Color ink=active?(w.Owner[j]==0?BattleHud.Cyan:Red):Sunlight;
                string tag="◇ "+(j+1)+"  "+Label(active?"RIV_WATCH":"RIV_POST")+"  "+CourseTime((int)remaining);
                var strip=new Rect(textArea.x+j*262*Scale,textArea.y,258*Scale,textArea.height);
                BattleHud.Fill(strip,new Color(.015f,.058f,.086f,.86f));
                PickerText(strip,tag,16,Scale,ink,TextAnchor.MiddleCenter);
                var site=w.Sites[j];
                var point=AimScreen(site);
                if(!BattleHud.SafeArea.Contains(point))continue;
                var old=GUI.color;
                SkillRing(site,w.Rules.radius,ink);
                if(active)SkillRing(site,w.Rules.sight,new Color(ink.r,ink.g,ink.b,.42f));
                GUI.color=old;
                BattleHud.Text(new Rect(point.x-26*Scale,point.y-17*Scale,52*Scale,34*Scale),"◇ "+(j+1),Mathf.RoundToInt(19*Scale),ink);
            }
            if(ReadOnlyView)return;
            int post=sim.NearbyPost(playerIndex);
            if(post<0)return;
            var rect=WatchButton;
            bool holding=w.Holding(playerIndex);
            string key=w.Live(post,now)?"RIV_REMOVE":"RIV_CLAIM";
            if(sim.Veil(playerIndex)>0)key=watchRevealConfirm>now?"RIV_CONFIRM":"RIV_REVEAL";
            if(holding)key=w.Head[post*2+1-sim.LocalTeam]>=0?"RIV_CONTEST":"RIV_CANCEL";
            BattleHud.Fill(rect,new Color(.015f,.085f,.12f,.96f));
            var bar=new Rect(rect.x,rect.yMax-7*Scale,rect.width,7*Scale);
            if(holding)
            {
                var channel=w.Active[playerIndex];
                bar.width*=channel.Progress/(float)(channel.Removing?w.Rules.remove_ticks:w.Rules.claim_ticks);
            }
            BattleHud.Fill(bar,holding?SeaGlass:Sunlight);
            PickerText(rect,Label(key),17,Scale,LobbyCream,TextAnchor.MiddleCenter);
        }
        #endregion
    }
}

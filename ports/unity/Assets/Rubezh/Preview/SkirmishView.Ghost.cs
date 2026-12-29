using System;
using System.IO;
using Rubezh.Simulation;
using UnityEngine;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private const string ShadowKey="arena.practice.shadow";
        private int shadowCourse;
        private ShadowTrail priorRun,currentRun;
        private string shadowFile;
        private GameObject shadowActor;
        private Animation shadowAnim;
        private int shadowActionAt,shadowAction;
        private bool shadowRecord,shadowFailure,raceFinished;
        private OfflineSkirmish honorsMatch;

        private void ReleaseEpochProgress()
        {
            if(shadowActor!=null){shadowActor.SetActive(false);Destroy(shadowActor);}
            currentRun=priorRun=null;
            CloseHonorsCourt(false);
        }

        private bool DrawShadowCatalog(Rect panel,int slot)
        {
            float s=Scale;
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            bool enabled=PlayerPrefs.GetInt(ShadowKey,1)!=0;
            PickerText(R(40,171,613,57),MasterText("GHOST"),25,s,Sunlight);
            if(HomeButton(R(655,173,308,54),MasterText(enabled?"GHOST_ON":"GHOST_OFF"),20,s,gold:enabled))
            {PlayerPrefs.SetInt(ShadowKey,enabled?0:1);PlayerPrefs.Save();return false;}
            for(int i=0;i<5;i++)
            {
                if(PickerTab(R(34+(i%3)*313,244+(i/3)*68,304,60),MasterText("TRACK"+i),s,shadowCourse==i))
                    shadowCourse=i;
            }
            ResultLine(panel,390,56,MasterText("PATH"+shadowCourse),22,Sunlight);
            ResultLine(panel,449,48,MasterText("SAME"),19,SeaGlass);
            ResultLine(panel,497,45,MasterText("GHOST_NOTE"),18,LobbyCream);
            if(HomeButton(R(150,560,700,76),Label("UX_NAV_START"),24,s,HomeIcon.Practice,true))
            {
                if(shadowCourse==4){journalPage=0;return false;}
                StartPractice(new PracticeOptions{Slot=slot,Level=8,Mode=OfflineSkirmish.Exercise.Dummy,
                    Started=true,Personal=false,Course=shadowCourse});
                journalHero=-1;
                return true;
            }
            return false;
        }

        private int ShadowSteps=>sim.Training.Racer!=null?3:sim.Training.Lesson.Steps.Length;
        private void StartShadow()
        {
            if(practice.Demo||practice.Day!=0||practice.Personal||practice.Purchases.Count!=0||
               practice.Level!=8||sim.Training?.Lesson==null)return;
            string hero=heroKits[practice.Slot].id;
            string key=hero+"-"+practice.Course+"-"+practice.Trial+"-"+practice.Tier;
            // Keep each hero, skill order, map version, loadout and difficulty separate.
            string context="course-v1:6731:8:empty:"+sim.LocalTeam+":"+key+":"+BuildReplayFingerprint();
            currentRun=new ShadowTrail(context);
            shadowFile=Path.Combine(Application.persistentDataPath,"shadow-"+key+".bin");
            foreach(string path in new[]{shadowFile,shadowFile+".bak"})
            {
                try
                {
                    if(!File.Exists(path)||new FileInfo(path).Length>ShadowTrail.MaxBytes)continue;
                    priorRun=ShadowTrail.Decode(File.ReadAllBytes(path),context,ShadowSteps);
                    if(priorRun!=null)break;
                }
                catch(Exception e)when(e is IOException or UnauthorizedAccessException){shadowFailure=true;}
            }
            if(priorRun==null||PlayerPrefs.GetInt(ShadowKey,1)==0||brushVeilMaterial==null)return;
            shadowActor=Instantiate(avatars[practice.Slot],transform);
            shadowActor.name="Personal time trial";
            shadowActor.SetActive(false);
            shadowActor.transform.localScale*=MatchArtScale(hero);
            foreach(var collider in shadowActor.GetComponentsInChildren<Collider>(true))collider.enabled=false;
            foreach(var renderer in shadowActor.GetComponentsInChildren<Renderer>(true))
            {
                var slots=renderer.sharedMaterials;
                for(int i=0;i<slots.Length;i++)slots[i]=brushVeilMaterial;
                renderer.sharedMaterials=slots;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows=false;
            }
            shadowAnim=shadowActor.GetComponentInChildren<Animation>(true);
            if(shadowAnim!=null){shadowAnim.Stop();ConfigureChannelAnimation(shadowAnim,heroKits[practice.Slot]);}
        }

        private void SaveShadow()
        {
            if(currentRun==null||!currentRun.FasterThan(priorRun,ShadowSteps))return;
            try
            {
                string tmp=shadowFile+".tmp",bak=shadowFile+".bak";
                File.WriteAllBytes(tmp,currentRun.Encode());
                if(File.Exists(shadowFile))
                {
                    if(File.Exists(bak))File.Delete(bak);
                    File.Move(shadowFile,bak);
                }
                File.Move(tmp,shadowFile);
                shadowRecord=true;
            }
            catch(Exception e)when(e is IOException or UnauthorizedAccessException)
            {shadowFailure=true;}
        }

        // Called once after each simulated tick. Sample before presenting an end
        // panel so a slow frame with several ticks cannot shift the record.
        private void TrackEpochProgress()
        {
            if(sim==null||sim.Expedition!=null||secondChanceActive||ReadOnlyView||qaStressScene||storyMatch)return;
            if(practice==null)
            {
                if(honorsMatch!=sim){honorsMatch=sim;sim.BeginHonors();}
                sim.ObserveHonors();
                return;
            }
            if(currentRun==null||sim.Training is not {} d||d.Lesson is not {} lesson)return;
            uint finish=d.Racer?.Finished??lesson.Finished;
            if((finish!=0&&sim.TickIndex>finish)||d.Racer?.Failed==true||lesson.Failed)return;
            int tick=(int)sim.TickIndex;
            var frame=sim.PlayerAt(d.Me);
            var p=frame.Hero.Position;
            int action=frame.LastShot==sim.TickIndex?2:0;
            for(int i=1;i<=3;i++)if(sim.HeroSkillCue(d.Me,i)==sim.TickIndex)action=i+2;
            if(action==0&&currentRun.Ticks>0)
            {
                var old=currentRun.At(tick-1);
                if(Mathf.Abs(p.X-old.East)+Mathf.Abs(p.Y-old.North)>.019f)action=1;
            }
            float yaw=Mathf.DeltaAngle(0f,90f-frame.Hero.Facing*Mathf.Rad2Deg);
            if(!currentRun.Push(tick,p.X,p.Y,yaw,action,d.Racer?.Progress??lesson.Progress))
            {currentRun=null;shadowFailure=true;return;}
            if(finish>0)SaveShadow();
        }

        private void PresentPersonalGhost()
        {
            if(shadowActor==null||priorRun==null||sim==null||sim.Expedition!=null||practice==null)return;
            int tick=(int)sim.TickIndex;
            bool show=tick>0&&tick<=priorRun.Ticks&&!practicePanel;
            if(shadowActor.activeSelf!=show)shadowActor.SetActive(show);
            if(!show)return;
            var point=priorRun.At(tick);
            var prev=priorRun.At(tick-1);
            float alpha=Mathf.Clamp01((float)timeBank*MatchMotion.TickRate);
            shadowActor.transform.SetPositionAndRotation(new Vector3(Mathf.Lerp(prev.East,point.East,alpha),.04f,
                Mathf.Lerp(prev.North,point.North,alpha)),Quaternion.Euler(0,Mathf.LerpAngle(prev.Yaw,point.Yaw,alpha),0));
            if(shadowAnim==null)return;
            // Scan over skipped ticks so short casts survive a slow frame.
            for(int i=Math.Max(shadowActionAt+1,tick-12);i<=tick;i++)
            {
                int action=priorRun.At(i).Action;
                if(action>1){shadowAction=action;shadowActionAt=i;}
            }
            var clips=actorSkillClips[playerIndex];
            string clip=tick-shadowActionAt<12&&shadowAction>1?
                shadowAction==2?"attack":clips[shadowAction-3]:point.Action==1?"run":"idle";
            if(string.IsNullOrEmpty(clip)||shadowAnim.GetClip(clip)==null||shadowAnim.IsPlaying(clip))return;
            shadowAnim[clip].wrapMode=clip=="run"||clip=="idle"?WrapMode.Loop:WrapMode.Once;
            shadowAnim.CrossFade(clip,.05f);
        }

        private string SplitLabel(int completed)
        {
            if(shadowFailure)return MasterText("GHOST_ERROR");
            if(shadowRecord)return MasterText("RECORD")+"  "+TrialTime(currentRun.Ticks);
            if(priorRun==null)return MasterText("GHOST_FIRST");
            string label=MasterText("BEST")+" "+TrialTime(priorRun.Ticks);
            if(completed<=0||currentRun==null||completed>currentRun.Steps)return label;
            int delta=currentRun.Split(completed-1)-priorRun.Split(completed-1);
            return label+"   ·   "+(delta/(float)MatchMotion.TickRate).ToString("+0.00;-0.00;0.00")+" s";
        }

        private bool PauseCourse(OfflineSkirmish.Race race)
        {
            if(!raceFinished&&(race.Failed||race.Finished!=0||sim.TickIndex>=race.Limit||sim.Ended))
            {raceFinished=true;OpenPracticePanel(true);}
            if(Input.GetKeyDown(KeyCode.Escape))
            {if(raceFinished)ClosePractice();else OpenPracticePanel(!practicePanel);return true;}
            return raceFinished||practicePanel;
        }

        private void DrawCourse(OfflineSkirmish.Race race)
        {
            float s=Scale;
            string title=MasterText("TRACK"+practice.Course);
            string clock=TrialTime((int)Math.Min(sim.TickIndex,race.Finished==0?race.Limit:race.Finished));
            if(!practicePanel&&!raceFinished)
            {
                if(HomeButton(PracticeButton,title,17,s,HomeIcon.Practice)){OpenPracticePanel(true);return;}
                if(Event.current.type!=EventType.Repaint)return;
                var safe=BattleHud.SafeArea;
                var strip=new Rect(safe.center.x-242*s,safe.yMax-226*s,484*s,96*s);
                BattleHud.Fill(strip,new Color(.014f,.04f,.068f,.92f));
                void Line(int line,string text,Color color)=>PickerText(new Rect(strip.x+8*s,strip.y+line*31*s,
                    strip.width-16*s,31*s),text,18,s,color,TextAnchor.MiddleCenter);
                Line(0,title+"   ·   "+race.Progress+" / 3   ·   "+clock+" / "+(race.Limit/MatchMotion.TickRate),Sunlight);
                Line(1,SplitLabel(race.Progress),SeaGlass);
                var delta=race.Goal-sim.PlayerAt(playerIndex).Hero.Position;
                var goal=battleCamera.WorldToScreenPoint(new Vector3(race.Goal.X,.1f,race.Goal.Y));
                var anchor=new Vector2(goal.x,Screen.height-goal.y);
                var direction=new Vector2(Vector3.Dot(battleCamera.transform.right,new Vector3(delta.X,0,delta.Y)),
                    -Vector3.Dot(battleCamera.transform.up,new Vector3(delta.X,0,delta.Y)));
                if(goal.z<=0||!safe.Contains(anchor))anchor=safe.center+direction.normalized*(safe.height*.28f);
                anchor.x=Mathf.Clamp(anchor.x,safe.x+27*s,safe.xMax-27*s);
                anchor.y=Mathf.Clamp(anchor.y,safe.y+27*s,safe.yMax-27*s);
                bool dodge=race.Course==OfflineSkirmish.ShadowCourse.Dodge;
                if(!dodge||delta.Length()>3.8f)
                {
                    Emblem(BattleHud.Centered(anchor,32*s),HomeIcon.Diamond);
                    float angle=Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg;
                    var matrix=GUI.matrix;
                    GUIUtility.RotateAroundPivot(angle,anchor);
                    PickerText(BattleHud.Centered(anchor+Vector2.right*22*s,30*s),"›",29,s,Sunlight,TextAnchor.MiddleCenter);
                    GUI.matrix=matrix;
                }
                string hint=dodge?MasterText(delta.Length()>3.8f?"CENTER":race.Fired==0?"WAIT":"EVADE"):
                    MasterText("PATH"+practice.Course)+"   ·   "+delta.Length().ToString("0.#")+" m";
                if(race.Course==OfflineSkirmish.ShadowCourse.Forest&&sim.Neutrals?.Monsters.Count>0&&
                   sim.Neutrals.Monsters[0].InitialSpawnAt>sim.TickIndex)
                    hint=MasterText("SPAWN")+" "+TrialTime((int)(sim.Neutrals.Monsters[0].InitialSpawnAt-sim.TickIndex));
                Line(2,hint,LobbyCream);
                return;
            }
            var panel=ResultPanel(870,465);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            ResultLine(panel,27,62,title+"   ·   "+race.Progress+" / 3",28,Sunlight);
            ResultLine(panel,101,46,(race.Finished>0?MasterText("SUCCESS"):raceFinished?
                MasterText(race.Failed?"LOST":"AGAIN"):Label("UNITY_VIEW_PAUSE"))+"   ·   "+clock,24,LobbyCream);
            ResultLine(panel,162,43,SplitLabel(race.Progress),21,SeaGlass);
            ResultLine(panel,215,42,MasterText("PATH"+practice.Course),20,LobbyCream);
            if(HomeButton(R(27,293,386,70),Label("UNITY_VIEW_MENU"),21,s)){ClosePractice();return;}
            if(HomeButton(R(438,293,405,70),Label("DRILL_RETRY"),22,s,gold:true))
            {ReloadPractice(practice);return;}
            if(!raceFinished&&HomeButton(R(255,377,360,61),Label("DRILL_RESUME"),19,s))OpenPracticePanel(false);
        }
    }
}

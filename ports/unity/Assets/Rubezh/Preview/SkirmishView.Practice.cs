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
            public int Trial=-1,Tier,Day,Course=-1;
            public int ScoutPass=-1,ScoutSpot;
            public bool OfferRetreat;
            public int RetreatPass=-1,RetreatWins,ReviewTick;
            public System.Numerics.Vector2 Approach;
            public bool Demo,Combat,Variant,Experiment;
            public long RetryStart;
            public Exercise Mode;
            public bool Normal,Personal=true,Started,ComparisonChanged,RiverWatch,LastHitMarks;
            public string First="";
            public readonly List<int> Purchases=new List<int>(8);
        }
        private enum PracticePage { Summary, Setup, Heroes, Skills, Exit }
        private PracticeOptions practice;
        private PracticeOptions practiceDraft;
        private static PracticeOptions pendingPractice;
        private static uint practiceSequence;
        private uint attemptSerial;
        private static readonly OfflineSkirmish.RetryTimings practiceLatency=new OfflineSkirmish.RetryTimings();
        private void MeasurePracticeRetry()
        {
            if(practice.RetryStart==0||practicePanel||matchPaused||qaApplicationPaused||!qaApplicationFocused)return;
            long delta=System.Diagnostics.Stopwatch.GetTimestamp()-practice.RetryStart;
            practice.RetryStart=0;
            uint elapsed=(uint)Math.Min(uint.MaxValue,Math.Ceiling(1000d*delta/System.Diagnostics.Stopwatch.Frequency));
            uint p95=practiceLatency.Add(elapsed);
            Debug.Log($"TRN-05 retry_ms={elapsed} p95_ms={p95} samples={practiceLatency.Count}");
        }
        private bool practicePanel,practiceReload;
        private PracticePage practiceView;
        private int practicePage;
        private Rect PracticeButton=>BattleHud.Bounds(Fight.QuickAction);

        private (bool Positions,int Group,int Selected) beforePractice;

        private void StartPractice(PracticeOptions options)
        {
            if(!lobbyMapRoles)return;
            practice=options;
            if(!options.Started)
            {
                // Keep the live lobby, selected hero, filter and draft until Start.
                // No throwaway simulation or scene reload when backing out of setup.
                beforePractice=(heroCatalog.ByPosition,heroCatalog.Group,heroCatalog.Selected);
                lobbyOrbit.Cancel();
                practicePanel=true;
                EditPractice();
                return;
            }
            practiceView=PracticePage.Summary;
            practicePanel=false;
            practiceDraft=null;
            storyMatch=false;
            EndLobbyPreview();
            BeginMatch(options.Slot);
        }

        private BattlePlan PracticePlan(int slot)=>TrainingLoadout(slot,practice.Personal);
        private BattlePlan TrainingLoadout(int slot,bool personal)
        {
            // Read only the saved hero plan. A pending lobby position or draft
            // must not change this independent training session.
            if(!personal||!lobbyMapRoles)return default;
            BattlePlan.Decode(PlayerPrefs.GetInt(PlanKey(heroKits[slot].id),0),out var saved);
            return saved;
        }
        private void SetupPractice()
        {
            if(practice.Normal)return;
            if(practice.Combat||practice.Trial>=0)attemptSerial=++practiceSequence;
            sim.BeginPractice(practice.Mode,practice.Level);
            if(practice.Mode==Exercise.Wave&&practice.LastHitMarks&&sim.Training is {} wave)
                wave.LastHitMarks=true;
            if(practice.OfferRetreat)
            {
                practicePanel=true;
                return;
            }
            if(practice.RetreatPass>=0)
            {
                sim.BeginRetreat(practice.RetreatPass,practice.Approach);
                return;
            }
            if(practice.ScoutPass>=0)
            {
                sim.BeginScouting(practice.ScoutPass,practice.ScoutSpot);
                return;
            }
            if(practice.Combat)
            {
                sim.BeginCombatCheck(practice.Variant,practice.Experiment);
                return;
            }
            if(practice.Course>=0)
            {
                var routes=ArenaRoute.ValidateThree(JsonUtility.FromJson<Map>(mapJson.text).routes);
                if(!sim.StartCourse((OfflineSkirmish.ShadowCourse)practice.Course,routes))
                {ClosePractice();return;}
                StartShadow();
                return;
            }
            if(practice.Trial>=0)
            {
                // Both the catalogue and a demonstration replay enter here.
                // Bind the accepted date and difficulty before the first playable tick.
                if(practice.Day>0&&!practice.Demo)
                {
                    bool changed=Journal.DailyStart!=practice.Day;
                    practice.Day=Journal.AcceptDay(practice.Day,practice.Tier);
                    practice.Tier=Journal.DailyTier;
                    if(changed)SaveJournal();
                }
                sim.SelectTrial(practice.Trial,practice.Tier,practice.Demo,practice.Day>0);
                StartShadow();
                return;
            }
            int me=sim.Training.Me;
            foreach(int id in practice.Purchases)sim.TryBuyItem(me,id);
            sim.Purchased+=(seat,id,_)=>
            {
                if(seat!=me)return;
                if(practice.Purchases.Count<8)practice.Purchases.Add(id);
                if(practice.First.Length!=0)practice.ComparisonChanged=true;
            };
        }
        private void ReloadPractice(PracticeOptions next)
        {
            if(practiceReload)return;
            ResetCombatTouch();
            next.Started=true;
            // A retry reuses the same options. Switching A/B, a demonstration
            // and its first playable run are not restart samples.
            next.RetryStart=ReferenceEquals(practice,next)&&!next.Demo&&
                (next.Combat||next.Trial>=0)&&sim?.Training?.Lesson is {Demo:false}?
                System.Diagnostics.Stopwatch.GetTimestamp():0;
            pendingPractice=next;
            practiceReload=true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
        private void RetryPractice()
        {
            if(sim.Training is {} d && (practice.First.Length==0||practice.ComparisonChanged))
                practice.First=PracticeTotals(d);
            practice.ComparisonChanged=false;
            ReloadPractice(practice);
        }
        private float practiceApplyAfter;
        private void ShowPracticeSetup()
        {
            practiceView=PracticePage.Setup;
            // A second tap in the footer of the previous screen can land on Start.
            practiceApplyAfter=Time.realtimeSinceStartup+.32f;
        }
        private void EditPractice()
        {
            practiceDraft=new PracticeOptions
            {
                Slot=practice.Slot, Level=practice.Level, Mode=practice.Mode,
                Normal=practice.Normal, Personal=practice.Personal,RiverWatch=practice.RiverWatch,LastHitMarks=practice.LastHitMarks
            };
            practiceDraft.Purchases.AddRange(practice.Purchases);
            ShowPracticeSetup();
        }
        private bool PracticeChanged=>practiceDraft.Slot!=practice.Slot || practiceDraft.Normal!=practice.Normal ||
            practiceDraft.Personal!=practice.Personal || practiceDraft.Purchases.Count!=practice.Purchases.Count ||
            practiceDraft.Normal&&practiceDraft.RiverWatch!=practice.RiverWatch ||
            !practiceDraft.Normal&&practiceDraft.Mode==Exercise.Wave&&practiceDraft.LastHitMarks!=practice.LastHitMarks ||
            !practiceDraft.Normal && (practiceDraft.Mode!=practice.Mode || practiceDraft.Level!=practice.Level);
        private void ApplyPractice()
        {
            if(!practice.Started)
            {
                practiceDraft.Started=true;
                StartPractice(practiceDraft);
                return;
            }
            if(!PracticeChanged)
            {
                if(sim.Ended)RetryPractice();
                else OpenPracticePanel(false);
                return;
            }
            if(practiceDraft.Slot!=practice.Slot || practiceDraft.Normal!=practice.Normal)
                practiceDraft.Purchases.Clear();
            practiceDraft.ComparisonChanged=practice.Started;
            ReloadPractice(practiceDraft);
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
            practicePanel=open;
            practiceView=PracticePage.Summary;
            practiceDraft=null;
            ResetCombatTouch();timeBank=0;
            practicePage=0;
            combatAudio?.SetPlaybackPaused(open);
            environmentAudio?.SetPaused(open);
        }
        private void PracticeBack()
        {
            if(practiceView==PracticePage.Heroes)ShowPracticeSetup();
            else if(practiceView==PracticePage.Setup && !practice.Started)
            {
                heroCatalog.Filter(beforePractice.Positions,beforePractice.Group,beforePractice.Selected);
                practice=practiceDraft=null;
                practicePanel=false;
                practiceView=PracticePage.Summary;
            }
            else if(practiceView!=PracticePage.Summary)
            {
                practiceDraft=null;
                practiceView=PracticePage.Summary;
            }
            else if(sim.Ended)practiceView=PracticePage.Exit;
            else OpenPracticePanel(!practicePanel);
        }
        private bool PracticePaused()
        {
            if(practice==null)return false;
            if(practiceReload)return true;
            if(practice.OfferRetreat)
            {
                if(Input.GetKeyDown(KeyCode.Escape))ClosePractice();
                timeBank=0;
                return true;
            }
            if(sim?.Training?.Retreat is {} run)
            {
                if(run.End!=0||sim.Ended)
                {
                    if(!practicePanel)OpenPracticePanel(true);
                    if(Input.GetKeyDown(KeyCode.Escape))ClosePractice();
                    return true;
                }
                if(Input.GetKeyDown(KeyCode.Escape)){OpenPracticePanel(!practicePanel);return true;}
                return practicePanel;
            }
            if(sim?.Training?.Scout is {} scout)
            {
                if(Input.GetKeyDown(KeyCode.Escape)){ClosePractice();return true;}
                if(!scout.Done&&!sim.Ended)return false;
                timeBank=0;
                return true;
            }
            if(sim?.Training?.Racer is {} race)return PauseCourse(race);
            if(sim?.Training?.Battle is {} check)
            {
                if(check.End!=0||sim.Ended)
                {
                    if(!practicePanel)
                    {
                        if(check.Passed&&check.Experiment==OfflineSkirmish.KitExperiment.None)
                        {Journal.CreditField(check.Hero);SaveJournal();}
                        OpenPracticePanel(true);
                    }
                    if(Input.GetKeyDown(KeyCode.Escape))ClosePractice();
                    return true;
                }
                if(Input.GetKeyDown(KeyCode.Escape)){OpenPracticePanel(!practicePanel);return true;}
                MeasurePracticeRetry();
                return practicePanel;
            }
            if(sim?.Training?.Lesson is {} trial)
            {
                if(EndTrial(trial))
                {
                    if(Input.GetKeyDown(KeyCode.Escape))ClosePractice();
                    return true;
                }
                if(Input.GetKeyDown(KeyCode.Escape))
                {OpenPracticePanel(!practicePanel);return true;}
                MeasurePracticeRetry();
                return practicePanel;
            }
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                PracticeBack();
                return true;
            }
            if(!practicePanel && sim!=null && !sim.Ended)return false;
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
        // Choosing a hero edits only the draft, just like the mode and level.
        private void OpenPracticePicker()
        {
            heroCatalog.Filter(false,0,Array.IndexOf(selectorSlots,practiceDraft.Slot));
            practiceView=PracticePage.Heroes;
        }

        private void DrawPracticeCatalog(Rect safe, float s)
        {
            float w = Mathf.Min(768*s,safe.width-30*s), h = 604*s;
            var panel = new Rect(safe.center.x-w*.5f,safe.center.y-h*.5f,w,h);
            BattleHud.Fill(safe,new Color(.01f,.025f,.045f,.8f));
            BattleHud.Fill(panel,new Color(.025f,.055f,.08f,.98f));
            if (!DrawHeroCatalog(panel,panel.x+18*s,w-36*s,s,true))
            { PracticeBack(); return; }
            int choice = heroCatalog.Selected;
            PickerText(new Rect(panel.x+18*s,panel.yMax-77*s,w-272*s,58*s),
                selectorNames[choice]+" · "+heroDetails[choice],20,s,LobbyCream);
            var confirm = new Rect(panel.xMax-240*s,panel.yMax-77*s,222*s,58*s);
            if (!HomeButton(confirm,Label("UNITY_LOBBY_SELECT"),19,s,HomeIcon.None,true)) return;
            practiceDraft.Slot=selectorSlots[choice];
            ShowPracticeSetup();
        }

        private string DrillRules(bool normal)=>normal ? Label("UX_NAV_NORMAL_RULES") :
            Label("UX_NAV_DRILL_RULES").Replace("{0}",OfflineSkirmish.PracticeBonusGold.ToString());
        private string DrillPlan(bool personal)=>Label(personal?"UX_NAV_MY_PLAN":"UX_NAV_DEFAULT");

        private void DrawPracticeSetup(float s)
        {
            var draft=practiceDraft;
            var panel=ResultPanel(982,682);
            Rect R(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            void Center(float y,string text,Color color)=>PickerText(R(32,y,918,40),text,19,s,color,TextAnchor.MiddleCenter);
            if(HomeButton(R(29,20,161,57),Label("HERO_SELECT_BACK"),20,s)){PracticeBack();return;}
            PickerText(R(212,20,380,57),Label("UX_NAV_SETUP"),26,s,Sunlight);
            if(HomeButton(R(603,20,350,57),Label("UNITY_LOBBY_HEROES")+" · "+Label(heroStats[draft.Slot].name_key),20,s))
            {OpenPracticePicker();return;}

            if(PickerTab(R(29,98,456,56),Label("UNITY_LEARN_DRILLS"),s,!draft.Normal))draft.Normal=false;
            if(PickerTab(R(497,98,456,56),Label("DRILL_RULES"),s,draft.Normal))draft.Normal=true;
            Center(158,DrillRules(draft.Normal),SeaGlass);
            if(!draft.Normal)
            {
                for(int i=0;i<6;i++)
                {
                    if(PickerTab(R(29+(i%3)*311,207+(i/3)*64,302,56),Label("DRILL_MODE_"+i),s,(int)draft.Mode==i))
                        draft.Mode=(Exercise)i;
                }
                PickerText(R(32,344,211,60),Label("DRILL_LEVEL")+"   "+draft.Level,22,s,LobbyCream);
                void Adjust(float x,string caption,int step)
                {
                    var bounds=R(x,344,98,60);
                    int next=draft.Level+step;
                    if(next<1||next>MatchEconomy.LevelCap)
                        PickerText(bounds,caption,24,s,LobbyQuiet,TextAnchor.MiddleCenter);
                    else if(HomeButton(bounds,caption,25,s))draft.Level=next;
                }
                Adjust(255,"−",-1);
                Adjust(361,"+",1);
                for(int i=0;i<4;i++)
                {
                    int rank=i==0?1:i==1?4:i==2?8:MatchEconomy.LevelCap;
                    if(PickerTab(R(478+i*121,344,113,60),rank.ToString(),s,draft.Level==rank))draft.Level=rank;
                }
            }
            else
            {
                PickerText(R(55,211,870,50),Label("DRILL_STANDARD"),21,s,LobbyCream,TextAnchor.MiddleCenter);
                Center(265,Label("UX_NAV_UNRANKED"),LobbyQuiet);
                if(WatchAllowed)
                {
                    if(PickerTab(R(205,328,572,61),Label("RIV_EXPERIMENT"),s,draft.RiverWatch))
                        draft.RiverWatch=!draft.RiverWatch;
                }
                else Center(339,Label("RIV_OFF"),LobbyQuiet);
            }

            if(lobbyMapRoles)
            {
                if(PickerTab(R(29,424,456,56),DrillPlan(true),s,draft.Personal))draft.Personal=true;
                if(PickerTab(R(497,424,456,56),DrillPlan(false),s,!draft.Personal))draft.Personal=false;
                var plan=TrainingLoadout(draft.Slot,draft.Personal);
                var role=EffectivePosition(plan,heroStats[draft.Slot].role);
                Center(483,PositionLabel(role)+"   ·   "+Label("PLAN_F1")+"   "+BattleSpellName(plan.SpellFor(role)),SeaGlass);
            }
            if(!draft.Normal&&draft.Mode==Exercise.Wave)
            {
                if(PickerTab(R(605,525,348,54),Label("AIM_LASTHIT_TRIAL"),s,draft.LastHitMarks))
                    draft.LastHitMarks=!draft.LastHitMarks;
                if(practice.Started&&PracticeChanged)
                    PickerText(R(29,525,566,54),Label("UX_NAV_RESTART_NOTE"),16,s,Sunlight,TextAnchor.MiddleCenter);
            }
            else if(practice.Started && PracticeChanged)
                Center(531,Label("UX_NAV_RESTART_NOTE"),Sunlight);
            if(!practice.Started&&!draft.Normal&&draft.Purchases.Count==0)
            {
                int shooter=heroKits[draft.Slot].skills[0].kind=="projectile"?draft.Slot:
                    Array.Find(selectorSlots,i=>heroKits[i].id=="iskra");
                if(HomeButton(R(30,585,286,67),Label("SC_TITLE")+" · "+Label(heroStats[shooter].name_key),18,s))
                {
                    StartPractice(new PracticeOptions{Slot=shooter,Started=true,Personal=false,Level=8,
                        Mode=Exercise.Cover,ScoutPass=0,ScoutSpot=UnityEngine.Random.Range(0,3)});
                    return;
                }
            }
            if(draft.Purchases.Count>0 && draft.Slot==practice.Slot && !draft.Normal &&
                HomeButton(R(30,585,286,67),Label("DRILL_CLEAR"),20,s))
            {
                draft.Purchases.Clear();
                return;
            }
            string action=!practice.Started?"UX_NAV_START":PracticeChanged?"UX_NAV_APPLY":
                sim.Ended?"DRILL_RETRY":"DRILL_RESUME";
            var apply=R(336,585,617,67);
            if(Event.current.type==EventType.MouseDown && Time.realtimeSinceStartup<practiceApplyAfter &&
                apply.Contains(Event.current.mousePosition))
            {Event.current.Use();return;}
            if(HomeButton(apply,Label(action),23,s,gold:true))ApplyPractice();
        }

        private void DrawPracticeExit(float s)
        {
            var panel=ResultPanel(740,342);
            ResultLine(panel,39,66,Label("UX_NAV_DRILL_EXIT_CHECK"),31,Sunlight);
            ResultLine(panel,115,53,Label("UX_NAV_DRILL_LOSS"),21,LobbyCream);
            if(HomeButton(new Rect(panel.x+37*s,panel.y+207*s,324*s,81*s),Label("UX_NAV_DRILL_EXIT"),21,s))
                ClosePractice();
            else if(HomeButton(new Rect(panel.x+376*s,panel.y+207*s,327*s,81*s),Label("UX_NAV_STAY"),23,s,gold:true))
                PracticeBack();
        }

        private void DrawPractice()
        {
            if(practice==null||practiceReload)return;
            var safe=BattleHud.SafeArea;
            float s=Scale;
            if(practice.OfferRetreat){DrawRetreatInvite();return;}
            if(sim?.Training?.Retreat is {} run){DrawRetreatPractice(run);return;}
            if(sim?.Training?.Racer is {} race){DrawCourse(race);return;}
            if(sim?.Training?.Scout is {} scout){DrawScouting(scout);return;}
            if(sim?.Training?.Battle is {} check){DrawCombatCheck(check);return;}
            if(sim?.Training?.Lesson is {} trial){DrawTrial(trial);return;}
            switch(practiceView)
            {
                case PracticePage.Heroes: DrawPracticeCatalog(safe,s);return;
                case PracticePage.Setup: DrawPracticeSetup(s);return;
                case PracticePage.Exit: DrawPracticeExit(s);return;
                case PracticePage.Skills: if(DrawPausedSkills())PracticeBack();return;
            }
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

            string mode=practice.Normal?Label("DRILL_RULES"):Label("DRILL_MODE_"+(int)practice.Mode)+
                "   ·   "+Label("DRILL_LEVEL")+" "+practice.Level;
            PickerText(R(38,77,875,46),mode,23,s,LobbyCream);
            Line(126,DrillRules(practice.Normal),SeaGlass);
            int spell=sim.BattleSpell(playerIndex);
            if(spell>=0)Line(163,DrillPlan(practice.Personal)+"   ·   "+Label("PLAN_F1")+"   "+BattleSpellName(spell),Sunlight);
            if(Option(0,211,Label("UX_NAV_SETUP"))){EditPractice();return;}
            if(Option(1,211,Label("UNITY_SKILL_DETAILS"))){practiceView=PracticePage.Skills;return;}
            if(d!=null&&!sim.Ended&&Option(2,211,Label("DRILL_RESTORE")))
            {sim.PracticeRestore();OpenPracticePanel(false);return;}

            BattleHud.Fill(R(32,282,886,146),new Color(.01f,.045f,.075f,.77f));
            if(d!=null)
            {
                Line(285,Label("DRILL_NOW")+"   "+PracticeTotals(d),Sunlight);
                Line(313,practice.ComparisonChanged ? Label("UX_NAV_CHANGED") : practice.First.Length==0 ?
                    Label("UNITY_LEARN_COMPARE") : Label("DRILL_FIRST")+"   "+practice.First,LobbyCream);
                Line(341,PracticeMetrics(d),SeaGlass);
                string control=d.Mode==Exercise.Moving ? "" :
                    Label("DRILL_CONTROL")+" "+(d.ControlTicks/(float)MatchMotion.TickRate).ToString("0.00")+" s    ";
                Line(369,control+Label("DRILL_TRAIT")+" "+d.Traits+"    "+Label("DRILL_SHOP"),LobbyCream);
                Line(397,Label("DRILL_INPUT"),LobbyQuiet);
                const int entries=4;
                int pages=Math.Max(1,(d.Events.Count+entries-1)/entries);
                PickerText(R(41,436,320,43),Label("UNITY_LEARN_JOURNAL")+"   "+(practicePage+1)+" / "+pages,18,s,SeaGlass);
                if(practicePage>0&&HomeButton(R(708,434,95,60),"‹",26,s)){practicePage--;return;}
                if(practicePage+1<pages&&HomeButton(R(815,434,95,60),"›",26,s)){practicePage++;return;}
                if(d.Events.Count==0)PickerText(R(42,486,633,40),Label("UNITY_LEARN_WAIT"),17,s,LobbyQuiet);
                for(int i=0;i<entries;i++)
                {
                    int index=d.Events.Count-1-practicePage*entries-i;
                    if(index<0)break;
                    PickerText(R(42,481+25*i,633,25),PracticeEntry(d.Events[index]),16,s,index==d.Events.Count-1?Sunlight:LobbyCream);
                }
            }
            else Line(337,Label("UX_NAV_UNRANKED"),LobbyCream);
            if(Option(0,590,Label("UX_NAV_DRILL_EXIT"))){practiceView=PracticePage.Exit;return;}
            if(Option(1,590,Label("DRILL_RETRY"),sim.Ended)){RetryPractice();return;}
            if(!sim.Ended&&Option(2,590,Label("DRILL_RESUME"),true))OpenPracticePanel(false);
        }
    }
}

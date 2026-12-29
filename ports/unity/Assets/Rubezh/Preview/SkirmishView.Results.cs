using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private readonly MatchConclusion conclusion = new MatchConclusion();
        private bool matchPaused, flowLeaving, resultTeams;
        private enum PausePage { Menu, Skills, Leave }
        private PausePage pausePage;
        private int resultTab, goldSelection;
        private OfflineSkirmish.FinalMatch resultSource;
        private double?[,] resultReview;
        private double[] resultPeaks;
        private static readonly string[] ReviewSections = {
            "UNITY_REVIEW_SCORE", "UNITY_REVIEW_FIGHT", "UNITY_REVIEW_GUARD",
            "UNITY_REVIEW_INCOME", "UNITY_REVIEW_TARGETS", "UNITY_REVIEW_SWING"
        };
        private static readonly string[] ReviewHeadings = {
            "UNITY_REVIEW_PARTICIPATION", "UNITY_REVIEW_DAMAGE_SHARE", "UNITY_REVIEW_CONTROL",
            "UNITY_REVIEW_TAKEN", "UNITY_TRIAL_HEAL", "UNITY_LIVE_SHIELD",
            "UNITY_ATTR_LEVEL", "UNITY_REVIEW_RATE", "UNITY_REVIEW_SHARE",
            "UNITY_REVIEW_STRUCTURES", "UNITY_REVIEW_NEUTRALS", "UNITY_REVIEW_WAVES"
        };
        private static string failedRecording,failedObservation;
        private static (string Hero, bool Story, bool Observe, BattlePlan Plan)? pendingRematch;

        // A replay's slot indexes the original roster, not the filtered picker.
        // A fresh match resolves the stable hero id again after the scene reload.
        private void ResumeRematch()
        {
            if (!pendingRematch.HasValue) return;
            var next = pendingRematch.Value;
            pendingRematch = null;
            foreach (int slot in selectorSlots)
            {
                if (heroKits[slot].id != next.Hero) continue;
                storyMatch = next.Story;
                EndLobbyPreview();
                BeginMatch(slot, next.Observe, rematchPlan:next.Plan);
                return;
            }
        }

        private static bool RejectedReplay(ReplayTape tape) =>
            tape.FinalDigest != null && tape.FinalDigest == (tape.BotMatch?failedObservation:failedRecording);

        private void LeaveArena()
        {
            if (flowLeaving) return;
            flowLeaving = true;
            if (replayPlayback?.Diverged == true && lastReplay!=null)
            {
                if(lastReplay.BotMatch)failedObservation=lastReplay.FinalDigest;
                else failedRecording=lastReplay.FinalDigest;
            }
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private void SetMatchPause(bool paused)
        {
            if (ReadOnlyView) playbackPaused = paused;
            else
            {
                matchPaused = paused;
                pausePage = PausePage.Menu;
            }
            ResetCombatTouch();
            timeBank = 0;
            qaSkipReportFrame = true;
            ResetQaFrameWindow();
            mobileGovernor?.ResetWindow();
            nextDisplayRead = 0;
            StressPlaybackChanged(paused);
            bool silence=paused||economyOverlay.IsOpen;
            if(silence)StopAccents();
            combatAudio?.SetPlaybackPaused(silence);
            environmentAudio?.SetPaused(silence);
        }

        private void PauseBackgroundMatch()
        {
            if (sim == null || sim.Ended || qaStressScene || practice != null || projectedQa != null ||
                academy != null || matchPaused || playbackPaused || flowLeaving || !Application.isMobilePlatform) return;
            SetMatchPause(true);
        }

        private bool HandleMatchNavigation()
        {
            if (flowLeaving) return true;
            bool back = Input.GetKeyDown(KeyCode.Escape);
            if (replayPlayback?.Diverged == true)
            {
                if (back) LeaveArena();
                return true;
            }
            if (back && practice == null)
            {
                if (qaStressScene) StopStressAndReturn();
                else if (ReadOnlyView) LeaveArena();
                else if (matchPaused && pausePage!=PausePage.Menu) pausePage=PausePage.Menu;
                else SetMatchPause(!matchPaused);
                return true;
            }
            return matchPaused;
        }

        private void DrawMatchPauseButton()
        {
            var button = BattleHud.Bounds(Fight.Pause);
            if (HomeHit(button)) SetMatchPause(true);
            if (Event.current.type != EventType.Repaint) return;
            BattleHud.Fill(button, new Color(.015f,.075f,.13f,.88f));
            var bar = new Rect(button.center.x-10*Scale,button.center.y-11*Scale,7*Scale,22*Scale);
            BattleHud.Fill(bar,LobbyCream);
            bar.x += 13*Scale;
            BattleHud.Fill(bar,LobbyCream);
        }

        private Rect ResultPanel(float w, float h)
        {
            var center = BattleHud.SafeArea.center;
            var panel = new Rect(center.x-w*.5f*Scale, center.y-h*.5f*Scale, w*Scale, h*Scale);
            BattleHud.Fill(new Rect(0,0,Screen.width,Screen.height),new Color(.005f,.016f,.038f,.76f));
            if (homeArt != null) HomeImage(panel,512,256,512,256);
            else BattleHud.Fill(panel,new Color(.03f,.10f,.14f));
            return panel;
        }

        private void ResultLine(Rect panel, float y, float height, string value, float size, Color tint)
        {
            PickerText(new Rect(panel.x+38*Scale,panel.y+y*Scale,panel.width-76*Scale,height*Scale),
                value,size,Scale,tint,TextAnchor.MiddleCenter);
        }

        private void DrawMatchPause()
        {
            float s = Scale;
            if (pausePage==PausePage.Skills)
            {
                if (DrawPausedSkills()) pausePage=PausePage.Menu;
                return;
            }
            var panel = ResultPanel(710,350);
            Rect Area(float x,float y,float w)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,76*s);
            if (pausePage==PausePage.Leave)
            {
                ResultLine(panel,16,56,Label("UX_NAV_LEAVE_CHECK"),33,Sunlight);
                ResultLine(panel,73,48,Label("UNITY_END_LEAVE"),22,LobbyCream);
                // A double-tap on 'Menu' must never confirm the destructive action.
                if (HomeButton(Area(42,131,626),Label("UX_NAV_LEAVE"),21,s)) LeaveArena();
                else if (HomeButton(Area(42,225,626),Label("UX_NAV_STAY"),23,s,gold:true))
                    pausePage=PausePage.Menu;
                return;
            }
            ResultLine(panel,30,62,Label("UNITY_END_PAUSED"),35,Sunlight);
            if (HomeButton(Area(42,117,626),Label("UNITY_SKILL_DETAILS"),23,s))
                pausePage=PausePage.Skills;
            else if (HomeButton(Area(42,220,239),Label("UNITY_VIEW_MENU"),21,s))
                pausePage=PausePage.Leave;
            else if (HomeButton(Area(296,220,372),Label("UNITY_VIEW_RESUME"),24,s,HomeIcon.Swords,true))
                SetMatchPause(false);
        }

        // Use the active kit, including in drills after changing heroes. No live
        // skill input is routed through this view and Back keeps the match paused.
        private bool DrawPausedSkills()
        {
            float s=Scale;
            var panel=ResultPanel(982,604);
            Rect At(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            if(HomeButton(At(32,27,157,63),Label("HERO_SELECT_BACK"),20,s))return true;
            if(Event.current.type!=EventType.Repaint)return false;
            PickerText(At(212,27,735,63),resultNames[playerIndex]+"  ·  "+Label("UNITY_SKILL_DETAILS"),28,s,Sunlight);
            for(int i=0;i<localKit.skills.Length && i<3;i++)
            {
                var skill=localKit.skills[i];
                float y=107+151*i;
                BattleHud.Fill(At(32,y,918,140),new Color(.017f,.064f,.098f,.9f));
                DrawSigil(At(47,y+29,80,80),ArenaPresentation.SkillIcon(localKit.id,i+1),
                    i==2?BattleHud.Amber:BattleHud.Cyan,fallback:skill.kind);
                PickerText(At(151,y+8,537,42),Label(skill.name_key),23,s,LobbyCream);
                string duration=(skill.cooldown*sim.SkillCooldownFactor(playerIndex,i)).ToString("0.#");
                PickerText(At(693,y+8,229,42),Label("UNITY_SKILL_COOLDOWN").Replace("%s",duration),
                    20,s,SeaGlass,TextAnchor.MiddleRight);
                LobbyText(At(151,y+52,773,83),Label(string.IsNullOrEmpty(skill.desc_key)?skill.short_key:skill.desc_key),
                    20,s,LobbyQuiet,fit:true);
            }
            return false;
        }

        private void DrawReadOnlyControls()
        {
            float s = Scale;
            var safe = BattleHud.SafeArea;
            bool indexed=replayPlayback!=null&&replayPlayback.MarkerCount>0;
            bool seeking=replayPlayback?.Seeking!=null;
            float height=indexed?175*s:112*s;
            var area = new Rect(safe.center.x-260*s,safe.yMax-13*s-height,520*s,height);
            BattleHud.Fill(area,new Color(.014f,.054f,.09f,.93f));
            string mode = Label(replayPlayback!=null ? "UNITY_REPLAY_MODE" : "UNITY_SPECTATE_MODE");
            if (qaStressScene && qaStress!=null)
            {
                int remaining = (int)System.Math.Ceiling(qaStress.RemainingMs/1000);
                mode = Label("UNITY_QA_STRESS_MODE")+$" · {remaining/60:00}:{remaining%60:00}";
            }
            if (replayPlayback!=null)
            {
                DrawDirectorTools(area,seeking);
                string EventName(ReplayMarker m)=>Label(
                    m.Has(ReplayEvent.Siege)?"UNITY_REPLAY_SIEGE":
                    m.Has(ReplayEvent.Death)&&lastReplay?.BotMatch!=true?"UNITY_REPLAY_DEATH":
                    m.Has(ReplayEvent.Guardian)?"UNITY_REPLAY_GUARDIAN":
                    m.Has(ReplayEvent.River)?"UNITY_REPLAY_RIVER":
                    m.Has(ReplayEvent.Tower)?"UNITY_REPLAY_TOWER":"UNITY_REPLAY_KILL");
                int elapsed = replayPlayback.Frame/MatchMotion.TickRate;
                int total = replayPlayback.FrameCount/MatchMotion.TickRate;
                mode += $"   {elapsed/60:00}:{elapsed%60:00} / {total/60:00}:{total%60:00}";
                BattleHud.Fill(new Rect(area.x,area.y,area.width*replayPlayback.Frame/
                    Mathf.Max(1,replayPlayback.FrameCount),4*s),SeaGlass);
                if(indexed)
                {
                    float last=area.x-4*s;
                    for(int i=0;i<replayPlayback.MarkerCount;i++)
                    {
                        var mark=replayPlayback.MarkerAt(i);
                        float x=area.x+(area.width-3*s)*mark.Tick/replayPlayback.FrameCount;
                        if(x-last<3*s&&!mark.Has(ReplayEvent.Siege))continue;
                        BattleHud.Fill(new Rect(x,area.y-2*s,2.5f*s,8*s),mark.Has(ReplayEvent.Death)?Red:
                            mark.Has(ReplayEvent.Guardian|ReplayEvent.River|ReplayEvent.Siege)?Sunlight:LobbyCream);
                        last=x;
                    }
                    var upcoming=replayPlayback.Preview??replayPlayback.Upcoming;
                    var target=directorSeek!=null?(ReplayMarker?)null:replayPlayback.Seeking??replayPlayback.NextStop;
                    var seekButton=new Rect(area.x+10*s,area.y+110*s,500*s,56*s);
                    string countdown=null;
                    // Inside a highlight's lead-in the next seek target may already
                    // be null. The highlight is still ahead until its actual tick.
                    if(!seeking && upcoming is {} near && near.PreviewFrame<=replayPlayback.Frame &&
                        near.Tick>replayPlayback.Frame)
                    {
                        int at=near.Tick/MatchMotion.TickRate;
                        int left=(near.Tick-replayPlayback.Frame+MatchMotion.TickRate-1)/MatchMotion.TickRate;
                        mode+=$"  ·  {at/60:00}:{at%60:00}  "+EventName(near);
                        countdown=Label("UX_NAV_COUNTDOWN").Replace("{0}",left.ToString());
                    }
                    // Retain the skip button when later episodes can still be reached.
                    if(target is {} next)
                    {
                        int at=next.Tick/MatchMotion.TickRate;
                        string title=$"{at/60:00}:{at%60:00}   {EventName(next)}   ·   "+
                            Label(seeking?"UNITY_REPLAY_STOP":"UNITY_REPLAY_SEEK");
                        if(HomeButton(seekButton,title,18,s,HomeIcon.None,true))
                        {
                            if(seeking)CancelDirectorSeek();
                            else if(replayPlayback.BeginSeek()){loopFrom=loopEnd=-1;SetMatchPause(true);}
                        }
                    }
                    else if(directorSeek!=null)PickerText(seekButton,EpochText("DIR_WAIT"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                    else if(countdown!=null && playbackPaused)
                    {
                        if(HomeButton(seekButton,countdown+"  ·  "+Label("UNITY_VIEW_RESUME"),19,s,gold:true))
                            SetMatchPause(false);
                    }
                    else PickerText(seekButton,countdown??Label("UNITY_REPLAY_LAST"),19,s,
                        countdown==null?LobbyQuiet:SeaGlass,TextAnchor.MiddleCenter);
                }
            }
            ResultLine(area,6,36,mode,19,SeaGlass);
            Rect Button(float x,float w) => new Rect(area.x+x*s,area.y+43*s,w*s,60*s);
            if(seeking)PickerText(Button(10,184),Label("UNITY_REPLAY_SEEKING"),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            else if (HomeButton(Button(10,184),Label(playbackPaused?"UNITY_VIEW_RESUME":"UNITY_VIEW_PAUSE"),19,s))
                SetMatchPause(!playbackPaused);
            if (qaStressScene) PickerText(Button(202,108),"1×",21,s,LobbyQuiet,TextAnchor.MiddleCenter);
            else if (HomeButton(Button(202,108),playbackSpeed.ToString("0.##")+"×",21,s))
                playbackSpeed = playbackSpeed==2f ? (replayPlayback==null?1f:.25f) : playbackSpeed*2;
            if (HomeButton(Button(318,192),Label(qaStressScene?"UNITY_QA_STRESS_STOP":"UNITY_VIEW_MENU"),19,s))
            {
                if (qaStressScene) StopStressAndReturn();
                else LeaveArena();
            }
        }

        private bool replayDiagnosticWritten;
        private void ReplayDiagnostic(Rect panel,float y)
        {
            if(replayPlayback==null)return;
            int last=replayPlayback.LastVerifiedCheckpoint,failed=replayPlayback.FirstMismatch;
            if(!replayDiagnosticWritten)
            {
                replayDiagnosticWritten=true;
                Debug.LogWarning($"RUBEZH_REPLAY last_verified_tick={last} first_mismatch={failed}");
            }
            ResultLine(panel,y,36,Label("FIELD_VERIFIED")+" "+last+"  ·  "+Label("FIELD_MISMATCH")+" "+failed,17,SeaGlass);
        }

        private void DrawReplayFailure()
        {
            var panel = ResultPanel(706,318);
            ResultLine(panel,40,62,Label("UNITY_REPLAY_DIVERGED"),30,Sunlight);
            ResultLine(panel,100,44,Label("UNITY_END_REPLACE"),20,LobbyCream);
            ReplayDiagnostic(panel,145);
            if (HomeButton(new Rect(panel.center.x-138*Scale,panel.y+193*Scale,276*Scale,77*Scale),
                Label("UNITY_VIEW_MENU"),23,Scale,HomeIcon.None,true)) LeaveArena();
        }

        private float revealTime=-1f;
        private void DrawResult()
        {
            if (qaStressScene)
            {
                BattleHud.Text(new Rect(BattleHud.SafeArea.x,BattleHud.SafeArea.center.y-20*Scale,BattleHud.SafeArea.width,40*Scale),
                    Label("UNITY_QA_STRESS_NEXT"),Mathf.RoundToInt(20*Scale),Color.white);
                return;
            }
            if(championPanel){DrawChampion();return;}
            float s = Scale;
            var panel = ResultPanel(1000,658);
            var outcome = MatchConclusion.Outcome(sim.WinningTeam,sim.LocalTeam,ReadOnlyView);
            var tint = outcome switch
            {
                "RESULT_LOSE" or "UNITY_VIEW_RED_WIN" => new Color(1f,.62f,.48f),
                "RESULT_DRAW" => LobbyQuiet, "UNITY_VIEW_BLUE_WIN" => SeaGlass, _ => Sunlight
            };
            if(revealTime<0)revealTime=Time.unscaledTime;
            float progress=Mathf.Clamp01((Time.unscaledTime-revealTime)*2.8f);
            float wing=(88f+7f*Mathf.Sin(progress*Mathf.PI))*s;
            int medal=MatchConclusion.Medal(outcome);
            if(Event.current.type==EventType.Repaint)
            {
                float hair=Mathf.Max(1f,1.5f*s);
                for(int side=-1;side<=1;side+=2)
                {
                    var center=new Vector2(panel.center.x+side*407*s,panel.y+59*s);
                    var band=new Rect(panel.center.x+(side<0?-359:324)*s,panel.y+57*s,35*s,hair);
                    BattleHud.Fill(band,new Color(tint.r,tint.g,tint.b,.7f));
                    Emblem(BattleHud.Centered(new Vector2(side<0?band.xMax:band.x,band.center.y),16*s),HomeIcon.Diamond);
                    DrawQuarter(BattleHud.Centered(center,wing),medallions,medal);
                }
            }
            PickerText(new Rect(panel.x+187*s,panel.y+23*s,panel.width-374*s,65*s),
                Label(outcome),42,s,tint,TextAnchor.MiddleCenter);
            int seconds = (int)sim.TickIndex / MatchMotion.TickRate;
            string reason = Label(sim.FinalResult?.CoreDestroyed==true?"RESULT_CORE_DESTROYED":"RESULT_TIME_LIMIT");
            if(sim.FinalResult?.CoreDestroyed==false && sim.Expedition==null && sim.Lanes is {} board)
            {
                string blue="",red="";
                for(int i=0;i<board.Objectives.BuildingCount;i++)
                {
                    var b=board.Objectives.BuildingAt(i);
                    if(!b.IsCore)continue;
                    var hp=b.Health.ToString("G9")+"/"+b.MaxHealth.ToString("G9");
                    if(b.Team==0)blue=hp;else red=hp;
                }
                if(blue.Length>0&&red.Length>0)reason+="   ·   "+blue+"   "+(sim.WinningTeam==0?">":sim.WinningTeam==1?"<":"=")+"   "+red;
            }
            ResultLine(panel,86,40,$"{seconds/60:00}:{seconds%60:00}   ·   "+reason,reason.Length>40?17:22,LobbyCream);
            if (resultTeams || ReadOnlyView) DrawResultTeams(panel);
            else DrawPersonalResult(panel);

            // Never offer the previous match's tape when this recording failed.
            bool canReplay = lastReplay?.Complete==true && recording==null;
            bool playback = replayPlayback!=null;
            float bottom = panel.yMax-116*s;
            bool middle = canReplay && !playback;
            if (HomeButton(new Rect(panel.x+62*s,bottom,251*s,78*s),Label("UNITY_VIEW_MENU"),23,s))
            { LeaveArena(); return; }
            if (middle && HomeButton(new Rect(panel.x+326*s,bottom,252*s,78*s),Label("UNITY_LOBBY_REPLAY"),22,s))
            { OpenLastReplay(); return; }
            string again = MatchConclusion.Next(playback,spectatorMode);
            if ((!playback || canReplay) && HomeButton(new Rect(panel.xMax-409*s,bottom,347*s,78*s),Label(again),24,s,
                ReadOnlyView ? HomeIcon.None : HomeIcon.Swords,true))
            {
                if (playback) OpenLastReplay();
                else
                {
                    pendingRematch = (localKit.id,storyMatch,spectatorMode,startedPlan);
                    LeaveArena();
                }
            }
        }

        private void DrawPersonalResult(Rect panel)
        {
            float s = Scale;
            var stats = sim.ResultRow(playerIndex);
            int slot = activeHeroSlot;
            DrawHeroPortrait(new Rect(panel.x+61*s,panel.y+142*s,150*s,120*s),slot,SeaGlass);
            PickerText(new Rect(panel.x+237*s,panel.y+148*s,327*s,56*s),resultNames[playerIndex],35,s,LobbyCream);
            PickerText(new Rect(panel.x+238*s,panel.y+203*s,326*s,41*s),
                Label(sim.LocalTeam==0?"UNITY_END_BLUE":"UNITY_END_RED"),22,s,SeaGlass);
            DrawTeamScore(panel,615,143,320,111);
            void Stat(int i,string key,long value)
            {
                var cell = new Rect(panel.x+(62+176*i)*s,panel.y+282*s,172*s,102*s);
                BattleHud.Fill(cell,new Color(.025f,.075f,.12f,.85f));
                PickerText(new Rect(cell.x+7*s,cell.y+8*s,158*s,33*s),Label(key),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                PickerText(new Rect(cell.x+7*s,cell.y+42*s,158*s,50*s),value.ToString(),30,s,
                    i==4 ? Sunlight : LobbyCream,TextAnchor.MiddleCenter);
            }
            Stat(0,"RESULT_KILLS",stats.Kills);
            Stat(1,"RESULT_DEATHS",stats.Deaths);
            Stat(2,"UNITY_END_ASSISTS",stats.Assists);
            Stat(3,"UNITY_END_DAMAGE",stats.Damage);
            Stat(4,"RESULT_GOLD",sim.ResultGold(playerIndex));
            string story = MatchStory.OutcomeKey(storyMatch,sim.Ended,sim.WinningTeam,sim.LocalTeam);
            if (story.Length>0)
            {
                ResultLine(panel,390,35,Label("STORY_MATCH_CHAPTER")+"   ·   "+Label(story),19,Sunlight);
                ResultLine(panel,425,31,Label("STORY_MATCH_CODA"),17,LobbyQuiet);
            }
            if (story.Length==0 && sim.Economy?.Enabled==true)
            {
                int count=sim.Economy.OwnedCount(playerIndex);
                int drawn=0;
                for (int i=0;i<sim.Economy.SlotCount;i++)
                {
                    int id=sim.Economy.EquipmentAt(playerIndex,i);
                    if(id<=0)continue;
                    int icon=ArenaPresentation.EquipmentIcon(MatchEconomy.BaseId(id));
                    DrawIconTile(new Rect(panel.center.x+(-20*count+40*drawn++)*s,panel.y+387*s,36*s,36*s),
                        IconPage(icon),icon);
                }
            }
            float actionY = panel.y+(story.Length>0?462:428)*s;
            bool journal=HasReview;
            if(journal)PreparePersonalCard();
            if(HomeButton(new Rect(panel.center.x-438*s,actionY,(journal?199:406)*s,64*s),
                Label("UX_NAV_STATS"),19,s,HomeIcon.Stats))
            {resultTeams=true;resultTab=0;return;}
            if(journal && HomeButton(new Rect(panel.center.x-231*s,actionY,232*s,64*s),EpochText("DIR_REVIEW"),19,s))
            {OpenReview(true);return;}
            if(journal && HomeButton(new Rect(panel.center.x+9*s,actionY,210*s,64*s),Label("EP_CARD"),19,s))
            {OpenPersonalCard();return;}
            if(HomeButton(new Rect(panel.center.x+(journal?227:-14)*s,actionY,(journal?211:452)*s,64*s),
                Label("LEG_MVP"),19,s,HomeIcon.Diamond,true))OpenChampion();
        }

        private void DrawTeamScore(Rect panel,float x,float y,float width,float height)
        {
            var box = new Rect(panel.x+x*Scale,panel.y+y*Scale,width*Scale,height*Scale);
            for (int i=0;i<2;++i)
            {
                var half = new Rect(box.x+i*box.width*.5f,box.y,box.width*.5f,box.height);
                var color = i==0 ? SeaGlass : new Color(1f,.60f,.53f);
                PickerText(new Rect(half.x,half.y,half.width,half.height*.38f),
                    Label(i==0?"UNITY_END_BLUE":"UNITY_END_RED"),19,Scale,color,TextAnchor.MiddleCenter);
                PickerText(new Rect(half.x,half.y+half.height*.38f,half.width,half.height*.62f),
                    sim.Score(i).ToString(),38,Scale,color,TextAnchor.MiddleCenter);
            }
        }

        // Build once from the completed match, with a common scale per
        // column for all ten players so both sides remain comparable.
        private void PrepareResultReview(OfflineSkirmish.FinalMatch result)
        {
            if (resultSource == result) return;
            resultSource = result;
            goldSelection = result.GoldHistory.Count - 1;
            resultReview = new double?[result.Players.Count, ReviewHeadings.Length];
            resultPeaks = new double[ReviewHeadings.Length];
            for (int i = 0; i < result.Players.Count; i++)
            {
                var ratios = sim.ResultShares(i);
                var audit = sim.CombatAuditAt(i);
                resultReview[i,0] = ratios.Participation;
                resultReview[i,1] = ratios.DamageShare;
                resultReview[i,2] = audit.ControlExtensionTicks / (double)MatchMotion.TickRate;
                resultReview[i,3] = audit.Taken;
                resultReview[i,4] = audit.Heal;
                resultReview[i,5] = audit.ShieldAbsorbed;
                resultReview[i,6] = result.Players[i].Level;
                resultReview[i,7] = ratios.GoldPerMinute;
                resultReview[i,8] = ratios.GoldShare;
                resultReview[i,9] = audit.BuildingDamage;
                resultReview[i,10] = audit.NeutralDamage;
                resultReview[i,11] = audit.MinionDamage;
                for (int c = 0; c < resultPeaks.Length; c++)
                    resultPeaks[c] = System.Math.Max(resultPeaks[c], resultReview[i,c] ?? 0);
            }
        }

        private void DrawResultValue(Rect cell, int hero, int metric, Color tint)
        {
            double? value = resultReview[hero,metric];
            if (value > 0 && resultPeaks[metric] > 0)
            {
                float width = cell.width * (float)(value.Value / resultPeaks[metric]);
                BattleHud.Fill(new Rect(cell.x,cell.yMax-3*Scale,width,2*Scale),tint);
            }
            string text = !value.HasValue ? "—" : metric == 0 || metric == 1 || metric == 8
                ? value.Value.ToString("0.#")+"%" : value.Value.ToString(metric == 2 ? "0.#" : "0");
            PickerText(cell,text,17,Scale,LobbyCream,TextAnchor.MiddleCenter);
        }

        private MatchEconomy settlementWallet;
        private int settlement=-1;
        private void DrawSettlements(Rect panel,OfflineSkirmish.FinalMatch result,MatchEconomy.KillCredit row,int total)
        {
            float s=Scale;
            ResultLine(panel,184,39,$"{settlement+1}/{total}    {resultNames[row.Killer]}   →   {resultNames[row.Victim]}",23,Sunlight);
            ResultLine(panel,226,39,Label("FIELDPLAN_BONUS")+$"   {row.Base} + {row.Personal/1000d:0.000}    ·    "+
                Label("FIELDPLAN_POOL")+$"   {row.Each*row.Allies/1000d:0.000}",20,LobbyCream);
            ResultLine(panel,268,39,Label("FIELDPLAN_GAP")+$"   {row.LevelGap:+0;-0;0}   /   {row.TeamLevelGap:+0;-0;0}   ·   "+
                Label("RESULT_GOLD")+$"   {row.GoldGap:0.#%}",18,SeaGlass);
            int k=0;
            for(int i=0;i<result.Players.Count;i++)
            {
                if(result.Players[i].Team!=row.Team)continue;
                float w=908f/row.Allies;
                var cell=new Rect(panel.x+(46+w*k++)*s,panel.y+314*s,(w-5)*s,45*s);
                PickerText(cell,resultNames[i],18,s,LobbyCream,TextAnchor.MiddleCenter);
                cell.y+=45*s;
                PickerText(cell,"+"+(row.Each/1000d).ToString("0.000"),21,s,Sunlight,TextAnchor.MiddleCenter);
            }
            if(row.Capped)ResultLine(panel,414,39,Label("FIELDPLAN_CAP"),17,LobbyQuiet);
            if(HomeButton(new Rect(panel.x+55*s,panel.y+465*s,253*s,61*s),Label("RESULT_GOLD"),19,s))settlement=-1;
            if(HomeButton(new Rect(panel.x+696*s,panel.y+465*s,253*s,61*s),"‹   "+(settlement+1)+" / "+total+"   ›",19,s))
                settlement=(settlement+1)%total;
        }
        private void DrawResultTeams(Rect panel)
        {
            float s = Scale;
            if (sim.FinalResult is not { } result) return;
            if(sim.Economy!=settlementWallet){settlementWallet=sim.Economy;settlement=-1;}
            PrepareResultReview(result);
            float tabWidth = 918f / ReviewSections.Length;
            for (int t = 0; t < ReviewSections.Length; t++)
            {
                var area = new Rect(panel.x+(43+tabWidth*t)*s,panel.y+129*s,(tabWidth-4)*s,46*s);
                if (PickerTab(area, Label(t==ReviewSections.Length-1?"RESULT_GOLD":ReviewSections[t]),s,resultTab==t)) resultTab=t;
            }
            bool creditOpen=false;
            if (resultTab == ReviewSections.Length - 1)
            {
                int total=sim.Economy?.SettlementCount(sim.LocalTeam)??0;
                if(!ReadOnlyView&&sim.Economy?.Settlement(sim.LocalTeam,settlement) is {} credit)
                {DrawSettlements(panel,result,credit,total);creditOpen=true;}
                else
                {
                    DrawGoldHistory(panel,result);
                    if(!ReadOnlyView&&total>0&&HomeButton(new Rect(panel.x+687*s,panel.y+465*s,269*s,61*s),
                        Label("FIELDPLAN_CREDITS"),19,s))settlement=0;
                }
            }
            else DrawReviewRows(panel,result);
            if (resultTab==0)
                ResultLine(panel,420,39,"K / D / A    ·    "+Label("RESULT_KILLS")+" / "+Label("RESULT_DEATHS")+
                    " / "+Label("UNITY_END_ASSISTS"),18,LobbyQuiet);
            else if(resultTab==ReviewSections.Length-1)
            {
                if(!creditOpen)ResultLine(panel,420,39,Label("UX_NAV_GAP_NOTE"),17,LobbyQuiet);
            }
            else if(resultTab==2 && !ReadOnlyView && sim.CombatAuditAt(playerIndex).LifeSavingShields>0)
                ResultLine(panel,420,39,Label("FIELD_SAVED")+"   × "+sim.CombatAuditAt(playerIndex).LifeSavingShields,17,SeaGlass);
            else
                ResultLine(panel,420,39,Label(ReviewSections[resultTab]+"_NOTE"),17,LobbyQuiet);
            if (!ReadOnlyView && HomeButton(new Rect(panel.center.x-155*s,panel.y+465*s,310*s,61*s),
                Label("UNITY_END_SUMMARY"),21,s)) resultTeams = false;
            if (ReadOnlyView && HasReview && HomeButton(new Rect(panel.center.x-155*s,panel.y+465*s,310*s,61*s),
                EpochText("DIR_REVIEW"),21,s))OpenReview(true);
        }

        private void DrawReviewRows(Rect panel, OfflineSkirmish.FinalMatch result)
        {
            float s = Scale;
            int first = (resultTab-1)*3;
            for (int team=0;team<2;team++)
            {
                float x = panel.x+(team==0?43:508)*s;
                Color tint = team==0 ? SeaGlass : new Color(1f,.60f,.53f);
                Rect Cell(float left,float y,float w) => new Rect(x+left*s,panel.y+y*s,w*s,36*s);
                Rect Metric(int column,float y) => Cell(131+column*106,y,101);
                PickerText(Cell(0,177,128),Label(team==0?"UNITY_END_BLUE":"UNITY_END_RED")+"  "+sim.Score(team),
                    19,s,tint,TextAnchor.MiddleCenter);
                for (int c=0;c<3;c++)
                {
                    string key = resultTab==0 ? c==1 ? "UNITY_END_DAMAGE" : "RESULT_GOLD" : ReviewHeadings[first+c];
                    string heading = resultTab==0 && c==0 ? "K / D / A" : Label(key);
                    PickerText(Metric(c,177),heading,16,s,LobbyQuiet,TextAnchor.MiddleCenter);
                }
                int row = 0;
                for (int i=0;i<result.Players.Count;i++)
                {
                    var r = result.Players[i];
                    if (r.Team!=team) continue;
                    bool local = i==playerIndex && (!ReadOnlyView || replayPlayback!=null && lastReplay?.BotMatch==false);
                    float y = 216+row++*41;
                    BattleHud.Fill(Cell(0,y,450),local ? new Color(.36f,.25f,.10f) : new Color(.021f,.06f,.10f,.8f));
                    PickerText(Cell(7,y,119),local?Label("UX_NAV_YOU")+" · "+resultNames[i]:resultNames[i],
                        18,s,local ? Sunlight : tint);
                    if (resultTab==0)
                    {
                        PickerText(Metric(0,y),$"{r.Kills}/{r.Deaths}/{r.Assists}",17,s,LobbyCream,TextAnchor.MiddleCenter);
                        PickerText(Metric(1,y),r.Damage.ToString(),17,s,LobbyCream,TextAnchor.MiddleCenter);
                        PickerText(Metric(2,y),r.Gold.ToString(),17,s,LobbyCream,TextAnchor.MiddleCenter);
                    }
                    else for (int c=0;c<3;c++) DrawResultValue(Metric(c,y),i,first+c,tint);
                }
            }
        }

        private void DrawGoldHistory(Rect panel, OfflineSkirmish.FinalMatch result)
        {
            var history = result.GoldHistory;
            if (history.Count == 0) return;
            float s = Scale;
            Rect Area(float x,float y,float width,float height) =>
                new Rect(panel.x+x*s,panel.y+y*s,width*s,height*s);
            string Clock(uint tick)
            {
                uint seconds=tick/MatchMotion.TickRate;
                return $"{seconds/60:00}:{seconds%60:00}";
            }
            var red = new Color(1f,.60f,.53f);
            var plot = Area(127,247,790,135);
            float middle = plot.center.y;
            float TimeX(uint tick) => plot.x + plot.width*tick/Mathf.Max(1f,result.Tick);
            long peak = 0;
            for (int i=0;i<history.Count;i++)
                peak=System.Math.Max(peak,System.Math.Abs(history[i].Difference));
            Vector2 Point(int index) => new Vector2(TimeX(history[index].Tick),
                middle - (float)history[index].Difference/System.Math.Max(1L,peak)*plot.height*.5f);

            // Tap a position on the timeline and use the two large controls
            // to reach adjacent samples even in a very long match.
            if (PickerTab(Area(43,182,65,52),"<",s,false)) goldSelection=Mathf.Max(0,goldSelection-1);
            if (PickerTab(Area(892,182,65,52),">",s,false)) goldSelection=Mathf.Min(history.Count-1,goldSelection+1);
            float tap=Event.current.mousePosition.x;
            if (HomeHit(Area(110,237,824,180)))
            {
                float nearest=float.PositiveInfinity;
                for (int i=0;i<history.Count;i++)
                {
                    float distance=Mathf.Abs(tap-TimeX(history[i].Tick));
                    if (distance>nearest) continue;
                    nearest=distance;
                    goldSelection=i;
                }
            }
            var selected=history[goldSelection];
            PickerText(Area(116,183,246,50),Label("UNITY_END_BLUE")+"  "+selected.Blue,
                22,s,SeaGlass,TextAnchor.MiddleCenter);
            PickerText(Area(638,183,246,50),Label("UNITY_END_RED")+"  "+selected.Red,
                22,s,red,TextAnchor.MiddleCenter);
            string leader=selected.Difference==0?"=":Label(selected.Difference>0?"UNITY_END_BLUE":"UNITY_END_RED");
            string delta=selected.Difference==0?"":("  +"+System.Math.Abs(selected.Difference));
            PickerText(Area(364,183,272,50),Clock(selected.Tick)+"   "+leader+delta,
                21,s,Sunlight,TextAnchor.MiddleCenter);

            BattleHud.Fill(Area(43,237,914,180),new Color(.01f,.04f,.07f,.88f));
            if (peak>0)
            {
                PickerText(Area(46,235,74,25),"+"+peak,17,s,SeaGlass,TextAnchor.MiddleRight);
                PickerText(Area(46,369,74,25),"-"+peak,17,s,red,TextAnchor.MiddleRight);
            }
            PickerText(Area(46,302,74,25),"0",17,s,LobbyQuiet,TextAnchor.MiddleRight);
            int divisions=result.Tick>=4*MatchMotion.TickRate ? 4 : 1;
            for (int j=0;j<=divisions;j++)
            {
                uint tick=(uint)((ulong)result.Tick*(uint)j/(uint)divisions);
                float x=TimeX(tick);
                BattleHud.Fill(new Rect(x,plot.y,s,plot.height),new Color(.45f,.68f,.82f,.24f));
                PickerText(new Rect(x-40*s,plot.yMax+4*s,80*s,28*s),Clock(tick),
                    17,s,LobbyQuiet,TextAnchor.MiddleCenter);
                if (result.Tick==0) break;
            }
            BattleHud.Fill(new Rect(plot.x,middle-s*.5f,plot.width,s),LobbyQuiet);
            if (Event.current.type!=EventType.Repaint) return;
            var original=GUI.color;
            for (int i=1;i<history.Count;i++)
            {
                Vector2 a=Point(i-1), b=Point(i);
                long from=history[i-1].Difference, to=history[i].Difference;
                if (from==0 && to==0) continue;
                // Split a lead change exactly at the shared zero axis.
                if (from<0 && to>0 || from>0 && to<0)
                {
                    var crossing=Vector2.Lerp(a,b,(float)from/(from-to));
                    GUI.color=from>0 ? SeaGlass : red;
                    DrawAimLine(a,crossing);
                    a=crossing;
                }
                GUI.color=to>0 || (to==0 && from>0) ? SeaGlass : red;
                DrawAimLine(a,b);
            }
            GUI.color=original;
            var cursor=Point(goldSelection);
            BattleHud.Fill(new Rect(cursor.x-s,plot.y,2*s,plot.height),new Color(1f,.81f,.46f,.58f));
            BattleHud.Fill(new Rect(cursor.x-7*s,cursor.y-7*s,14*s,14*s),PickerInk,true);
            BattleHud.Fill(new Rect(cursor.x-5*s,cursor.y-5*s,10*s,10*s),Sunlight,true);
        }
    }
}

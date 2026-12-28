using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private readonly MatchConclusion conclusion = new MatchConclusion();
        private bool matchPaused, flowLeaving, resultTeams;
        private static string failedRecording;
        private static (string Hero, bool Story, bool Observe)? pendingRematch;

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
                BeginMatch(slot, next.Observe);
                return;
            }
        }

        private static bool RejectedReplay(ReplayTape tape) =>
            failedRecording != null && tape.FinalDigest == failedRecording;

        private void LeaveArena()
        {
            if (flowLeaving) return;
            flowLeaving = true;
            if (replayPlayback?.Diverged == true) failedRecording = lastReplay?.FinalDigest;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private void SetMatchPause(bool paused)
        {
            if (ReadOnlyView) playbackPaused = paused;
            else matchPaused = paused;
            ResetCombatTouch();
            timeBank = 0;
            qaSkipReportFrame = true;
            ResetQaFrameWindow();
            mobileGovernor?.ResetWindow();
            nextDisplayRead = 0;
            StressPlaybackChanged(paused);
            combatAudio?.SetPlaybackPaused(paused);
            environmentAudio?.SetPaused(paused);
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
            var panel = ResultPanel(680,326);
            ResultLine(panel,40,58,Label("UNITY_END_PAUSED"),35,Sunlight);
            ResultLine(panel,112,52,Label("UNITY_END_LEAVE"),21,LobbyCream);
            if (HomeButton(new Rect(panel.x+52*s,panel.y+197*s,232*s,77*s),Label("UNITY_VIEW_MENU"),21,s))
                LeaveArena();
            else if (HomeButton(new Rect(panel.x+298*s,panel.y+197*s,330*s,77*s),
                Label("UNITY_VIEW_RESUME"),24,s,HomeIcon.Swords,true)) SetMatchPause(false);
        }

        private void DrawReadOnlyControls()
        {
            float s = Scale;
            var safe = BattleHud.SafeArea;
            var area = new Rect(safe.center.x-260*s,safe.yMax-125*s,520*s,112*s);
            BattleHud.Fill(area,new Color(.014f,.054f,.09f,.93f));
            string mode = Label(replayPlayback!=null ? "UNITY_REPLAY_MODE" : "UNITY_SPECTATE_MODE");
            if (qaStressScene && qaStress!=null)
            {
                int remaining = (int)System.Math.Ceiling(qaStress.RemainingMs/1000);
                mode = Label("UNITY_QA_STRESS_MODE")+$" · {remaining/60:00}:{remaining%60:00}";
            }
            if (replayPlayback!=null)
            {
                int elapsed = replayPlayback.Frame/MatchMotion.TickRate;
                int total = replayPlayback.FrameCount/MatchMotion.TickRate;
                mode += $"   {elapsed/60:00}:{elapsed%60:00} / {total/60:00}:{total%60:00}";
                BattleHud.Fill(new Rect(area.x,area.y,area.width*replayPlayback.Frame/
                    Mathf.Max(1,replayPlayback.FrameCount),4*s),SeaGlass);
            }
            ResultLine(area,6,36,mode,19,SeaGlass);
            Rect Button(float x,float w) => new Rect(area.x+x*s,area.y+43*s,w*s,60*s);
            if (HomeButton(Button(10,184),Label(playbackPaused?"UNITY_VIEW_RESUME":"UNITY_VIEW_PAUSE"),19,s))
                SetMatchPause(!playbackPaused);
            if (qaStressScene) PickerText(Button(202,108),"1×",21,s,LobbyQuiet,TextAnchor.MiddleCenter);
            else if (HomeButton(Button(202,108),playbackSpeed==1f?"1×":"2×",22,s))
                playbackSpeed = playbackSpeed==1f ? 2f : 1f;
            if (HomeButton(Button(318,192),Label(qaStressScene?"UNITY_QA_STRESS_STOP":"UNITY_VIEW_MENU"),19,s))
            {
                if (qaStressScene) StopStressAndReturn();
                else LeaveArena();
            }
        }

        private void DrawReplayFailure()
        {
            var panel = ResultPanel(706,318);
            ResultLine(panel,40,62,Label("UNITY_REPLAY_DIVERGED"),30,Sunlight);
            ResultLine(panel,106,52,Label("UNITY_END_REPLACE"),21,LobbyCream);
            if (HomeButton(new Rect(panel.center.x-138*Scale,panel.y+193*Scale,276*Scale,77*Scale),
                Label("UNITY_VIEW_MENU"),23,Scale,HomeIcon.None,true)) LeaveArena();
        }

        private void DrawResult()
        {
            if (qaStressScene)
            {
                BattleHud.Text(new Rect(BattleHud.SafeArea.x,BattleHud.SafeArea.center.y-20*Scale,BattleHud.SafeArea.width,40*Scale),
                    Label("UNITY_QA_STRESS_NEXT"),Mathf.RoundToInt(20*Scale),Color.white);
                return;
            }
            float s = Scale;
            var panel = ResultPanel(1000,658);
            var outcome = MatchConclusion.Outcome(sim.WinningTeam,sim.LocalTeam,ReadOnlyView);
            ResultLine(panel,23,65,Label(outcome),42,Sunlight);
            int seconds = (int)sim.TickIndex / MatchMotion.TickRate;
            string reason = Label(sim.FinalResult?.CoreDestroyed==true?"RESULT_CORE_DESTROYED":"RESULT_TIME_LIMIT");
            ResultLine(panel,86,40,$"{seconds/60:00}:{seconds%60:00}   ·   "+reason,22,LobbyCream);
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
                    pendingRematch = (localKit.id,storyMatch,spectatorMode);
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
            if (HomeButton(new Rect(panel.center.x-176*s,panel.y+(story.Length>0?462:428)*s,352*s,61*s),
                Label("UNITY_END_TEAMS"),20,s,HomeIcon.Stats)) resultTeams = true;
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

        private void DrawResultTeams(Rect panel)
        {
            float s = Scale;
            for (int team=0;team<2;team++)
            {
                float x = panel.x+(team==0?43:508)*s;
                Color tint = team==0 ? SeaGlass : new Color(1f,.60f,.53f);
                Rect Cell(float left,float y,float w) => new Rect(x+left*s,panel.y+y*s,w*s,43*s);
                PickerText(Cell(0,136,450),Label(team==0?"UNITY_END_BLUE":"UNITY_END_RED")+"   "+sim.Score(team),
                    25,s,tint,TextAnchor.MiddleCenter);
                void Numbers(float y,string kda,string damage,string gold,int font,Color color)
                {
                    PickerText(Cell(138,y,112),kda,font,s,color,TextAnchor.MiddleCenter);
                    PickerText(Cell(255,y,95),damage,font,s,color,TextAnchor.MiddleCenter);
                    PickerText(Cell(355,y,90),gold,font,s,color,TextAnchor.MiddleCenter);
                }
                Numbers(176,"K / D / A",Label("UNITY_END_DAMAGE"),Label("RESULT_GOLD"),16,LobbyQuiet);
                int row = 0;
                for (int i=0;i<sim.PlayerCount;i++)
                {
                    if (sim.PlayerAt(i).Hero.Spec.Team!=team) continue;
                    bool local = !ReadOnlyView && i==playerIndex;
                    var r = sim.ResultRow(i);
                    float y = 217+row++*47;
                    BattleHud.Fill(Cell(0,y,450),local ? new Color(.36f,.25f,.10f) : new Color(.021f,.06f,.10f,.8f));
                    PickerText(Cell(10,y,122),resultNames[i],19,s,local ? Sunlight : tint);
                    Numbers(y,$"{r.Kills}/{r.Deaths}/{r.Assists}",r.Damage.ToString(),sim.ResultGold(i).ToString(),19,LobbyCream);
                }
            }
            if (!ReadOnlyView && HomeButton(new Rect(panel.center.x-155*s,panel.y+465*s,310*s,61*s),
                Label("UNITY_END_SUMMARY"),21,s)) resultTeams = false;
        }
    }
}

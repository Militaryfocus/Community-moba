using System;
using UnityEngine;
using Rubezh.Simulation;
using N2=System.Numerics.Vector2;
using Sample=Rubezh.Preview.ReplayReview.Sample;
using Clip=Rubezh.Preview.ReplayReview.Clip;
using Status=Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private ReplayReview review;
        private ReplayTape reviewTape;
        private int reviewMarker,reviewIndex,reviewCursor,attemptIndex;
        private bool reviewOpen,secondChanceActive,attemptReady,attemptEnded,attemptRejected;
        private bool directorOneStep,directorClean,directorCapture,directorAims;
        private int loopFrom=-1,loopEnd=-1;
        private int aimFrame;
        private N2 aimFrom,aimTo,directorOrigin;
        private float directorNoteUntil;
        private Sample attemptResult;
        private string directorNote;
        private int reviewOverlap;
        private readonly int[] reviewLaneTime=new int[4];
        private const int ClockRate=MatchMotion.TickRate;

        // A fresh scene gives a fresh match, pools and fog. Only carry immutable
        // tape identity, the original ledger and the requested cut across it.
        private sealed class DirectorRequest
        {
            internal ReplayTape Tape;
            internal ReplayReview Ledger;
            internal int Index,Loop=-1,Seat,Watch=-1;
            internal int Overlap;
            internal float Speed;
            internal bool TakeOver,Aims;
        }
        private static DirectorRequest directorPending;
        private DirectorRequest directorSeek;
        private static string DirectorTime(int frame)
        {
            int sec=frame/ClockRate;
            return $"{sec/60:00}:{sec%60:00}";
        }

        private Sample LocalSample()
        {
            var p=sim.PlayerAt(playerIndex);
            var row=sim.ResultRow(playerIndex);
            bool dash=false;
            if(p.Alive && !sim.HeroCastLocked(playerIndex) &&
                (sim.VisualStatus(playerIndex)&(Status.Root|Status.Stun|Status.Taunt))==0 && localKit!=null)
                for(int slot=1;slot<=localKit.skills.Length && slot<=3;slot++)
                    if(localKit.skills[slot-1].kind=="dash" && sim.SkillUnlocked(playerIndex,slot) &&
                       sim.SkillCooldown(slot)<=0 && sim.CanFundSkill(playerIndex,slot))
                    {dash=true;break;}
            var audit=sim.CombatAuditAt(playerIndex);
            int balance=sim.Economy?.Gold(playerIndex)??0;
            int spent=(sim.Economy?.TotalGold(playerIndex)??0)-balance;
            return new Sample((int)sim.TickIndex,p.Hero.Position,p.Alive?p.Health:0,row.Damage,
                audit.Taken,row.Kills,row.Assists,dash,balance,spent,audit.ControlOverlaps,audit.NeutralDamage,
                p.Shield,new System.Numerics.Vector3(sim.SkillCooldown(1),sim.SkillCooldown(2),sim.SkillCooldown(3)));
        }

        private void BeginDirector()
        {
            var pending=directorPending;
            directorPending=null;
            if(qaStressScene || practice!=null || storyMatch || spectatorMode)return;
            reviewTape=replayPlayback!=null?lastReplay:recording;
            if(reviewTape==null)return;
            if(!reviewTape.BotMatch)
            {
                review=new ReplayReview(ClockRate,LocalSample());
                if(replayPlayback!=null)replayPlayback.VerifiedTick+=ReadReviewFrame;
            }
            if(replayPlayback==null || pending==null || pending.Tape!=reviewTape)return;
            if(pending.Watch>=0)
            {
                if(pending.TakeOver || !replayPlayback.SeekLoopStart(pending.Watch))return;
                observerIndex=playerIndex;
            }
            else if(pending.Loop>=0)
            {
                if(!replayPlayback.SeekLoopStart(pending.Loop))return;
                observerIndex=pending.Seat;
                loopFrom=pending.Loop;
                loopEnd=Math.Min(replayPlayback.FrameCount,loopFrom+5*ClockRate);
            }
            else
            {
                if(pending.Ledger==null || pending.Ledger.LastTick!=reviewTape.FrameCount ||
                   (uint)pending.Index>=(uint)pending.Ledger.Events.Count)return;
                var clip=pending.Ledger.Events[pending.Index];
                if(clip.Marker>=0)
                {
                    if(!replayPlayback.SeekHighlight(clip.Marker))return;
                }
                else if(pending.TakeOver || !replayPlayback.SeekLoopStart(clip.Anchor.Tick))return;
                observerIndex=playerIndex;
            }
            directorSeek=pending;
            playbackSpeed=pending.Speed;
            directorAims=pending.Aims;
            SetMatchPause(true);
            // Even a zero-frame lead-in waits for the next update. BeginMatch
            // must finish creating geometry and resetting controls first.
        }

        private void ReadReviewFrame()
        {
            var now=LocalSample();
            int marker=-1;
            while(reviewMarker<reviewTape.MarkerCount && reviewTape.MarkerAt(reviewMarker).Tick<=now.Tick)
            {
                var m=reviewTape.MarkerAt(reviewMarker);
                if(m.Tick==now.Tick && m.Has(ReplayEvent.Death))marker=reviewMarker;
                reviewMarker++;
            }
            int lane=-1;
            bool affordable=false;
            if(now.Health>0 && now.Tick%ClockRate==0)
            {
                lane=minimap.ReviewLane(now.Position);
                if(sim.CanShop(playerIndex) && sim.Economy is {} wallet)
                    for(int i=0;i<wallet.Items.Count;i++)
                    {
                        var item=wallet.Items[i];
                        if(item.price<=0 || item.id<=0)continue;
                        var offer=wallet.Offer(playerIndex,item.id);
                        if(offer.Cost<=0 || offer.Reason!=MatchEconomy.Refusal.None)continue;
                        affordable=true;
                        break;
                    }
            }
            review.Push(now,marker,lane,affordable);
            reviewOverlap=now.Overlaps;
        }

        private bool HasReview=>review!=null && review.LastTick>0 && !secondChanceActive;
        private bool ReviewCompatible=>reviewTape==lastReplay && reviewTape?.Complete==true &&
            !reviewTape.BotMatch && recording==null && !RejectedReplay(reviewTape);

        private void RunClip(bool takeOver)
        {
            if(flowLeaving || !ReviewCompatible || !CompatibleReplay(reviewTape) ||
                reviewIndex<0 || reviewIndex>=review.Events.Count)return;
            var clip=review.Events[reviewIndex];
            if(takeOver && !clip.CanRetry)return;
            directorPending=new DirectorRequest{ Tape=reviewTape,Ledger=review,Index=reviewIndex,
                TakeOver=takeOver,Speed=1,Overlap=reviewOverlap };
            OpenLastReplay();
        }

        private void WatchReviewCursor()
        {
            if(flowLeaving || !ReviewCompatible || !CompatibleReplay(reviewTape))return;
            directorPending=new DirectorRequest{ Tape=reviewTape,Watch=review.AnchorTick(reviewCursor),Speed=1 };
            OpenLastReplay();
        }

        private void FinishDirectorSeek()
        {
            if(directorSeek==null || replayPlayback==null || replayPlayback.Seeking.HasValue)return;
            var request=directorSeek;
            directorSeek=null;
            if(replayPlayback.Diverged)return;
            if(!request.TakeOver)
            {
                if(qaApplicationFocused && !qaApplicationPaused)SetMatchPause(false);
                return;
            }
            var clip=request.Ledger.Events[request.Index];
            // Verified ticks, milestones and checkpoints plus an exact check
            // of the human hero at the handoff. No command from this frame
            // has been executed yet. Track no progress or history thereafter.
            if(!clip.Anchor.Matches(LocalSample()) || !replayPlayback.TakeControl(clip.Marker))
            {
                attemptRejected=true;
                return;
            }
            secondChanceActive=true;
            replayPlayback=null;
            playbackPaused=false;
            playbackSpeed=1;
            review=request.Ledger;
            reviewOverlap=request.Overlap;
            reviewIndex=attemptIndex=request.Index;
            observerIndex=deathSpectateIndex=-1;
            minimap.CancelInput();
            if(minimap.Expanded)minimap.ToggleExpanded();
            minimap.FollowHero();
            economyOverlay.QuickEnabled=true;
            ResetLedger();
            sim.LocalImpact+=NoteImpact;
            attemptReady=true;
            SetMatchPause(true);
        }

        private bool DirectorStep()
        {
            if(!directorOneStep)return false;
            directorOneStep=false;
            return replayPlayback!=null && playbackPaused;
        }

        private bool StopDirectorClock()
        {
            if(secondChanceActive)
            {
                if(sim.TickIndex<review.Events[reviewIndex].End.Tick && !sim.Ended)return false;
                attemptResult=LocalSample();
                attemptEnded=true;
                SetMatchPause(true);
                return true;
            }
            if(replayPlayback==null)return false;
            int frame=replayPlayback.Frame;
            if(directorAims && !lastReplay.BotMatch && frame>0)
            {
                var command=lastReplay.FrameAt(frame-1);
                int slot=command.CastBolt?1:command.Skill;
                N2? aim=command.CastBolt?command.BoltAim:command.ExtraAim;
                if(slot>0 && sim.SkillCue(slot)==sim.TickIndex &&
                   aim is N2 direction && direction.LengthSquared()>.0001f)
                {
                    aimFrom=directorOrigin;
                    aimTo=aimFrom+N2.Normalize(direction)*4;
                    aimFrame=frame;
                }
            }
            if(loopFrom<0 || frame<loopEnd || replayPlayback.Diverged || flowLeaving)return false;
            directorPending=new DirectorRequest{Tape=lastReplay,Loop=loopFrom,Speed=playbackSpeed,
                Seat=observerIndex,Aims=directorAims};
            OpenLastReplay();
            return true;
        }

        private bool UpdateDirector()
        {
            if(flowLeaving)return true;
            bool back=Input.GetKeyDown(KeyCode.Escape);
            if(reviewOpen)
            {
                if(back)CloseReview();
                return true;
            }
            if(directorSeek!=null && replayPlayback?.Seeking==null)FinishDirectorSeek();
            if(attemptReady || attemptEnded || attemptRejected)
            {
                if(back)LeaveArena();
                return true;
            }
            if(directorCapture)return true;
            if(directorClean && (back || Input.GetMouseButtonDown(0) ||
               Input.touchCount>0 && Input.GetTouch(0).phase==TouchPhase.Began))
            {
                directorClean=false;
                return true;
            }
            return false;
        }

        private bool DrawDirectorOverlay()
        {
            if(reviewOpen){DrawReview();return true;}
            if(attemptReady || attemptEnded || attemptRejected){DrawAttempt();return true;}
            if(directorCapture || directorClean && !sim.Ended)return true;
            if(secondChanceActive && !matchPaused && !sim.Ended)
            {
                var safe=BattleHud.SafeArea;
                var box=new Rect(safe.center.x-128*Scale,safe.yMax-46*Scale,256*Scale,36*Scale);
                float left=(review.Events[reviewIndex].End.Tick-(int)sim.TickIndex)/(float)ClockRate;
                BattleHud.Fill(box,PickerInk);
                PickerText(box,EpochText("DIR_DRILL")+"   "+left.ToString("0.0"),18,Scale,Sunlight,TextAnchor.MiddleCenter);
            }
            return false;
        }

        private void DrawAttempt()
        {
            var panel=ResultPanel(870,470);
            float s=Scale;
            Rect A(float x,float y,float w,float h=60)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            if(attemptRejected)
            {
                ResultLine(panel,102,60,Label("UNITY_REPLAY_DIVERGED"),25,Sunlight);
                if(HomeButton(A(220,300,430),Label("UNITY_VIEW_MENU"),21,s))LeaveArena();
                return;
            }
            var clip=review.Events[reviewIndex];
            ResultLine(panel,17,56,EpochText("DIR_RETRY")+"    "+DirectorTime(clip.Anchor.Tick)+"  →  "+
                DirectorTime(clip.End.Tick),30,Sunlight);
            ResultLine(panel,72,43,EpochText("DIR_PRIVATE"),19,LobbyQuiet);
            if(attemptReady)
            {
                ResultLine(panel,143,58,resultNames[playerIndex]+"     "+EpochText("DIR_HP")+"  "+clip.Anchor.Health.ToString("0"),26,SeaGlass);
                ResultLine(panel,222,58,EpochText(clip.DashBeforeDeath?"DIR_ADVISE_DASH":"DIR_ADVISE_ESCAPE"),21,LobbyCream);
                if(HomeButton(A(60,343,236,72),Label("UNITY_VIEW_MENU"),20,s))LeaveArena();
                if(HomeButton(A(310,343,500,72),EpochText("DIR_TRY"),23,s,gold:true))
                {attemptReady=false;SetMatchPause(false);}
                return;
            }
            void Cell(int col,int row,string text,Color color)
            {
                var bounds=A(45+col*259,126+row*48,253,43);
                BattleHud.Fill(bounds,PickerInk);
                PickerText(bounds,text,20,s,color,TextAnchor.MiddleCenter);
            }
            Cell(1,0,EpochText("DIR_ORIGINAL"),Sunlight);
            Cell(2,0,EpochText("DIR_RETAKE"),SeaGlass);
            Cell(0,1,EpochText("DIR_HP"),LobbyQuiet);
            Cell(0,2,Label("UNITY_END_DAMAGE"),LobbyQuiet);
            Cell(0,3,Label("UNITY_REVIEW_TAKEN"),LobbyQuiet);
            void Measures(int col,Sample attempt)
            {
                Cell(col,1,attempt.Health.ToString("0"),attempt.Health>0?SeaGlass:new Color(1,.58f,.41f));
                Cell(col,2,(attempt.Dealt-clip.Anchor.Dealt).ToString(),LobbyCream);
                Cell(col,3,(attempt.Taken-clip.Anchor.Taken).ToString("0"),LobbyCream);
            }
            Measures(1,clip.End);Measures(2,attemptResult);
            if(attemptResult.Tick<clip.End.Tick)ResultLine(panel,319,35,EpochText("DIR_EARLY"),17,LobbyQuiet);
            if(HomeButton(A(43,360,232,69),Label("UNITY_VIEW_MENU"),20,s))LeaveArena();
            if(HomeButton(A(289,360,258,69),EpochText("DIR_REVIEW"),20,s))OpenReview(false);
            if(HomeButton(A(562,360,265,69),EpochText("DIR_TRY"),20,s,gold:true))RunClip(true);
        }

        private bool DirectorBlocks(Vector2 p)
        {
            if(replayPlayback==null || minimap.Expanded)return false;
            var safe=BattleHud.SafeArea;
            return Mathf.Abs(p.x-safe.center.x)<491*Scale && p.y>safe.yMax-205*Scale;
        }

        private void DrawDirectorTools(Rect strip,bool seeking)
        {
            float s=Scale;
            Rect Button(bool right,int y)=>new Rect(right?strip.xMax+10*s:strip.x-220*s,strip.yMax-(57+y*59)*s,210*s,54*s);
            if(seeking)
            {
                if(directorSeek!=null && HomeButton(Button(false,0),Label("UNITY_REPLAY_STOP"),18,s))CancelDirectorSeek();
                return;
            }
            if(minimap.Expanded)return;
            if(HomeButton(Button(false,0),EpochText("DIR_STEP"),18,s))
            {SetMatchPause(true);directorOneStep=true;}
            if(HomeButton(Button(false,1),EpochText(loopFrom>=0?"DIR_UNLOOP":"DIR_LOOP"),18,s,gold:loopFrom>=0))
            {
                if(loopFrom>=0)loopFrom=loopEnd=-1;
                else
                {
                    loopFrom=replayPlayback.Frame;
                    loopEnd=Math.Min(replayPlayback.FrameCount,loopFrom+5*ClockRate);
                    SetMatchPause(false);
                }
            }
            if(HomeButton(Button(false,2),EpochText("DIR_CAMERA"),18,s))
            {minimap.FollowHero();HandleCameraControl();}
            if(HomeButton(Button(true,0),EpochText("DIR_SHOT"),18,s))
            {
                SetMatchPause(true);
                directorCapture=true;
                StartCoroutine(CaptureDirector());
            }
            if(HomeButton(Button(true,1),EpochText("DIR_HIDE"),17,s))directorClean=true;
            if(!lastReplay.BotMatch && HomeButton(Button(true,2),EpochText("DIR_AIM"),18,s,gold:directorAims))
                directorAims=!directorAims;
            if(Event.current.type!=EventType.Repaint)return;
            var message=new Rect(strip.x,strip.y-42*s,strip.width,39*s);
            string tip=directorNoteUntil>Time.unscaledTime?directorNote:
                loopFrom>=0?EpochText("DIR_REBUILD")+"  "+DirectorTime(loopFrom)+"–"+DirectorTime(loopEnd):
                playbackPaused?"# "+replayPlayback.Frame+"   ·   "+EpochText("DIR_FOG"):"";
            if(tip.Length>0)
            {
                BattleHud.Fill(message,PickerInk);
                PickerText(message,tip,16,s,SeaGlass,TextAnchor.MiddleCenter);
            }
            if(directorAims && aimFrame>0 && replayPlayback.Frame-aimFrame<ClockRate/2)
            {
                var a=AimScreen(aimFrom);
                var b=AimScreen(aimTo);
                if(!BattleHud.SafeArea.Contains(a) || !BattleHud.SafeArea.Contains(b))return;
                var old=GUI.color;
                GUI.color=Sunlight;
                var d=(b-a).normalized;
                var side=new Vector2(d.y,-d.x);
                DrawAimLine(a,b);
                DrawAimLine(b,b-d*15*s+side*7*s);
                DrawAimLine(b,b-d*15*s-side*7*s);
                GUI.color=old;
            }
        }

        private void CancelDirectorSeek()
        {
            highlightSeeking=false;
            directorSeek=null;
            replayPlayback.CancelSeek();
            loopFrom=loopEnd=-1;
        }

        private System.Collections.IEnumerator CaptureDirector()
        {
            // Wait through one completely clean GUI frame, even when the
            // capture was requested during an IMGUI input event.
            yield return null;
            yield return new WaitForEndOfFrame();
            if(!flowLeaving && qaApplicationFocused && !qaApplicationPaused && replayPlayback!=null)
            {
                CaptureChampion(new Rect(0,0,Screen.width,Screen.height),"Arena-Frame");
                directorNote=saveNote;
                directorNoteUntil=Time.unscaledTime+3;
            }
            directorCapture=false;
        }

        private void CloseReview()
        {
            reviewOpen=false;
            if(secondChanceActive)reviewIndex=attemptIndex;
        }

        private void OpenReview(bool reset)
        {
            reviewOpen=true;
            PrepareReviewComparison();
            if(reset)
            {
                reviewIndex=review.LastDeath>=0?review.LastDeath:review.Events.Count-1;
                reviewCursor=review.LastTick;
            }
            else reviewCursor=reviewIndex>=0?review.Events[reviewIndex].End.Tick:review.LastTick;
            RebuildTrail();
        }

        private bool reviewComparison;
        private int reviewPrevious;
        private string currentKda,previousKda,currentIncome,previousIncome;

        // Only compare the personal recording linked to the newest saved
        // result. A spectator, older imported tape or drill cannot be scored.
        private void PrepareReviewComparison()
        {
            reviewComparison=false;
            reviewPrevious=0;
            if(!ReviewCompatible || !CanReplayHistory(0))return;
            var rows=Journal.Recent;
            if(rows.Count<2)return;
            var now=rows[rows.Count-1];
            if(now.Hero!=localKit.id || now.Seconds!=Math.Max(1,review.LastTick/ClockRate))return;
            long kills=0,deaths=0,assists=0,gold=0,seconds=0;
            for(int i=rows.Count-2;i>=0 && reviewPrevious<10;i--)
            {
                var game=rows[i];
                if(game.Hero!=now.Hero)continue;
                reviewPrevious++;
                kills+=game.Kills;
                deaths+=game.Deaths;
                assists+=game.Assists;
                gold+=game.Gold;
                seconds+=game.Seconds;
            }
            if(reviewPrevious==0)return;
            string Kda(long k,long d,long a)=>((k+a)/(double)Math.Max(1,d)).ToString("0.00");
            currentKda=Kda(now.Kills,now.Deaths,now.Assists);
            previousKda=Kda(kills,deaths,assists);
            currentIncome=(60.0*now.Gold/now.Seconds).ToString("0");
            previousIncome=(60.0*gold/seconds).ToString("0");
        }

        private bool showHeat=true;
        private Texture2D reviewOverlay;
        private const int TrailSide=256;
        private readonly int[] residence=new int[32*32];
        private Color32[] trailInk;

        // Static terrain + own movements only. Bake on user input, not on
        // every repaint. Do not join the death and respawn positions.
        private void RebuildTrail()
        {
            const int size=TrailSide;
            var rect=new Rect(0,0,size-1,size-1);
            if(reviewOverlay==null)
            {
                reviewOverlay=new Texture2D(size,size,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
                trailInk=new Color32[size*size];
            }
            review.LanesUntil(reviewCursor,reviewLaneTime);
            Array.Clear(trailInk,0,trailInk.Length);
            Array.Clear(residence,0,residence.Length);
            int peak=0;
            void Spot(Vector2 p,Color ink)
            {
                int x=Mathf.Clamp(Mathf.RoundToInt(p.x),1,size-2);
                int y=Mathf.Clamp(Mathf.RoundToInt(p.y),1,size-2);
                for(int v=-1;v<=1;v++)
                for(int u=-1;u<=1;u++)trailInk[(size-1-y+v)*size+x+u]=ink;
            }
            var prev=Vector2.zero;
            bool drawing=false;
            foreach(var sample in review.Trail)
            {
                if(sample.Tick>reviewCursor)break;
                if(sample.Health<=0){drawing=false;continue;}
                var at=minimap.Pixel(sample.Position,rect);
                if(showHeat)
                {
                    int x=Mathf.Clamp((int)(at.x/8),0,31);
                    int y=Mathf.Clamp((int)(at.y/8),0,31);
                    peak=Math.Max(peak,++residence[y*32+x]);
                }
                else
                {
                    int n=drawing?Mathf.Clamp(Mathf.CeilToInt((at-prev).magnitude),1,256):1;
                    var ink=Color.Lerp(SeaGlass,Sunlight,sample.Tick/(float)Math.Max(1,reviewCursor));
                    for(int i=1;i<=n;i++)Spot(Vector2.Lerp(prev,at,i/(float)n),ink);
                    drawing=true;
                }
                prev=at;
            }
            if(showHeat)
            for(int i=0;i<residence.Length;i++)
            {
                if(residence[i]==0)continue;
                float ratio=Mathf.Sqrt(residence[i]/(float)peak);
                var tint=Color.Lerp(new Color(.2f,.94f,.99f,.38f),new Color(1,.37f,.1f,.96f),ratio);
                for(int v=0;v<8;v++)
                for(int u=0;u<8;u++)trailInk[(size-1-(i/32*8+v))*size+i%32*8+u]=tint;
            }
            reviewOverlay.SetPixels32(trailInk);
            reviewOverlay.Apply(false,false);
        }

        private void SelectReview(int index)
        {
            reviewIndex=index;
            reviewCursor=review.Events[index].End.Tick;
            RebuildTrail();
        }

        private void DrawReview()
        {
            var panel=ResultPanel(1000,658);
            float s=Scale;
            Rect A(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            void Hint(float y,string text,Color color,float size=18f)=>
                PickerText(A(460,y,499,41),text,size,s,color,TextAnchor.MiddleCenter);
            if(HomeButton(A(36,24,164,58),Label("LEG_BACK"),20,s)){CloseReview();return;}
            PickerText(A(212,24,245,58),resultNames[playerIndex],26,s,Sunlight,TextAnchor.MiddleCenter);
            if(lobbyMapRoles && HomeButton(A(467,24,215,58),EpochText("DIR_DRILL"),19,s,HomeIcon.Practice))
            {
                string hero=heroKits[activeHeroSlot].id;
                int task=reviewIndex>=0 && (review.Events[reviewIndex].DashBeforeDeath ||
                    review.Events[reviewIndex].Overlap)?1:0;
                ReloadPractice(new PracticeOptions{Slot=activeHeroSlot,Level=8,
                    Mode=OfflineSkirmish.TrialMode(hero,task),Personal=false,Trial=task});
                return;
            }
            bool heat=PickerTab(A(697,24,127,58),EpochText("DIR_HEAT"),s,showHeat);
            bool line=PickerTab(A(831,24,132,58),EpochText("DIR_TRAIL"),s,!showHeat);
            if(heat && !showHeat || line && showHeat){showHeat=heat;RebuildTrail();}
            var map=A(39,100,396,396);
            // The marker is the player's own location, including on assists.
            // Picking it never turns a redacted target into a map coordinate.
            Vector2 tap=Event.current.mousePosition;
            if(HomeHit(map))
            {
                int best=-1;
                float limit=24*s;
                for(int i=0;i<review.Events.Count;i++)
                {
                    var item=review.Events[i];
                    if(item.End.Tick>reviewCursor)break;
                    float distance=Vector2.Distance(tap,minimap.Pixel(item.End.Position,map));
                    if(distance>limit)continue;
                    best=i;
                    limit=distance;
                }
                if(best>=0)SelectReview(best);
            }
            if(Event.current.type==EventType.Repaint)
            {
                GUI.DrawTexture(map,minimap.TerrainTexture());
                GUI.DrawTexture(map,reviewOverlay);
                for(int i=0;i<review.Events.Count;i++)
                {
                    var item=review.Events[i];
                    if(item.End.Tick>reviewCursor)break;
                    var mark=minimap.Pixel(item.End.Position,map);
                    if(i==reviewIndex)BattleHud.Fill(BattleHud.Centered(mark,22*s),Color.white,true);
                    BattleHud.Fill(BattleHud.Centered(mark,16*s),PickerInk,true);
                    BattleHud.Fill(BattleHud.Centered(mark,11*s),item.Death?Red:item.Fight?SeaGlass:
                        item.Neutral?Sunlight:new Color(.8f,.58f,1f),true);
                }
            }
            PickerText(A(36,498,115,40),Label("RESULT_DEATHS"),16,s,new Color(1,.53f,.44f),TextAnchor.MiddleCenter);
            PickerText(A(152,498,175,40),EpochText("DIR_FIGHT"),16,s,SeaGlass,TextAnchor.MiddleCenter);
            PickerText(A(329,498,110,40),Label("UNITY_REVIEW_NEUTRALS"),16,s,Sunlight,TextAnchor.MiddleCenter);
            var track=A(39,543,396,61);
            BattleHud.Fill(track,PickerInk);
            BattleHud.Fill(A(39,543,396f*reviewCursor/review.LastTick,4),Sunlight);
            PickerText(track,DirectorTime(reviewCursor)+"  /  "+DirectorTime(review.LastTick),21,s,LobbyCream,TextAnchor.MiddleCenter);
            float cursor=Event.current.mousePosition.x;
            if(HomeHit(track))
            {
                reviewCursor=Mathf.Clamp(Mathf.RoundToInt((cursor-track.x)/track.width*review.LastTick),0,review.LastTick);
                reviewIndex=-1;
                // Seeking across long quiet stretches should not select a
                // death minutes away from the timestamp under the finger.
                for(int i=0;i<review.Events.Count && review.Events[i].End.Tick<=reviewCursor;i++)
                    if(reviewCursor-review.Events[i].End.Tick<=ClockRate)reviewIndex=i;
                RebuildTrail();
            }
            PickerText(A(36,605,401,32),EpochText("DIR_SCRUB"),16,s,LobbyQuiet,TextAnchor.MiddleCenter);
            BattleHud.Fill(A(456,100,508,206),PickerInk);
            if(reviewPrevious>0)
            {
                if(PickerTab(A(457,100,253,47),EpochText("DIR_COACH"),s,!reviewComparison))reviewComparison=false;
                if(PickerTab(A(711,100,252,47),Label("EP_COMPARE"),s,reviewComparison))reviewComparison=true;
            }
            else Hint(106,EpochText("DIR_COACH"),Sunlight,23);
            void Advice(float y,string key,int count,bool dash)
            {
                int index=review.NextAdvice(reviewIndex,dash);
                var rect=A(467,y,486,47);
                if(index>=0 && HomeHit(rect))SelectReview(index);
                string text=EpochText(key)+"   "+count+(index>=0?"    ›":"");
                PickerText(rect,text,18,s,index<0?LobbyQuiet:dash?LobbyCream:new Color(.8f,.58f,1f),TextAnchor.MiddleCenter);
            }
            if(reviewComparison)
            {
                void Metric(int row,string title,string current,string prior)
                {
                    float y=152+row*49;
                    PickerText(A(465,y,179,45),title,18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                    PickerText(A(648,y,113,45),current,19,s,SeaGlass,TextAnchor.MiddleCenter);
                    PickerText(A(765,y,191,45),prior,18,s,LobbyCream,TextAnchor.MiddleCenter);
                }
                Metric(0,resultNames[playerIndex],Label("DRILL_NOW"),Label("PLAN_RECENT")+" · "+reviewPrevious);
                Metric(1,"KDA",currentKda,previousKda);
                Metric(2,Label("UNITY_REVIEW_RATE"),currentIncome,previousIncome);
            }
            else
            {
                Advice(148,"DIR_DASH",review.DeathsWithDash,true);
                Advice(197,"DIR_OVERLAP",reviewOverlap,false);
                var shop=A(467,246,486,47);
                if(review.ShopRun>0 && HomeHit(shop))
                {
                    reviewIndex=-1;
                    reviewCursor=review.ShopAt;
                    RebuildTrail();
                }
                PickerText(shop,EpochText("DIR_SHOP")+"   "+review.ShopRun+
                    (review.ShopRun>0?"   ·   "+DirectorTime(review.ShopAt)+"   ›":""),18,s,
                    review.ShopRun>0?LobbyCream:LobbyQuiet,TextAnchor.MiddleCenter);
            }
            for(int i=0;i<3;i++)
            {
                string lane=PositionLabel(i==0?ArenaRole.Exp:i==1?ArenaRole.Mid:ArenaRole.Gold);
                PickerText(A(457+i*170,307,166,43),lane+"  "+DirectorTime(ClockRate*reviewLaneTime[i]),17,s,SeaGlass,TextAnchor.MiddleCenter);
            }
            if(review.Events.Count>0)
            {
                bool prev=HomeButton(A(457,365,76,59),"<",26,s);
                bool next=HomeButton(A(887,365,76,59),">",26,s);
                if(prev || next)
                {
                    int n=review.Events.Count;
                    SelectReview(reviewIndex<0?(prev?n-1:0):(reviewIndex+(prev?n-1:1))%n);
                }
            }
            if(reviewIndex<0)
            {
                bool buying=review.ShopRun>0 && reviewCursor==review.ShopAt;
                PickerText(A(540,361,342,66),DirectorTime(reviewCursor)+"   ·   "+EpochText(buying?"DIR_SHOP":"DIR_NONE")+
                    (buying?"   "+review.ShopRun:""),18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                Hint(445,EpochText(buying?"DIR_ADVISE_SHOP":"DIR_ADVISE_MAP"),SeaGlass);
                if(ReviewCompatible && HomeButton(A(550,541,320,72),Label("UNITY_LOBBY_REPLAY"),19,s))
                    WatchReviewCursor();
                return;
            }
            var clip=review.Events[reviewIndex];
            string kind=clip.Death?Label("UNITY_REPLAY_DEATH"):clip.Fight?EpochText("DIR_FIGHT"):
                clip.Neutral?Label("UNITY_REVIEW_NEUTRALS"):EpochText("DIR_OVERLAP");
            PickerText(A(540,361,342,66),$"{reviewIndex+1}/{review.Events.Count}   {DirectorTime(clip.End.Tick)}   {kind}",19,s,Sunlight,TextAnchor.MiddleCenter);
            string damage=clip.Neutral && !clip.Fight && !clip.Death?
                Label("UNITY_REVIEW_NEUTRALS")+"   "+(clip.End.Neutral-clip.Anchor.Neutral).ToString("0"):
                Label("UNITY_END_DAMAGE")+"   "+(clip.End.Dealt-clip.Anchor.Dealt);
            Hint(434,DirectorTime(clip.Anchor.Tick)+"   ·   "+damage+"     "+
                Label("UNITY_REVIEW_TAKEN")+"   "+(clip.End.Taken-clip.Anchor.Taken).ToString("0"),LobbyCream);
            string key=clip.DashBeforeDeath?"DIR_ADVISE_DASH":clip.Overlap?"DIR_ADVISE_CC":
                clip.Death?"DIR_ADVISE_ESCAPE":"DIR_ADVISE_MAP";
            Hint(477,EpochText(key),SeaGlass);
            if(!ReviewCompatible){Hint(553,EpochText("DIR_INCOMPATIBLE"),LobbyQuiet);return;}
            if(HomeButton(A(457,541,219,72),Label("UNITY_LOBBY_REPLAY"),19,s))RunClip(false);
            if(clip.CanRetry)
            {
                if(HomeButton(A(688,541,274,72),EpochText("DIR_RETRY"),19,s,gold:true))RunClip(true);
            }
            else PickerText(A(688,541,274,72),EpochText(clip.Death?"DIR_INCOMPATIBLE":"DIR_CHOOSE"),
                16,s,LobbyQuiet,TextAnchor.MiddleCenter);
        }
    }
}

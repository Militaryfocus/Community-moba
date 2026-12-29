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
        private int aimFrame,markA=-1;
        private bool cameraChoices,cameraWasPaused;
        private readonly (int frame,N2 from,N2 to)[] visibleAngles=new (int,N2,N2)[10];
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
            internal int Index,Loop=-1,Until=-1,Seat,Watch=-1;
            internal int Overlap;
            internal float Speed;
            internal bool TakeOver,Aims,Paused;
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
            int blocked=0;
            N2 exitDirection=default;
            if(p.Alive&&localKit!=null)
            {
                for(int slot=1;slot<=localKit.skills.Length&&slot<=3;slot++)
                {
                    if(localKit.skills[slot-1].kind!="dash"||!sim.SkillUnlocked(playerIndex,slot)||sim.SkillCooldown(slot)>0)continue;
                    if(sim.HeroCastLocked(playerIndex)||(sim.VisualStatus(playerIndex)&(Status.Root|Status.Stun|Status.Taunt))!=0)
                    {blocked=1;continue;}
                    if(!sim.CanFundSkill(playerIndex,slot)){blocked=2;continue;}
                    var origin=p.Hero.Position;
                    N2 toward=default;
                    float nearest=17f*17f;
                    for(int i=0;i<sim.PlayerCount;i++)
                    {
                        if(!sim.CanSeeHero(sim.LocalTeam,i))continue;
                        var other=sim.PlayerAt(i);
                        if(!other.Alive||other.Hero.Spec.Team==sim.LocalTeam)continue;
                        var offset=other.Hero.Position-origin;
                        if(offset.LengthSquared()>=nearest)continue;
                        nearest=offset.LengthSquared();toward=offset;
                    }
                    if(toward.LengthSquared()<.0001f){blocked=3;continue;}
                    // Only observable threats, and only legal landings from the live preview.
                    var away=-N2.Normalize(toward);
                    for(int k=0;k<5;k++)
                    {
                        float a=((k+1)/2)*(k%2==1?1:-1)*.5235988f;
                        var dir=away*Mathf.Cos(a)+new N2(-away.Y,away.X)*Mathf.Sin(a);
                        if(sim.TryAimPreview(slot,dir,out var end,out _)&&N2.Dot(end-origin,away)>=1.5f)
                        {dash=true;exitDirection=away;blocked=0;break;}
                    }
                    if(dash)break;
                }
            }
            int defenses=0;
            if(sim.Lanes is {} battlefield)
                for(int i=0;i<battlefield.Objectives.BuildingCount;i++)
                {
                    var b=battlefield.Objectives.BuildingAt(i);
                    if(b.Team==sim.LocalTeam&&b.Health>0f)defenses++;
                }
            var audit=sim.CombatAuditAt(playerIndex);
            int balance=sim.Economy?.Gold(playerIndex)??0;
            int spent=(sim.Economy?.TotalGold(playerIndex)??0)-balance;
            int lockIndex=p.Alive?(sim.Lanes?.FocusedTower(playerIndex,p.Hero)??-1):-1;
            bool tower=lockIndex>=0 && !sim.Lanes.Objectives.BuildingAt(lockIndex).IsCore &&
                sim.Lanes.TryLocalTowerThreat(lockIndex,sim,playerIndex,out _,out bool focused) && focused;
            return new Sample((int)sim.TickIndex,p.Hero.Position,p.Alive?p.Health:0,row.Damage,
                audit.Taken-audit.WardAbsorbed,row.Kills,row.Assists,dash,balance,spent,audit.LongControlOverlaps,audit.NeutralDamage,
                p.Shield,new System.Numerics.Vector3(sim.SkillCooldown(1),sim.SkillCooldown(2),sim.SkillCooldown(3)),
                sim.MaxHealth(playerIndex),p.Alive?CountNearbyFoes(p.Hero.Position):0,tower,audit.WardAbsorbed,defenses,blocked,exitDirection,sim.LocalDashDelta,sim.LocalRecallCompleted);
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
                var teamIndex=new int[10];
                for(int seat=0;seat<Math.Min(10,sim.PlayerCount);seat++)teamIndex[seat]=sim.PlayerAt(seat).Hero.Spec.Team;
                review=new ReplayReview(ClockRate,LocalSample(),teamIndex);
                ObserveEncounters();
                if(replayPlayback!=null)replayPlayback.VerifiedTick+=ReadReviewFrame;
            }
            if(replayPlayback==null || pending==null || pending.Tape!=reviewTape)return;
            if(pending.Watch>=0)
            {
                if(pending.TakeOver || !replayPlayback.SeekLoopStart(pending.Watch))return;
                observerIndex=pending.Seat;
            }
            else if(pending.Loop>=0)
            {
                if(!replayPlayback.SeekLoopStart(pending.Loop))return;
                observerIndex=pending.Seat;
                loopFrom=pending.Loop;
                loopEnd=Math.Min(replayPlayback.FrameCount,pending.Until>loopFrom?pending.Until:loopFrom+5*ClockRate);
            }
            else
            {
                if(pending.Ledger==null || pending.Ledger.LastTick!=reviewTape.FrameCount ||
                   !pending.Ledger.HasClip(pending.Index))return;
                var clip=pending.Ledger.At(pending.Index);
                if(pending.TakeOver)
                {
                    if(!clip.CanPractice || !replayPlayback.SeekEpisode(clip.Anchor.Tick,clip.End.Tick,clip.Marker))return;
                }
                else if(!replayPlayback.SeekLoopStart(clip.Anchor.Tick))return;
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
            int shopItem=0;
            if(now.Health>0)
            {
                if(now.Tick%ClockRate==0)lane=minimap.ReviewLane(now.Position);
                if(sim.CanShop(playerIndex) && sim.Economy is {} wallet)
                {
                    // Same recommendation and refusal rules as quick buy.
                    // A change of recommended item ends the previous window.
                    shopItem=sim.ShopDecision(playerIndex,out _);
                    affordable=shopItem>0 && wallet.Why(playerIndex,shopItem)==MatchEconomy.Refusal.None;
                }
            }
            ObserveAssistance();
            review.Push(now,marker,lane,affordable,waveLost,shopItem);
            waveLost=false;
            reviewOverlap=now.Overlaps;
        }

        private bool HasReview=>review!=null && review.LastTick>0 && !secondChanceActive;
        private bool ReviewCompatible=>reviewTape==lastReplay && reviewTape?.Complete==true &&
            !reviewTape.BotMatch && recording==null && !RejectedReplay(reviewTape);

        private void RunClip(bool takeOver)
        {
            if(flowLeaving || !ReviewCompatible || !CompatibleReplay(reviewTape) ||
                !review.HasClip(reviewIndex))return;
            var clip=review.At(reviewIndex);
            if(takeOver && !clip.CanPractice)return;
            directorPending=new DirectorRequest{ Tape=reviewTape,Ledger=review,Index=reviewIndex,
                TakeOver=takeOver,Speed=1,Overlap=reviewOverlap };
            OpenLastReplay();
        }

        private void WatchReviewCursor()
        {
            if(flowLeaving || !ReviewCompatible || !CompatibleReplay(reviewTape))return;
            directorPending=new DirectorRequest{ Tape=reviewTape,Watch=review.AnchorTick(reviewCursor),Seat=playerIndex,Speed=1 };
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
                if(!request.Paused && qaApplicationFocused && !qaApplicationPaused)SetMatchPause(false);
                return;
            }
            var clip=request.Ledger.At(request.Index);
            // Verified ticks, milestones and checkpoints plus an exact check
            // of the human hero at the handoff. No command from this frame
            // has been executed yet. Track no progress or history thereafter.
            if(!clip.Anchor.Matches(LocalSample()) || !replayPlayback.TakeEpisode(clip.Anchor.Tick,clip.End.Tick,clip.Marker))
            {
                replayPlayback.RejectHandoff();
                attemptRejected=true;
                return;
            }
            // A detached attempt cannot append events or progress to either
            // the verified journal or the original post-match statistics.
            sim.ReviewContact-=ObserveContact;
            sim.ReviewLostCreep-=ObserveLost;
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
                if(sim.TickIndex<review.At(reviewIndex).End.Tick && !sim.Ended)return false;
                attemptResult=LocalSample();
                attemptEnded=true;
                SetMatchPause(true);
                return true;
            }
            if(replayPlayback==null)return false;
            int frame=replayPlayback.Frame;
            if(directorAims && frame>0)
            {
                for(int seat=0;seat<sim.PlayerCount;seat++)
                {
                    if(!sim.CanSeeHero(sim.LocalTeam,seat) || !sim.PlayerAt(seat).Alive)
                    {
                        visibleAngles[seat]=default;
                        continue;
                    }
                    // Simulation exposes only a visible cast bearing, never
                    // the target's identity, range, last location or intent.
                    if(!sim.TryContactFacing(seat,out float angle,out bool skill) || !skill)continue;
                    var origin=sim.PlayerAt(seat).Hero.Position;
                    visibleAngles[seat]=(frame,origin,origin+4*new N2(Mathf.Cos(angle),Mathf.Sin(angle)));
                }
            }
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
            directorPending=new DirectorRequest{Tape=lastReplay,Loop=loopFrom,Until=loopEnd,Speed=playbackSpeed,
                Seat=observerIndex,Aims=directorAims};
            OpenLastReplay();
            return true;
        }

        private bool UpdateDirector()
        {
            if(flowLeaving)return true;
            bool back=Input.GetKeyDown(KeyCode.Escape);
            if(cameraChoices)
            {
                if(back)EndCameraChoices();
                return true;
            }
            if(reviewOpen)
            {
                if(back){if(encounterOpen)encounterOpen=false;else CloseReview();}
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
            if(cameraChoices){DrawCameraChoices();return true;}
            if(reviewOpen){if(encounterOpen)DrawEncounter();else DrawReview();return true;}
            if(attemptReady || attemptEnded || attemptRejected){DrawAttempt();return true;}
            if(directorCapture || directorClean && !sim.Ended)return true;
            if(secondChanceActive && !matchPaused && !sim.Ended)
            {
                var safe=BattleHud.SafeArea;
                var box=new Rect(safe.center.x-128*Scale,safe.yMax-46*Scale,256*Scale,36*Scale);
                float left=(review.At(reviewIndex).End.Tick-(int)sim.TickIndex)/(float)ClockRate;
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
                ReplayDiagnostic(panel,170);
                if(HomeButton(A(220,300,430),Label("UNITY_VIEW_MENU"),21,s))LeaveArena();
                return;
            }
            var clip=review.At(reviewIndex);
            ResultLine(panel,17,56,EpochText("DIR_RETRY")+"    "+DirectorTime(clip.Anchor.Tick)+"  →  "+
                DirectorTime(clip.End.Tick),30,Sunlight);
            if(attemptReady)
            {
                ResultLine(panel,72,43,EpochText("DIR_PRIVATE"),19,LobbyQuiet);
                ResultLine(panel,143,58,resultNames[playerIndex]+"     "+EpochText("DIR_HP")+"  "+clip.Anchor.Health.ToString("0"),26,SeaGlass);
                ResultLine(panel,222,58,ClipAdvice(clip),21,LobbyCream);
                if(HomeButton(A(60,343,236,72),Label("UNITY_VIEW_MENU"),20,s))LeaveArena();
                if(HomeButton(A(310,343,500,72),EpochText("DIR_TRY"),23,s,gold:true))
                {attemptReady=false;SetMatchPause(false);}
                return;
            }
            void Cell(int col,int row,string text,Color color)
            {
                var bounds=A(45+col*259,77+row*34,253,31);
                BattleHud.Fill(bounds,PickerInk);
                PickerText(bounds,text,20,s,color,TextAnchor.MiddleCenter);
            }
            Cell(1,0,EpochText("DIR_ORIGINAL"),Sunlight);
            Cell(2,0,EpochText("DIR_RETAKE"),SeaGlass);
            Cell(0,1,EpochText("DIR_HP"),LobbyQuiet);
            Cell(0,2,Label("UNITY_END_DAMAGE"),LobbyQuiet);
            Cell(0,3,Label("UNITY_REVIEW_TAKEN"),LobbyQuiet);
            Cell(0,4,Label("LEG_SHIELD"),LobbyQuiet);
            Cell(0,5,Label("FIELD_INCOME"),LobbyQuiet);
            Cell(0,6,Label("FIELD_LOSSES"),LobbyQuiet);
            void Measures(int col,Sample attempt)
            {
                string state=Label(attempt.Health>0?"RV_ALIVE":"RV_DEAD");
                Cell(col,1,state+"   "+(100*attempt.Health/Math.Max(1f,attempt.Maximum)).ToString("0.#")+"%",
                    attempt.Health>0?SeaGlass:new Color(1,.58f,.41f));
                Cell(col,2,(attempt.Dealt-clip.Anchor.Dealt).ToString(),LobbyCream);
                Cell(col,3,(attempt.Taken-clip.Anchor.Taken).ToString("0"),LobbyCream);
                Cell(col,4,(attempt.Absorbed-clip.Anchor.Absorbed).ToString("0"),LobbyCream);
                Cell(col,5,(attempt.Gold+attempt.Spent-clip.Anchor.Gold-clip.Anchor.Spent).ToString(),LobbyCream);
                Cell(col,6,(clip.Anchor.Defenses-attempt.Defenses).ToString(),LobbyCream);
            }
            Measures(1,clip.Through(attemptResult.Tick));Measures(2,attemptResult);
            if(attemptResult.Tick<clip.End.Tick)ResultLine(panel,319,35,EpochText("DIR_EARLY")+" · "+DirectorTime(attemptResult.Tick),17,LobbyQuiet);
            if(HomeButton(A(43,360,232,69),Label("UNITY_VIEW_MENU"),20,s))LeaveArena();
            if(HomeButton(A(289,360,258,69),EpochText("DIR_REVIEW"),20,s))OpenReview(false);
            if(HomeButton(A(562,360,265,69),EpochText("DIR_TRY"),20,s,gold:true))RunClip(true);
        }

        private bool DirectorBlocks(Vector2 p)
        {
            if(replayPlayback==null || minimap.Expanded)return false;
            var safe=BattleHud.SafeArea;
            return Mathf.Abs(p.x-safe.center.x)<491*Scale && p.y>safe.yMax-260*Scale;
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
            var left=Button(false,0);
            if(HomeButton(new Rect(left.x,left.y,102*s,left.height),"◀  1",19,s) && replayPlayback.Frame>0)
            {
                directorPending=new DirectorRequest{ Tape=lastReplay,Watch=replayPlayback.Frame-1,Speed=playbackSpeed,
                    Seat=observerIndex,Aims=directorAims,Paused=true };
                OpenLastReplay();
                return;
            }
            if(HomeButton(new Rect(left.x+108*s,left.y,102*s,left.height),"1  ▶",19,s))
            {SetMatchPause(true);directorOneStep=true;}
            if(HomeButton(Button(false,1),EpochText(loopFrom>=0?"DIR_UNLOOP":"DIR_LOOP"),18,s,gold:loopFrom>=0))
            {
                if(loopFrom>=0)loopFrom=loopEnd=-1;
                else
                {
                    markA=-1;
                    loopFrom=replayPlayback.Frame;
                    loopEnd=Math.Min(replayPlayback.FrameCount,loopFrom+5*ClockRate);
                    SetMatchPause(false);
                }
            }
            if(HomeButton(Button(false,2),EpochText("DIR_CAMERA"),18,s))
            {minimap.FollowHero();HandleCameraControl();}
            if(HomeButton(Button(false,3),Label(markA<0?"RV_POINT_A":"RV_POINT_B"),17,s,gold:markA>=0))
            {
                loopFrom=loopEnd=-1;
                if(markA<0)markA=replayPlayback.Frame;
                else if(replayPlayback.Frame<=markA)markA=-1;
                else
                {
                    directorPending=new DirectorRequest{ Tape=lastReplay,Loop=markA,Until=replayPlayback.Frame,
                        Speed=playbackSpeed,Seat=observerIndex,Aims=directorAims };
                    OpenLastReplay();
                    return;
                }
            }
            if(HomeButton(Button(true,3),Label("RV_FOLLOW"),18,s))
            {
                cameraWasPaused=playbackPaused;
                cameraChoices=true;
                SetMatchPause(true);
                return;
            }
            if(HomeButton(Button(true,0),EpochText("DIR_SHOT"),18,s))
            {
                SetMatchPause(true);
                directorCapture=true;
                StartCoroutine(CaptureDirector());
            }
            if(HomeButton(Button(true,1),EpochText("DIR_HIDE"),17,s))directorClean=true;
            if(HomeButton(Button(true,2),EpochText("DIR_AIM"),18,s,gold:directorAims))
            {
                directorAims=!directorAims;
                aimFrame=0;
                Array.Clear(visibleAngles,0,visibleAngles.Length);
            }
            if(Event.current.type!=EventType.Repaint)return;
            var message=new Rect(strip.x,strip.y-42*s,strip.width,39*s);
            string tip=directorNoteUntil>Time.unscaledTime?directorNote:
                markA>=0?"A  ·  "+DirectorTime(markA)+"    →    "+DirectorTime(replayPlayback.Frame):
                loopFrom>=0?EpochText("DIR_REBUILD")+"  "+DirectorTime(loopFrom)+"–"+DirectorTime(loopEnd):
                playbackPaused?"# "+replayPlayback.Frame+"   ·   "+EpochText("DIR_FOG"):"";
            if(tip.Length>0)
            {
                BattleHud.Fill(message,PickerInk);
                PickerText(message,tip,16,s,SeaGlass,TextAnchor.MiddleCenter);
            }
            if(!directorAims)return;
            bool own=aimFrame>0 && replayPlayback.Frame-aimFrame<ClockRate/2;
            if(own)Arrow(aimFrom,aimTo,Sunlight);
            for(int seat=0;seat<sim.PlayerCount;seat++)
            {
                var ray=visibleAngles[seat];
                if(own && seat==playerIndex || ray.frame==0 || replayPlayback.Frame-ray.frame>=ClockRate/2 ||
                   !sim.CanSeeHero(sim.LocalTeam,seat) || !sim.PlayerAt(seat).Alive)continue;
                Arrow(ray.from,ray.to,sim.PlayerAt(seat).Hero.Spec.Team==sim.LocalTeam?SeaGlass:Red);
            }
            void Arrow(N2 from,N2 to,Color color)
            {
                var a=AimScreen(from);
                var b=AimScreen(to);
                if(!BattleHud.SafeArea.Contains(a) || !BattleHud.SafeArea.Contains(b))return;
                var old=GUI.color;
                GUI.color=color;
                var d=(b-a).normalized;
                var side=new Vector2(d.y,-d.x);
                DrawAimLine(a,b);
                DrawAimLine(b,b-d*15*s+side*7*s);
                DrawAimLine(b,b-d*15*s-side*7*s);
                GUI.color=old;
            }
        }

        private void EndCameraChoices()
        {
            cameraChoices=false;
            if(!cameraWasPaused && qaApplicationFocused && !qaApplicationPaused)SetMatchPause(false);
        }

        private void DrawCameraChoices()
        {
            var panel=ResultPanel(970,378);
            float s=Scale;
            Rect A(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            ResultLine(panel,16,56,Label("RV_FOLLOW")+"   ·   "+Label("DIR_FOG"),22,Sunlight);
            int i=0;
            for(int seat=0;seat<sim.PlayerCount;seat++)
            {
                var player=sim.PlayerAt(seat);
                if(player.Hero.Spec.Team!=sim.LocalTeam)continue;
                int x=35+(i++)*182;
                var area=A(x,78,171,184);
                if(player.Alive && HomeHit(area))
                {
                    observerIndex=seat;
                    minimap.FollowHero();
                    EndCameraChoices();
                    return;
                }
                BattleHud.Fill(area,PickerInk);
                Color color=!player.Alive?LobbyQuiet:seat==observerIndex?Sunlight:SeaGlass;
                if(Event.current.type==EventType.Repaint)DrawHeroPortrait(A(x+14,87,143,115),chronicleSlots[seat],color);
                PickerText(A(x+4,205,163,50),resultNames[seat],18,s,color,TextAnchor.MiddleCenter);
            }
            if(HomeButton(A(326,284,318,60),Label("LEG_BACK"),20,s))EndCameraChoices();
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
            encounterOpen=false;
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
            else reviewCursor=review.HasClip(reviewIndex)?review.At(reviewIndex).End.Tick:review.LastTick;
            RebuildTrail();
        }

        private bool reviewComparison;
        private int reviewPrevious,reviewCoached;
        private readonly long[] adviceTotals=new long[4];
        private string currentKda,previousKda,currentIncome,previousIncome;

        // Only compare the personal recording linked to the newest saved
        // result. A spectator, older imported tape or drill cannot be scored.
        private void PrepareReviewComparison()
        {
            reviewComparison=false;
            reviewPrevious=reviewCoached=0;
            Array.Clear(adviceTotals,0,adviceTotals.Length);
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
                if(game.Coaching==1)
                {
                    reviewCoached++;
                    adviceTotals[0]+=game.DashDeaths;
                    adviceTotals[1]+=game.ControlOverlap;
                    adviceTotals[2]+=game.ShopWait;
                    adviceTotals[3]+=game.MissedWaves;
                }
            }
            if(reviewPrevious==0)return;
            string Kda(long k,long d,long a)=>((k+a)/(double)Math.Max(1,d)).ToString("0.00");
            currentKda=Kda(now.Kills,now.Deaths,now.Assists);
            previousKda=Kda(kills,deaths,assists);
            currentIncome=(60.0*now.Gold/now.Seconds).ToString("0");
            previousIncome=(60.0*gold/seconds).ToString("0");
        }

        private enum ReviewLayer { Heat, Trail, Quiet, Battles }
        private ReviewLayer reviewLayer;
        private bool showHeat=>reviewLayer!=ReviewLayer.Trail;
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
            Sample previous=default;
            bool drawing=false;
            foreach(var sample in review.Trail)
            {
                if(sample.Tick>reviewCursor)break;
                if(sample.Health<=0){drawing=false;continue;}
                drawing=drawing&&ReplayReview.Connect(previous,sample,ClockRate/2);
                previous=sample;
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
                if(reviewLayer==ReviewLayer.Battles)break;
                bool quiet=reviewLayer==ReviewLayer.Quiet;
                if(!quiet && residence[i]==0 || quiet && residence[i]>=4)continue;
                float ratio=Mathf.Sqrt(residence[i]/(float)Math.Max(1,peak));
                var tint=quiet?(residence[i]==0?new Color(.14f,.18f,.42f,.58f):new Color(.41f,.84f,1f,.48f)):
                    Color.Lerp(new Color(.2f,.94f,.99f,.38f),new Color(1,.37f,.1f,.96f),ratio);
                for(int v=0;v<8;v++)
                for(int u=0;u<8;u++)trailInk[(size-1-(i/32*8+v))*size+i%32*8+u]=tint;
            }
            reviewOverlay.SetPixels32(trailInk);
            reviewOverlay.Apply(false,false);
        }

        private void SelectReview(int index)
        {
            reviewIndex=index;
            reviewCursor=review.At(index).End.Tick;
            RebuildTrail();
        }

        private string ReviewOffer(Clip clip)
        {
            if(sim.Economy is {} wallet)
                foreach(var item in wallet.Items)
                {
                    if(item.id!=MatchEconomy.BaseId(review.ShopItem))continue;
                    bool upgraded=MatchEconomy.Upgraded(review.ShopItem);
                    string name=Label("SHOP_ITEM_"+item.key.ToUpperInvariant())+(upgraded?" ★":"");
                    return name+"    "+(upgraded?item.reforge_cost:item.price)+"   /   "+clip.End.Gold+
                        "    ·    "+DirectorTime(review.ShopAt-(review.ShopRun-1)*ClockRate)+"–"+DirectorTime(review.ShopAt);
                }
            return Label("DIR_SHOP");
        }

        private string ClipAdvice(Clip clip)=>EpochText(clip.DashBeforeDeath?"FIELD_EXIT":
            clip.DashBlock==1?"FIELD_PINNED":clip.DashBlock==2?"FIELD_LOW":clip.DashBlock==3?"FIELD_READY":
            clip.Tower?"RV_ADVISE_TOWER":
            clip.Wave?"RV_ADVISE_WAVE":clip.Shop?"DIR_ADVISE_SHOP":clip.Overlap?"DIR_ADVISE_CC":
            clip.Death?"DIR_ADVISE_ESCAPE":"DIR_ADVISE_MAP");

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
                var clipToTrain=review.HasClip(reviewIndex)?review.At(reviewIndex):default;
                if(clipToTrain.DashBeforeDeath)
                {
                    // Reuse the last legal exit direction, never an enemy
                    // position. Older clips fall back to the player's own path.
                    var approach=clipToTrain.End.Position-clipToTrain.Anchor.Position;
                    int ready=0;
                    N2 last=default;
                    for(int t=clipToTrain.End.Tick-1;t>=Math.Max(clipToTrain.Anchor.Tick,clipToTrain.End.Tick-ClockRate);t--)
                    {
                        var frame=clipToTrain.Through(t);
                        if(frame.Tick!=t||!frame.Dash||frame.Health<=0||frame.ExitDirection.LengthSquared()<.0001f)
                        {ready=0;continue;}
                        if(ready++==0)last=-frame.ExitDirection;
                        if(ready==6){approach=last;break;}
                    }
                    ReloadPractice(new PracticeOptions{Slot=activeHeroSlot,Level=8,Personal=false,
                        Mode=OfflineSkirmish.Exercise.Dummy,OfferRetreat=true,
                        ReviewTick=clipToTrain.End.Tick,Approach=approach});
                    return;
                }
                int task=clipToTrain.Overlap?1:0;
                var mode=OfflineSkirmish.TrialMode(hero,task);
                if(clipToTrain.Shop || clipToTrain.Wave)
                {
                    task=-1;
                    mode=clipToTrain.Wave?OfflineSkirmish.Exercise.Wave:OfflineSkirmish.Exercise.Dummy;
                }
                ReloadPractice(new PracticeOptions{Slot=activeHeroSlot,Level=8,Mode=mode,Personal=false,Trial=task});
                return;
            }
            var fights=review.Battles.Fights;
            bool atEnd=reviewCursor>=review.LastTick;
            if(!atEnd && HomeButton(A(697,24,266,58),Label("FIELD_END"),18,s))
            {
                reviewCursor=review.LastTick;reviewIndex=-1;
                reviewPinTick=-1;RebuildTrail();return;
            }
            if(atEnd&&fights.Count>0 && HomeButton(A(697,24,266,58),Label("RV_FIGHTS")+" · "+fights.Count,18,s))
            {
                int best=review.Battles.Highlight(playerIndex);
                OpenEncounter(Math.Max(0,best));
                return;
            }
            if(atEnd&&fights.Count==0)PickerText(A(697,24,266,58),Label("RV_FIGHTS")+" · 0",18,s,LobbyQuiet,TextAnchor.MiddleCenter);
            void Layer(int i,string key)
            {
                if(PickerTab(A(38+i*101,91,97,46),Label(key),s,(int)reviewLayer==i) && (int)reviewLayer!=i)
                {reviewLayer=(ReviewLayer)i;RebuildTrail();}
            }
            Layer(0,"DIR_HEAT");Layer(1,"DIR_TRAIL");Layer(2,"RV_QUIET");Layer(3,"RV_ZONES");
            var map=A(60,141,354,354);
            // The marker is the player's own location, including on assists.
            // Picking it never turns a redacted target into a map coordinate.
            Vector2 tap=Event.current.mousePosition;
            if(HomeHit(map))
            {
                int best=-1;
                float limit=24*s;
                if(reviewLayer==ReviewLayer.Battles)
                {
                    for(int i=0;i<fights.Count;i++)
                    {
                        if(!fights[i].LocationAt(reviewCursor,out var position))continue;
                        float dist=Vector2.Distance(tap,minimap.Pixel(position,map));
                        if(dist>limit)continue;
                        best=i;
                        limit=dist;
                    }
                    if(best>=0)
                    {
                        if(atEnd)OpenEncounter(best);
                        else if(fights[best].LocationAt(reviewCursor,out var current))
                        {reviewPin=current;reviewPinTick=reviewCursor;}
                        return;
                    }
                }
                else for(int i=0;i<review.Events.Count;i++)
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
                if(reviewLayer==ReviewLayer.Battles)
                {
                    for(int i=0;i<fights.Count;i++)
                    {
                        var engagement=fights[i];
                        if(!engagement.LocationAt(reviewCursor,out var position))continue;
                        var center=minimap.Pixel(position,map);
                        int witnessed=reviewCursor>=engagement.Last?engagement.Kills:0;
                        BattleHud.Fill(BattleHud.Centered(center,(34+Math.Min(24,witnessed*5))*s),
                            new Color(1,.42f,.13f,.32f),true);
                        BattleHud.Fill(BattleHud.Centered(center,28*s),PickerInk,true);
                        PickerText(BattleHud.Centered(center,28*s),(i+1).ToString(),15,s,
                            reviewCursor>=engagement.Last && engagement.Includes(playerIndex)?Sunlight:SeaGlass,TextAnchor.MiddleCenter);
                    }
                    if(reviewPinTick==reviewCursor)
                    {
                        var pin=minimap.Pixel(reviewPin,map);
                        BattleHud.Fill(BattleHud.Centered(pin,16*s),Color.white,true);
                        BattleHud.Fill(BattleHud.Centered(pin,10*s),Red,true);
                    }
                }
                else for(int i=0;i<review.Events.Count;i++)
                {
                    var item=review.Events[i];
                    if(item.End.Tick>reviewCursor)break;
                    var mark=minimap.Pixel(item.End.Position,map);
                    if(i==reviewIndex)BattleHud.Fill(BattleHud.Centered(mark,22*s),Color.white,true);
                    BattleHud.Fill(BattleHud.Centered(mark,16*s),PickerInk,true);
                    BattleHud.Fill(BattleHud.Centered(mark,11*s),item.Death?Red:item.Kill?SeaGlass:item.Fight?new Color(.39f,.65f,.99f):
                        item.Neutral?Sunlight:new Color(.8f,.58f,1f),true);
                }
            }
            if(reviewLayer==ReviewLayer.Quiet || reviewLayer==ReviewLayer.Battles)
                PickerText(A(36,498,405,40),Label(reviewLayer==ReviewLayer.Quiet?"RV_QUIET_KEY":"RV_ZONE_KEY"),16,s,SeaGlass,TextAnchor.MiddleCenter);
            else
            {
                void Key(int i,string key,Color ink)=>PickerText(A(36+i*102,498,101,40),Label(key),16,s,ink,TextAnchor.MiddleCenter);
                Key(0,"RESULT_DEATHS",new Color(1,.53f,.44f));Key(1,"UNITY_REPLAY_KILL",SeaGlass);
                Key(2,"RV_ASSIST",new Color(.4f,.66f,1f));Key(3,"UNITY_REVIEW_NEUTRALS",Sunlight);
            }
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
            atEnd=reviewCursor>=review.LastTick;
            if(!atEnd)reviewComparison=false;
            if(atEnd&&reviewPrevious>0)
            {
                if(PickerTab(A(457,100,253,47),EpochText("DIR_COACH"),s,!reviewComparison))reviewComparison=false;
                if(PickerTab(A(711,100,252,47),Label("EP_COMPARE"),s,reviewComparison))reviewComparison=true;
            }
            else Hint(106,EpochText("DIR_COACH"),Sunlight,23);
            void Advice(int row,string key,int count,int index,bool gold=false)
            {
                float y=149+row*40;
                var rect=A(467,y,486,39);
                bool present=count>0&&review.HasClip(index);
                if(present && HomeHit(rect))SelectReview(index);
                string text=EpochText(key)+"   "+count+(present?"    ›":"");
                PickerText(rect,text,17,s,!present?LobbyQuiet:gold?Sunlight:LobbyCream,TextAnchor.MiddleCenter);
            }
            if(!atEnd)
            {
                Hint(155,DirectorTime(reviewCursor),SeaGlass,23);
                Hint(202,Label("FIELD_END_NOTE"),LobbyQuiet,16);
            }
            else if(reviewComparison)
            {
                void Metric(int row,string title,string current,string prior)
                {
                    float y=148+row*31;
                    PickerText(A(465,y,230,31),title,16,s,LobbyQuiet,TextAnchor.MiddleCenter);
                    PickerText(A(696,y,86,31),current,17,s,SeaGlass,TextAnchor.MiddleCenter);
                    PickerText(A(783,y,173,31),prior,16,s,LobbyCream,TextAnchor.MiddleCenter);
                }
                string Earlier(int row)=>reviewCoached>0?(adviceTotals[row]/(float)reviewCoached).ToString("0.#"):"—";
                Metric(0,resultNames[playerIndex],Label("DRILL_NOW"),Label("PLAN_RECENT")+" · "+reviewPrevious);
                Metric(1,"KDA",currentKda,previousKda);
                Metric(2,Label("UNITY_REVIEW_RATE"),currentIncome,previousIncome);
                var chosen=review.HasClip(reviewIndex)?review.At(reviewIndex):default;
                int metric=chosen.Shop?2:chosen.Wave?3:chosen.Overlap?1:0;
                Metric(3,Label(metric==0?"DIR_DASH":metric==1?"DIR_OVERLAP":metric==2?"DIR_SHOP":"RV_WAVE"),
                    (metric==0?review.DeathsWithDash:metric==1?reviewOverlap:metric==2?review.ShopRun:review.MissedWaves).ToString(),
                    Earlier(metric)+(reviewCoached>0?"  ·  "+reviewCoached:""));
                var history=Journal.ExitHistory(localKit.id,(int)sim.PositionRole(playerIndex));
                Metric(4,Label("FIELD_LEARN"),history.Before+"/"+history.After,history.Delta.HasValue?
                    history.Delta.Value.ToString("+0.#;-0.#;0")+" "+Label("FIELD_PP"):"—");
            }
            else
            {
                // Keep all episodes on the timeline, but lead with no more than three
                // distinct, actionable recommendations. Never offer an empty link.
                int count=0;
                void Suggest(string key,int amount,int index,bool gold=false)
                {
                    if(count>=3||amount<=0||!review.HasClip(index))return;
                    Advice(count++,key,amount,index,gold);
                }
                Suggest("DIR_DASH",review.DeathsWithDash,review.NextAdvice(reviewIndex,true));
                Suggest("DIR_OVERLAP",reviewOverlap,review.NextAdvice(reviewIndex,false));
                Suggest("DIR_SHOP",review.ShopRun>=15?review.ShopRun:0,ReplayReview.ShopIndex,true);
                Suggest("RV_WAVE",review.MissedWaves,review.NextWave(reviewIndex));
                if(count==0)Hint(182,Label("FIELD_QUIET"),LobbyQuiet,17);
            }
            for(int i=0;i<3;i++)
            {
                string lane=PositionLabel(i==0?ArenaRole.Exp:i==1?ArenaRole.Mid:ArenaRole.Gold);
                PickerText(A(457+i*170,307,166,43),lane+"  "+DirectorTime(ClockRate*reviewLaneTime[i]),17,s,SeaGlass,TextAnchor.MiddleCenter);
            }
            int known=review.EventsThrough(reviewCursor);
            if(known>0)
            {
                bool prev=HomeButton(A(457,365,76,59),"<",26,s);
                bool next=HomeButton(A(887,365,76,59),">",26,s);
                if(prev || next)
                {
                    int n=known;
                    SelectReview(reviewIndex<0?(prev?n-1:0):(reviewIndex+(prev?n-1:1))%n);
                    known=review.EventsThrough(reviewCursor);
                }
            }
            if(!review.HasClip(reviewIndex))
            {
                PickerText(A(540,361,342,66),DirectorTime(reviewCursor)+"   ·   "+EpochText("DIR_NONE"),
                    18,s,LobbyQuiet,TextAnchor.MiddleCenter);
                Hint(445,EpochText("DIR_ADVISE_MAP"),SeaGlass);
                if(ReviewCompatible && HomeButton(A(550,541,320,72),Label("UNITY_LOBBY_REPLAY"),19,s))
                    WatchReviewCursor();
                return;
            }
            var clip=review.At(reviewIndex);
            string kind=clip.Shop?Label("DIR_SHOP"):clip.Tower?Label("RV_TOWER"):clip.Death?Label("UNITY_REPLAY_DEATH"):
                clip.Wave?Label("RV_WAVE"):clip.Kill?Label("UNITY_REPLAY_KILL"):clip.Fight?Label("RV_ASSIST"):
                clip.Neutral?Label("UNITY_REVIEW_NEUTRALS"):EpochText("DIR_OVERLAP");
            PickerText(A(540,361,342,66),(clip.Shop?"":$"{reviewIndex+1}/{known}   ")+DirectorTime(clip.End.Tick)+"   "+kind,19,s,Sunlight,TextAnchor.MiddleCenter);
            string damage=clip.Neutral && !clip.Fight && !clip.Death?
                Label("UNITY_REVIEW_NEUTRALS")+"   "+(clip.End.Neutral-clip.Anchor.Neutral).ToString("0"):
                Label("UNITY_END_DAMAGE")+"   "+(clip.End.Dealt-clip.Anchor.Dealt);
            Hint(434,clip.Shop?ReviewOffer(clip):DirectorTime(clip.Anchor.Tick)+"   ·   "+damage+"     "+
                Label("UNITY_REVIEW_TAKEN")+"   "+(clip.End.Taken-clip.Anchor.Taken).ToString("0"),LobbyCream);
            if(clip.Death)Hint(469,Label("RV_NEAR")+"  "+clip.Enemies,Sunlight,16);
            Hint(clip.Death?499:477,ClipAdvice(clip),SeaGlass,17);
            if(!ReviewCompatible){Hint(553,EpochText("DIR_INCOMPATIBLE"),LobbyQuiet);return;}
            if(HomeButton(A(457,541,219,72),Label("UNITY_LOBBY_REPLAY"),19,s))RunClip(false);
            if(clip.CanPractice)
            {
                if(HomeButton(A(688,541,274,72),EpochText("DIR_RETRY"),19,s,gold:true))RunClip(true);
            }
            else PickerText(A(688,541,274,72),EpochText(clip.Death?"DIR_INCOMPATIBLE":"DIR_CHOOSE"),
                16,s,LobbyQuiet,TextAnchor.MiddleCenter);
        }
    }
}

using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private OfflineSkirmish filmMatch;
        private bool cameraOffset,openingCancelled;
        private Vector3 stableEye,impactAxis;
        private float recoilUntil,filmStart,endStart=-1;
        private uint readTick;
        private int lastPoints,lastFrags,lastDeaths,streak,lastLevel,lastMoney,lastExperience;
        private bool lastLife,lastGuardian;
        private byte[] knownSpires;
        private string headline,income;
        private float headlineUntil,incomeUntil;
        private Color headlineColor;
        private int headlinePriority;
        private readonly float[] readyAt=new float[3];
        private readonly bool[] readySkill=new bool[3];

        private void RestoreEye()
        {
            if(cameraOffset && battleCamera!=null)battleCamera.transform.position=stableEye;
            cameraOffset=false;
        }

        private void OffsetEye(Vector3 offset)
        {
            stableEye=battleCamera.transform.position;
            battleCamera.transform.position=stableEye+offset;
            cameraOffset=true;
        }

        private void FrameBrokenCore(Vector3 at,float t)
        {
            if(battleCamera==null || sim==null || !sim.Ended || !qaApplicationFocused || qaApplicationPaused ||
                ReadOnlyView || matchPaused || skipFinale || !longFinale)return;
            var lens=battleCamera.transform;
            // Keep north fixed. Cut instead of traversing fog if the core is
            // outside the old frame. Refresh the actual team sight texture.
            var pin=at+Vector3.up*1.04f;
            float depth=Mathf.Abs((lens.position.y-pin.y)/Mathf.Min(-.01f,lens.forward.y));
            float close=Mathf.SmoothStep(0,1,t/.31f);
            float release=Mathf.SmoothStep(0,1,(t-.36f)/.58f);
            float distance=depth*(1-.29f*close+.23f*release);
            var view=battleCamera.WorldToViewportPoint(pin);
            bool alreadyFramed=view.z>0 && view.x>.12f && view.x<.88f && view.y>.14f && view.y<.86f;
            var offset=pin-lens.forward*distance-lens.position;
            OffsetEye(offset*(alreadyFramed?Mathf.SmoothStep(0,1,t/.19f):1));
            UpdateGroundSight();
        }

        private void PresentArenaFilm()
        {
            if(introducing)return;
            if(sim==null || sim.Expedition!=null || projectedQa!=null || academy!=null || practice!=null || qaStressScene ||
                ReadOnlyView || battleCamera==null || playerIndex<0 || playerIndex>=sim.PlayerCount)
            {
                filmMatch=null;
                return;
            }
            float now=Time.unscaledTime;
            bool reset=filmMatch!=sim || sim.TickIndex<readTick;
            if(reset)
            {
                filmMatch=sim;
                endStart=-1;recoilUntil=0;skipFinale=false;
                filmStart=now;openingCancelled=sim.TickIndex>3;
                headlineUntil=incomeUntil=0;streak=0;
                knownSpires=lanes==null?null:new byte[lanes.Objectives.BuildingCount];
            }
            if(reset || readTick!=sim.TickIndex)ReadMoments(reset,now);
            readTick=sim.TickIndex;
            bool free=Input.touchCount==0 && !Input.GetMouseButton(0);
            bool locked=attackHeld || minimap==null || minimap.HasManualFocus || minimap.Expanded ||
                economyOverlay.IsOpen || flowLeaving || !qaApplicationFocused || qaApplicationPaused;
            bool steady=ArenaArtPolicy.AllowCamera(true,free,aimingFinger>=0,locked,matchPaused,ReadOnlyView);
            var lens=battleCamera.transform;
            if(!steady){openingCancelled=true;recoilUntil=0;}
            if(sim.Ended)
            {
                if(endStart<0)endStart=now;
                // The last camera stays in its own sight. A short dolly can
                // only close in on an already visible, confirmed collapse.
                if(longFinale || skipFinale || !showFilms || !ArtMotion || !steady || finishingHeart==null ||
                    sim.FinalResult?.CoreDestroyed!=true || lanes==null || spires==null)return;
                for(int i=0;i<spires.Length && i<lanes.Objectives.BuildingCount;i++)
                {
                    if(spires[i]!=finishingHeart)continue;
                    var b=lanes.Objectives.BuildingAt(i);
                    if(!b.IsCore || !CanInspectStructure(i,b))return;
                    Vector3 pin=Raised(b.Position,.7f);
                    var v=battleCamera.WorldToViewportPoint(pin);
                    if(v.z>0 && v.x>.12f && v.x<.88f && v.y>.12f && v.y<.88f)
                        OffsetEye((pin-lens.position).normalized*((longFinale?1.26f:.44f)*Mathf.SmoothStep(0,1,(now-endStart)/1.32f)));
                    return;
                }
                return;
            }
            if(!steady || !ArtMotion || !sim.PlayerAt(playerIndex).Alive)return;
            if(showFilms && !openingCancelled && now-filmStart<1.12f)
            {
                float move=1f-Mathf.SmoothStep(0,1,(now-filmStart)/1.12f);
                OffsetEye(lens.forward*(.84f*move));
                return;
            }
            if(cameraKick==0)return;
            if(impactKick>0)
            {
                float side=battleCamera.WorldToViewportPoint(impactOrigin).x-.5f;
                impactAxis=(lens.up*.82f-lens.right*side).normalized*Mathf.Clamp01(impactKick);
                recoilUntil=now+.14f;
            }
            float t=(recoilUntil-now)/.14f;
            if(t>0)OffsetEye(impactAxis*(.025f*KickStrength*t*t*Mathf.Sin(10f*(1-t))));
        }

        private void Announce(string key,Color color,int priority,int suffix=0)
        {
            if(headlineUntil>Time.unscaledTime && priority<headlinePriority)return;
            headline=Label(key)+(suffix>0?"  "+suffix:"");
            headlineColor=color;
            headlinePriority=priority;
            headlineUntil=Time.unscaledTime+1.42f;
        }

        private void ReadMoments(bool reset,float now)
        {
            int points=sim.Score(0)+sim.Score(1);
            var row=sim.ResultRow(playerIndex);
            bool alive=sim.PlayerAt(playerIndex).Alive;
            bool guardian=sim.Guardian!=null && sim.Guardian.Alive;
            if(!reset)
            {
                if(!lastLife && alive)Announce("ART_RESPAWN",SeaGlass,3);
                if(lastDeaths!=row.Deaths)streak=0;
                else if(row.Kills>lastFrags)
                {
                    streak+=row.Kills-lastFrags;
                    if(streak>=2)Announce("ART_STREAK",Sunlight,4,streak);
                }
                if(lastPoints==0 && points>0)Announce("ART_FIRST",Sunlight,5);
                // Guardian spawn and capture are public. HP, windups and
                // aggro never enter the feed. Keep the correct Lord name.
                if(lastGuardian!=guardian && sim.Guardian!=null && !sim.Guardian.LordMode)
                    Announce(guardian?"ART_GUARDIAN":"ART_VANQUISHED",Sunlight,2);
            }
            lastLife=alive;lastPoints=points;lastGuardian=guardian;
            lastFrags=row.Kills;lastDeaths=row.Deaths;
            if(knownSpires!=null && lanes!=null)
            for(int i=0;i<knownSpires.Length;i++)
            {
                var b=lanes.Objectives.BuildingAt(i);
                if(b.IsCore || !CanInspectStructure(i,b)){knownSpires[i]=0;continue;}
                if(knownSpires[i]==1 && b.Health<=0)
                    Announce("ART_FALL",b.Team==sim.LocalTeam?new Color(1,.57f,.44f):SeaGlass,2);
                knownSpires[i]=b.Health>0?(byte)1:(byte)2;
            }
            if(sim.Economy is { Enabled:true } wallet)
            {
                int level=wallet.Level(playerIndex);
                int money=wallet.TotalGold(playerIndex);
                int xp=(int)wallet.Xp(playerIndex);
                if(!reset && level>lastLevel)Announce("ART_RISE",SeaGlass,1,level);
                if(!reset && alive && (money-lastMoney>=5 || xp-lastExperience>=8))
                {
                    int gold=money-lastMoney,gain=xp-lastExperience;
                    income=gold>=5?"+"+gold+" "+Label("ART_GOLD"):"";
                    if(gain>0)income+=(income.Length>0?"   ":"")+"+"+gain+" "+Label("ART_XP");
                    incomeUntil=now+.89f;
                }
                lastLevel=level;lastMoney=money;lastExperience=xp;
            }
            for(int i=0;i<3;i++)
            {
                bool ready=alive && sim.SkillUnlocked(playerIndex,i+1) && sim.SkillCooldown(i+1)<=0 &&
                    sim.CanFundSkill(playerIndex,i+1);
                if(reset || !ready)readyAt[i]=-10f;
                else if(!readySkill[i])readyAt[i]=now;
                readySkill[i]=ready;
            }
        }

        private void DrawMoments()
        {
            if(filmMatch!=sim || Event.current.type!=EventType.Repaint || aimingFinger>=0 ||
                minimap.Expanded || sim.Guardian.Reward(sim.LocalTeam).Selecting ||
                sim.Upgrades?.Pending(playerIndex)!=null || sim.GuardianDangerFor(playerIndex) ||
                MatchStory.ShowOpening(storyMatch,sim.TickIndex,MatchMotion.TickRate,sim.Ended))return;
            float now=Time.unscaledTime;
            bool eventActive=now<headlineUntil;
            if(!eventActive && (now>=incomeUntil || !sim.PlayerAt(playerIndex).Alive))return;
            var frame=BattleHud.Bounds(Fight.Objective);
            float s=Scale, width=Mathf.Min(frame.width,280*s);
            if(width<170*s)return;
            float t=eventActive?(headlineUntil-now)/1.42f:(incomeUntil-now)/.89f;
            float dy=ArtMotion?Mathf.SmoothStep(0,1,1-t)*5*s:0;
            var rect=new Rect(frame.center.x-width*.5f,frame.yMax+9*s-dy,width,30*s);
            Color tint=eventActive?headlineColor:Sunlight;
            float bar=width*.47f*(ArtMotion?Mathf.SmoothStep(0,1,(1-t)*6):1);
            BattleHud.Fill(rect,new Color(.016f,.042f,.077f,.87f));
            BattleHud.Fill(new Rect(rect.center.x-bar,rect.yMax-2*s,bar*2,1.4f*s),tint);
            BattleHud.Text(rect,eventActive?headline:income,Mathf.RoundToInt((eventActive?18:15)*s),tint);
        }

        private bool DrawFinalFilm()
        {
            if(!showFilms || filmMatch!=sim || sim.FinalResult?.CoreDestroyed!=true || endStart<0)return false;
            float duration=longFinale?HeartDuration:1.4f;
            float t=(Time.unscaledTime-endStart)/duration;
            if(t>=1 || skipFinale)return false;
            var safe=BattleHud.SafeArea;
            float s=Scale, h=32*s;
            if(t>.08f && HomeButton(
                new Rect(safe.xMax-226*s,safe.yMax-112*s,199*s,68*s),EpochText("EART_SKIP"),20,s))
            {skipFinale=true;return true;}
            if(Event.current.type!=EventType.Repaint)return true;
            if(longFinale)t=Mathf.Clamp01((t-.43f)/.57f);
            var dark=new Color(.01f,.023f,.047f,.85f);
            BattleHud.Fill(new Rect(safe.x,safe.y,safe.width,h),dark);
            BattleHud.Fill(new Rect(safe.x,safe.yMax-h,safe.width,h),dark);
            if(t<.25f)return true;
            string outcome=MatchConclusion.Outcome(sim.WinningTeam,sim.LocalTeam,false);
            Color tint=outcome=="RESULT_LOSE"?new Color(1f,.62f,.48f):Sunlight;
            float reveal=ArtMotion?Mathf.SmoothStep(0,1,(t-.25f)*4f):1;
            var center=new Vector2(safe.center.x,safe.y+safe.height*.24f);
            float w=200f*s*reveal;
            BattleHud.Fill(new Rect(center.x-w,center.y+12*s,w*2,50*s),dark);
            BattleHud.Fill(new Rect(center.x-w,center.y+62*s,w*2,2*s),tint);
            if(medallions!=null)DrawQuarter(BattleHud.Centered(center-Vector2.up*29*s,86*s*reveal),medallions,MatchConclusion.Medal(outcome));
            if(reveal>.85f)PickerText(new Rect(center.x-w,center.y+12*s,w*2,50*s),
                Label(outcome),35,s,tint,TextAnchor.MiddleCenter);
            return true;
        }

        private void ReadyGlint(Rect rect,int slot,Color tint)
        {
            if(!ArtMotion || filmMatch!=sim || !readySkill[slot-1])return;
            float phase=(Time.unscaledTime-readyAt[slot-1])/.52f;
            if(phase<0 || phase>=1)return;
            float angle=phase*5.7f-.8f;
            var p=rect.center+new Vector2(Mathf.Sin(angle),-Mathf.Cos(angle))*rect.width*.476f;
            float size=rect.width*(.08f+.055f*Mathf.Sin(phase*Mathf.PI));
            BattleHud.Fill(BattleHud.Centered(p,size),tint,true);
            BattleHud.Fill(BattleHud.Centered(p,size*.54f),Color.white,true);
        }
    }
}

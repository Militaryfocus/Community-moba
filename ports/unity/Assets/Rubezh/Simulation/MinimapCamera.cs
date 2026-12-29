#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    [Serializable]
    public sealed class CameraConfig
    {
        public float follow_forward=1.38f, follow_half_life_sec=.10f, return_half_life_sec=.16f;
        public float aim_half_life_sec=.08f, aim_max_offset=3f, teleport_snap_dist=8f;
        public float height=16.4f, back=15f, look_down=14.5f, look_forward=13.7f;

        // Keep the 16:9 vertical framing, then cap horizontal coverage on tall phones in landscape.
        public static float VerticalFov(float aspect)
        {
            const float maxAspect=2.05f;
            if(!(aspect>maxAspect))return 36f;
            return 360f/MathF.PI*MathF.Atan(MathF.Tan(MathF.PI/10f)*maxAspect/aspect);
        }

        internal void Validate()
        {
            static bool Positive(float value)=>value>0f&&!float.IsInfinity(value);
            static bool Nonnegative(float value)=>value>=0f&&!float.IsInfinity(value);
            if(!Nonnegative(follow_forward)||!Positive(follow_half_life_sec)||
               !Positive(return_half_life_sec)||!Positive(aim_half_life_sec)||
               !Nonnegative(aim_max_offset)||!Positive(teleport_snap_dist)||
               !Positive(height)||!Positive(back)||!Positive(look_down)||!Positive(look_forward))
                throw new ArgumentOutOfRangeException(nameof(CameraConfig));
        }
    }

    // GUI pixels, top-left origin. Both drags and cancel hit testing use the
    // drawn safe-area geometry, including the utility strip beside the map.
    internal readonly struct AimViewport
    {
        internal readonly Vector2 Min, Max, Screen, Cancel;
        internal readonly float HeroHeight;
        internal AimViewport(Vector2 screen,Vector2 safeMin,Vector2 safeSize,Vector2 mapMax,bool left,float heroHeight,
            float? utilityRight=null)
        {
            Screen=screen;
            HeroHeight=heroHeight;
            float s=safeSize.Y/720f;
            var end=safeMin+safeSize;
            float x=left?safeMin.X+77*s:end.X-77*s;
            float y=end.Y-410*s;
            float mapRight=utilityRight??(mapMax.X+44*s);
            if(x-37*s<mapRight && y-37*s<mapMax.Y)
                x=Math.Min(end.X-39*s,mapRight+49*s);
            Cancel=new Vector2(x,y);
            float minX=Math.Max(mapRight+16*s,safeMin.X+(left?332:235)*s);
            if(left)minX=Math.Max(minX,x+53*s);
            float maxX=end.X-(left?235:332)*s;
            // Keep the optical center inside the fallback indicator area.
            Min=new Vector2(Math.Min(minX,screen.X*.47f),safeMin.Y+76*s);
            Max=new Vector2(Math.Max(maxX,screen.X*.53f),end.Y-122*s);
        }

        // Clip the ray from the hero to the edge of the unobstructed HUD.
        internal Vector2 Indicator(Vector2 from,Vector2 to)
        {
            from=Vector2.Clamp(from,Min,Max);
            var d=to-from;
            float t=1;
            if(to.X>Max.X || to.X<Min.X)t=Math.Min(t,((d.X>0?Max.X:Min.X)-from.X)/d.X);
            if(to.Y>Max.Y || to.Y<Min.Y)t=Math.Min(t,((d.Y>0?Max.Y:Min.Y)-from.Y)/d.Y);
            return t>=1?to:from+d*t;
        }
    }

    internal enum CameraFocusMode { Follow, FreeLook, SkillAim, MinimapFocus, Return, DeathSpectate, Spectator, Replay }

    // Presentation input state, independent of Android touch and Unity rendering.
    internal sealed class MinimapCamera
    {
        internal AimViewport Viewport { get; set; }
        internal float Pullback { get; private set; }

        // Invert the perspective projection at the two usable GUI edges.
        // Pull the eye back along its optical axis only when translation
        // alone cannot fit both points. This changes neither aim nor sight.
        private Vector2 FrameAim(Vector2 hero,Vector2 end,Vector2 desired,out float distance)
        {
            var screen=Viewport.Screen;
            float aspect=screen.X/screen.Y;
            float tan=MathF.Tan(CameraConfig.VerticalFov(aspect)*MathF.PI/360f);
            var pitch=Vector2.Normalize(new Vector2(config.look_down,config.look_forward));
            float down=pitch.X,forward=pitch.Y;
            float h=config.height+.02f-.06f; // camera anchor and AimScreen plane
            float depth=h*down+config.back*forward;
            float center=config.back*down-h*forward;
            var lo=(Viewport.Min/screen*2-Vector2.One)*new Vector2(aspect*tan,-tan);
            var hi=(Viewport.Max/screen*2-Vector2.One)*new Vector2(aspect*tan,-tan);
            distance=0;
            if(down<=lo.Y*forward || lo.X>=0 || hi.X<=0 || lo.Y<=0 || hi.Y>=0)return desired;
            // The health-bar anchor is higher and closer than the ground marker.
            float rise=Viewport.HeroHeight-.06f;
            float headroom=rise*(forward+lo.Y*down)/(down-lo.Y*forward);
            bool Fit(float extra,out Vector2 focus)
            {
                float z=depth+extra;
                float far=(lo.Y*z-center)/(down-lo.Y*forward);
                float near=(hi.Y*z-center)/(down-hi.Y*forward);
                float minY=Math.Max(hero.Y+headroom,end.Y)-far,maxY=Math.Min(hero.Y,end.Y)-near;
                // Always retain the hero if a long shot needs an edge marker.
                float heroTop=Math.Min(hero.Y+headroom-far,hero.Y-near);
                float y=Math.Clamp(Math.Clamp(desired.Y,minY,Math.Max(minY,maxY)),heroTop,hero.Y-near);
                float heroZ=z+(hero.Y-y)*forward-rise*down,endZ=z+(end.Y-y)*forward;
                if(heroZ<=0){focus=hero;return false;}
                float minX=Math.Max(hero.X-hi.X*heroZ,end.X-hi.X*endZ);
                float maxX=Math.Min(hero.X-lo.X*heroZ,end.X-lo.X*endZ);
                float x=Math.Clamp(Math.Clamp(desired.X,minX,Math.Max(minX,maxX)),hero.X-hi.X*heroZ,hero.X-lo.X*heroZ);
                focus=new Vector2(x,y);
                return minX<=maxX && minY<=maxY;
            }
            if(Fit(0,out var result))return result;
            float lower=0;
            distance=depth*1.25f;
            for(int j=0;j<10;j++)
            {
                float mid=(lower+distance)*.5f;
                if(Fit(mid,out _))distance=mid;else lower=mid;
            }
            Fit(distance,out result);
            return result;
        }

        private readonly Vector2 half;
        private readonly Vector2[] lanes;
        private readonly CameraConfig config;
        private int? owner, freeOwner;
        private Vector2? freeFocus;
        private Vector2 current, previousHero;
        private Vector2 returnOrigin;
        private float returnElapsed,returnDuration,returnPullback;
        private bool initialized, previousAlive;
        public Vector2? CurrentFocus=>initialized?current:null;
        public CameraFocusMode Mode { get; private set; }
        public int? FreePointer=>freeOwner;
        public bool FreeLookActive=>freeFocus.HasValue;
        private uint choice;
        private Vector2 origin;
        private bool released, dragged;
        private TacticalSignalKind armedSignal,activeSignal;
        private (TacticalSignalKind Kind,Vector2 Point)? completedSignal;
        public TacticalSignalKind ArmedSignal=>armedSignal;
        public bool Expanded { get; private set; }
        public bool ToggleExpanded()
        {
            if(owner.HasValue||freeOwner.HasValue)return false;
            Expanded=!Expanded;return true;
        }
        public Vector2? Focus { get; private set; }

        public MinimapCamera(Vector2 halfExtent, float[] laneX) : this(halfExtent, Array.ConvertAll(laneX, x => new Vector2(x, 0))) { }

        public MinimapCamera(Vector2 halfExtent, Vector2[] laneCenters,CameraConfig? cameraConfig=null)
        {
            if (!(halfExtent.X > 0f) || !(halfExtent.Y > 0f) ||
                float.IsInfinity(halfExtent.X + halfExtent.Y))
                throw new ArgumentOutOfRangeException(nameof(halfExtent));
            half = halfExtent;
            lanes = (Vector2[])laneCenters.Clone();
            config=cameraConfig??new CameraConfig();
            config.Validate();
        }

        public Vector2 Project(Vector2 world) => new Vector2((world.X / half.X + 1f) * .5f,
            (1f - world.Y / half.Y) * .5f);

        // Keep icons legible when the panel expands without allowing them to
        // grow as fast as the terrain. Input always uses the untouched field.
        internal static float MarkerScale(float height, float uiScale)
        {
            if(!(uiScale>0f)||!Finite(new Vector2(height,uiScale)))return 1f;
            float ratio=Math.Clamp(height/(216f*uiScale),1f,1.5625f);
            return uiScale*MathF.Sqrt(ratio);
        }

        // Clip the true four ground-ray edges. Clamping their endpoints
        // separately would invent a false camera edge along a map boundary.
        internal bool ProjectEdge(Vector2 a,Vector2 b,out Vector2 start,out Vector2 end)
        {
            start=end=default;
            if(!Finite(a)||!Finite(b))return false;
            var origin=Project(a);
            var delta=Project(b)-origin;
            if(!Finite(origin)||!Finite(delta)||delta.LengthSquared()<1e-12f)return false;
            float lo=0f,hi=1f;
            bool Clip(float x,float step)
            {
                if(MathF.Abs(step)<1e-7f)return x>=0f&&x<=1f;
                float t0=-x/step,t1=(1f-x)/step;
                lo=Math.Max(lo,Math.Min(t0,t1));
                hi=Math.Min(hi,Math.Max(t0,t1));
                return lo<hi;
            }
            if(!Clip(origin.X,delta.X)||!Clip(origin.Y,delta.Y))return false;
            start=Vector2.Clamp(origin+delta*lo,Vector2.Zero,Vector2.One);
            end=Vector2.Clamp(origin+delta*hi,Vector2.Zero,Vector2.One);
            return true;
        }

        public Vector2 Unproject(Vector2 unit)
        {
            if(!Finite(unit))return Vector2.Zero;
            unit = Vector2.Clamp(unit, Vector2.Zero, Vector2.One);
            return new Vector2(unit.X * 2f - 1f, 1f - unit.Y * 2f) * half;
        }

        public int? Pointer => owner;
        public bool Owns(int id) => owner == id;
        public bool Begin(int id, Vector2 unit, uint blessingDeadline)
        {
            if (owner.HasValue || freeOwner.HasValue || !Finite(unit) || unit.X < 0f || unit.X > 1f || unit.Y < 0f || unit.Y > 1f)
                return false;
            owner = id;
            origin = unit;
            activeSignal=armedSignal;
            armedSignal=TacticalSignalKind.None;
            completedSignal=null;
            choice = activeSignal==TacticalSignalKind.None?blessingDeadline:0;
            released = dragged = false;
            if (choice == 0 && activeSignal==TacticalSignalKind.None) Focus = Unproject(unit);
            return true;
        }

        public void Move(int id, Vector2 unit, Vector2 pixelsPerUnit, float slop)
        {
            if (!Owns(id) || released || !Finite(unit) || !Finite(pixelsPerUnit) ||
                !(slop>=0f) || float.IsInfinity(slop)) return;
            if (choice == 0 && activeSignal==TacticalSignalKind.None) Focus = Unproject(unit);
            else if (((unit - origin) * pixelsPerUnit).LengthSquared() > slop * slop) dragged = true;
        }

        public int End(int id, Vector2 unit, Vector2 pixelsPerUnit, float slop, uint blessingDeadline, bool canceled)
        {
            if (!Owns(id)) return -1;
            if(!Finite(unit)||!Finite(pixelsPerUnit)||!(slop>=0f)||float.IsInfinity(slop))canceled=true;
            if (!canceled) Move(id, unit, pixelsPerUnit, slop);
            owner = null;
            if(activeSignal!=TacticalSignalKind.None)
            {
                if(!released&&!canceled&&!dragged&&unit.X>=0f&&unit.X<=1f&&unit.Y>=0f&&unit.Y<=1f)
                    completedSignal=(activeSignal,Unproject(unit));
                activeSignal=TacticalSignalKind.None;
                return -1;
            }
            if (canceled && choice == 0) Focus = null;
            if (released || canceled || dragged || choice == 0 || choice != blessingDeadline ||
                unit.X < 0f || unit.X > 1f || unit.Y < 0f || unit.Y > 1f) return -1;
            var world = Unproject(unit);
            int closest = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < lanes.Length; i++)
            {
                float distance = Vector2.DistanceSquared(lanes[i], world);
                if (distance >= best) continue;
                best = distance;
                closest = i;
            }
            return closest;
        }

        // Preserve a deliberate overview while the player uses a second
        // finger on the joystick. Movement resumes normal follow after release.
        public void FollowOnMovement()
        {
            if(freeOwner.HasValue)return;
            if(owner.HasValue&&!released)
            {
                // A route vote and a ping are taps, not view drags. A second
                // finger moving the hero must not cancel either command.
                if(activeSignal!=TacticalSignalKind.None||choice!=0)Focus=null;
                return;
            }
            FollowHero();
        }

        public void FollowHero()
        {
            Focus = null;
            // Keep consuming a canceled drag pointer until its actual
            // release, so it cannot become a stray attack/skill gesture.
            freeFocus=null;
            released = owner.HasValue;
        }

        public bool ArmSignal(TacticalSignalKind kind)
        {
            if(owner.HasValue||freeOwner.HasValue || kind is < TacticalSignalKind.None or > TacticalSignalKind.Retreat)return false;
            armedSignal=armedSignal==kind?TacticalSignalKind.None:kind;
            return true;
        }

        public (TacticalSignalKind Kind,Vector2 Point)? ConsumeSignal()
        {
            var value=completedSignal;completedSignal=null;return value;
        }

        public bool BeginFreeLook(int id,Vector2 fallback)
        {
            if(owner.HasValue||freeOwner.HasValue||!Finite(fallback))return false;
            freeOwner=id;
            freeFocus=Clamp(CurrentFocus??Focus??fallback);
            Focus=null;
            return true;
        }

        public bool OwnsFree(int id)=>freeOwner==id;
        public void MoveFreeLook(int id,Vector2 worldDelta)
        {
            if(!OwnsFree(id)||!freeFocus.HasValue||!Finite(worldDelta))return;
            var target=freeFocus.Value+worldDelta;
            if(Finite(target))freeFocus=Clamp(target);
        }

        public void EndFreeLook(int id)
        {
            if(!OwnsFree(id))return;
            freeOwner=null;freeFocus=null;
        }

        // Camera only consumes approved presentation inputs. Resolving
        // focus never queries or modifies team sight or match state.
        public Vector2 ResolveFocus(Vector2 hero,bool alive,Vector2? alliedSpectate,
            Vector2? skillAimEnd,float deltaSeconds,CameraFocusMode? readOnlyMode=null)
        {
            if(!Finite(hero))return initialized?current:Vector2.Zero;
            hero=Clamp(hero);
            if(!float.IsNaN(deltaSeconds)&&!float.IsInfinity(deltaSeconds))deltaSeconds=Math.Clamp(deltaSeconds,0f,.25f);
            else deltaSeconds=0f;
            bool lifeChanged=initialized&&alive!=previousAlive;
            if(lifeChanged&&!readOnlyMode.HasValue&&!owner.HasValue&&!freeOwner.HasValue)Focus=null;
            float pullback=0;
            Vector2 desired;
            CameraFocusMode wanted;
            if(freeFocus.HasValue){desired=freeFocus.Value;wanted=CameraFocusMode.FreeLook;}
            else if(Focus.HasValue){desired=Focus.Value;wanted=CameraFocusMode.MinimapFocus;}
            else if(readOnlyMode is CameraFocusMode.Spectator or CameraFocusMode.Replay)
            {
                desired=(alliedSpectate.HasValue&&Finite(alliedSpectate.Value)?alliedSpectate.Value:hero)+
                    new Vector2(0,config.follow_forward);
                wanted=readOnlyMode.Value;
            }
            else if(!alive)
            {
                desired=(alliedSpectate.HasValue&&Finite(alliedSpectate.Value)?alliedSpectate.Value:hero)+
                    new Vector2(0,config.follow_forward);
                wanted=CameraFocusMode.DeathSpectate;
            }
            else if(skillAimEnd.HasValue&&Finite(skillAimEnd.Value))
            {
                var offset=Clamp(skillAimEnd.Value)-hero;
                float length=offset.Length();
                if(length>config.aim_max_offset)offset*=config.aim_max_offset/length;
                desired=hero+new Vector2(0,config.follow_forward)+offset;
                if(Viewport.Screen.X>0 && Viewport.Screen.Y>0)
                    desired=FrameAim(hero,skillAimEnd.Value,desired,out pullback);
                wanted=CameraFocusMode.SkillAim;
            }
            else
            {
                desired=hero+new Vector2(0,config.follow_forward);
                wanted=CameraFocusMode.Follow;
                if(initialized&&Mode!=CameraFocusMode.Follow&&
                   (Vector2.DistanceSquared(desired,current)>.0025f||Pullback>0f))wanted=CameraFocusMode.Return;
            }
            desired=Clamp(desired);
            bool direct=wanted is CameraFocusMode.FreeLook or CameraFocusMode.MinimapFocus;
            bool respawned=initialized&&alive&&!previousAlive;
            bool teleported=initialized&&alive&&previousAlive&&
                Vector2.DistanceSquared(hero,previousHero)>config.teleport_snap_dist*config.teleport_snap_dist;
            if(!initialized||direct||((respawned||teleported)&&wanted is CameraFocusMode.Follow or CameraFocusMode.Return))
            {
                current=desired;
                Pullback=pullback;
                if(wanted==CameraFocusMode.Return)wanted=CameraFocusMode.Follow;
            }
            else if(wanted==CameraFocusMode.Return)
            {
                // Converge to a running hero in finite time. A distance-only
                // threshold never closes while the target moves continuously.
                if(Mode!=CameraFocusMode.Return)
                {
                    returnOrigin=current;
                    returnPullback=Pullback;
                    returnElapsed=0f;
                    float span=Math.Min(1f,Vector2.Distance(current,desired)/config.teleport_snap_dist);
                    returnDuration=config.return_half_life_sec*(1f+1.8f*span);
                }
                returnElapsed+=deltaSeconds;
                float t=Math.Min(1f,returnElapsed/returnDuration);
                float blend=t*t*(3f-2f*t);
                current=Vector2.Lerp(returnOrigin,desired,blend);
                Pullback=returnPullback*(1f-blend);
                if(t>=1f)wanted=CameraFocusMode.Follow;
            }
            else
            {
                float halfLife=wanted==CameraFocusMode.SkillAim?config.aim_half_life_sec:
                    wanted==CameraFocusMode.DeathSpectate?config.return_half_life_sec:config.follow_half_life_sec;
                float blend=1f-MathF.Pow(.5f,deltaSeconds/halfLife);
                current=Vector2.Lerp(current,desired,blend);
                Pullback+=(pullback-Pullback)*blend;
                if(MathF.Abs(Pullback-pullback)<.01f)Pullback=pullback;
                if(Vector2.DistanceSquared(current,desired)<=.0025f)
                    current=desired;
            }
            Mode=wanted;initialized=true;previousHero=hero;previousAlive=alive;
            return current;
        }

        private Vector2 Clamp(Vector2 value)=>Vector2.Clamp(value,-half,half);
        private static bool Finite(Vector2 value)=>!float.IsNaN(value.X)&&!float.IsNaN(value.Y)&&
            !float.IsInfinity(value.X)&&!float.IsInfinity(value.Y);
    }
}

namespace Rubezh.Simulation
{
    // Input threshold is wall-clock UI time. All accepted commands below
    // are tied to the simulation tick, including after a replay seek.
    public static class RallyGesture
    {
        public const int HoldMilliseconds=350;
        public static bool Opens(int milliseconds)=>milliseconds>=HoldMilliseconds;
    }

    public enum RallyAction { None, Defend, Objective, Wave, Join, Busy, Cancel, Siege }
    public enum RallyEnd { None, Expired, Canceled, Retreat, Destroyed, Completed, MatchOver }
    public struct TeamRally
    {
        public int Team,Author,Sequence,Accepted,Busy,Votes,Structure,Alternative;
        public RallyAction Intent;
        public Vector2 Original,Point,SiegePoint;
        public uint Opened,Expires;
        public bool Switched;
        internal int ObjectiveKills;
        internal bool Late;
        internal uint NextLord,SwitchedAt;
        internal Vector2 ObjectivePoint;
        public int Key=>Sequence*10+Author;
        public bool Includes(int seat)=>(Accepted&(1<<seat))!=0;
        internal static int Count(int mask)
        {
            int count=0;
            while(mask!=0){mask&=mask-1;count++;}
            return count;
        }
        public int Participants=>Count(Accepted);
        public bool Gathering=>Participants>=3;
        public uint Remaining(uint now)=>now>=Expires?0:Expires-now;
    }
    public readonly struct RallyRecord
    {
        public readonly TeamRally State;
        public readonly uint Tick;
        public readonly int Sender;
        public readonly RallyAction Action;
        public readonly RallyEnd End;
        internal RallyRecord(TeamRally state,uint tick,int sender,RallyAction action,RallyEnd end)
        {State=state;Tick=tick;Sender=sender;Action=action;End=end;}
    }

    public sealed partial class OfflineSkirmish
    {
        // Offline replay and the network authority enable rallies separately.
        // An offline switch alone cannot enable a new network protocol.
        public const int LocalRallyProtocol=1, RallyTapeVersion=6;
        private bool rallyEnabled,authorityRallies;
        private readonly TeamRally[] rallies=new TeamRally[2];
        private readonly uint[] nextRally=new uint[2],warnings=new uint[2*MatchMotion.TeamSize];
        private readonly int[] rallySerial=new int[2*MatchMotion.TeamSize];
        private readonly System.Collections.Generic.List<RallyRecord> rallyLog=new System.Collections.Generic.List<RallyRecord>();
        internal System.Collections.Generic.IReadOnlyList<RallyRecord> RallyLog=>rallyLog;
        private bool RalliesEnabled=>rallyEnabled&&TeamPlay&&(authorityInputs!=null)==authorityRallies&&
            !BotScrimmage&&Training==null&&Expedition==null;
        public bool LocalRallies=>RalliesEnabled&&authorityInputs==null;
        internal void ConfigureAuthorityRallies(bool enabled)
        {
            if(TickIndex!=0||authorityInputs==null||rallyLog.Count!=0||enabled&&
                (!TeamPlay||BotScrimmage||Training!=null||Expedition!=null))
                throw new InvalidOperationException("Rallies require fresh authoritative team play.");
            rallyEnabled=authorityRallies=enabled;
        }
        internal uint RallyReady(int team)=>nextRally[team];
        public bool ConfigureLocalRallies(int protocol,int replayVersion)
        {
            if(TickIndex!=0||rallyLog.Count>0||authorityInputs!=null)return false;
            rallyEnabled=protocol==LocalRallyProtocol&&replayVersion==RallyTapeVersion;
            return LocalRallies;
        }
        public uint RallyVoteWindow=>(uint)(tactics?.rally_vote_ticks??0);
        public TeamRally? LocalRally=>LocalRallies?ActiveRally(LocalTeam):null;
        internal TeamRally? ActiveRally(int team)=>RalliesEnabled&&!Ended&&(uint)team<2&&
            rallies[team].Expires>TickIndex?rallies[team]:(TeamRally?)null;
        public bool MayProposeRally(int seat)=>RalliesEnabled&&!Ended&&(uint)seat<(uint)PlayerCount&&hp[seat]>0&&
            !ActiveRally(motion.HeroAt(seat).Spec.Team).HasValue&&TickIndex>=nextRally[motion.HeroAt(seat).Spec.Team];
        private void ReportRally(int team,int seat,RallyAction action,RallyEnd end=RallyEnd.None)
        {
            rallyLog.Add(new RallyRecord(rallies[team],TickIndex,seat,action,end));
        }
        private void EndRally(int team,RallyEnd reason,int actor=-1)
        {
            if(rallies[team].Expires==0)return;
            ReportRally(team,actor,RallyAction.None,reason);
            rallies[team]=default;
            nextRally[team]=TickIndex+(uint)tactics!.rally_cooldown_ticks;
        }
        private int RallyTower(int team,Vector2 point,bool alternative)
        {
            int selected=-1;float best=alternative?float.PositiveInfinity:tactics!.team_focus_radius;
            for(int i=0;i<Lanes!.Objectives.BuildingCount;i++)
            {
                var b=Lanes.Objectives.BuildingAt(i);
                if(b.IsCore||b.Health<=0||(b.Team==team)==alternative)continue;
                if(alternative&&(Lanes.Objectives.IsProtected(i)||!CanSeePoint(team,b.Position,Lanes.KitBuildingRadius(i))||
                    !Lanes.BotHasTowerCover(team,b.Position,tactics!.tower_range)))continue;
                float d=Vector2.Distance(b.Position,point);
                if(d<best){best=d;selected=i;}
            }
            return selected;
        }
        private bool CanVoteTower(TeamRally state)
        {
            int b=state.Alternative;
            return b>=0&&Lanes!.Objectives.BuildingAt(b).Health>0&&!Lanes.Objectives.IsProtected(b)&&
                CanSeePoint(state.Team,state.SiegePoint,Lanes.KitBuildingRadius(b))&&
                Lanes.BotHasTowerCover(state.Team,state.SiegePoint,tactics!.tower_range);
        }
        private bool PickRallyPoint(ref TeamRally state)
        {
            if(state.Intent==RallyAction.Wave)return true;
            if(state.Intent==RallyAction.Defend)
            {
                state.Structure=RallyTower(state.Team,state.Original,false);
                if(state.Structure<0)return false;
                state.Point=Lanes!.Objectives.BuildingAt(state.Structure).Position;
                return true;
            }
            if(state.Intent!=RallyAction.Objective)return false;
            float best=tactics!.team_focus_radius;
            bool found=false;
            if(Neutrals is {} river)
            {
                var publicPit=river.NextSpiritPosition(TickIndex,river.RiverTactics?.approach_notice_sec??0f);
                if(river.Spirit is {Alive:true} seen && CanSeePoint(state.Team,seen.Position,seen.Radius))publicPit=seen.Position;
                if(publicPit.HasValue&&Vector2.Distance(state.Original,publicPit.Value)<=best)
                {
                    state.Point=publicPit.Value;
                    best=Vector2.Distance(state.Original,state.Point);
                    state.ObjectiveKills=river.SpiritKills(0)+river.SpiritKills(1);
                    found=true;
                }
            }
            if(Guardian is {Alive:true} boss && Vector2.Distance(state.Original,boss.Position)<=best)
            {
                found=true;state.Point=boss.Position;state.Late=true;state.NextLord=boss.NextSpawn;
            }
            if(found&&LocalRallies&&tactics.rally_vote_trial&&!IsRecordingReplay)
            {
                state.Alternative=RallyTower(state.Team,state.Point,true);
                if(state.Alternative>=0)state.SiegePoint=Lanes!.Objectives.BuildingAt(state.Alternative).Position;
            }
            return found;
        }

        // A queued response includes the original proposal key. Old packets
        // can neither vote in a later proposal nor extend the current timer.
        public bool TryLocalRally(RallyAction action,Vector2 point=default,int key=0)=>
            LocalRallies&&ApplyRally(humanIndex,action,point,key,true);
        internal bool ApplyRally(int seat,RallyAction action,Vector2 point,int key,bool record,uint sequence=0)
        {
            if(!RalliesEnabled||Ended||(uint)seat>=(uint)PlayerCount||!ReplayFrame.Finite(point)||
                Math.Abs(point.X)>motion.HalfExtent.X||Math.Abs(point.Y)>motion.HalfExtent.Y)return false;
            int team=motion.HeroAt(seat).Spec.Team;
            ref var state=ref rallies[team];
            if(action is RallyAction.Defend or RallyAction.Objective or RallyAction.Wave)
            {
                if(key!=0||!MayProposeRally(seat)||state.Expires!=0)return false;
                if(sequence>(int.MaxValue-9)/10)return false;
                var proposed=new TeamRally{Team=team,Author=seat,Sequence=sequence==0?rallySerial[seat]+1:(int)sequence,
                    Intent=action,Accepted=1<<seat,Opened=TickIndex,Expires=TickIndex+(uint)tactics!.rally_duration_ticks,
                    Original=point,Point=point,Structure=-1,Alternative=-1};
                if(!PickRallyPoint(ref proposed))return false;
                state=proposed;
                rallySerial[seat]=proposed.Sequence;
                for(int j=0;j<PlayerCount;j++)if(motion.HeroAt(j).Spec.Team==team)warnings[j]=0;
                ReportRally(team,seat,action);
            }
            else
            {
                if(state.Expires<=TickIndex||state.Key!=key)return false;
                if(action==RallyAction.Cancel)
                {
                    if(seat!=state.Author)return false;
                    EndRally(team,RallyEnd.Canceled,seat);
                }
                else
                {
                    if(hp[seat]<=0||action is not (RallyAction.Join or RallyAction.Busy or RallyAction.Siege))return false;
                    if(action==RallyAction.Siege&&(state.Alternative<0||state.Switched||
                        TickIndex-state.Opened>=(uint)tactics!.rally_vote_ticks||
                        !CanVoteTower(state)))return false;
                    int bit=1<<seat;
                    if(((action==RallyAction.Join?state.Accepted:action==RallyAction.Busy?state.Busy:state.Votes)&bit)!=0)
                        return true;
                    state.Accepted&=~bit;state.Busy&=~bit;state.Votes&=~bit;
                    if(action==RallyAction.Join)state.Accepted|=bit;
                    if(action==RallyAction.Busy)state.Busy|=bit;
                    if(action==RallyAction.Siege)state.Votes|=bit;
                    if(TeamRally.Count(state.Votes)>=3)
                    {
                        state.Switched=true;state.SwitchedAt=TickIndex;state.ObjectivePoint=state.Point;
                        state.Accepted=state.Votes;state.Busy=state.Votes=0;
                        state.Structure=state.Alternative;state.Point=state.SiegePoint;
                    }
                    ReportRally(team,seat,action);
                }
            }
            if(record)RecordLocalReplayAction(ReplayActionKind.Rally,seat,(int)action,key,point);
            return true;
        }

        internal void DetachRally(int seat)
        {
            if((uint)seat>=(uint)PlayerCount)return;
            int team=motion.HeroAt(seat).Spec.Team;
            ref var state=ref rallies[team];int bit=1<<seat;
            if(((state.Accepted|state.Busy|state.Votes)&bit)==0)return;
            state.Accepted&=~bit;state.Busy&=~bit;state.Votes&=~bit;
            ReportRally(team,seat,RallyAction.None);
        }
        private void RetreatWarning(int seat,Vector2 point)
        {
            int team=motion.HeroAt(seat).Spec.Team;
            if(ActiveRally(team) is not {} state)return;
            // Accept a retreat at the original pit in the same tick as a
            // decisive vote, whichever of the two commands was decoded first.
            float radius=tactics!.rally_warning_radius;
            if(Vector2.Distance(point,state.Point)>radius&&
                !(state.Switched&&state.SwitchedAt==TickIndex&&Vector2.Distance(point,state.ObjectivePoint)<=radius))return;
            warnings[seat]=TickIndex+(uint)tactics.rally_warning_ticks;
            for(int i=0;i<PlayerCount;i++)
                if(i!=seat&&motion.HeroAt(i).Spec.Team==team&&warnings[i]>TickIndex)
                {EndRally(team,RallyEnd.Retreat,seat);return;}
        }
        private void MaintainRallies(bool respond=true)
        {
            if(!rallyEnabled)return;
            for(int team=0;team<2;team++)
            {
                ref var state=ref rallies[team];
                if(state.Expires==0)continue;
                if(Ended){EndRally(team,RallyEnd.MatchOver);continue;}
                if(TickIndex>=state.Expires){EndRally(team,RallyEnd.Expired);continue;}
                if(state.Structure>=0&&Lanes!.Objectives.BuildingAt(state.Structure).Health<=0)
                {EndRally(team,RallyEnd.Destroyed);continue;}
                if(state.Intent==RallyAction.Objective&&!state.Switched&&
                    (state.Late?Guardian==null||Guardian.NextSpawn!=state.NextLord:
                        Neutrals==null||Neutrals.SpiritKills(0)+Neutrals.SpiritKills(1)!=state.ObjectiveKills||Neutrals.TurtleFinished))
                {EndRally(team,RallyEnd.Completed);continue;}
                if(!respond)continue;
                for(int i=0;i<hp.Length;i++)
                {
                    if(motion.HeroAt(i).Spec.Team!=team)continue;
                    if(hp[i]<=0f){DetachRally(i);continue;}
                    if(TickIndex%(uint)tactics!.team_step_ticks!=0||IsControlled(i)||i==state.Author||
                        ((state.Accepted|state.Votes|state.Busy)&(1<<i))!=0)continue;
                    var actor=motion.HeroAt(i);
                    float stop=Math.Max(attacks[i].Range*.7f,actor.Spec.BodyRadius);
                    if(state.Structure>=0)stop+=Lanes!.KitBuildingRadius(state.Structure);
                    bool ready=ReadyForCall(i,team)&&!Assigned(team,i)&&baseGuard[team]!=i&&
                        hp[i]>=MaxHealth(i)*tactics.signal_response_min_hp;
                    int eta=ready&&SafeFlank(i,state.Point,tactics)?
                        WalkTicks(i,actor.Position,state.Point,stop,out _):int.MaxValue;
                    RallyAction reply=eta<=state.Remaining(TickIndex)?RallyAction.Join:RallyAction.Busy;
                    if(ready&&state.Alternative>=0&&!state.Switched&&
                        TickIndex-state.Opened<(uint)tactics.rally_vote_ticks&&
                        CanVoteTower(state)&&SafeFlank(i,state.SiegePoint,tactics))
                    {
                        float siegeStop=stop+Lanes!.KitBuildingRadius(state.Alternative);
                        int siege=WalkTicks(i,actor.Position,state.SiegePoint,siegeStop,out _);
                        if(siege<eta&&siege<=state.Remaining(TickIndex))reply=RallyAction.Siege;
                    }
                    ApplyRally(i,reply,default,state.Key,false);
                }
            }
        }
        private bool FollowRally(int i,int team,TacticsRules rules,out Vector2 move)
        {
            move=default;
            if(ActiveRally(team) is not {} state||!state.Gathering||!state.Includes(i)||!ReadyForCall(i,team)||
                !SafeFlank(i,state.Point,rules)||hp[i]<MaxHealth(i)*rules.signal_response_min_hp)return false;
            var actor=motion.HeroAt(i);
            float stop=Math.Max(attacks[i].Range*.7f,actor.Spec.BodyRadius);
            if(state.Structure>=0)stop+=Lanes!.KitBuildingRadius(state.Structure);
            if(WalkTicks(i,actor.Position,state.Point,stop,out var next)==int.MaxValue)return false;
            intentions[i]=BotIntent.Signal;
            move=SafeApproach(actor,next-actor.Position,rules);
            return true;
        }
    }
}

namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        public uint MatchTicksLeft=>TickIndex>=endTick?0:endTick-TickIndex;
        public bool FinalMinute=>!Ended&&endTick==1800*MatchMotion.TickRate&&MatchTicksLeft<=60*MatchMotion.TickRate;
        public bool KnowsBuilding(int index)
        {
            if(Ended||Lanes==null||(uint)index>=(uint)Lanes.Objectives.BuildingCount)return false;
            var b=Lanes.Objectives.BuildingAt(index);
            return b.Health>0&&(b.Team==LocalTeam||!UsesTeamVision||CanSeePoint(LocalTeam,b.Position,Lanes.KitBuildingRadius(index)));
        }
        public (uint Ticks,float Amount) RepairForecast(int index)
        {
            if(!KnowsBuilding(index))return default;
            var o=Lanes!.Objectives;uint at=o.CoreRepairAt(index);
            return at>TickIndex?(at-TickIndex,o.NextRepairAmount(index)):default;
        }
        public bool WardReady(int index)=>KnowsBuilding(index)&&Lanes!.Objectives.BaseWardPending(index);
        public int? KnownCoreLead()
        {
            if(!FinalMinute||Lanes==null)return null;
            int known=0;
            for(int i=0;i<Lanes.Objectives.BuildingCount;i++)
            {
                var b=Lanes.Objectives.BuildingAt(i);
                if(!b.IsCore||!KnowsBuilding(i))continue;
                known++;
            }
            if(known!=2)return null;
            int? winner=Lanes.WinnerAtTimeLimit();
            return !winner.HasValue?0:winner.Value==LocalTeam?1:-1;
        }
        public int EstimateWalk(Vector2 from,Vector2 point,float stop=0)
        {
            if(!ReplayFrame.Finite(from)||!ReplayFrame.Finite(point)||stop<0||float.IsInfinity(stop)||float.IsNaN(stop)||!TeamPlay)return -1;
            int ticks=WalkTicks(humanIndex,from,point,stop,out _,true);
            return ticks==int.MaxValue?-1:ticks;
        }
        public Vector2? FirstAssignment()
        {
            if(!TeamPlay||Ended||TickIndex>=MatchMotion.TickRate*30||Training!=null||Expedition!=null||
                hp[humanIndex]<=0f||lastShot[humanIndex]!=0||RecentAlliedHeroCombat(LocalTeam,humanIndex))return null;
            var actor=motion.HeroAt(humanIndex);
            var role=mapRoles[humanIndex];
            if(role==ArenaRole.Roam)
            {
                int ally=AllyAtRole(-1,LocalTeam,ArenaRole.Mid);
                if(ally<0)ally=NearestFitAlly(humanIndex,tactics!.roam_escort_radius);
                return ally>=0?motion.HeroAt(ally).Position:(Vector2?)null;
            }
            if(role==ArenaRole.Jungle)
            {
                if(Neutrals==null)return null;
                Vector2? first=null;float best=float.PositiveInfinity;
                for(int n=0;n<Neutrals.Monsters.Count;n++)
                {
                    var c=Neutrals.Monsters[n];
                    if(Vector2.Dot(c.Home,EconomyCore(LocalTeam))<=0||
                        (emptyThrough.GetLength(1)>n&&emptyThrough[LocalTeam,n]>TickIndex))continue;
                    float d=Vector2.DistanceSquared(actor.Position,c.Home);
                    if(d>=best||TickIndex>=c.InitialSpawnAt&&CanSeePoint(LocalTeam,c.Home,c.Radius)&&
                        (!c.Alive||!CanSeePoint(LocalTeam,c.Position,c.Radius)))continue;
                    best=d;first=c.Home;
                }
                return first;
            }
            int route=ArenaRoles.Route(role);
            var path=Lanes!.TacticalRoute(route);
            float progress=-1f;
            for(int n=0;n<Lanes.Creeps.Count;n++)
            {
                var c=Lanes.Creeps[n];
                if(c.Health>0&&c.Team==LocalTeam&&c.Route==route&&!c.IsSummon)
                    progress=Math.Max(progress,path.TeamProgress(LocalTeam,c.Position));
            }
            return path.TeamAt(LocalTeam,progress<0?path.Length*.32f:Math.Max(0,progress-actor.Spec.BodyRadius*2));
        }
    }
}

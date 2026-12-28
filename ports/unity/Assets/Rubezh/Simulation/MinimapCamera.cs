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

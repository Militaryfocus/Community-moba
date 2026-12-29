using System;
using System.Numerics;

namespace Rubezh.Preview
{
    // UI-only state. Never passed to the simulation, aim solver or replay.
    internal static class ArenaPresentation
    {
        // Distances are in the same 720p units as the drawn stick. Feed
        // the normalized result to both motion and the thumb indicator.
        internal const float StickRadius=48f, StickRest=4f;
        internal const float StickPlate=264f, StickThumb=104f;

        // The suspended anchor touches down first, then the right pauldron.
        // Metres in model space, measured across the four skins at 30 Hz.
        internal static float GranitFallLift(float phase)
        {
            float Ease(float a,float b)
            {
                float t=Math.Clamp((phase-a)/(b-a),0f,1f);
                return t*t*(3f-2f*t);
            }
            return .078f*Ease(.48f,.60f)+.081f*Ease(.61f,.79f);
        }

        // Draw in safe-area coordinates measured in 720p units. Keep the
        // plate and pointer inside the safe area, without changing the input origin.
        internal static Vector2 StickCenter(Vector2 contact,float width,bool active,bool mirror,float height=720f)
        {
            if(!(width>0f) || !(height>0f) || float.IsInfinity(width+height))return Vector2.Zero;
            if(!active)
            {
                float inset=Math.Min(width*.5f,250f);
                return new Vector2(mirror?width-inset:inset,height-156f);
            }
            const float edge=StickPlate*.5f;
            return new Vector2(width<edge*2?width*.5f:Math.Clamp(contact.X,edge,width-edge),
                height<edge*2?height*.5f:Math.Clamp(contact.Y,edge,height-edge));
        }

        internal struct SoftFocus
        {
            private int held,challenger;
            private uint previous;
            internal int Current=>held-1;
            internal int Select(uint tick,int next,float candidate,float current,bool valid,bool direct=false)
            {
                if(!valid||held==0||direct){held=next+1;challenger=0;previous=tick;return Current;}
                if(previous==tick)return Current;
                if(next<0||held==next+1||current<=0||candidate<=0||candidate>current*.92f)challenger=0;
                else if(challenger==next+1&&previous+1==tick){held=next+1;challenger=0;}
                else challenger=next+1;
                previous=tick;return Current;
            }
        }

        internal static bool TouchBefore(int phase,int id,int otherPhase,int otherId,long at=0,long otherAt=0) =>
            phase<otherPhase||phase==otherPhase&&(at<otherAt||at==otherAt&&id<otherId);

        internal static string? Refusal(bool alive,bool controlled,bool unlocked,float cd,bool funded,bool target)
            => !alive?"FIELD_DEAD":controlled?"FIELD_CONTROL":!unlocked?"FIELD_RANK":
                !SkillBuffer.InWindow(cd)?"FIELD_CD":!funded?"FIELD_COST":!target?"FIELD_TARGET":null;

        internal static Vector2 Thumb(Vector2 pixels,float scale,float rest,ref bool engaged)
        {
            if(!(scale>0)||float.IsInfinity(scale)||!(rest>=.05f&&rest<=.25f)){engaged=false;return default;}
            var unit=pixels/(StickRadius*scale);
            float length=unit.Length();
            if(!(length>=rest-.02f-1e-6f)||float.IsInfinity(length)){engaged=false;return default;}
            if(length<=rest+1e-6f)return default;
            engaged=true;
            return unit*(Math.Min(1f,(length-rest)/(1-rest))/length);
        }
        internal static Vector2 StickInput(Vector2 pixels,float scale)
        {
            if(!(scale>0f) || float.IsInfinity(scale))return Vector2.Zero;
            var delta=pixels/scale;
            float radius=delta.Length();
            if(!(radius>StickRest) || float.IsInfinity(radius))return Vector2.Zero;
            float power=Math.Min(1f,(radius-StickRest)/(StickRadius-StickRest));
            return delta*(power/radius);
        }

        // Keep the length of a partial drag for placed dashes and ground spells.
        // Input pixels use a bottom-left origin, independent of GUI hit testing.
        internal static Vector2 SkillDrag(Vector2 pixels,float scale,Vector2 right,Vector2 forward,
            Vector2? contact=null,Vector2? extent=null)
        {
            if(!(scale>0f) || float.IsInfinity(scale))return Vector2.Zero;
            var delta=pixels/scale;
            float radius=delta.Length();
            if(!(radius>=8f) || float.IsInfinity(radius))return Vector2.Zero;
            float travel=95f;
            if(contact.HasValue&&extent.HasValue)
            {
                var origin=contact.Value/scale;var size=extent.Value/scale;
                var dir=delta/radius;
                if(Math.Abs(dir.X)>.00001f)
                    travel=Math.Min(travel,dir.X>0f?(size.X-origin.X)/dir.X:-origin.X/dir.X);
                if(Math.Abs(dir.Y)>.00001f)
                    travel=Math.Min(travel,dir.Y>0f?(size.Y-origin.Y)/dir.Y:-origin.Y/dir.Y);
                // The buttons leave at least 46.5 units of safe travel.
                // Tiny/invalid margins must never turn a tap into a full leap.
                travel=Math.Max(40f,travel);
            }
            var drag=delta/Math.Max(travel,radius);
            return right*drag.X+forward*drag.Y;
        }

        // A roll follows movement at release, even if the stick changes
        // before the network queue is drained. A deliberate drag wins.
        internal static Vector2? ReleasedAim(bool directional,Vector2 drag,bool roll,Vector2 movement)
        {
            if(!directional)return null;
            if(drag.LengthSquared()>0f)return drag;
            return roll?movement:(Vector2?)null;
        }

        // Only the owning seat receives a personal cover cue. Bits 0 and 1
        // of a projected hero encode alive and concealed, independently of
        // any combat effects in the higher bits (MapMatchAuthority).
        internal static bool ProjectedVeil(int seat,int team,int id,int actorTeam,int flags,float health)
            => id==seat && team==actorTeam && (flags&3)==3 && health>0f;

        // Ease the grass down over the first 24 cm on the short axis.
        // Evaluate from the current position so seeks, pauses and a change
        // of spectator target cannot leave a trail in the previous brush.
        internal static float BrushPressure(float dx,float dz,float rx,float rz,bool visible)
        {
            if(!visible || !(rx>0f && rz>0f))return 0f;
            float x=dx/rx,z=dz/rz;
            float q=x*x+z*z;
            if(!(q<1f))return 0f;
            float depth=(1f-MathF.Sqrt(q))*Math.Min(rx,rz);
            float t=Math.Min(1f,depth/.24f);
            return t*t*(3f-2f*t);
        }

        // A negative phase means no channel. Ending or interrupting
        // recall removes the cue immediately, even at a paused render clock.
        internal static float RecallPhase(uint tick,uint end,uint duration,float fraction=0f)
        {
            if(duration==0 || end<=tick || end-tick>duration)return -1f;
            return (duration-(end-tick)+Math.Clamp(fraction,0f,1f))/duration;
        }

        // A conservative window in the 48x48 terrain-tint mask. No entity
        // or targeting decision ever uses this texture.
        internal readonly struct SightWindow
        {
            internal readonly int X0,Y0,X1,Y1;
            internal bool Covers(int x,int y)=>x>=X0 && x<X1 && y>=Y0 && y<Y1;

            internal SightWindow(int size,float extent,float minX,float minZ,float maxX,float maxZ)
            {
                if(!(extent>0 && minX<=maxX && minZ<=maxZ) ||
                   minX<float.MinValue || minZ<float.MinValue || maxX>float.MaxValue || maxZ>float.MaxValue)
                {X0=Y0=0;X1=Y1=size;return;}
                // Bilinear sampling uses both neighbours even at the edge.
                // Keep one further cell as a guard for camera motion.
                int Cell(float world)=>(int)Math.Floor(Math.Clamp(world/extent+.5f,0f,1f)*size);
                X0=Math.Max(0,Cell(minX)-2);X1=Math.Min(size,Cell(maxX)+3);
                Y0=Math.Max(0,Cell(minZ)-2);Y1=Math.Min(size,Cell(maxZ)+3);
            }
        }

        // Logical UI coordinates at 720p. Populate exclusively from the
        // visible actors in this frame, before drawing any labels.
        internal sealed class HeroBars
        {
            private const int Seats=10;
            private const float Width=144,Pitch=29;
            private readonly Vector2[] anchors=new Vector2[Seats],placed=new Vector2[Seats];
            private readonly bool[] shown=new bool[Seats],ready=new bool[Seats];

            internal void Begin()
            {
                Array.Clear(shown,0,Seats);
                Array.Clear(ready,0,Seats);
            }
            internal void Add(int seat,float x,float y)
            {
                if((uint)seat>=Seats)return;
                shown[seat]=true;
                anchors[seat]=new Vector2(x,y);
            }
            internal bool Get(int seat,out Vector2 center)
            {
                center=default;
                if((uint)seat>=Seats || !ready[seat])return false;
                center=placed[seat];
                return true;
            }
            internal bool CaptionFits(int seat)
            {
                if(!Get(seat,out var p) || p!=anchors[seat])return false;
                for(int i=0;i<Seats;i++)
                    if(ready[i] && i!=seat && Math.Abs(p.X-placed[i].X)<Width &&
                       p.Y>placed[i].Y && p.Y-placed[i].Y<51)return false;
                return true;
            }
            internal enum BadgeSlot { Below, Above, Level }
            internal BadgeSlot CoverBadgeSlot(int seat,float top,float bottom)
            {
                if(!Get(seat,out var p))return BadgeSlot.Level;
                bool below=p.Y+43<=bottom;
                for(int i=0;i<Seats;i++)
                    if(i!=seat && ready[i] && Math.Abs(p.X-placed[i].X)<Width &&
                       placed[i].Y>p.Y && placed[i].Y-p.Y<67)below=false;
                if(below)return BadgeSlot.Below;
                if(p.Y>=top+32 && CaptionFits(seat))return BadgeSlot.Above;
                // In a packed fight never cover a second health bar.
                return BadgeSlot.Level;
            }
            internal void Pack(int focus,float left,float right,float top,float bottom)
            {
                if(right-left<Width || bottom-top<Pitch)return;
                if((uint)focus<Seats && shown[focus])Place(focus,left,right,top,bottom);
                for(int i=0;i<Seats;i++)
                    if(shown[i]&&!ready[i])Place(i,left,right,top,bottom);
            }

            private void Place(int seat,float left,float right,float top,float bottom)
            {
                var origin=anchors[seat];
                var start=new Vector2(Math.Clamp(origin.X,left+72,right-72),
                    Math.Clamp(origin.Y,top+9,bottom-19));
                Vector2 best=start;
                float score=float.PositiveInfinity;
                // Keep the focus locked to the head. Prefer vertical separation
                // to putting a bar directly over a neighbouring character.
                for(int offset=0;offset<=4;offset++)
                for(int row=0;row<Seats;row++)
                {
                    float cost=offset*3f+row;
                    if(cost>=score)break;
                    float dx=(offset%2==0?1:-1)*((offset+1)/2)*Width*.5f;
                    var point=start+new Vector2(dx,-row*Pitch);
                    if(point.Y<top+9)point.Y=start.Y+(row-(int)((start.Y-top-9)/Pitch))*Pitch;
                    if(point.X<left+72 || point.X>right-72 || point.Y>bottom-19)continue;
                    bool clear=true;
                    for(int i=0;i<Seats;i++)
                        if(ready[i] && Math.Abs(point.X-placed[i].X)<Width-.01f &&
                           Math.Abs(point.Y-placed[i].Y)<Pitch-.01f){clear=false;break;}
                    if(clear){score=cost;best=point;break;}
                }
                ready[seat]=true;
                placed[seat]=best;
            }
        }

        public const int Attack = 3, Recall = 7, Retribution = 11;

        // Full box size in world metres. The Lord is larger than a regular
        // wave unit. The active box extends one metre more on each side.
        internal static float CreepBoundsSize(bool lord,bool active) =>
            (lord ? 9f : 5f) + (active ? 2f : 0f);

        public static int SkillIcon(string heroId, int slot)
        {
            if (slot < 1 || slot > 3) return -1;
            int first = heroId switch
            {
                "ratibor" => 0, "granit" => 4, "iskra" => 8, "lada" => 12,
                "strizh" => 16, "mgla" => 19, "tikhon" => 22, "omela" => 25,
                "gorn" => 28, "veya" => 32, "klin" => 35, "asteria" => 38, _ => -1
            };
            return first < 0 ? -1 : first + slot - 1;
        }

        // Five 4x4 pages. Page C spans skills and equipment; D continues
        // equipment and contains each actual battle action (not the Auto choice).
        public const int IconCount = 80, RecoveryIcon = 62, VeilIcon = 63;
        public static int EquipmentIcon(int id) => id>=1 && id<=9 ? 40+id : -1;
        public static int SpellIcon(int spell) => spell>=0 && spell<12 ? 50+spell : -1;
        public static int PlanIcon(int field,int choice) => field switch
        {
            1 when choice>0 => SpellIcon(choice),
            2 when choice>=0 && choice<7 => 64+choice,
            >=3 and <=5 when choice>=0 && choice<3 => 71+(field-3)*3+choice,
            _ => -1
        };

        // Upper left first. In Unity the bottom row has UV v=0.
        public static int TextureRow(int icon) => 3 - (icon % 16) / 4;

        public static int RemainingSlice(float remaining, float duration)
        {
            if (!(remaining > 0) || !(duration > 0)) return 0;
            return (int)Math.Ceiling(63.0 * Math.Min(1, remaining / duration));
        }

        // Outer vertices sit on radius one. Inward teeth distinguish this
        // boundary from a persistent skill field without overstating reach.
        internal static (Vector2[] Points,int[] Indices) RangeShape()
        {
            const int segments=96;
            var points=new Vector2[segments*2];
            var triangles=new int[segments*6];
            for(int i=0;i<segments;i++)
            {
                float a=i*(2f*MathF.PI/segments);
                int x=i*2, y=(x+2)%points.Length, at=i*6;
                var v=new Vector2(MathF.Cos(a),MathF.Sin(a));
                points[x]=v;
                points[x+1]=v*(i%24==0?.89f:i%8==0?.935f:.973f);
                triangles[at]=x;triangles[at+1]=y;triangles[at+2]=x+1;
                triangles[at+3]=x+1;triangles[at+4]=y;triangles[at+5]=y+1;
            }
            return (points,triangles);
        }

        // One gesture owns attack until release. Crossing the button with a
        // movement or camera finger can never start an extra basic attack.
        internal struct AttackPointer
        {
            private int? owner;
            public bool Active => owner.HasValue;
            public bool Owns(int id) => owner == id;
            public bool Begin(int id, bool inside)
            {
                if (!inside || id < 0 || Active) return false;
                owner=id;
                return true;
            }
            public void End(int id) { if (Owns(id)) owner=null; }
            public void Reset() => owner=null;
        }

        // UI intent only. Submit once to the usual simulation at its next
        // legal tick. No retries after a rejected command or target loss.
        internal struct SkillBuffer
        {
            internal const uint Window = 4;
            public int Slot { get; private set; }
            private Vector2? aim;
            private uint pressed;
            internal uint OriginTick=>pressed;
            internal long OriginClock { get; private set; }
            private double realStart;
            public static bool InWindow(float remaining) =>
                remaining >= 0f && remaining <= Window/(float)Rubezh.Simulation.MatchMotion.TickRate;
            public void Cancel() => this=default;
            public bool Begin(int slot, Vector2? point, uint tick, double now, float remaining)
            {
                if (slot<1 || slot>3 || !InWindow(remaining)) return false;
                Slot=slot; aim=point; pressed=tick; realStart=now;
                OriginClock=System.Diagnostics.Stopwatch.GetTimestamp();
                return true;
            }
            public int Poll(uint tick, double now, float remaining, bool locked, bool cancel, out Vector2? point)
            {
                point=null;
                if (Slot==0) return 0;
                if (cancel || tick<pressed || tick-pressed>Window || now-realStart>.20 || !InWindow(remaining))
                {
                    Cancel(); return 0;
                }
                if (locked || remaining>1f/Rubezh.Simulation.MatchMotion.TickRate) return 0;
                int slot=Slot;
                point=aim;
                Cancel();
                return slot;
            }
        }

        // Face the confirmed contact briefly, then ease back to locomotion.
        // Store only an angle, never a target position or an entity reference.
        internal struct StrikePose
        {
            private uint started;
            private int duration;
            private float angle;
            public void Clear() => this=default;
            public void Start(uint tick, float facing, bool skill)
            {
                started=tick; angle=facing;
                duration=skill ? 10 : 7;
            }
            public float Heading(uint tick, float locomotion)
            {
                if (duration==0 || tick<started || tick-started>=duration) return locomotion;
                float weight=Math.Min(1f,(duration-(tick-started))/3f);
                return locomotion+weight*(float)Math.IEEERemainder(angle-locomotion,2.0*Math.PI);
            }
        }

        // Pool only inactive, unassigned visual shells. One per 5 simulation
        // ticks at most, between the first second and the first spawn.
        internal struct WaveWarmup
        {
            private uint next;
            public bool ShouldPrepare(uint tick,uint spawn,int pooled,int requested,float frameSeconds)
            {
                if(tick<Rubezh.Simulation.MatchMotion.TickRate || tick>=spawn || tick<next ||
                    pooled>=Math.Min(12,requested) || frameSeconds<=0 || !(frameSeconds<=.05f))return false;
                next=tick+5;
                return true;
            }
        }

        internal struct Motion
        {
            private Vector2 from, to;
            private float angle, arc;
            private uint lastTick;
            public bool Valid { get; private set; }

            public void Clear() => this = default;

            public bool Confirm(Vector2 point, float heading, uint tick, bool continuous)
            {
                float delta2 = Vector2.DistanceSquared(point, to);
                bool walking = Valid && continuous && delta2 > .000001f;
                // Snap on first sight, death, recall, large dashes and frame
                // stalls. Never expose a path through a hidden part of the map.
                bool blend = Valid && continuous && lastTick + 1 == tick && delta2 <= .25f;
                from = blend ? to : point;
                to = point;
                float old = angle + arc;
                angle = blend ? old : heading;
                arc = blend ? (float)Math.IEEERemainder(heading - angle, 2.0 * Math.PI) : 0f;
                angle = (float)Math.IEEERemainder(angle, 2.0 * Math.PI);
                lastTick = tick;
                Valid = true;
                return walking;
            }

            public Vector2 Sample(float alpha, out float heading)
            {
                float t = Math.Min(1f, Math.Max(0f, alpha));
                heading = angle + t * arc;
                return Vector2.Lerp(from, to, t);
            }
        }
    }
}

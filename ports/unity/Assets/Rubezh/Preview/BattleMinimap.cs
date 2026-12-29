using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using N2 = System.Numerics.Vector2;

namespace Rubezh.Preview
{
    internal sealed class BattleMinimap
    {
        [Serializable] internal sealed class Trail { public Point[] points; public float width; public bool is_lane; }
        [Serializable] internal sealed class Region { public Point center; public float rx, ry; }
        [Serializable] internal sealed class Layout { public Trail[] trails; public Region[] brushes, obstacles; }
        [Serializable] internal sealed class Point { public float x, y; }
        private readonly Trail[] trails;
        private readonly N2[] laneCenters;
        private readonly ArenaRoute[] openingRoutes;
        private readonly string[] laneLabels;
        private readonly float aspect;
        private readonly N2 half;
        private readonly N2? springSite, grottoSite;
        private readonly Region[] brushes, obstacles;
        private readonly MinimapCamera camera;
        internal const int Mouse = -2, FreeMouse = -3;
        internal BattleMinimap(N2 half, float[] laneX, string layout, ArenaRoute[] routes = null,
            CameraConfig config=null,string[] laneLabels=null,N2? springSite=null,N2? grottoSite=null)
        {
            // Projected QA can arrive straight from JsonUtility, before a
            // LaneCombat has computed the cumulative lengths for Project().
            if(routes?.Length==3)ArenaRoute.ValidateThree(routes);
            openingRoutes=routes;
            laneCenters = routes != null ? Array.ConvertAll(routes, r => r.At(r.Length * .5f)) : Array.ConvertAll(laneX, x => new N2(x, 0));
            this.laneLabels=laneLabels??Array.Empty<string>();
            this.half = half;
            this.springSite=springSite;
            this.grottoSite=grottoSite;
            aspect = Mathf.Clamp(half.X / half.Y, .45f, 1f);
            var art=JsonUtility.FromJson<Layout>(layout);
            trails = art?.trails ?? Array.Empty<Trail>();
            brushes=art?.brushes??Array.Empty<Region>();
            obstacles=art?.obstacles??Array.Empty<Region>();
            camera = new MinimapCamera(half, laneCenters,config);
        }

        internal N2? Focus => camera.Focus;
        internal N2? CurrentFocus=>camera.CurrentFocus;
        internal AimViewport Viewport { set=>camera.Viewport=value; }
        internal float Pullback=>camera.Pullback;
        internal bool HasManualFocus=>camera.Focus.HasValue||camera.FreeLookActive;
        internal CameraFocusMode CameraMode=>camera.Mode;
        internal bool Expanded=>camera.Expanded;
        internal bool ToggleExpanded()=>camera.ToggleExpanded();
        // My assignment stays mine during the death camera. This timer is
        // presentation-only, so requesting guidance never changes a replay.
        internal ArenaRole? GuideRole {get;set;}
        internal string CoverLabel,UncoveredLabel;
        private uint routeUntil;
        internal void ShowRoute(uint tick)=>routeUntil=tick+10u*MatchMotion.TickRate;
        internal bool ShowingRoute(uint tick)=>tick<routeUntil;
        internal TacticalSignalKind ArmedSignal=>camera.ArmedSignal;
        internal bool ArmSignal(TacticalSignalKind kind)=>camera.ArmSignal(kind);
        internal (TacticalSignalKind Kind,N2 Point)? ConsumeSignal()=>camera.ConsumeSignal();
        internal int? FreePointer=>camera.FreePointer;
        internal bool OwnsFree(int id)=>camera.OwnsFree(id);
        internal bool BeginFreeLook(int id,N2 fallback)=>camera.BeginFreeLook(id,fallback);
        internal void MoveFreeLook(int id,N2 delta)=>camera.MoveFreeLook(id,delta);
        internal void EndFreeLook(int id)=>camera.EndFreeLook(id);
        internal N2 ResolveFocus(N2 hero,bool alive,N2? ally,N2? skillEnd,float dt,CameraFocusMode? readOnlyMode=null)=>
            camera.ResolveFocus(hero,alive,ally,skillEnd,dt,readOnlyMode);
        internal void FollowHero() => camera.FollowHero();
        internal void FollowOnMovement() => camera.FollowOnMovement();
        internal int? Pointer => camera.Pointer;
        internal bool Owns(int id) => camera.Owns(id);
        internal void CancelInput()
        {
            if(camera.Pointer is int id)camera.End(id,N2.Zero,N2.One,0,0,true);
            if(camera.FreePointer is int free)camera.EndFreeLook(free);
            camera.ArmSignal(TacticalSignalKind.None);
            camera.ConsumeSignal();
        }
        internal static Rect Bounds(float scale,bool expanded=false)
        {
            return BattleHud.Bounds(BattleHud.Layout(expanded:expanded).Map);
        }
        private Rect Field(Rect rect)
        {
            float width = rect.width * aspect;
            return new Rect(rect.center.x - width * .5f, rect.y, width, rect.height);
        }

        private N2 Local(Vector2 p, Rect rect)
        {
            var field = Field(rect);
            return new N2((p.x - field.x) / field.width, (p.y - field.y) / field.height);
        }
        private double pressedAt;
        private Vector2 pressPoint;
        internal N2? OpeningPoint;
        internal int WardIndex=-1,CampA=-1,CampB=-1;
        internal bool Holding=>Pointer.HasValue&&Time.unscaledTimeAsDouble-pressedAt>=.35;
        internal bool ShortTap(Vector2 point,float scale)=>Pointer.HasValue&&!Holding&&Vector2.Distance(pressPoint,point)<=12*scale;
        internal bool Begin(int id, Vector2 position, Rect box, uint deadline)
        {
            if(!camera.Begin(id,Local(position,box),deadline))return false;
            pressedAt=Time.unscaledTimeAsDouble;pressPoint=position;return true;
        }
        internal void Move(int id, Vector2 position, Rect box, float scale) =>
            camera.Move(id, Local(position, box), new N2(Field(box).width, box.height), 12 * scale);
        internal int End(int id, Vector2 position, Rect box, float scale, uint deadline, bool canceled) =>
            camera.End(id, Local(position, box), new N2(Field(box).width, box.height), 12 * scale, deadline, canceled);

        internal Vector2 Pixel(N2 point, Rect box) => LocalPixel(camera.Project(point),box);
        internal int ReviewLane(N2 position)
        {
            int best=-1;
            if(openingRoutes?.Length!=3)return best;
            float range=float.MaxValue;
            for(int i=0;i<openingRoutes.Length;i++)
            {
                var route=openingRoutes[i];
                float distance=route.DistanceTo(position);
                if(distance>=range || distance>route.width*.5f)continue;
                range=distance;
                best=i;
            }
            return best;
        }
        private Vector2 LocalPixel(N2 unit, Rect box)
        {
            var field = Field(box);
            return new Vector2(field.x + unit.X * field.width, field.y + unit.Y * field.height);
        }

        private void Mark(N2 position, Rect box, float size, Color color, float rotation = 0f)
        {
            var center = Pixel(position, box);
            // Each marker inherits the map's alpha, never that of the last
            // marker. Restore the neutral tint before drawing faces or text.
            var old = GUI.color;
            color.a *= old.a;
            GUI.color = color;
            var rect = new Rect(center.x - size / 2, center.y - size / 2, size, size);
            if (rotation == 0f) GUI.DrawTexture(rect, Texture2D.whiteTexture);
            else
            {
                var matrix = GUI.matrix;
                GUIUtility.RotateAroundPivot(rotation, center);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.matrix = matrix;
            }
            GUI.color = old;
        }

        private void Bearing(N2 world,float facing,Rect box,float scale)
        {
            var point=Pixel(world,box);
            var toward=Pixel(world+new N2(Mathf.Cos(facing),Mathf.Sin(facing)),box)-point;
            float angle=Mathf.Atan2(toward.y,toward.x)*Mathf.Rad2Deg;
            var old=GUI.matrix;
            GUIUtility.RotateAroundPivot(angle,point);
            BattleHud.Fill(new Rect(point.x+5*scale,point.y-1.6f*scale,7*scale,3.2f*scale),Color.white);
            var tip=point+Vector2.right*11*scale;
            GUIUtility.RotateAroundPivot(45f,tip);
            BattleHud.Fill(BattleHud.Centered(tip,5*scale),Color.white);
            GUI.matrix=old;
            BattleHud.Bezel(BattleHud.Centered(point,17*scale),BattleHud.Amber);
        }

        private Texture2D terrainTexture;
        // Fixed layout geometry is rasterized once, while all gameplay markers
        // continue to update every frame using the original fog and projection.
        internal Texture2D TerrainTexture()
        {
            if (terrainTexture != null) return terrainTexture;
            const int size = 256;
            var box = new Rect(0, 0, size, size);
            var pixels = new Color32[size * size];
            bool jade=openingRoutes?.Length==3;
            void Put(int x, int y, Color color, float coverage=1f)
            {
                if (x < 0 || x >= size || y < 0 || y >= size)return;
                int i=(size-1-y)*size+x;
                pixels[i]=coverage<1f?Color.Lerp(pixels[i],color,coverage):color;
            }
            void PaintRegion(Rect r, Color color)
            {
                for (int y = Mathf.Max(0, Mathf.FloorToInt(r.yMin)); y < Mathf.Min(size, Mathf.CeilToInt(r.yMax)); y++)
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(r.xMin)); x < Mathf.Min(size, Mathf.CeilToInt(r.xMax)); x++)
                    {
                        float u=(x+.5f-r.center.x)/(r.width*.5f),v=(y+.5f-r.center.y)/(r.height*.5f);
                        float d=u*u+v*v;
                        if(d>1f)continue;
                        float relief=.92f-u*.12f-v*.28f;
                        if(jade)
                        {
                            float crest=Mathf.Clamp01(1f-Mathf.Abs(d-.58f)*5.5f);
                            // Leaf ridges stay inside the true ellipse. Stone
                            // receives a harder lip than an enterable bush.
                            bool cover=color.g>color.b;
                            float cut=cover?Mathf.Abs(u)*.92f+v:u*.42f+v;
                            relief+=crest*(v<0?.22f:-.18f);
                            relief+=Mathf.Clamp01(.94f-Mathf.Abs(cut+.14f)*4.4f)*(cover?.38f:.17f);
                        }
                        Put(x,y,new Color(color.r*relief,color.g*relief,color.b*relief,color.a),
                            jade?(1f-d)*Mathf.Min(r.width,r.height)*.25f:1f);
                    }
            }
            float px=Field(box).width/(2*half.X);
            int exp=ArenaRoles.Route(ArenaRole.Exp),gold=ArenaRoles.Route(ArenaRole.Gold);
            Color Road(Trail trail)
            {
                if(!jade)return trail.is_lane?new Color(.60f,.66f,.62f):new Color(.21f,.36f,.36f);
                if(!trail.is_lane)return new Color(.37f,.32f,.25f);
                // Match by world geometry, independent of JSON draw order or local team.
                var middle=trail.points[trail.points.Length/2];
                int route=ArenaRoute.Nearest(openingRoutes,new N2(middle.x,middle.y));
                return route==exp?new Color(.45f,.55f,.63f):
                    route==gold?new Color(.62f,.49f,.31f):new Color(.42f,.62f,.54f);
            }
            for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    float d=Mathf.Abs(x-y)/(float)size;
                    var c=Color.Lerp(new Color(.068f,.19f,.20f,.75f),new Color(.018f,.06f,.12f,.85f),d);
                    if(Mathf.Min(Mathf.Min(x,y),Mathf.Min(size-1-x,size-1-y))<2)
                        c=new Color(.53f,.68f,.65f,.7f);
                    Put(x,y,c);
                }
            // Paint the entire edging before the fill so bends have no seams.
            for(int pass=0;pass<2;pass++)
            for(int edge=jade?1:0;edge>=0;edge--)
            foreach (var trail in trails)
            {
                if(trail.is_lane!=(pass==1)||trail.points.Length<2)continue;
                var color=Road(trail);
                if(edge==1)color=trail.is_lane?Color.Lerp(color,new Color(.84f,.87f,.80f),.42f):
                    new Color(.22f,.24f,.20f);
                for (int i=1;i<trail.points.Length;i++)
                {
                    var start = Pixel(new N2(trail.points[i-1].x,trail.points[i-1].y),box);
                    var end = Pixel(new N2(trail.points[i].x,trail.points[i].y),box);
                    var delta = end - start;
                    float len=delta.sqrMagnitude;
                    if (len < .001f) continue;
                    float width = trail.width>0 ? Mathf.Max(1f,trail.width*px*.82f) : 1.2f*size/216f;
                    float radius=width*.5f+edge*1.25f+(jade ? .5f : 0f);
                    for(int y=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(start.y,end.y)-radius));y<Mathf.Min(size,Mathf.CeilToInt(Mathf.Max(start.y,end.y)+radius));y++)
                        for(int x=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(start.x,end.x)-radius));x<Mathf.Min(size,Mathf.CeilToInt(Mathf.Max(start.x,end.x)+radius));x++)
                        {
                            var v=new Vector2(x+.5f,y+.5f)-start;
                            var t=Mathf.Clamp01(Vector2.Dot(v,delta)/len);
                            float d=(v-delta*t).sqrMagnitude;
                            if(d>radius*radius)continue;
                            float w=radius-Mathf.Sqrt(d);
                            Color ink=color;
                            if(jade && edge==0 && trail.is_lane)
                                ink=Color.Lerp(color,new Color(.99f,.94f,.74f),.27f*Mathf.Clamp01(w-.5f));
                            Put(x,y,ink,jade?w:1f);
                        }
                }
            }
            if(jade)
            {
                void Inset(N2 site,float radius, Color rim, Color fill)
                {
                    var c=Pixel(site,box);
                    float r=radius*px;
                    PaintRegion(new Rect(c.x-r,c.y-r,2*r,2*r),rim);
                    r-=1.75f;
                    PaintRegion(new Rect(c.x-r,c.y-r,2*r,2*r),fill);
                }
                // Cover the shared lane ends with the same neutral stone on both sides.
                var mid=openingRoutes[ArenaRoles.Route(ArenaRole.Mid)];
                for(int team=0;team<2;team++)
                    Inset(mid.TeamAt(team,0),mid.width*.55f,new Color(.58f,.67f,.60f),new Color(.31f,.42f,.42f));

                // Match JadeGround's public shores, independent of current spawns.
                if(springSite is N2 spring)
                    Inset(spring,4.50f,new Color(.27f,.63f,.60f),new Color(.06f,.36f,.39f));
                if(grottoSite is N2 grotto)
                    Inset(grotto,4.90f,new Color(.43f,.43f,.61f),new Color(.15f,.17f,.34f));
            }
            void DrawRegions(Region[] regions, Color color)
            {
                foreach(var region in regions)
                {
                    var c=Pixel(new N2(region.center.x,region.center.y),box);
                    float rx=region.rx*px,ry=region.ry*box.height/(2*half.Y);
                    PaintRegion(new Rect(c.x-rx,c.y-ry,2*rx,2*ry),color);
                }
            }
            DrawRegions(brushes,new Color(.15f,.63f,.44f,.98f));
            DrawRegions(obstacles,new Color(.23f,.33f,.41f,.98f));
            // Composite the static backing once. Drawing both layers at the
            // selected opacity would make a 40% map nearly 60% opaque.
            var backing=new Color(.045f,.085f,.09f,.91f);
            for(int i=0;i<pixels.Length;i++)
            {
                Color ink=pixels[i];
                float alpha=ink.a+backing.a*(1f-ink.a);
                var combined=Color.Lerp(backing,ink,ink.a/alpha);
                combined.a=alpha;
                pixels[i]=combined;
            }
            terrainTexture=new Texture2D(size,size,TextureFormat.RGBA32,false)
            {
                name="Static battle minimap layout", filterMode=FilterMode.Bilinear,
                wrapMode=TextureWrapMode.Clamp
            };
            terrainTexture.SetPixels32(pixels);
            terrainTexture.Apply(false,true);
            return terrainTexture;
        }

        internal void Dispose()
        {
            if (terrainTexture != null) UnityEngine.Object.Destroy(terrainTexture);
            terrainTexture = null;
        }

        private Texture2D portraits;
        private int[] portraitIDs;
        private LegendRules.Sighting[] fogMemory;
        private float[] lastTower;
        private uint[] flareAt;
        private uint lastRead;
        private static readonly string[] secondsText=BuildSeconds();
        private static string[] BuildSeconds()
        {
            var result=new string[61];
            for(int i=1;i<result.Length;i++)result[i]=i.ToString();
            return result;
        }

        internal void SetPortraits(Texture2D sheet,int[] tiles,int buildings)
        {
            portraits=sheet;portraitIDs=tiles;
            fogMemory=new LegendRules.Sighting[tiles.Length];
            lastTower=new float[buildings];flareAt=new uint[buildings];
            lastRead=0;
        }

        // Sample only the filtered positions. A hidden actor cannot move a
        // remembered pin, nor can a hidden death make that pin disappear.
        internal void Observe(OfflineSkirmish match,LaneCombat lanes)
        {
            if(fogMemory==null || lanes==null || match.TickIndex==lastRead)return;
            uint now=match.TickIndex;
            bool discontinuity=now<lastRead || now-lastRead>1;
            lastRead=now;
            for(int i=0;i<fogMemory.Length;i++)
            {
                ref var pin=ref fogMemory[i];
                if(discontinuity)pin=default;
                if(match.CanSeeHero(match.LocalTeam,i))
                {
                    var p=match.PlayerAt(i);
                    if(p.Hero.Spec.Team==match.LocalTeam || !p.Alive){pin=default;continue;}
                    pin.Witness(p.Hero.Position.X,p.Hero.Position.Y,now);
                }
                else if(match.CanSeeCorpse(match.LocalTeam,i))pin=default;
            }
            for(int i=0;i<lastTower.Length;i++)
            {
                if(!TeamView.StructureDetails(match,lanes,i))
                {lastTower[i]=0;flareAt[i]=0;continue;}
                float hp=lanes.PublicStructureHealthFraction(i);
                if(discontinuity)flareAt[i]=0;
                else if(hp>0 && hp<lastTower[i])flareAt[i]=now;
                lastTower[i]=hp;
            }
        }

        private void PortraitMarker(int i,Vector2 point,float size)
        {
            int tile=portraitIDs[i];
            var face=BattleHud.Centered(point,size);
            GUI.DrawTextureWithTexCoords(face,portraits,new Rect((tile%4+.20f)*.25f,
                (2-tile/4+.21f)/3f,.6f*.25f,.75f/3f));
        }

        private void HeroMarker(N2 world,float facing,Rect box,float scale,Color side,bool subject,bool hostile,int index=-1)
        {
            var point=Pixel(world,box);
            if(index>=0 && portraits!=null && portraitIDs!=null && index<portraitIDs.Length && portraitIDs[index]>=0 &&
                (Expanded || subject || hostile))
            {
                float size=(Expanded?20f:subject?13.5f:11f)*scale;
                var rim=subject?BattleHud.Amber:side;
                if(hostile)Mark(world,box,size*1.35f,rim,45f);
                else BattleHud.Fill(BattleHud.Centered(point,size*1.37f),rim,true);
                BattleHud.Fill(BattleHud.Centered(point,size+2*scale),new Color(.01f,.04f,.075f));
                PortraitMarker(index,point,size);
                if(!hostile)Bearing(world,facing,box,scale*(Expanded?1.54f:1.07f));
                return;
            }
            if (hostile && !subject)
            {
                // A dark rim and a notched diamond distinguish a live threat
                // from the round allied markers even without team colours.
                var old=GUI.color;
                Mark(world,box,9.8f*scale,new Color(.07f,.035f,.055f),45f);
                Mark(world,box,7.8f*scale,side,45f);
                GUI.color=old;
                BattleHud.Fill(BattleHud.Centered(point,3*scale),new Color(.14f,.03f,.06f),true);
                return;
            }
            BattleHud.Fill(BattleHud.Centered(point,(subject?13:11)*scale),
                subject?Color.white:new Color(.035f,.055f,.065f,.95f),true);
            BattleHud.Fill(BattleHud.Centered(point,9*scale),side,true);
            if(subject)
            {
                BattleHud.Fill(BattleHud.Centered(point,5f*scale),new Color(.024f,.112f,.135f),true);
                BattleHud.Fill(BattleHud.Centered(point,2.7f*scale),Color.white,true);
                Bearing(world,facing,box,scale);
            }
        }

        // The network QA view consumes the exact same filtered entity list
        // as 3D rendering. Camera gestures cannot request extra world data.
        internal void DrawProjected(Rect bounds,float scale,MapSnapshot frame,int localSeat,Color blue,Color red,Camera worldCamera)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var old=GUI.color;GUI.BeginGroup(bounds);
            var box=new Rect(0,0,bounds.width,bounds.height);
            GUI.color=new Color(1f,1f,1f,old.a);
            GUI.DrawTexture(box,TerrainTexture());
            DrawCameraFootprint(worldCamera,box,scale);
            scale=MinimapCamera.MarkerScale(box.height,scale);
            foreach(var e in frame.Entities)
            {
                float size;Color color=e.Team==frame.Team?blue:e.Team>=0?red:new Color(.9f,.79f,.43f);
                switch(e.Kind)
                {
                    case MapEntityKind.Building:if((e.Flags&1)==0)continue;size=e.Variant==3?11:7;break;
                    case MapEntityKind.Minion:
                        size=((LaneCombat.CreepKind)e.Variant) switch
                        {
                            LaneCombat.CreepKind.Lord or LaneCombat.CreepKind.Escort=>5,
                            LaneCombat.CreepKind.Companion=>2,
                            _=>3
                        };
                        break;
                    case MapEntityKind.Camp:size=4;break;
                    case MapEntityKind.Turtle:case MapEntityKind.Lord:size=8;break;
                    case MapEntityKind.Barrier:size=4;color=new Color(.72f,.41f,.19f);break;
                    case MapEntityKind.Zone:if((e.Flags&1)==0)continue;size=4;break;
                    default:continue;
                }
                Mark(e.Position,box,size*scale,color,e.Kind==MapEntityKind.Building?45f:0);
            }
            // Match offline order. A minion must never obscure a hero marker.
            foreach(var e in frame.Entities)
                if(e.Kind==MapEntityKind.Hero&&(e.Flags&1)!=0)
                    HeroMarker(e.Position,e.Facing,box,scale,e.Team==frame.Team?blue:red,e.Id==localSeat,e.Team!=frame.Team);
            if(frame.Rally is {} call)
            {
                Mark(call.Point,box,17*scale,call.Gathering?BattleHud.Cyan:BattleHud.Amber,45f);
                BattleHud.Text(BattleHud.Centered(Pixel(call.Point,box),20*scale),call.Participants.ToString(),
                    Mathf.RoundToInt(13*scale),Color.black);
            }
            foreach(var signal in frame.Signals)Mark(signal.Point,box,8*scale,SignalColor(signal.Kind),45f);
            GUI.color=old;GUI.EndGroup();
        }

        // Only public lane geometry and camp homes are used. The guide fades
        // before first-wave fights and never issues movement or looks up targets.
        private void OpeningGuide(Rect box,float scale,OfflineSkirmish sim)
        {
            if(openingRoutes==null || openingRoutes.Length!=3 || GuideRole is not ArenaRole role)return;
            uint until=Math.Max(20u*MatchMotion.TickRate,routeUntil);
            if(!Expanded&&sim.TickIndex>=until)return;
            float seconds=sim.TickIndex/(float)MatchMotion.TickRate;
            float alpha=Expanded?1f:Mathf.Clamp01((until/(float)MatchMotion.TickRate-seconds)/4f);
            int team=sim.LocalTeam;
            var old=GUI.color;
            if(role==ArenaRole.Jungle)
            {
                var jungle=sim.Neutrals;
                if(jungle==null || !sim.UsesTeamVision)return;
                var mid=openingRoutes[1];
                var home=mid.At(team==0?0f:mid.Length);
                for(int j=0;j<jungle.CampSiteCount;j++)
                {
                    var site=jungle.CampSitePosition(j);
                    var kind=jungle.CampSiteKind(j);
                    if(N2.Dot(site,home)<=0 || (kind!=NeutralObjectives.CampKind.Purple &&
                       kind!=NeutralObjectives.CampKind.Orange))continue;
                    Mark(site,box,scale*(10+2*Mathf.Sin(seconds*4)),new Color(1,.89f,.5f,.85f*alpha),45);
                }
            }
            else
            {
                var route=openingRoutes[ArenaRoles.Route(role)];
                float phase=Mathf.Repeat(seconds*.82f,1f);
                for(int i=0;i<10;i++)
                {
                    float t=(i+phase)*.05f;
                    var spot=route.At(route.Length*(team==0?t:1f-t));
                    Mark(spot,box,(Expanded?5f:3.4f)*scale,new Color(.98f,.90f,.47f,alpha*.94f),45);
                }
            }
            GUI.color=old;
        }

        internal void Draw(Rect bounds, float scale, OfflineSkirmish sim, LaneCombat lanes, int localIndex, Color blue, Color red, HashSet<int> visibleCreepIds,Camera worldCamera=null,bool guide=false)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.BeginGroup(bounds);
            var box = new Rect(0f, 0f, bounds.width, bounds.height);
            GUI.color=new Color(1f,1f,1f,old.a);
            GUI.DrawTexture(box,TerrainTexture());
            bool outline=DrawCameraFootprint(worldCamera,box,scale);
            if(guide)OpeningGuide(box,scale,sim);
            if(Expanded&&laneLabels.Length==laneCenters.Length)
                for(int r=0;r<laneCenters.Length;r++)
                {
                    var point=Pixel(laneCenters[r],box);
                    bool own=guide && GuideRole is ArenaRole role && role!=ArenaRole.Jungle &&
                        role!=ArenaRole.Roam && r==ArenaRoles.Route(role);
                    float w=Mathf.Min(106f*scale,box.width*.37f),h=21f*scale;
                    var label=new Rect(Mathf.Clamp(point.x-w*.5f,0f,box.width-w),
                        Mathf.Clamp(point.y-h-7f*scale,0f,box.height-h),w,h);
                    BattleHud.Fill(label,own?new Color(.02f,.23f,.25f,.96f):new Color(.025f,.045f,.06f,.84f));
                    if(own)BattleHud.Fill(new Rect(label.x,label.yMax-2*scale,label.width,2*scale),BattleHud.Amber);
                    var duty=sim.LocalLaneDuty(r);
                    if(portraits!=null&&portraitIDs!=null&&duty.Owner>=0&&duty.Owner<portraitIDs.Length&&portraitIDs[duty.Owner]>=0)
                    {
                        PortraitMarker(duty.Owner,new Vector2(label.x+10*scale,label.center.y),19*scale);
                        if(duty.Guard>=0||duty.Uncovered)
                        {
                            var text=new Rect(label.x,label.y-18*scale,label.width,18*scale);
                            BattleHud.Fill(text,new Color(.02f,.06f,.1f,.96f));
                            if(duty.Guard>=0&&duty.Guard<portraitIDs.Length&&portraitIDs[duty.Guard]>=0)
                                PortraitMarker(duty.Guard,new Vector2(text.x+8*scale,text.center.y),15*scale);
                            SkirmishView.PickerText(text,duty.Guard>=0?CoverLabel:UncoveredLabel,11,scale,
                                duty.Guard>=0?BattleHud.Cyan:BattleHud.Amber,TextAnchor.MiddleCenter);
                        }
                        label.xMin+=19*scale;
                    }
                    SkirmishView.PickerText(label,laneLabels[r],13,scale,own?Color.white:
                        r==ArenaRoles.Route(ArenaRole.Gold)?new Color(1f,.81f,.35f):
                        r==ArenaRoles.Route(ArenaRole.Exp)?new Color(.82f,.62f,1f):Color.white,TextAnchor.MiddleCenter);
                }
            scale=MinimapCamera.MarkerScale(box.height,scale);
            for (int i = 0; i < lanes.Objectives.BuildingCount; i++)
            {
                var b = lanes.Objectives.BuildingAt(i);
                float health=lanes.PublicStructureHealthFraction(i);
                if(health<=0f)continue;
                Color side=b.Team==sim.LocalTeam?blue:red;
                if(flareAt!=null && i<flareAt.Length && flareAt[i]!=0 && sim.TickIndex>=flareAt[i] &&
                    sim.TickIndex-flareAt[i]<MatchMotion.TickRate)
                {
                    float age=(sim.TickIndex-flareAt[i])/(float)MatchMotion.TickRate;
                    Mark(b.Position,box,(13f+age*10f)*scale,new Color(1f,.68f,.19f,.72f*(1-age)),45f);
                }
                Mark(b.Position,box,(b.IsCore?12:8)*scale,new Color(.03f,.075f,.13f),45f);
                Mark(b.Position,box,(b.IsCore?9:6)*scale,side,45f);
                Mark(b.Position,box,2.4f*scale,Color.white,45f);
                var center=Pixel(b.Position,box);
                float width=(b.IsCore?12f:9f)*scale;
                var meter=new Rect(center.x-width*.5f,center.y+4.5f*scale,width,Mathf.Max(1f,1.4f*scale));
                BattleHud.Fill(meter,new Color(.06f,.08f,.1f,.9f));
                meter.width*=health;
                BattleHud.Fill(meter,side);
                // Offline health is intentionally public to players and bots.
                // Shield and temporary protection effects require team sight.
                if(!TeamView.StructureDetails(sim,lanes,i))continue;
                if(sim.WardReady(i))
                {
                    Mark(b.Position,box,8*scale,BattleHud.Amber,45f);
                    if(WardIndex==i&&Holding)
                        for(int step=0;step<40;step++)
                        {
                            float angle=step*Mathf.PI/20;
                            Mark(b.Position+new N2(Mathf.Cos(angle),Mathf.Sin(angle))*lanes.WardStats.Reach,
                                box,1.8f*scale,BattleHud.Amber);
                        }
                }
                var repair=sim.RepairForecast(i);
                if(repair.Ticks>0&&Expanded)
                {
                    float w=70*scale;
                    var info=new Rect(Mathf.Clamp(center.x-w*.5f,0,box.width-w),
                        Mathf.Clamp(center.y-24*scale,0,box.height-17*scale),w,17*scale);
                    BattleHud.Fill(info,new Color(.02f,.06f,.1f,.94f));
                    BattleHud.Text(info,(repair.Ticks/30f).ToString("0.0")+" +"+Mathf.CeilToInt(repair.Amount),
                        Mathf.RoundToInt(11*scale),repair.Ticks<=90?BattleHud.Amber:BattleHud.Cyan);
                }
                float shield=lanes.Objectives.ShieldFraction(i,sim.TickIndex),guard=lanes.Objectives.GuardFraction(i,sim.TickIndex);
                if(shield>0f||guard>0f)
                    BattleHud.Fill(new Rect(center.x-width*.5f,center.y+6.6f*scale,width*(shield>0f?shield:guard),Mathf.Max(1f,scale)),
                        shield>0f?new Color(1f,.79f,.25f):new Color(.6f,.87f,1f));
            }
            foreach (var creep in lanes.Creeps)
                if (creep.Health > 0f && visibleCreepIds.Contains(creep.Id))
                {
                    if(creep.IsLord)
                    {
                        Mark(creep.Position,box,8*scale,new Color(1f,.82f,.35f),45f);
                        if(Expanded&&creep.LordEvolved&&creep.Team==sim.LocalTeam)
                        {
                            int defense=Mathf.RoundToInt(100-lanes.ExpectedCreepDamage(creep,100,sim));
                            var where=Pixel(creep.Position,box)+Vector2.up*14*scale;
                            BattleHud.Text(BattleHud.Centered(where,32*scale),defense+"%",Mathf.RoundToInt(12*scale),BattleHud.Amber);
                        }
                    }
                    else if(creep.Kind==LaneCombat.CreepKind.Escort)Mark(creep.Position,box,7*scale,new Color(.32f,1f,.77f),45f);
                    else if (creep.Empowered) Mark(creep.Position, box, (creep.Banner ? 5 : 4) * scale, new Color(1f, .85f, .4f));
                    float size=creep.Kind switch
                    {LaneCombat.CreepKind.Siege=>3.6f,LaneCombat.CreepKind.Enhanced=>4.2f,
                        LaneCombat.CreepKind.Escort=>4.5f,LaneCombat.CreepKind.Companion=>2f,
                        LaneCombat.CreepKind.EnhancedMelee=>3.2f,LaneCombat.CreepKind.EnhancedRanged=>3f,LaneCombat.CreepKind.Ranged=>2.2f,LaneCombat.CreepKind.Lord=>5.3f,LaneCombat.CreepKind.Summon=>3.2f,_=>2.6f};
                    Mark(creep.Position,box,size*scale,creep.Team==sim.LocalTeam?blue:red);
                }
            // Physical barrier geometry is public; no caster identity.
            // Armed traps have the same team-filtered visibility as the world.
            for(int i=0;i<sim.MapBarrierCount;i++)
            {
                var barrier=sim.MapBarrierAt(i);
                Mark(barrier.Position,box,4.2f*scale,new Color(.72f,.41f,.19f),45f);
            }
            for(int i=0;i<sim.KitFieldCount;i++)
                if(sim.KitFieldArmed(i)&&sim.KitFieldVisible(i,sim.LocalTeam))
                    Mark(sim.KitFieldAt(i).Center,box,4.8f*scale,
                        sim.KitFieldVisualOwner(i,sim.LocalTeam).Hostile?red:blue,45f);
            if (sim.Expedition==null && sim.Guardian is { } guardian)
            {
                int countdown = Mathf.CeilToInt(Mathf.Max(0f, (float)guardian.NextSpawn - sim.TickIndex) / MatchMotion.TickRate);
                if (GuardianBrief.VisibleOnMap(guardian.Alive, countdown))
                {
                    bool attack = guardian.Phase == GuardianEncounter.Stance.Windup &&
                        sim.CanSeeGuardian(sim.LocalTeam);
                    if(!guardian.Alive && countdown>0 && countdown<secondsText.Length)
                    {
                        var timer=Pixel(guardian.Position,box)-Vector2.up*11*scale;
                        BattleHud.Fill(new Rect(timer.x-9*scale,timer.y-7*scale,18*scale,14*scale),new Color(.02f,.04f,.08f,.9f));
                        BattleHud.Text(BattleHud.Centered(timer,19*scale),secondsText[countdown],
                            Mathf.Max(9,Mathf.RoundToInt(11*scale)),BattleHud.Amber);
                    }
                    Mark(guardian.Position, box, (attack ? 11 : 8) * scale,
                        attack ? new Color(1f, .46f, .31f) : guardian.Alive ?
                        new Color(.54f, .88f, .72f) : new Color(1f, .8f, .37f), 45f);
                }
            }
            if (sim.Expedition==null && sim.Neutrals != null)
            {
                if (sim.UsesTeamVision)
                    for(int site=0;site<sim.Neutrals.CampSiteCount;site++)
                    {
                        Color known=sim.Neutrals.CampSiteKind(site) switch
                        {NeutralObjectives.CampKind.Purple=>new Color(.44f,.34f,.65f),
                            NeutralObjectives.CampKind.Orange=>new Color(.65f,.35f,.2f),
                            _=>new Color(.40f,.42f,.39f)};
                        Mark(sim.Neutrals.CampSitePosition(site),box,4*scale,known);
                    }
                foreach (var camp in sim.Neutrals.Monsters)
                    if (camp.Alive && (!sim.UsesTeamVision || sim.CanSeePoint(sim.LocalTeam, camp.Position, camp.Radius)))
                        Mark(camp.Position, box, 4 * scale, new Color(.9f, .8f, .4f));
                if (sim.Neutrals.Spirit is { Alive: true } spirit &&
                    (!sim.UsesTeamVision || sim.CanSeePoint(sim.LocalTeam, spirit.Position, spirit.Radius)))
                {
                    bool flash = sim.Neutrals.SpiritBlinkUntil > sim.TickIndex && sim.TickIndex % 15 < 8;
                    Mark(spirit.Position,box,(sim.Neutrals.CoordinatedTurtle?8:6)*scale,flash?new Color(1f,.9f,.5f):Color.cyan,45f);
                }
                else if(sim.Neutrals.CoordinatedTurtle&&sim.Neutrals.NextSpiritPosition(sim.TickIndex,30f) is N2 announcedPit)
                    Mark(announcedPit,box,7*scale,new Color(.28f,.52f,.58f),45f);
            }
            for (int i = 0; i < sim.PlayerCount; i++)
            {
                var hero = sim.PlayerAt(i);
                if (!sim.CanSeeHero(sim.LocalTeam,i))
                {
                    if(fogMemory==null || i>=fogMemory.Length)continue;
                    var pin=fogMemory[i];
                    float fade=pin.Alpha(sim.TickIndex,MatchMotion.TickRate);
                    if(fade>0)
                    {
                        var past=Pixel(new N2(pin.X,pin.Y),box);
                        BattleHud.Fill(BattleHud.Centered(past,14f*scale),new Color(.10f,.045f,.055f,.85f*fade),true);
                        BattleHud.Text(BattleHud.Centered(past,19f*scale),"?",Mathf.Max(9,Mathf.RoundToInt(13*scale)),
                            new Color(1,.72f,.55f,fade));
                    }
                    continue;
                }
                if(!hero.Alive)continue;
                bool ally = hero.Hero.Spec.Team == sim.LocalTeam;
                var point = Pixel(hero.Hero.Position, box);
                if(sim.Expedition is { Giant:true } giant && i==giant.Rival)
                {
                    Mark(hero.Hero.Position,box,13*scale,red,45f);
                    Mark(hero.Hero.Position,box,7*scale,new Color(.51f,1f,.86f),45f);
                    continue;
                }
                // Actual recent PvP activity, not guesses from proximity.
                // Only allies get this marker; unseen enemy positions stay hidden.
                if (ally && sim.RecentAlliedHeroCombat(sim.LocalTeam,i))
                {
                    float pulse = 14f + 4f * Mathf.PingPong(sim.TickIndex / 12f,1f);
                    BattleHud.Fill(BattleHud.Centered(point,pulse*scale),new Color(1f,.70f,.20f,.75f),true);
                }
                HeroMarker(hero.Hero.Position,hero.Hero.Facing,box,scale,ally?blue:red,i==localIndex,!ally,i);
                if (ally)
                {
                    var hp = new Rect(point.x-5*scale,point.y+6*scale,10*scale,2*scale);
                    BattleHud.Fill(hp,new Color(.05f,.07f,.08f,.95f));
                    BattleHud.Fill(new Rect(hp.x,hp.y,hp.width*Mathf.Clamp01(hero.Health/sim.MaxHealth(i)),hp.height),
                        new Color(.43f,.94f,.48f));
                }
            }
            var reward = sim.Guardian.Reward(sim.LocalTeam);
            if (reward.Selecting)
                foreach (var center in laneCenters) Mark(center, box, 10 * scale, new Color(1f, .8f, .37f), 45f);
            else if (reward.Remaining > 0 && reward.Route >= 0 && reward.Route < laneCenters.Length)
                Mark(laneCenters[reward.Route], box, 6 * scale, new Color(1f, .8f, .37f), 45f);
            if(OpeningPoint.HasValue)
            {
                Mark(OpeningPoint.Value,box,11*scale,BattleHud.Amber,45f);
                Mark(OpeningPoint.Value,box,6*scale,new Color(.03f,.16f,.19f),45f);
            }
            if(Expanded&&sim.Neutrals!=null&&CampA>=0)
            {
                for(int n=0;n<2;n++)
                {
                    int site=n==0?CampA:CampB;
                    if(site<0)continue;
                    var p=sim.Neutrals.CampSitePosition(site);
                    Mark(p,box,13*scale,BattleHud.Cyan,45f);
                    BattleHud.Text(BattleHud.Centered(Pixel(p,box),17*scale),(n+1).ToString(),Mathf.RoundToInt(11*scale),Color.black);
                }
            }
            if(sim.LocalRally is {} rally)
            {
                Mark(rally.Point,box,17*scale,rally.Gathering?BattleHud.Cyan:BattleHud.Amber,45f);
                BattleHud.Text(BattleHud.Centered(Pixel(rally.Point,box),20*scale),rally.Participants.ToString(),
                    Mathf.RoundToInt(13*scale),Color.black);
                if(rally.Alternative>=0&&!rally.Switched&&sim.TickIndex-rally.Opened<sim.RallyVoteWindow)
                    Mark(rally.SiegePoint,box,11*scale,BattleHud.Amber,45f);
            }
            foreach(var ping in sim.TacticalSignals(sim.LocalTeam))
            {
                var point=Pixel(ping.Point,box);
                var color=SignalColor(ping.Kind);
                float pulse=(16f+6f*Mathf.PingPong((sim.TickIndex-ping.Tick)/8f,1f))*scale;
                float travel=Mathf.Repeat((sim.TickIndex-ping.Tick)/22f,1f);
                var echo=new Color(color.r,color.g,color.b,(1f-travel)*.28f);
                BattleHud.Fill(BattleHud.Centered(point,(19f+14f*travel)*scale),echo,true);
                BattleHud.Fill(BattleHud.Centered(point,pulse),new Color(color.r,color.g,color.b,.72f),true);
                BattleHud.Text(BattleHud.Centered(point,17*scale),SignalGlyph(ping.Kind),Mathf.RoundToInt(12*scale),Color.white);
            }
            if (!outline && camera.Mode!=CameraFocusMode.Follow && CurrentFocus is N2 focus)
            {
                var pixel = Pixel(focus, box);
                var size = 14 * scale;
                GUI.color = new Color(1f, .94f, .7f, old.a);
                BoxOutline(new Rect(Mathf.Clamp(pixel.x - size / 2, 0f, box.width - size),
                    Mathf.Clamp(pixel.y - size / 2, 0f, box.height - size), size, size), scale);
            }
            GUI.color = new Color(1, 1, 1, .4f*old.a);
            BoxOutline(box, scale);
            GUI.EndGroup();
            GUI.color = old;
        }

        private bool DrawCameraFootprint(Camera view,Rect box,float scale)
        {
            if(view==null)return false;
            var ground=new Plane(Vector3.up,Vector3.zero);
            // No per-frame arrays. Intersect the actual outside camera rays
            // with map ground, then clip to the playable part of the panel.
            bool Corner(float x,float y,out N2 world)
            {
                var ray=view.ViewportPointToRay(new Vector3(x,y,0));
                world=default;
                if(!ground.Raycast(ray,out float distance)||distance>150f)return false;
                var point=ray.GetPoint(distance);
                world=new N2(point.x,point.z);return true;
            }
            if(!Corner(0,0,out var a)||!Corner(1,0,out var b)||
               !Corner(1,1,out var c)||!Corner(0,1,out var d))return false;
            var old=GUI.color;
            bool emphasized=Expanded||camera.Mode!=CameraFocusMode.Follow;
            GUI.color=new Color(1f,.94f,.7f,old.a*(emphasized ? .82f : .47f));
            void Edge(N2 first,N2 last)
            {
                if(!camera.ProjectEdge(first,last,out var u,out var v))return;
                var from=LocalPixel(u,box);
                var to=LocalPixel(v,box);
                var delta=to-from;
                var matrix=GUI.matrix;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,from);
                GUI.DrawTexture(new Rect(from.x,from.y,delta.magnitude,Mathf.Max(1f,scale)),Texture2D.whiteTexture);
                GUI.matrix=matrix;
            }
            Edge(a,b);Edge(b,c);Edge(c,d);Edge(d,a);
            GUI.color=old;return true;
        }

        internal static Color SignalColor(TacticalSignalKind kind)=>kind==TacticalSignalKind.Attack?
            new Color(1f,.32f,.25f):kind==TacticalSignalKind.Retreat?BattleHud.Cyan:BattleHud.Amber;
        internal static string SignalGlyph(TacticalSignalKind kind)=>kind==TacticalSignalKind.Attack?"↑":
            kind==TacticalSignalKind.Retreat?"↓":"!";

        private static void BoxOutline(Rect r, float t)
        {
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, t, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, r.height), Texture2D.whiteTexture);
        }
    }
}

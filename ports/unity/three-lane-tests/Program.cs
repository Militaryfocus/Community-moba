using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

if(args.Length!=1)throw new ArgumentException("Expected layout JSON");
using var document = JsonDocument.Parse(File.ReadAllText(args[0]));
var map=document.RootElement;
var routes=ArenaRoute.ValidateThree(JsonSerializer.Deserialize<ArenaRoute[]>(map.GetProperty("routes").GetRawText(),
    new JsonSerializerOptions{IncludeFields=true})!);
int checks=0;
void Check(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);checks++;}
ReplayMarkerChecks.Run(Check);
SymmetryNavigation.Check(Check);
for (uint seed = 0; seed < OfflineSkirmish.FarmPeriod; seed++)
{
    var phases = new HashSet<uint>();
    foreach (var role in Enum.GetValues<ArenaRole>())
    {
        uint phase = OfflineSkirmish.FarmPhase(role, 0, seed);
        Check(phase < OfflineSkirmish.FarmPeriod && phases.Add(phase), "Map skill polls stagger distinct roles");
        for (int i=0; i<10; i++)
            Check(OfflineSkirmish.FarmPhase(role,i,seed)==phase,"Farm opportunity follows role across ID and slot swaps");
    }
}
for (int i=0; i<10; i++)
    Check(OfflineSkirmish.FarmPhase(null,i,17)==(uint)(i%6),"Unassigned fixtures keep the legacy poll schedule");
Vector2 Pos(JsonElement el)=>new(el[0].GetSingle(),el[1].GetSingle());
for(int r=0;r<3;r++)
{
    var route=routes[r];
    Check(r==1 ? route.Length>83 && route.Length<85 : route.Length>109 && route.Length<112,"Route length");
    for (int k=0;k<=1000;k++)
    {
        float distance=route.Length*k/1000f;
        Vector2 MirrorRoute(Vector2 v)=>new(-v.Y,-v.X);
        var bluePoint=route.TeamAt(0,distance);
        var redPoint=MirrorRoute(bluePoint);
        Check(Vector2.Distance(redPoint,route.TeamAt(1,distance))<.001f &&
            Vector2.Distance(MirrorRoute(route.Forward(0,bluePoint)),route.Forward(1,redPoint))<.001f,
            "Team progress and next waypoint mirror on the same lane");
    }
    Check(Math.Abs(route.TeamProgress(0,route.At(route.Length*.5f))-route.Length*.5f)<.001f,"Blue midpoint");
    Check(Math.Abs(route.TeamProgress(1,route.At(route.Length*.5f))-route.Length*.5f)<.001f,"Red midpoint");
    for(int team=0;team<2;team++)
    {
        var p=route.TeamAt(team,4);
        for(int i=0;i<1300;i++)
        {
            var next=route.Forward(team,p);var d=next-p;
            p+=d.Length()>.1f?Vector2.Normalize(d)*.1f:d;
        }
        Check(Vector2.Distance(p,route.TeamAt(team,route.Length))<.25f,"Route forward convergence");
        Check(route.DistanceTo(route.TeamAt(team,route.Length*.5f))<.001f,"Path projection");
    }
}
Check(Math.Abs(routes[0].At(routes[0].Length*.5f).X-routes[2].At(routes[2].Length*.5f).X)>30,"Independent outer lanes");
// Navigation check exercises the actual authoritative circle solver,
 // rather than just verifying the visual route polyline.
var jsonOptions=new JsonSerializerOptions{IncludeFields=true};
// A wider display must not expose the adjacent paved surface in the lane fight.
var lens=JsonSerializer.Deserialize<CameraConfig>(map.GetProperty("camera").GetRawText(),jsonOptions)!;
lens.Validate();
foreach(float aspect in new[]{16f/9f,1536f/677f,21f/9f,3f})
{
    float fov=CameraConfig.VerticalFov(aspect);
    float tangent=MathF.Tan(fov*MathF.PI/360f);
    var pitch=Vector2.Normalize(new Vector2(lens.look_down,lens.look_forward));
    float height=lens.height+.075f, span=tangent*aspect;
    float playerWidth=2f*span*(height*pitch.X+(lens.back-lens.follow_forward)*pitch.Y);
    Check(fov>24f && fov<=36f && playerWidth>=16.5f && playerWidth<=19.5f,"Capped combat camera at player depth");
    foreach(var lane in routes)
    for(int lanePercent=34;lanePercent<=66;lanePercent+=2)
    {
        var eye=lane.At(lane.Length*(lanePercent*.01f))+new Vector2(0,lens.follow_forward-lens.back);
        foreach(var adjacent in routes)
        {
            if(lane.lane==adjacent.lane)continue;
            // Expand the ground footprint of the frustum by the full half-width of the other road.
            float margin=adjacent.width*.5f+.06f;
            for(float travel=0;travel<=adjacent.Length;travel+=.1f)
            {
                var d=adjacent.At(travel)-eye;
                float z=height*pitch.X+d.Y*pitch.Y, y=d.Y*pitch.X-height*pitch.Y;
                if(MathF.Abs(d.X)>span*z+margin*MathF.Sqrt(1f+span*span*pitch.Y*pitch.Y) ||
                    y>tangent*z+margin*(pitch.X-tangent*pitch.Y) ||
                    -y>tangent*z+margin*(pitch.X+tangent*pitch.Y))continue;
                throw new InvalidOperationException($"Camera reveals adjacent road at {aspect}, {lane.lane}, {lanePercent}%");
            }
        }
    }
}
MapMotion.ObstacleRules? ReadRules(JsonElement e)=>e.TryGetProperty("rules",out var value)?
    JsonSerializer.Deserialize<MapMotion.ObstacleRules>(value.GetRawText(),jsonOptions):null;
MapMotion.Circle ReadBody(JsonElement e)=>new(Pos(e.GetProperty("pos")),e.GetProperty("radius").GetSingle(),ReadRules(e));
var staticBodies=map.GetProperty("towers").EnumerateArray().Append(map.GetProperty("strazh"))
    .Concat(map.GetProperty("stones").EnumerateArray()).Concat(map.GetProperty("obstacles").EnumerateArray())
    .Select(ReadBody).ToArray();
var fieldHalf = new Vector2(map.GetProperty("half_width").GetSingle(),map.GetProperty("half_length").GetSingle());
foreach (var route in routes)
for (int team=0;team<2;team++)
{
    var p=route.TeamAt(team,3.2f);
    for (int tick=0;tick<1500;tick++)
    {
        var next = route.Forward(team,p)-p;
        if(next.LengthSquared()<.00001f)break;
        var step=Vector2.Normalize(next)*Math.Min(.075f,next.Length());
        p=MapMotion.Move(p,step,.45f,staticBodies,fieldHalf,.5f);
    }
    Check(route.TeamProgress(team,p)>route.Length-1f,"Wave traverses complete routed lane with actual collision solver");
}
var coreObstacleRules=JsonSerializer.Deserialize<MapMotion.ObstacleRules>(map.GetProperty("core_obstacle_rules").GetRawText(),jsonOptions);
var transitBodies=staticBodies.Concat(new[]{
    new MapMotion.Circle(new Vector2(-map.GetProperty("core_x").GetSingle(),-map.GetProperty("core_z").GetSingle()),map.GetProperty("core_radius").GetSingle(),coreObstacleRules),
    new MapMotion.Circle(new Vector2(map.GetProperty("core_x").GetSingle(),map.GetProperty("core_z").GetSingle()),map.GetProperty("core_radius").GetSingle(),coreObstacleRules)}).ToArray();
// Flood actual authored clearance for the largest current hero. Grid
// adjacency uses straight segments, not diagonal corner cutting.
const float gridStep=.5f, largestHero=.75f;
int cells=(int)((fieldHalf.X-largestHero)/gridStep);
var blocked=new HashSet<(int x,int y)>();
bool Clear(Vector2 at)=>transitBodies.All(o=>Vector2.DistanceSquared(at,o.Center)>
    (o.Radius+largestHero)*(o.Radius+largestHero));
bool OpenSegment(Vector2 a,Vector2 b,MapMotion.Circle obstacle)
{
    var delta=b-a;
    float t=Math.Clamp(Vector2.Dot(obstacle.Center-a,delta)/delta.LengthSquared(),0,1);
    float r=largestHero+obstacle.Radius;
    return Vector2.DistanceSquared(a+t*delta,obstacle.Center)>r*r;
}
for(int x=-cells;x<=cells;x++)
for(int y=-cells;y<=cells;y++)
    if(!Clear(new Vector2(x,y)*gridStep)) blocked.Add((x,y));
(int x,int y) Cell(Vector2 at)=>((int)MathF.Round(at.X/gridStep),(int)MathF.Round(at.Y/gridStep));
var steps=new[]{(1,0),(-1,0),(0,1),(0,-1)};
Dictionary<(int x,int y),int> Reach(Vector2 start,Vector2? avoidBasin=null)
{
    var origin=Cell(start);
    if(blocked.Contains(origin))throw new InvalidOperationException("Blocked navigation anchor");
    var seen=new Dictionary<(int x,int y),int>{{origin,0}};
    var queue=new Queue<(int x,int y)>();queue.Enqueue(origin);
    while(queue.Count>0)
    {
        var a=queue.Dequeue();
        foreach(var d in steps)
        {
            var b=(x:a.x+d.Item1,y:a.y+d.Item2);
            if(Math.Abs(b.x)>cells||Math.Abs(b.y)>cells||blocked.Contains(b)||seen.ContainsKey(b))continue;
            if(avoidBasin is Vector2 center &&
                Vector2.DistanceSquared(new Vector2(b.x,b.y)*gridStep,center)<12f*12f)continue;
            var from=new Vector2(a.x,a.y)*gridStep;
            var to=new Vector2(b.x,b.y)*gridStep;
            bool blockedEdge=false;
            foreach(var body in transitBodies)
                if(!OpenSegment(from,to,body)){blockedEdge=true;break;}
            if(blockedEdge)continue;
            seen[b]=seen[a]+1;queue.Enqueue(b);
        }
    }
    return seen;
}
var campMembers=map.GetProperty("side_camps").GetProperty("sites").EnumerateArray()
    .SelectMany(c=>c.GetProperty("members").EnumerateArray().Select(Pos)).ToArray();
var anchors=campMembers.Concat(map.GetProperty("spirit_sites").EnumerateArray().Select(Pos))
    .Concat(routes.Select(r=>r.At(r.Length*.5f))).ToArray();
var home=new Vector2(-map.GetProperty("hero_spawn_x").GetSingle(),-map.GetProperty("hero_spawn_z").GetSingle());
var blueReach=Reach(home);var redReach=Reach(-home);
foreach(var at in anchors)
{
    Check(blueReach.ContainsKey(Cell(at)) && redReach.ContainsKey(Cell(at)),"Both bases reach lane or neutral anchor with tank clearance");
    var mirrored=new Vector2(-at.Y,-at.X);
    Check(redReach.ContainsKey(Cell(mirrored)) && Math.Abs(blueReach[Cell(at)]-redReach[Cell(mirrored)])<=2,
        "Mirrored route travel distance within one metre");
}
foreach(var site in anchors)
{
    // Local clearance is necessary but does not prove separate entrances.
    var a=Cell(site);
    Check(steps.Count(d=>blueReach.ContainsKey((a.x+d.Item1,a.y+d.Item2)))>=2,
        "Anchor has at least two free neighbouring cells");
}

// Require two opposing approaches from outside the pit. Both teams must
// reach BOTH ends without passing through the basin first. Test the final
// corridor continuously against inflated colliders, including the live boss.
foreach(var basin in map.GetProperty("spirit_sites").EnumerateArray().Select(Pos)
    .Append(Pos(map.GetProperty("strazh").GetProperty("pos"))))
{
    var blueOutside=Reach(home,basin);
    var redOutside=Reach(-home,basin);
    foreach(int side in new[]{-1,1})
    {
        var axis=Vector2.Normalize(new Vector2(side,-side));
        var entrance=basin+new Vector2(side*8.5f,-side*8.5f);
        var edge=basin+axis*3.5f;
        var entry=Cell(entrance);
        Check(blueOutside.ContainsKey(entry) && redOutside.ContainsKey(entry),
            $"Both bases can approach {basin} via {entrance} without crossing the pit");
        bool AllowsPassage(MapMotion.Circle obstacle)=>OpenSegment(edge,entrance,obstacle);
        Check(transitBodies.All(AllowsPassage),$"Open boss corridor at {basin} via {entrance}");
        Check(!AllowsPassage(new MapMotion.Circle(basin+axis*8,1)),
            "Blocking the middle of this corridor must fail even with free neighbours at the objective");
    }
}

// Real movement replay across all ordered camp-member/objective pairs.
// Direct movement used to strand bots between the middle tower and a rock,
// even though a geometrically valid path existed.
var transitAnchors=campMembers.Concat(map.GetProperty("spirit_sites").EnumerateArray().Select(Pos)).ToArray();
// MAP-003 / MAP-004 / NAV-003: actual boundary/tower seam from
// randomized probing. Restore the entire body inside the field, not just
// the centre, and ensure the final point is not inside a collider.
var legalBound=fieldHalf-new Vector2(largestHero);
// Keep the original clearance between wall and boundary as a regression fixture.
var seamBodies=new[]{new MapMotion.Circle(new Vector2(2.25f-fieldHalf.X,-12f),1.45f)};
var seamStart=new Vector2(.753866f-fieldHalf.X,-13.689086f);
var seamStep=new Vector2(-.2547005f,.4302646f);
Check(MapMotion.Legal(seamStart,largestHero,seamBodies,legalBound),"Boundary regression starts legally");
Check(!MapMotion.Legal(MapMotion.Move(seamStart,seamStep,largestHero,seamBodies,fieldHalf,.5f),
    largestHero,seamBodies,legalBound),"Legacy collision leaves invalid boundary position");
Check(MapMotion.Legal(MapMotion.MoveConstrained(seamStart,seamStep,largestHero,seamBodies,fieldHalf,.5f),
    largestHero,seamBodies,legalBound),"Constrained boundary and tower seam resolves legally");
// A chase step may be projected out by the collision solver. The old
// post-solver radial leash clamp can put the monster back inside a wall.
var leashData=map.GetProperty("side_camps");
float leashRadius=leashData.GetProperty("leash_radius").GetSingle();
float monsterRadius=leashData.GetProperty("body_radius").GetSingle();
float chaseStep=leashData.GetProperty("chase_speed").GetSingle()/MatchMotion.TickRate;
var monsterBound=fieldHalf-new Vector2(Math.Max(.5f,monsterRadius));
var seamCenter=Vector2.Zero;
var syntheticLeashBodies=new[]{new MapMotion.Circle(new Vector2(3.59452284f,0f),1.33620174f)};
var leashStart=new Vector2(5.09232307f,1.04359007f);
var leashTarget=new Vector2(3.16732714f,-2.37682409f);
var leashStep=Vector2.Normalize(leashTarget-leashStart)*chaseStep;
Check(MapMotion.Legal(leashStart,monsterRadius,syntheticLeashBodies,monsterBound)&&
    Vector2.DistanceSquared(leashStart,seamCenter)<=leashRadius*leashRadius&&
    Vector2.DistanceSquared(leashTarget,seamCenter)<=leashRadius*leashRadius&&
    MapMotion.Legal(leashTarget,.75f,syntheticLeashBodies,legalBound)&&
    Vector2.Distance(leashStart,leashTarget)>leashData.GetProperty("bite_range").GetSingle()+.75f,
    "Leash collision fixture starts legally with a legal in-range chase target");
var collided=MapMotion.MoveConstrained(leashStart,leashStep,monsterRadius,syntheticLeashBodies,fieldHalf,.5f);
Check(MapMotion.Legal(collided,monsterRadius,syntheticLeashBodies,monsterBound)&&collided.Length()>leashRadius,
    "Collision correction can push a neutral outside its pursuit radius");
var legacyLeash=seamCenter+collided*(leashRadius/collided.Length());
Check(!MapMotion.Legal(legacyLeash,monsterRadius,syntheticLeashBodies,monsterBound),
    "Old radial clamp demonstrably puts neutral inside a wall");
var fixedLeash=MapMotion.MoveWithinLeash(leashStart,leashStep,monsterRadius,syntheticLeashBodies,
    fieldHalf,.5f,seamCenter,leashRadius);
Check(MapMotion.Legal(fixedLeash,monsterRadius,syntheticLeashBodies,monsterBound)&&
    Vector2.DistanceSquared(fixedLeash,seamCenter)<=leashRadius*leashRadius&&
    Vector2.Distance(fixedLeash,leashStart)<=chaseStep+.001f,
    "Leash seam correction retains clearance and original movement budget");
var unobstructed=new Vector2(1f,2f);
Check(MapMotion.MoveWithinLeash(unobstructed,leashStep,monsterRadius,syntheticLeashBodies,
    fieldHalf,.5f,seamCenter,leashRadius)==unobstructed+leashStep,"Ordinary chase path unchanged");
var boundaryStart=new Vector2(0,leashRadius-.01f);
var boundaryResult=MapMotion.MoveWithinLeash(boundaryStart,Vector2.UnitY*chaseStep,monsterRadius,
    syntheticLeashBodies,fieldHalf,.5f,seamCenter,leashRadius);
Check(boundaryResult.Y>=boundaryStart.Y&&boundaryResult.LengthSquared()<=leashRadius*leashRadius,
    "Unobstructed chase cannot leave its leash");
// Sweep real map camp sites with deterministic near-boundary probes.
var leashRng=new Random(60817);
int leashSamples=0;
foreach(var site in leashData.GetProperty("sites").EnumerateArray())
{
    var campCenter=Pos(site.GetProperty("center"));
    for(int k=0;k<2000;k++)
    {
        float a=(float)(leashRng.NextDouble()*Math.PI*2);
        var from=campCenter+new Vector2(MathF.Cos(a),MathF.Sin(a))*(leashRadius-(float)leashRng.NextDouble()*.2f);
        if(!MapMotion.Legal(from,monsterRadius,transitBodies,monsterBound))continue;
        float heading=(float)(leashRng.NextDouble()*Math.PI*2);
        var delta=new Vector2(MathF.Cos(heading),MathF.Sin(heading))*chaseStep;
        var at=MapMotion.MoveWithinLeash(from,delta,monsterRadius,transitBodies,fieldHalf,.5f,campCenter,leashRadius);
        if(!MapMotion.Legal(at,monsterRadius,transitBodies,monsterBound)||
            Vector2.DistanceSquared(at,campCenter)>leashRadius*leashRadius)
            throw new InvalidOperationException("Authored camp leash escaped or intersected solid");
        leashSamples++;
    }
}
Check(leashSamples>=4000,"Real map neutral leash clearance sweep");
Console.WriteLine($"NEUTRAL_LEASH_SWEEP {leashSamples} valid endpoints");
var rng=new Random(492617);
int validSamples=0;
for(int n=0;n<10000;n++)
{
    // Concentrate probes around all actual collider perimeters as well as
    // the boundary. Sweep directions and steps up to a dash solver substep.
    var obstacle=transitBodies[n%transitBodies.Length];
    float angle=(float)(rng.NextDouble()*2*Math.PI);
    var unit=new Vector2(MathF.Cos(angle),MathF.Sin(angle));
    var from=obstacle.Center+unit*(obstacle.Radius+largestHero+(float)rng.NextDouble()*.6f);
    if(!MapMotion.Legal(from,largestHero,transitBodies,legalBound))continue;
    float heading=(float)(rng.NextDouble()*2*Math.PI);
    var step=new Vector2(MathF.Cos(heading),MathF.Sin(heading))*.5f;
    var at=MapMotion.MoveConstrained(from,step,largestHero,transitBodies,fieldHalf,.5f);
    if(!MapMotion.Legal(at,largestHero,transitBodies,legalBound))
        throw new InvalidOperationException($"Illegal final position {from} -> {at}");
    validSamples++;
}
Check(validSamples>=7000,"Thousands of valid near-collider movements stay legal");
Console.WriteLine($"MAP001_VALID_POSITION_SWEEP {validSamples} legal positions");
var leapOnly=new MapMotion.Circle(Vector2.Zero,1f,new MapMotion.ObstacleRules
    {blocks_movement=true,allows_dash=true,allows_teleport=false});
var phaseOnly=new MapMotion.Circle(Vector2.Zero,1f,new MapMotion.ObstacleRules
    {blocks_movement=true,allows_dash=false,allows_teleport=true});
var fromWall=new Vector2(-4,0);
Vector2 Cross(MapMotion.Circle wall,MapMotion.AbilityTravel travel,float distance=8f) =>
    MapMotion.AbilityDestination(fromWall,Vector2.UnitX,distance,.75f,new[]{wall},fieldHalf,.5f,travel);
Check(Cross(leapOnly,MapMotion.AbilityTravel.Leap).X>1.75f &&
    Cross(leapOnly,MapMotion.AbilityTravel.Phase).X< -1.75f,"Dash and teleport flags are independent");
Check(Cross(phaseOnly,MapMotion.AbilityTravel.Phase).X>1.75f &&
    Cross(phaseOnly,MapMotion.AbilityTravel.Leap).X< -1.75f,"Phase exception does not grant leap passage");
Check(Cross(leapOnly,MapMotion.AbilityTravel.Leap,4f).X< -1.75f,"Landing inside wall retreats to legal point without extending range");
Check(Cross(leapOnly,MapMotion.AbilityTravel.GroundStop).X< -1.75f,"Ground charge does not use a leap exception");
var solidTower=new MapMotion.Circle(Vector2.Zero,1f,new MapMotion.ObstacleRules{blocks_movement=true,is_destructible=true});
Check(Cross(solidTower,MapMotion.AbilityTravel.Leap).X< -1.75f &&
    Cross(solidTower,MapMotion.AbilityTravel.Phase).X< -1.75f,"Tower is never a crossable terrain island");
var decorative=new MapMotion.Circle(Vector2.Zero,1f,new MapMotion.ObstacleRules{blocks_movement=false,is_decorative=true});
Check(MapMotion.MoveConstrained(new Vector2(-2,0),new Vector2(2,0),.75f,new[]{decorative},fieldHalf,.5f)==Vector2.Zero &&
    MapMotion.ClearSight(fromWall,-fromWall,new[]{decorative}) &&
    float.IsPositiveInfinity(MapMotion.ProjectileEntry(fromWall,-fromWall,.5f,new[]{decorative})),
    "Decoration cannot affect movement, vision or projectile");
bool invalidRules=false;
try { _=new MapMotion.Circle(Vector2.Zero,1f,new MapMotion.ObstacleRules{is_decorative=true}); }
catch(ArgumentException) { invalidRules=true; }
Check(invalidRules,"Contradictory decorative obstacle policy is rejected");
bool Travel(Vector2 from,Vector2 target,bool steer,IReadOnlyList<MapMotion.Circle> solids)
{
    var nav=new MapMotion.BotDetour();
    for(int tick=0;tick<1500;tick++)
    {
        if(Vector2.DistanceSquared(from,target)<.64f)return true;
        var desired=target-from;
        var direction=steer?nav.Steer(from,desired,.1f,0,largestHero,solids,fieldHalf-new Vector2(largestHero+.1f)):desired;
        if(steer)nav.Observe(from,direction,.1f);
        var step=Vector2.Normalize(direction)*(.1f*Math.Min(1f,direction.Length()));
        from=steer?MapMotion.MoveConstrained(from,step,largestHero,solids,fieldHalf,.5f):
            MapMotion.Move(from,step,largestHero,solids,fieldHalf,.5f);
        if(steer&&!MapMotion.Legal(from,largestHero,solids,legalBound))throw new InvalidOperationException("Illegal rotation position");
    }
    return false;
}
int directFailures=0,transits=0;
foreach(var from in transitAnchors)
foreach(var target in transitAnchors)
{
    if(from==target)continue;
    transits++;
    if(!Travel(from,target,false,transitBodies))directFailures++;
    Check(Travel(from,target,true,transitBodies),"Bot escape from collision pocket on neutral rotation");
}
Check(transits==182,"Every distinct ordered pair of 12 camp members and two spirit sites was attempted");
foreach(var tower in map.GetProperty("towers").EnumerateArray().Select(ReadBody))
foreach(var wall in map.GetProperty("obstacles").EnumerateArray().Select(ReadBody))
    Check(Vector2.Distance(tower.Center,wall.Center)>tower.Radius+wall.Radius,"Tower and jungle silhouettes do not intersect");
Console.WriteLine($"NEUTRAL_TRANSITS {transits} direct_failures={directFailures} steered_failures=0");

// Observed late-game stall: the EXP-side outer turret and adjacent
// island create a narrow concave pocket for a pursuing Mgla.
var chaseStart=new Vector2(-3.1157672f,-9.022756f);
var chaseCommand=new Vector2(.104397915f,.29191914f);
var chaseGoal=chaseStart+Vector2.Normalize(chaseCommand)*7f;
// Keep the actual pre-rift regression geometry even when the production
// layout opens the passage. A blocked route must still engage recovery.
var chaseBodies=new[]{
    new MapMotion.Circle(new Vector2(-3.57f,-7.04f),1.45f),
    new MapMotion.Circle(new Vector2(-1f,-8f),1.8f)
};
var historicFrom=new Vector2(-7,-14);
var historicTo=-historicFrom;
Check(!Travel(historicFrom,historicTo,false,chaseBodies)&&Travel(historicFrom,historicTo,true,chaseBodies),
    "Original tower/rock pocket blocks direct travel but allows the actual detour");
var chase=chaseStart;var baselineChase=chaseStart;var chaseNav=new MapMotion.BotDetour();
bool deviated=false;
for(int k=0;k<300;k++)
{
    var requested=chaseGoal-chase;
    var steered=chaseNav.Steer(chase,requested,chaseCommand.Length(),1,.55f,chaseBodies,fieldHalf-new Vector2(.65f),true);
    if(k<30)Check(steered==requested,"Chase guard does not change ordinary command before confirmed stall");
    if(steered!=requested)deviated=true;
    chaseNav.Observe(chase,steered,chaseCommand.Length());
    chase=MapMotion.MoveConstrained(chase,Vector2.Normalize(steered)*Math.Min(chaseCommand.Length(),steered.Length()*chaseCommand.Length()),.55f,chaseBodies,fieldHalf,.5f);
    Check(MapMotion.Legal(chase,.55f,chaseBodies,fieldHalf-new Vector2(.55f)),"Chase detour remains legal");
    var direct=chaseGoal-baselineChase;
    baselineChase=MapMotion.MoveConstrained(baselineChase,Vector2.Normalize(direct)*Math.Min(chaseCommand.Length(),direct.Length()*chaseCommand.Length()),.55f,chaseBodies,fieldHalf,.5f);
    if(Vector2.DistanceSquared(chase,chaseGoal)<.09f)break;
}
Check(deviated && Vector2.DistanceSquared(chase,chaseGoal)<.09f &&
    Vector2.DistanceSquared(baselineChase,chaseStart)<.01f,"Confirmed collision detour reaches goal while direct remains trapped");
var holdNav=new MapMotion.BotDetour();
for(int k=0;k<60;k++)
{
    // A movement command not executed on open ground (e.g. external
    // action suppression) isn't proof that an obstacle was hit.
    var open=new Vector2(10,10);
    Check(holdNav.Steer(open,Vector2.UnitX,.1f,1,.55f,chaseBodies,fieldHalf,true)==Vector2.UnitX,
        "No collision recovery without actual blocking geometry");
    holdNav.Observe(open,Vector2.UnitX,.1f);
}
Check(holdNav.Steer(new Vector2(10,10),Vector2.Zero,.1f,1,.55f,chaseBodies,fieldHalf,true)==Vector2.Zero,
    "Intentional hold resets chase state");
Check(chaseNav.Steer(chase,Vector2.Zero,chaseCommand.Length(),1,.55f,chaseBodies,fieldHalf,true)==Vector2.Zero,"No chase when attack range or deliberate hold");
var buildings=map.GetProperty("towers").EnumerateArray()
    .Select(t=>new LaneObjectives.Building(t.GetProperty("team").GetInt32(),Pos(t.GetProperty("pos")),100f,false,
        t.GetProperty("inner").GetBoolean(),t.GetProperty("route").GetInt32(),t.GetProperty("tier").GetInt32())).ToList();
float core=map.GetProperty("core_z").GetSingle();
float coreX=map.GetProperty("core_x").GetSingle();
float spawnX=map.GetProperty("hero_spawn_x").GetSingle();
float spawnZ=map.GetProperty("hero_spawn_z").GetSingle();
float regenFraction=map.GetProperty("fountain_regen_fraction").GetSingle();
var regenConfig = new OfflineSkirmish.RecallData { enabled = true, FountainRegen = 10,
    FountainRegenFraction = regenFraction, regen_hp_fraction_per_sec = .001f };
var fountain = new RecallMotion(regenConfig, 2);
Check(Math.Abs(fountain.Regeneration(0, 30, true, 1500)*30 - 90) < .001f, "Tank recovers six percent per second at fountain");
Check(Math.Abs(fountain.Regeneration(1, 30, true, 1000)*30 - 60) < .001f, "Equal relative fountain recovery for lower HP hero");
Check(Math.Abs(fountain.Regeneration(0, 30, false, 1500)*30 - 1.5f) < .001f, "No fountain boost outside base");
regenConfig.FountainRegenFraction = 0;
var legacyFountain = new RecallMotion(regenConfig, 2);
Check(Math.Abs(legacyFountain.Regeneration(0, 30, true, 1500)*30 - 10) < .001f, "Legacy fixed fountain behavior unchanged");
foreach(float invalid in new[]{float.NaN,float.PositiveInfinity,-.01f,1.01f})
{
    regenConfig.FountainRegenFraction=invalid;
    bool rejected=false;
    try { _=new RecallMotion(regenConfig,2); }
    catch(ArgumentOutOfRangeException) { rejected=true; }
    Check(rejected,"Invalid fountain fraction rejected");
}


buildings.Add(new LaneObjectives.Building(0,new(-coreX,-core),100f,true,false));
buildings.Add(new LaneObjectives.Building(1,new(coreX,core),100f,true,false));
var rules=new LaneObjectives(buildings,true,1f,1f,1f,0,1f);
Check(rules.IsProtected(10)&&rules.IsProtected(11)&&!rules.IsProtected(9),"Outer to inner gate");
Check(rules.IsProtected(19),"Core protected initially");
Check(rules.Hit(10,0,100f,false,true,0)==0,"Cannot skip outer tower");
Check(rules.Hit(9,0,100f,false,true,0)==100,"Destroy outer");
Check(!rules.IsProtected(10)&&rules.IsProtected(11),"Next tower only");
Check(rules.IsProtected(13),"Other lane gates not changed");
rules.Hit(10,0,100f,false,true,0);rules.Hit(11,0,100f,false,true,0);
Check(!rules.IsProtected(19),"Breach one lane unlocks core");
Check(rules.IsProtected(13),"Other lane still gated");
rules.Hit(19,0,100f,false,true,0);
Check(rules.Winner==0,"Core controls victory");
// New map's information scope is separate from the legacy brush-only rules.
float heroVision = map.GetProperty("hero_sight_radius").GetSingle();
float creepVision = map.GetProperty("creep_sight_radius").GetSingle();
var roster = Enumerable.Range(1, 10).Select(i =>
    new MatchMotion.HeroSpec(i, i <= 5 ? 0 : 1, (i - 1) % 5 - 2, 100f, 0f, .5f)).ToArray();
var diagonalMotion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), fieldHalf, .5f, spawnZ, 1.6f, spawnX);
var diagonalRecall = new OfflineSkirmish.RecallData { FountainX=coreX, FountainZ=core, FountainRadius=4.5f };
for (int i=0;i<5;i++)
{
    var a=diagonalMotion.HeroAt(i); var b=diagonalMotion.HeroAt(i+5);
    Check(Vector2.Distance(a.Position,new Vector2(-b.Position.Y,-b.Position.X))<.001f,"Paired spawns reflected across the objective axis");
    Check(Vector2.Distance(a.Position,diagonalRecall.Fountain(0))<4.5f,"Blue spawn at correct fountain");
    Check(Vector2.Distance(b.Position,diagonalRecall.Fountain(1))<4.5f,"Red spawn at correct fountain");
}
var badSpawnMotion=new MatchMotion(roster,new[]{new MapMotion.Circle(diagonalMotion.HeroAt(0).Position,1f)},
    fieldHalf,.5f,spawnZ,1.6f,spawnX);
bool spawnRejected=false;
try { badSpawnMotion.EnableConstrainedMap(); }
catch(ArgumentException) { spawnRejected=true; }
Check(spawnRejected,"Invalid authored spawn rejects map setup rather than trapping a hero");
var actualDashRoster=roster.Select(h=>new MatchMotion.HeroSpec(h.Id,h.Team,h.Slot,h.MaxHealth,3.5f,.75f)).ToArray();
var dashMotion=new MatchMotion(actualDashRoster,transitBodies,fieldHalf,.5f,spawnZ,1.6f,spawnX);
dashMotion.EnableConstrainedMap();
foreach(int i in new[]{0,2,5,7})
{
    foreach(var direction in new[]{Vector2.UnitX,-Vector2.UnitX,Vector2.UnitY,-Vector2.UnitY})
    {
        dashMotion.ResetHero(i);
        var preview=dashMotion.DashDestination(i,direction,18f);
        dashMotion.DashHero(i,direction,18f);
        var final=dashMotion.HeroAt(i).Position;
        Check(Vector2.Distance(preview,final)<.0001f &&
            MapMotion.Legal(final,.75f,transitBodies,legalBound),"Dash preview and applied destination agree and are legal");
    }
}
var centers=routes.Select(r=>r.At(r.Length*.5f)).ToArray();
var diagonalMinimap=new MinimapCamera(fieldHalf,centers);
for(int r=0;r<3;r++)
{
    var unit=diagonalMinimap.Project(centers[r]);
    Check(diagonalMinimap.Begin(r,unit,123),"Route marker can be selected");
    Check(diagonalMinimap.End(r,unit,new Vector2(216),12,123,false)==r,"Select actual diagonal route midpoint");
}
var remoteUnit = diagonalMinimap.Project(centers[0]);
Check(diagonalMinimap.Begin(9,remoteUnit,0),"Remote map camera can be held");
diagonalMinimap.FollowOnMovement();
Check(diagonalMinimap.Focus.HasValue,"Second finger movement cannot cancel deliberate remote preview");
diagonalMinimap.Move(9,diagonalMinimap.Project(centers[2]),new Vector2(216),12);
Check(Vector2.Distance(diagonalMinimap.Focus!.Value,centers[2])<.001f,"Remote overview can be dragged while moving");
Check(diagonalMinimap.End(9,remoteUnit,new Vector2(216),12,0,false)==-1,"Overview tap is never a blessing selection");
diagonalMinimap.FollowOnMovement();
Check(!diagonalMinimap.Focus.HasValue,"After releasing map, normal movement follows local hero");
Check(diagonalMinimap.Begin(9,remoteUnit,0),"Overview recaptures correctly");
diagonalMinimap.End(9,remoteUnit,new Vector2(216),12,0,true);
Check(!diagonalMinimap.Focus.HasValue,"Canceled remote touch cannot strand camera");

// MAP-001 CAM-001..004: independent presentation camera contract.
// Independent projection of the pitched Unity camera at the AimScreen plane.
// Include cutouts, both hands, expanded map controls, both seats and diagonals.
{
    int layouts=0,aims=0;
    foreach(var screen in new[]{new Vector2(1280,720),new Vector2(1600,720),new Vector2(1680,720),
        new Vector2(2400,1080),new Vector2(1920,1080)})
    foreach(bool left in new[]{false,true})
    foreach(bool expanded in new[]{false,true})
    foreach(bool notch in new[]{false,true})
    {
        var safeMin=notch?new Vector2(41,9):Vector2.Zero;
        var safeSize=screen-safeMin-(notch?new Vector2(12,21):Vector2.Zero);
        float s=safeSize.Y/720;
        var mapMax=safeMin+new Vector2(12*s+(expanded?Math.Min(360*s,Math.Min(safeSize.X*.55f,safeSize.Y*.48f)):216*s));
        var frame=new AimViewport(screen,safeMin,safeSize,mapMax,left,2.1f*1.25f);
        var min=frame.Cancel-new Vector2(37*s);
        var max=frame.Cancel+new Vector2(37*s);
        Check((min.X>mapMax.X+44*s||min.Y>mapMax.Y)&&Vector2.Max(min,safeMin)==min&&
            Vector2.Min(max,safeMin+safeSize)==max,"Cancel overlaps map utilities or cutout");
        layouts++;
        float aspect=screen.X/screen.Y,tan=MathF.Tan(CameraConfig.VerticalFov(aspect)*MathF.PI/360);
        var pitch=Vector2.Normalize(new Vector2(lens.look_down,lens.look_forward));
        foreach(int team in new[]{0,1})
        foreach(float reach in new[]{7f,8f,8.5f,10f,12f,14.8f})
        for(int angle=0;angle<360;angle+=45)
        {
            float a=angle*MathF.PI/180;
            var here=new Vector2(4,4)*(team==0?1:-1);
            var end=here+new Vector2(MathF.Sin(a),MathF.Cos(a))*reach;
            var cam=new MinimapCamera(fieldHalf,centers,lens){Viewport=frame};
            cam.ResolveFocus(here,true,null,null,1f/60);
            for(int j=0;j<90;j++)cam.ResolveFocus(here,true,null,end,1f/60);
            var focus=cam.CurrentFocus!.Value;
            Vector2 ProjectAim(Vector2 point,float elevation=.06f)
            {
                var delta=point-focus;
                float h=lens.height+.02f-elevation+cam.Pullback*pitch.X;
                float d=delta.Y+lens.back+cam.Pullback*pitch.Y;
                float z=h*pitch.X+d*pitch.Y;
                return screen*.5f+new Vector2(delta.X,h*pitch.Y-d*pitch.X)*(screen.Y*.5f/(tan*z));
            }
            var player=ProjectAim(here);
            var marker=ProjectAim(end);
            bool Inside(Vector2 point)=>point.X>=frame.Min.X-.1f&&point.X<=frame.Max.X+.1f&&
                point.Y>=frame.Min.Y-.1f&&point.Y<=frame.Max.Y+.1f;
            Check(Inside(player)&&Inside(ProjectAim(here,frame.HeroHeight))&&Inside(frame.Indicator(player,marker)),"Lost hero or edge indicator "+player+" "+marker);
            if(reach<=10||angle%180==0)Check(Inside(marker),$"Lost center {marker} at {reach}m, {screen}, {angle}, {frame.Min}-{frame.Max}");
            if(!notch&&!left&&!expanded&&team==0&&angle%180==0&&screen.Y==720)
                Console.WriteLine($"AIM {screen.X} reach={reach} angle={angle} marker={marker.Y:F1} hero={player.Y:F1} pullback={cam.Pullback:F2}");
            for(int j=0;j<45;j++)cam.ResolveFocus(here,true,null,null,1f/60);
            Check(cam.Mode==CameraFocusMode.Follow&&cam.Pullback==0,"Aim zoom persisted after release");
            aims++;
        }
    }
    Console.WriteLine($"PASS {layouts} safe cancel layouts, {aims} aimed camera projections and returns.");
}

var cameraConfig=JsonSerializer.Deserialize<CameraConfig>(map.GetProperty("camera").GetRawText(),
    new JsonSerializerOptions{IncludeFields=true})!;
foreach(int hz in new[]{30,45,60,90,120})
{
    var moving=new MinimapCamera(fieldHalf,centers,cameraConfig);
    var away=new Vector2(-23f,0f);
    var tap=moving.Project(away);
    moving.Begin(1,tap,0);
    moving.ResolveFocus(Vector2.Zero,true,null,null,1f/hz);
    moving.End(1,tap,new Vector2(216),12,0,false);
    moving.FollowOnMovement();
    float before=away.X;
    int frame=0;
    do
    {
        frame++;
        var hero=new Vector2(5f*frame/hz,0);
        var focus=moving.ResolveFocus(hero,true,null,null,1f/hz);
        Check(focus.X>=before-.0001f && focus.X<=hero.X+.0001f,"No reverse motion or overshoot on return");
        before=focus.X;
    } while(moving.Mode==CameraFocusMode.Return && frame<hz);
    Check(moving.Mode==CameraFocusMode.Follow && frame<=MathF.Ceiling(.45f*hz) &&
        MathF.Abs(before-5f*frame/hz)<.001f,"Return completes even during a sprint");
    Console.WriteLine($"CAMERA_RUNNING_RETURN hz={hz} seconds={(float)frame/hz:F3}");
}
var camera=new MinimapCamera(fieldHalf,centers,cameraConfig);
var cameraHero=new Vector2(0,-3);
var firstFocus=camera.ResolveFocus(cameraHero,true,null,null,1f/60f);
Check(firstFocus==cameraHero+new Vector2(0,cameraConfig.follow_forward)&&camera.Mode==CameraFocusMode.Follow,
    "Camera initializes at configured follow offset");
var walking=cameraHero+Vector2.UnitX;
var eased=camera.ResolveFocus(walking,true,null,null,1f/60f);
Check(eased.X>firstFocus.X&&eased.X<walking.X&&camera.Mode==CameraFocusMode.Follow,"Continuous follow interpolates without overshoot");
for(int k=0;k<120;k++)camera.ResolveFocus(walking,true,null,null,1f/60f);
Check(Vector2.Distance(camera.CurrentFocus!.Value,walking+new Vector2(0,cameraConfig.follow_forward))<.051f,
    "Follow converges at normal frame rate");
var teleport=new Vector2(15,15);
Check(camera.ResolveFocus(teleport,true,null,null,1f/60f)==teleport+new Vector2(0,cameraConfig.follow_forward),
    "Large confirmed teleport recentres immediately");
Check(!camera.Begin(21,new Vector2(float.NaN,.5f),0)&&camera.Focus==null,"Invalid camera pointer cannot corrupt position");
var mapTarget=new Vector2(-13,10);
Check(camera.Begin(21,camera.Project(mapTarget),0),"Map focus claims its pointer");
Check(!camera.BeginFreeLook(22,teleport),"Free look cannot steal held minimap pointer");
var mapFocus=camera.ResolveFocus(teleport,true,null,null,1f/60f);
Check(Vector2.Distance(mapFocus,mapTarget)<.001f&&camera.Mode==CameraFocusMode.MinimapFocus,"Minimap focus responds to tap");
camera.FollowOnMovement();
Check(camera.ResolveFocus(teleport+Vector2.UnitX,true,null,null,1f/60f)==mapFocus,
    "Moving joystick does not cancel held minimap focus");
camera.End(21,camera.Project(mapTarget),new Vector2(216),12,0,false);
Check(camera.ResolveFocus(teleport,true,null,null,1f/60f)==mapFocus,"Released map tap remains latched");
camera.FollowOnMovement();
var returning=camera.ResolveFocus(teleport,true,null,null,1f/60f);
Check(camera.Mode==CameraFocusMode.Return&&returning.X>mapFocus.X&&returning.X<teleport.X,
    "Normal movement resumes a smooth return");
for(int k=0;k<180;k++)camera.ResolveFocus(teleport,true,null,null,1f/60f);
Check(camera.Mode==CameraFocusMode.Follow,"Return settles to follow");
Check(camera.BeginFreeLook(31,teleport),"Free look claims independent pointer");
camera.MoveFreeLook(31,new Vector2(100,100));
Check(camera.ResolveFocus(teleport,true,null,null,1f/60f)==fieldHalf&&camera.Mode==CameraFocusMode.FreeLook,
    "Free look clamps to map boundary");
Check(!camera.Begin(32,new Vector2(.5f),0),"Minimap cannot steal free-look pointer");
camera.MoveFreeLook(31,new Vector2(float.NaN,0));
camera.FollowOnMovement();
Check(camera.ResolveFocus(teleport,true,null,null,1f/60f)==fieldHalf,"Held free look ignores movement and invalid delta");
camera.EndFreeLook(31);
camera.ResolveFocus(teleport,true,null,null,1f/60f);
Check(camera.Mode==CameraFocusMode.Return,"Free-look release returns smoothly");
for(int k=0;k<180;k++)camera.ResolveFocus(teleport,true,null,null,1f/60f);
var aimEnd=teleport+new Vector2(30,0);
for(int k=0;k<120;k++)camera.ResolveFocus(teleport,true,null,aimEnd,1f/60f);
Check(camera.Mode==CameraFocusMode.SkillAim&&MathF.Abs(camera.CurrentFocus!.Value.X-teleport.X-cameraConfig.aim_max_offset)<.051f,
    "Distant skill preview pans only configured maximum");
camera.ResolveFocus(teleport,true,null,null,1f/60f);
Check(camera.Mode==CameraFocusMode.Return,"Cancelling aim returns camera");
var allyFocus=new Vector2(-6,4);
for(int k=0;k<180;k++)camera.ResolveFocus(teleport,false,allyFocus,null,1f/60f);
Check(camera.Mode==CameraFocusMode.DeathSpectate&&Vector2.Distance(camera.CurrentFocus!.Value,
    allyFocus+new Vector2(0,cameraConfig.follow_forward))<.051f,
    "Death spectate follows supplied living ally");
var respawnCamera=new Vector2(-20,-20);
Check(camera.ResolveFocus(respawnCamera,true,null,null,1f/60f)==respawnCamera+new Vector2(0,cameraConfig.follow_forward) &&
    camera.Mode==CameraFocusMode.Follow,"Respawn returns to own hero");
bool invalidCamera=false;try{_=new MinimapCamera(fieldHalf,centers,new CameraConfig{follow_half_life_sec=0});}
catch(ArgumentOutOfRangeException){invalidCamera=true;}
Check(invalidCamera,"Reject invalid camera easing configuration");
var viewCamera=new MinimapCamera(fieldHalf,centers,cameraConfig);
var viewPoint=new Vector2(6,-4);
viewCamera.ResolveFocus(Vector2.Zero,true,viewPoint,null,1f/60f,CameraFocusMode.Spectator);
Check(viewCamera.Mode==CameraFocusMode.Spectator &&
    viewCamera.CurrentFocus==viewPoint+new Vector2(0,cameraConfig.follow_forward),
    "Actual spectator uses selected approved allied subject");
Check(viewCamera.Begin(97,new Vector2(.1f,.1f),0),"Spectator may move remote focus");
viewCamera.End(97,new Vector2(.1f,.1f),new Vector2(216),12,0,false);
var remoteView=viewCamera.ResolveFocus(Vector2.Zero,false,viewPoint,null,1f/60f,CameraFocusMode.Spectator);
Check(viewCamera.Mode==CameraFocusMode.MinimapFocus&&viewCamera.Focus.HasValue,
    "Death of original player never interrupts spectator's chosen remote view");
viewCamera.FollowHero();
var replayFocus=viewCamera.ResolveFocus(Vector2.Zero,true,viewPoint,null,1f/60f,CameraFocusMode.Replay);
Check(viewCamera.Mode==CameraFocusMode.Replay&&replayFocus!=remoteView,
    "Replay uses selected subject and independently returns from overview");

Check(camera.BeginFreeLook(57,respawnCamera),"Second free-look gesture accepted");
camera.MoveFreeLook(57,new Vector2(8,0));
camera.ResolveFocus(respawnCamera,true,null,null,1f/60f);
camera.FollowHero();
var canceledFocus=camera.ResolveFocus(respawnCamera,true,null,null,1f/60f);
camera.MoveFreeLook(57,new Vector2(20,0));
Check(camera.OwnsFree(57)&&!camera.FreeLookActive &&
    camera.ResolveFocus(respawnCamera,true,null,null,0f)==canceledFocus,
    "Explicit return consumes old pan pointer without applying new movement");
camera.EndFreeLook(57);
Check(!camera.OwnsFree(57),"Physical release clears canceled camera pointer");

Check(camera.ToggleExpanded()&&camera.Expanded,"Expanded map state toggles without changing focus");
var pingLocation=new Vector2(9,-7);
Check(camera.ArmSignal(TacticalSignalKind.Attack)&&camera.ArmedSignal==TacticalSignalKind.Attack,
    "Explicit tactical mode is armed");
Check(camera.Begin(43,camera.Project(pingLocation),190)&&
    !camera.ToggleExpanded()&&!camera.ArmSignal(TacticalSignalKind.Retreat),"Held tactical gesture owns pointer and layout");
camera.FollowOnMovement();
Check(camera.End(43,camera.Project(pingLocation),new Vector2(360),12,190,false)==-1,
    "Tactical tap cannot select a blessing even when deadline active");
var signal=camera.ConsumeSignal();
Check(signal.HasValue&&signal.Value.Kind==TacticalSignalKind.Attack&&Vector2.Distance(signal.Value.Point,pingLocation)<.001f&&
    camera.Focus==null&&camera.ArmedSignal==TacticalSignalKind.None&&camera.ConsumeSignal()==null,
    "Ping is a one-shot command at exact projected coordinate, not camera focus");
Check(camera.ArmSignal(TacticalSignalKind.Retreat)&&camera.Begin(44,new Vector2(.5f),0),"Retreat gesture begins");
camera.Move(44,new Vector2(.8f),new Vector2(360),12);
camera.End(44,new Vector2(.8f),new Vector2(360),12,0,false);
Check(camera.ConsumeSignal()==null,"Dragged tactical gesture cannot send a false tap");
Check(camera.ArmSignal(TacticalSignalKind.Attention)&&camera.Begin(45,new Vector2(.5f),0),"Attention gesture begins");
camera.End(45,new Vector2(.5f),new Vector2(360),12,0,true);
Check(camera.ConsumeSignal()==null&&camera.ToggleExpanded()&&!camera.Expanded,
    "Cancellation sends nothing and releases expanded map layout");


var remoteMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var remoteFight=new OfflineSkirmish(remoteMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(2f,10f,1f)),5f,0f,30f,120f);
remoteFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
Check(!remoteFight.RecentAlliedHeroCombat(0,0),"Idle allies do not flash as a fight");
remoteFight.ApplyLaneDamage(0,1f,1);
Check(!remoteFight.RecentAlliedHeroCombat(0,0),"Creep and tower damage are not PvP");
remoteMotion.DashHero(0,Vector2.UnitY,19f);
remoteMotion.DashHero(5,-Vector2.UnitY,19f);
Check(Vector2.Distance(remoteMotion.HeroAt(2).Position,remoteMotion.HeroAt(0).Position)>heroVision,
    "Remote battle is outside local hero vision");
remoteFight.Advance(Vector2.Zero,false);
Check(remoteFight.PlayerAt(0).Health<99f && remoteFight.PlayerAt(5).Health<100f &&
    remoteFight.RecentAlliedHeroCombat(0,0)&&remoteFight.RecentAlliedHeroCombat(1,5),
    "Actual remote allied hero fight activates both teams' own combat markers");
Check(remoteFight.CanSeeHero(0,5)&& !remoteFight.RecentAlliedHeroCombat(0,5),
    "Team vision reveals remote opponent but only own heroes get combat halo");
remoteMotion.DashHero(5,Vector2.UnitY,19f);
Check(!remoteFight.CanSeeHero(0,5),"Camera does not reveal enemy outside team vision");
var hiddenCameraPoint=remoteFight.PlayerAt(5).Hero.Position;
Check(camera.Begin(42,camera.Project(hiddenCameraPoint),0),"Can pan over a known map coordinate");
camera.ResolveFocus(remoteFight.PlayerAt(2).Hero.Position,true,null,null,1f/60f);
Check(!remoteFight.CanSeeHero(0,5)&&!remoteFight.CanSeePoint(0,hiddenCameraPoint),
    "Camera position is never a vision source");
camera.End(42,camera.Project(hiddenCameraPoint),new Vector2(216),12,0,true);
Check(remoteFight.TrySendTacticalSignal(2,TacticalSignalKind.Attention,hiddenCameraPoint)&&
    remoteFight.TacticalSignals(0).Count==1&&remoteFight.TacticalSignals(1).Count==0&&
    !remoteFight.CanSeeHero(0,5),"Signal to a map point is team-scoped and grants no vision");
Check(!remoteFight.TrySendTacticalSignal(2,TacticalSignalKind.Attack,Vector2.Zero)&&
    !remoteFight.TrySendTacticalSignal(0,TacticalSignalKind.None,Vector2.Zero)&&
    !remoteFight.TrySendTacticalSignal(0,TacticalSignalKind.Retreat,new Vector2(100,0))&&
    !remoteFight.TrySendTacticalSignal(0,TacticalSignalKind.Attention,new Vector2(float.NaN,0)),
    "Signal rate limit, kind and bounds validated");
Check(remoteFight.TrySendTacticalSignal(5,TacticalSignalKind.Retreat,Vector2.Zero)&&
    remoteFight.TacticalSignals(1).Count==1&&remoteFight.TacticalSignals(0).Count==1,
    "Each team receives only its own signal");


for(int k=0;k<2*MatchMotion.TickRate;k++)remoteFight.Advance(Vector2.Zero,false);
Check(!remoteFight.RecentAlliedHeroCombat(0,0),"Combat indicator expires without further PvP");
Check(remoteFight.TacticalSignals(0).Count==1,"Signal still live before configured expiry");
for(int k=0;k<MatchMotion.TickRate;k++)remoteFight.Advance(Vector2.Zero,false);
Check(remoteFight.TacticalSignals(0).Count==0&&remoteFight.TacticalSignals(1).Count==0,
    "Team signals expire at canonical match tick");
var endSignalMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var endSignalFight=new OfflineSkirmish(endSignalMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,.2f);
Check(endSignalFight.TrySendTacticalSignal(2,TacticalSignalKind.Attention,Vector2.Zero),"Signal accepted before match ends");
while(!endSignalFight.Ended)endSignalFight.Advance(Vector2.Zero,false);
Check(endSignalFight.TacticalSignals(0).Count==0&&!endSignalFight.TrySendTacticalSignal(2,TacticalSignalKind.Attack,Vector2.Zero),
    "Ending match clears signals and rejects later input");



var visionMotion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30, 30), .5f, 20f, 2f);
var visionFight = new OfflineSkirmish(visionMotion, 3,
    roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(7.5f, 10f, 1f)),
    5f, 0f, 30f, 120f);
visionFight.ConfigureBrush(new[] { new OfflineSkirmish.Brush(new Vector2(0, 0), new Vector2(2, 2)) },
    1.5f, heroVision, creepVision);
Check(visionFight.UsesTeamVision, "Three lane vision enabled");
Check(visionFight.CanSeeHero(0, 2) && !visionFight.CanSeeHero(1, 2), "Allied hero visible, distant open enemy hidden");
Check(!visionFight.CanSeePoint(0, new Vector2(0, 18)), "Far open point is not globally visible");
visionMotion.DashHero(2, Vector2.UnitY, 20f);
visionMotion.DashHero(7, -Vector2.UnitY, 20f);
Check(visionFight.CanSeeHero(0, 7) && visionFight.CanSeeHero(1, 2), "Shared brush reveals enemies");
visionMotion.DashHero(2, -Vector2.UnitY, 3f);
Check(!visionFight.CanSeeHero(0, 7) && visionFight.CanSeeHero(1, 2), "Enemy in brush concealed from outside; exposed hero visible");
visionMotion.DashHero(7, Vector2.UnitY, 4f);
Check(visionFight.CanSeeHero(0, 7), "Enemy emerges into nearby sight");
visionMotion.DashHero(7, Vector2.UnitY, 14f);
Check(!visionFight.CanSeeHero(0, 7), "Leaving team sight hides enemy immediately");
visionFight.ApplyLaneDamage(2, 1000f, 7);
Check(!visionFight.CanSeePoint(0, new Vector2(0, 0)), "Dead hero provides no sight");
Check(visionFight.HeroVisibility(1,2)==OfflineSkirmish.VisibilityState.Hidden &&
    !visionFight.CanSeeCorpse(1,2),"Unwitnessed death has no enemy coordinates");
Check(visionFight.CanSeeCorpse(0,2),"Allied death remains available to own team");
var sightRocks=map.GetProperty("obstacles").EnumerateArray().Select(ReadBody).ToArray();
var wallSightMotion=new MatchMotion(roster,staticBodies,fieldHalf,.5f,spawnZ,1.6f,spawnX);
foreach(var rock in sightRocks)
{
    var edge=Vector2.UnitX*(rock.Radius+.5f);
    Check(rock.BlocksVision && !rock.BlocksProjectile && !wallSightMotion.ClearSight(rock.Center-edge,rock.Center+edge),
        "Each jungle wall blocks sight independently from projectile travel");
}
var sightSamples=new Random(13853);
for(int test=0;test<2048;test++)
{
    Vector2 SampleSight()=>new Vector2((float)sightSamples.NextDouble()*2f-1f,(float)sightSamples.NextDouble()*2f-1f)*fieldHalf;
    var rayStart=SampleSight();var end=SampleSight();
    Check(wallSightMotion.ClearSight(rayStart,end)==MapMotion.ClearSight(rayStart,end,staticBodies),"Sight broad phase agrees with ray test");
}
var occludingRock=new MapMotion.Circle(Vector2.Zero,1.6f,new MapMotion.ObstacleRules{blocks_vision=true});
var wallMotion=new MatchMotion(roster,new[]{occludingRock},fieldHalf,.5f,20f,2f);
var wallFight=new OfflineSkirmish(wallMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(7.5f,10f,1f)),5f,0f,30f,120f);
wallFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
wallMotion.DashHero(2,Vector2.UnitY,17f);
wallMotion.DashHero(7,-Vector2.UnitY,17f);
Check(!wallFight.CanSeeHero(0,7) && !wallFight.CanSeeHero(1,2),"Two close heroes cannot see through a wall");
wallMotion.DashHero(2,Vector2.UnitX,5f);
Check(wallFight.CanSeeHero(0,7) && wallFight.CanSeeHero(1,2),"Sight returns immediately at an open angle");
var stateMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var stateFight=new OfflineSkirmish(stateMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f);
stateFight.ConfigureBrush(new[]{new OfflineSkirmish.Brush(Vector2.Zero,new Vector2(2,2))},1.5f,heroVision,creepVision);
stateMotion.DashHero(2,Vector2.UnitY,17f);
stateMotion.DashHero(7,-Vector2.UnitY,20f);
Check(stateFight.HeroVisibility(0,7)==OfflineSkirmish.VisibilityState.Concealed,"Separate bush concealment");
stateFight.GrantInvisibility(7,2f);
Check(stateFight.HeroVisibility(0,7)==OfflineSkirmish.VisibilityState.Invisible &&
    stateFight.HeroVisibility(1,7)==OfflineSkirmish.VisibilityState.Visible,"Invisible enemy, visible ally");
stateFight.RevealToTeam(1,7,10f);
Check(!stateFight.CanSeeHero(0,7),"Own team reveal cannot affect enemy visibility");
stateFight.RevealToTeam(0,7,1f);
Check(stateFight.HeroVisibility(0,7)==OfflineSkirmish.VisibilityState.Revealed,"Explicit opposing reveal overrides invisibility and brush");
stateMotion.DashHero(7,Vector2.UnitY,18f);
Check(stateFight.CanSeeHero(0,7),"Explicit reveal travels with target outside ordinary radius");
for(int k=0;k<29;k++)stateFight.Advance(Vector2.Zero,false);
Check(stateFight.CanSeeHero(0,7),"Reveal remains before exact expiry");
stateFight.Advance(Vector2.Zero,false);
Check(stateFight.HeroVisibility(0,7)==OfflineSkirmish.VisibilityState.Invisible,"Reveal expires independently of invisibility");
for(int k=0;k<30;k++)stateFight.Advance(Vector2.Zero,false);
Check(stateFight.HeroVisibility(0,7)==OfflineSkirmish.VisibilityState.Hidden,"Invisibility expiry restores normal hidden state");
stateMotion.DashHero(7,-Vector2.UnitY,22f);
Check(stateFight.CanSeeHero(0,7),"Open target becomes visible from friendly source");
stateFight.GrantInvisibility(7,30f);
stateFight.RevealToTeam(0,7,30f);
stateFight.ApplyLaneDamage(7,1000f,0);
Check(!stateFight.CanSeeHero(0,7)&&stateFight.CanSeeCorpse(0,7),"Witnessed corpse is presentable but not a live target");
Check(stateFight.PublicAliveCount(1)==MatchMotion.TeamSize-1,"Public life count reflects death without coordinates");
uint rebirth=stateFight.PlayerAt(7).RespawnAt;
while(stateFight.TickIndex<rebirth)stateFight.Advance(Vector2.Zero,false);
Check(stateFight.PlayerAt(7).Alive && stateFight.HeroVisibility(0,7)==OfflineSkirmish.VisibilityState.Hidden &&
    !stateFight.CanSeeCorpse(0,7),"Respawn clears prior reveal, invisibility and corpse witness");
Check(stateFight.PublicAliveCount(1)==MatchMotion.TeamSize,"Public life count restores on respawn");

var recallMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var recallFight=new OfflineSkirmish(recallMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f,
    recallData:new OfflineSkirmish.RecallData{enabled=true,channel_sec=.2f,cooldown_sec=1f,
      FountainZ=20f,FountainRadius=3f,regen_delay_sec=1f,regen_hp_fraction_per_sec=.01f});
recallFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
recallMotion.DashHero(2,Vector2.UnitY,18f);
recallMotion.DashHero(7,-Vector2.UnitY,18f);
Check(recallFight.CanSeeHero(1,2)&&recallFight.CanSeeHero(0,7),"Recall starts in mutual team visibility");
recallFight.Advance(Vector2.Zero,false,requestRecall:true);
uint recallEnd=recallFight.RecallStatus(2).End;
Check(recallEnd>recallFight.TickIndex,"Real recall channel accepted");
while(recallFight.TickIndex<recallEnd)recallFight.Advance(Vector2.Zero,false);
Check(Vector2.Distance(recallFight.PlayerAt(2).Hero.Position,new Vector2(0,-20))<.1f &&
      !recallFight.CanSeeHero(1,2)&&!recallFight.CanSeeHero(0,7),
      "Recall teleport immediately updates both teams without stale position");


// The reference's short mutual-vision bush transition is explicitly
// enabled only by the authored v4 map; all legacy fixtures keep instant concealment.
float transitionSeconds = map.GetProperty("brush_transition_sec").GetSingle();
var concealMotion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30,30), .5f, 20f, 2f);
var concealFight = new OfflineSkirmish(concealMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f);
concealFight.ConfigureBrush(new[] { new OfflineSkirmish.Brush(Vector2.Zero,new Vector2(2,2)) },
    1.5f,heroVision,creepVision,transitionSeconds);
concealMotion.DashHero(2,Vector2.UnitY,17f);
concealMotion.DashHero(7,-Vector2.UnitY,17f);
Check(concealFight.CanSeeHero(1,2)&&concealFight.CanSeeHero(0,7),"Both teams see the two exposed heroes");
concealFight.CaptureBrushTransitions();
concealMotion.DashHero(2,Vector2.UnitY,3f);
concealFight.ApplyBrushTransitions();
Check(concealFight.CanSeeHero(1,2)&&!concealFight.IsConcealedByBrush(2),"Previously mutually visible bush entry retains sight");
uint delay=SkillTiming.Ticks(transitionSeconds);
for(uint i=0;i<delay-1;i++) concealFight.Advance(Vector2.Zero,false);
Check(concealFight.CanSeeHero(1,2),"Entry grace has not expired early");
concealFight.Advance(Vector2.Zero,false);
Check(!concealFight.CanSeeHero(1,2)&&concealFight.IsConcealedByBrush(2),"Eye appears when grace expires");
concealFight.CaptureBrushTransitions();
concealMotion.DashHero(7,-Vector2.UnitY,3f);
concealFight.ApplyBrushTransitions();
Check(concealFight.CanSeeHero(1,2)&&!concealFight.IsConcealedByBrush(2),"Shared bush immediately reveals both");
concealFight.CaptureBrushTransitions();
concealMotion.DashHero(7,Vector2.UnitY,3f);
concealFight.ApplyBrushTransitions();
Check(concealFight.CanSeeHero(1,2),"Leaving a shared bush retains nearby enemy vision briefly");
for(uint i=0;i<delay;i++) concealFight.Advance(Vector2.Zero,false);
Check(!concealFight.CanSeeHero(1,2)&&concealFight.IsConcealedByBrush(2),"Exit grace expires");
concealMotion.DashHero(7,Vector2.UnitY,17f);
concealMotion.DashHero(2,-Vector2.UnitY,3f);
concealFight.CaptureBrushTransitions();
concealMotion.DashHero(2,Vector2.UnitY,3f);
concealFight.ApplyBrushTransitions();
Check(concealFight.IsConcealedByBrush(2),"Unseen bush entry is concealed immediately");
// An invisible entry cannot manufacture the previous mutual witness
// needed for the short concealment transition.
var invisibleMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var invisibleFight=new OfflineSkirmish(invisibleMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f);
invisibleFight.ConfigureBrush(new[]{new OfflineSkirmish.Brush(Vector2.Zero,new Vector2(2,2))},
    1.5f,heroVision,creepVision,transitionSeconds);
invisibleMotion.DashHero(2,Vector2.UnitY,17f);
invisibleMotion.DashHero(7,-Vector2.UnitY,17f);
invisibleFight.GrantInvisibility(2,1f/30f);
invisibleFight.CaptureBrushTransitions();
invisibleMotion.DashHero(2,Vector2.UnitY,3f);
invisibleFight.ApplyBrushTransitions();
invisibleFight.Advance(Vector2.Zero,false);
Check(invisibleFight.HeroVisibility(1,2)==OfflineSkirmish.VisibilityState.Concealed,
    "Invisible entry does not receive fictitious mutual-sight grace after invisibility expires");

// Distinct regions of the same authored group act as one brush.
var groupedMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var groupedFight=new OfflineSkirmish(groupedMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f);
groupedFight.ConfigureBrush(new[]{
    new OfflineSkirmish.Brush(new Vector2(0,-1),new Vector2(2,2),1),
    new OfflineSkirmish.Brush(new Vector2(0,2),new Vector2(2,2),1),
    new OfflineSkirmish.Brush(new Vector2(0,6),new Vector2(1,1),2)},1.5f,heroVision,creepVision,transitionSeconds);
groupedMotion.DashHero(2,Vector2.UnitY,18f);
groupedMotion.DashHero(7,-Vector2.UnitY,17f);
Check(groupedFight.CanSeeHero(0,7)&&groupedFight.CanSeeHero(1,2),"Linked brush regions share lawful sight");
groupedFight.CaptureBrushTransitions();groupedMotion.DashHero(7,-Vector2.UnitY,3f);groupedFight.ApplyBrushTransitions();
Check(groupedFight.CanSeeHero(0,7),"Crossing connected brush seam preserves visibility");
groupedMotion.DashHero(7,Vector2.UnitY,6f);
Check(!groupedFight.CanSeeHero(0,7),"Distinct brush groups do not share concealment");
bool invalidBrush=false;try{_=new OfflineSkirmish.Brush(new Vector2(float.NaN,0),Vector2.One);}catch(ArgumentOutOfRangeException){invalidBrush=true;}
Check(invalidBrush,"Reject corrupt brush geometry");
var towerRules = new LaneCombat.DefenseData { hp_max = 100, attack_range = 5, attack_cooldown = 1 };
var independentTower=new LaneCombat.DefenseData { hp_max=100,attack_range=2f,vision_range=7f,
    attack_cooldown=1,hero_damage_mult_without_creeps=1,creep_damage_mult=1 };
var separateBase=new LaneCombat.DefenseData { hp_max=100,attack_range=2f,vision_range=6f,attack_cooldown=1 };
var sightBuildings=new[]{new LaneObjectives.Building(0,Vector2.Zero,100,false,false),
    new LaneObjectives.Building(1,new Vector2(15,0),100,true,false)};
var independentLanes=new LaneCombat(sightBuildings,new[]{1f,1f},new LaneCombat.CreepData(),
    independentTower,separateBase,20f);
Check(independentLanes.StructureReveals(0,new Vector2(5,0),0,stateMotion) &&
    !independentLanes.StructureReveals(1,new Vector2(5,0),0,stateMotion),"Independent tower vision beyond attack range");
Check(independentLanes.StructureReveals(1,new Vector2(20,0),0,stateMotion),"Base has its own configured vision");
var thicketMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,20f,2f);
var thicketFight=new OfflineSkirmish(thicketMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f,lanes:independentLanes);
thicketFight.ConfigureBrush(new[]{new OfflineSkirmish.Brush(new Vector2(0,4),Vector2.One)},1.5f,heroVision,creepVision);
thicketMotion.DashHero(7,-Vector2.UnitY,16f);
Check(independentLanes.StructureReveals(0,new Vector2(0,4),0,thicketMotion) &&
    thicketFight.IsConcealedByBrush(7) && !thicketFight.CanSeePoint(0,new Vector2(0,4)),"Tower cannot expose a brush");
Check(!independentLanes.TryVisiblePush(thicketFight,0,sightBuildings[0],out _),
    "Defenders cannot infer enemies hidden inside tower vision");
thicketMotion.DashHero(7,Vector2.UnitY,1.5f);
Check(!thicketFight.InBrush(7) && thicketFight.CanSeeHero(0,7),"Uncovered hero immediately enters friendly tower sight");
thicketMotion.DashHero(7,-Vector2.UnitY,1.5f);
thicketFight.RevealToTeam(0,7,1f);
Check(thicketFight.InBrush(7) && !thicketFight.IsConcealedByBrush(7) && thicketFight.CanSeeHero(0,7),
    "Skill detection can reveal a hidden enemy without revealing the entire brush");
Check(independentLanes.TryVisiblePush(thicketFight,0,sightBuildings[0],out var intercept16) &&
    intercept16==thicketMotion.HeroAt(7).Position &&
    !independentLanes.TryVisiblePush(thicketFight,1,sightBuildings[0],out _),
    "Explicit reveal makes a push visible only to the defending side");
Check(independentLanes.Objectives.Hit(0,1,1000,true,true,0)>0 &&
    !independentLanes.StructureReveals(0,new Vector2(5,0),0,stateMotion),"Destroyed tower stops providing vision");
var waveRules = new LaneCombat.CreepData { enabled = true, per_wave = 1, first_wave_sec = 1,
    wave_interval_sec = 30, wave_gap_x = .9f, spawn_offset = 1.8f, lane_spawn_frac = .5f,
    hp_max = 100, move_speed = 0, body_radius = .45f, attack_range = .9f,
    attack_cooldown = 1, aggro_range = 1, late_max_mult = 1 };
var hiddenTowerLanes=new LaneCombat(new[]{new LaneObjectives.Building(1,Vector2.Zero,100f,false,false)},
    new[]{1f},new LaneCombat.CreepData(),independentTower,separateBase,20f);
var hiddenTowerMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var hiddenTowerFight=new OfflineSkirmish(hiddenTowerMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,120f,lanes:hiddenTowerLanes);
hiddenTowerFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
Check(hiddenTowerLanes.Objectives.Hit(0,0,95f,true,true,0)>0 &&
    !hiddenTowerFight.CanSeePoint(0,Vector2.Zero,1f),"Fixture unseen low HP tower");
Check(!Rubezh.Preview.TeamView.StructureDetails(hiddenTowerFight,hiddenTowerLanes,0),
    "An unseen public building has no temporary protection hints");
var towerApproach=new Vector2(0,-5);
Check(MathF.Abs(hiddenTowerLanes.PublicStructureHealthFraction(0)-.05f)<.0001f &&
      hiddenTowerLanes.BotRespectTowers(0,towerApproach,Vector2.UnitY,5f,.15f)==Vector2.UnitY &&
      !hiddenTowerLanes.BotUnderUncoveredTower(0,towerApproach,5f,.15f),
      "Public low-health structure meter equals the bot's available information");
hiddenTowerMotion.DashHero(2,Vector2.UnitY,15f);
Check(Rubezh.Preview.TeamView.StructureDetails(hiddenTowerFight,hiddenTowerLanes,0),
    "A scout returning to the building restores protection hints");
Check(hiddenTowerFight.CanSeePoint(0,Vector2.Zero,1f) &&
      MathF.Abs(hiddenTowerLanes.PublicStructureHealthFraction(0)-.05f)<.0001f,
      "Structure meter is public and independent of camera or hero vision");
Check(hiddenTowerLanes.Objectives.Hit(0,0,100f,true,true,0)>0 &&
      hiddenTowerLanes.PublicStructureHealthFraction(0)==0f,"Destroyed structure has zero public health");
var watchLanes = new LaneCombat(buildings, Enumerable.Repeat(1f, buildings.Count).ToArray(),
    waveRules, towerRules, towerRules, core, routes);
// On the v4 map a destroyed tower is no longer an invisible wall.
// Exercise actual movement including the same solver used by dashes and waves.
var collisionMotion=new MatchMotion(roster,transitBodies,fieldHalf,.5f,spawnZ,1.6f,spawnX);
var gatedTower=new LaneCombat.DefenseData { gates=true,hp_max=100,attack_range=5,attack_cooldown=1,hero_damage_mult_without_creeps=1,creep_damage_mult=1 };
var collisionLanes=new LaneCombat(buildings,
    map.GetProperty("towers").EnumerateArray().Select(t=>t.GetProperty("radius").GetSingle())
    .Concat(new[]{map.GetProperty("core_radius").GetSingle(),map.GetProperty("core_radius").GetSingle()}).ToArray(),
    waveRules,gatedTower,towerRules,core,routes);
_ = new OfflineSkirmish(collisionMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(7.5f,10f,1f)),
    5f,0f,30f,120f,lanes:collisionLanes);
var authoredCreepPath=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0]))!,
    "../../../../data/balance/creep.json"));
var bd=Path.GetDirectoryName(authoredCreepPath)!;
T Rules<T>(string file)=>JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(bd,file+".json")),jsonOptions)!;
var granitStats=Rules<JsonElement>("hero_granit");
var mglaRadius=Rules<JsonElement>("hero_mgla").GetProperty("body_radius").GetSingle();
var rocks=map.GetProperty("obstacles").EnumerateArray().Select(ReadBody).ToArray();
JadeForestRoute.CheckPath(Check,map,routes,transitBodies,collisionMotion,granitStats);
JadeRouteEncounters.Run(Check,map,transitBodies,routes,buildings,granitStats,Rules<LaneCombat.DefenseData>("tower"));
bool MidT2(LaneObjectives.Building b) => !b.IsCore && b.Route==ArenaRoles.Route(ArenaRole.Mid) && b.Tier==1;
var middleTowers=buildings.Where(MidT2).ToArray();
Check(middleTowers.Length==2 && middleTowers[0].Team!=middleTowers[1].Team &&
    Vector2.Distance(middleTowers[0].Position,new Vector2(-middleTowers[1].Position.Y,-middleTowers[1].Position.X))<.001f,
    "Each team has a mirrored Mid T2 tower");
var liveTower=buildings[9].Position;
var nextTower=buildings[10].Position;
Check(Vector2.Distance(collisionMotion.MoveOtherBody(liveTower,Vector2.Zero,.75f),liveTower)>1f,
    "Standing tower occupies actual collision space");
Check(collisionLanes.Objectives.Hit(10,0,100f,false,true,0)==0 &&
    Vector2.Distance(collisionMotion.MoveOtherBody(nextTower,Vector2.Zero,.75f),nextTower)>1f,
    "Protected tower remains solid");
Check(collisionLanes.Objectives.Hit(9,0,10000f,false,true,0)>0 &&
    collisionLanes.Objectives.BuildingAt(9).Health==0f,"Outer tower destroyed");
Check(Vector2.Distance(collisionMotion.MoveOtherBody(liveTower,Vector2.Zero,.75f),liveTower)<.001f,
    "Destroyed tower immediately frees movement");
Check(Vector2.Distance(collisionMotion.MoveOtherBody(nextTower,Vector2.Zero,.75f),nextTower)>1f,
    "Neighbouring tower remains solid");
for(int i=0;i<18;i++)
{
    if(i==9)continue;
    var tower=collisionLanes.Objectives.BuildingAt(i);
    Check(Vector2.Distance(collisionMotion.MoveOtherBody(tower.Position,Vector2.Zero,.75f),tower.Position)>1f,
        "Every other live tower remains solid");
    void CheckMidGap(bool destroyed)
    {
        if(MidT2(tower))
            JadeForestRoute.CheckGap(Check,collisionMotion,ReadBody(map.GetProperty("towers")[i]),
                rocks,mglaRadius,granitStats.GetProperty("body_radius").GetSingle(),destroyed);
    }
    CheckMidGap(false);
    Check(collisionLanes.Objectives.Hit(i,1-tower.Team,10000f,false,true,0)>0,
        "Ordered tower can be destroyed on either side");
    CheckMidGap(true);
    Check(Vector2.Distance(collisionMotion.MoveOtherBody(tower.Position,Vector2.Zero,.75f),tower.Position)<.001f,
        "Every destroyed tower frees its exact footprint");
}
for(int i=18;i<20;i++)
{
    var basePosition=buildings[i].Position;
    Check(Vector2.Distance(collisionMotion.MoveOtherBody(basePosition,Vector2.Zero,.75f),basePosition)>1f,
        "Living core remains solid after all towers fall");
}
foreach(var terrain in map.GetProperty("obstacles").EnumerateArray())
{
    var at=Pos(terrain.GetProperty("pos"));
    Check(Vector2.Distance(collisionMotion.MoveOtherBody(at,Vector2.Zero,.75f),at)>1f,
        "Permanent terrain collision remains intact");
}

var watchMotion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30, 30), .5f, 26f, 2f);
var watchFight = new OfflineSkirmish(watchMotion, 3,
    roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(7.5f, 10f, 1f)),
    5f, 0f, 30f, 120f, lanes: watchLanes);
watchFight.ConfigureBrush(new[]{new OfflineSkirmish.Brush(new Vector2(2,0),Vector2.One)}, 1.5f, heroVision, creepVision);
Check(watchFight.CanSeePoint(0, buildings[0].Position) && !watchFight.CanSeePoint(1, buildings[0].Position),
    "Living friendly tower grants team-scoped sight");
for (int tick = 0; tick < MatchMotion.TickRate; tick++) watchFight.Advance(Vector2.Zero, false);
var scoutCreep = watchLanes.Creeps.First(c => c.Team == 0);
scoutCreep.Position = new Vector2(0, 0);
Check(watchFight.CanSeePoint(0, Vector2.Zero) && !watchFight.CanSeePoint(1, Vector2.Zero),
    "Living allied creep grants sight in otherwise dark area");
scoutCreep.Position=new Vector2(2,0);
Check(!watchFight.CanSeePoint(0,scoutCreep.Position) && watchFight.CanSeePoint(0,Vector2.Zero),
    "A wave crossing brush cannot act as a hero scout");
scoutCreep.Health = 0;
Check(!watchFight.CanSeePoint(0, Vector2.Zero), "Dead creep stops granting sight");
var testKit = new OfflineSkirmish.KitSpec { id = "test", skills = new[] {
    new OfflineSkirmish.KitSkill { kind = "projectile", range = 12, speed = 16, radius = .6f, damage = 10, cooldown = 4, spawn_offset = .8f },
    new OfflineSkirmish.KitSkill { kind = "target", range = 9, damage = 10, cooldown = 7 },
    new OfflineSkirmish.KitSkill { kind = "aoe", windup_sec = .5f, range = 10, radius = 3, damage = 10, cooldown = 10.5f, dot_sec = 2, place_frac = .6f }
}};
var effectsMotion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30, 30), .5f, 20f, 2f);
var effectsFight = new OfflineSkirmish(effectsMotion, 3,
    roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(7.5f, 10f, 1f)),
    5f, 0f, 30f, 120f, kits: new Dictionary<int, OfflineSkirmish.KitSpec> { [3] = testKit });
effectsFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(), 1.5f, heroVision, creepVision);
effectsFight.Advance(Vector2.Zero, false, castBolt: true, boltAim: Vector2.UnitY);
Check(effectsFight.KitProjectileCount == 1 && effectsFight.KitProjectileVisible(0, 0) &&
    !effectsFight.KitProjectileVisible(0, 1), "Unseen enemy projectile does not disclose its launch");
effectsFight.Advance(Vector2.Zero, false, extraSkill: 3, extraAim: Vector2.UnitY);
Check(effectsFight.KitFieldCount == 1 && effectsFight.KitFieldVisible(0, 0) &&
    !effectsFight.KitFieldVisible(0, 1), "Unseen enemy field does not disclose its cast");
effectsMotion.DashHero(7, -Vector2.UnitY, 35f);
Check(effectsFight.KitProjectileVisible(0, 1) && effectsFight.KitFieldVisible(0, 1), "Effects become visible upon reaching team sight");
var heroClasses = new[] { "mage", "tank", "fighter", "marksman", "assassin", "support", "mage", "fighter", "tank" };
var candidates = Enumerable.Range(0, heroClasses.Length).ToArray();
for (int preferred = 0; preferred < heroClasses.Length; preferred++)
{
    var draft = ArenaRoles.Draft(heroClasses, candidates, preferred, 2);
    Check(draft[2] == preferred, "Human keeps selected hero");
    Check(draft.Distinct().Count() == 5 && draft.Select(i => ArenaRoles.ForClass(heroClasses[i])).Distinct().Count() == 5,
        "Every team has exactly one of each map role");
}
var redDraft = ArenaRoles.Draft(heroClasses, candidates.Reverse().ToArray());
Check(redDraft.Select(i => ArenaRoles.ForClass(heroClasses[i])).Distinct().Count() == 5, "Opposing team also has all five roles");
Check(ArenaRoles.Route(ArenaRole.Exp) == 0 && ArenaRoles.Route(ArenaRole.Mid) == 1 && ArenaRoles.Route(ArenaRole.Gold) == 2,
    "EXP and Gold stay on separate routes with distinct Mid");
bool missingRoleRejected = false;
try { ArenaRoles.Draft(heroClasses, new[] { 0, 1, 2, 3 }); }
catch (ArgumentException) { missingRoleRejected = true; }
Check(missingRoleRejected, "Incomplete roster fails instead of assigning duplicate roles");
var campRules = JsonSerializer.Deserialize<NeutralObjectives.CampData>(map.GetProperty("side_camps").GetRawText(),
    new JsonSerializerOptions { IncludeFields = true })!;
var riverRules = new NeutralObjectives.RiverData {
    first_sec = 100, interval_sec = 100, last_sec = 200, body_radius = .5f,
    hp = 100, attack_range = 5, damage = 1, cooldown_sec = 1, contest_min_team = 1
};
// Exercise the real chase path, not only the pure solver. Home/spirit
// placement validation rejects invalid authored geometry before the match.
var seamLanes=new LaneCombat(buildings,Enumerable.Repeat(1f,buildings.Count).ToArray(),
    waveRules,towerRules,towerRules,core,routes);
var neutralSeamMotion=new MatchMotion(roster,syntheticLeashBodies,fieldHalf,.5f,5f,1.6f);
var neutralSeam=new NeutralObjectives(riverRules,new[]{new Vector2(-10,-2),new Vector2(-10,2)},campRules,
    new[]{new NeutralObjectives.CampSite(seamCenter,new[]{seamCenter},false,true)},1,15);
var neutralSeamFight=new OfflineSkirmish(neutralSeamMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5f,0f,30f,120f,lanes:seamLanes,neutrals:neutralSeam);
var seamAim=leashTarget-neutralSeamMotion.HeroAt(2).Position;
neutralSeamMotion.DashHero(2,Vector2.Normalize(seamAim),seamAim.Length());
Check(Vector2.Distance(neutralSeamMotion.HeroAt(2).Position,leashTarget)<.001f,"Runtime chase fixture target reached");
var seamMonster=neutralSeam.Monsters[0];
seamMonster.Position=leashStart;
Check(neutralSeam.TryAttackObjective(neutralSeamFight,neutralSeamFight.PlayerAt(2).Hero,seamMonster,10f,1f),
    "Actual camp attack starts pursuit");
neutralSeam.Fight(neutralSeamFight);
Check(MapMotion.Legal(seamMonster.Position,monsterRadius,syntheticLeashBodies,monsterBound)&&
    seamMonster.Position.LengthSquared()<=leashRadius*leashRadius,"Actual neutral chase preserves both constraints");
neutralSeamMotion.ResetHero(2);
seamMonster.Phase=NeutralObjectives.CampPhase.Return;
seamMonster.ReturnAt=neutralSeamFight.TickIndex;
for(int k=0;k<(int)(campRules.return_max_sec*MatchMotion.TickRate)+1;k++)
{
    neutralSeamFight.Advance(Vector2.Zero,false);
    if(!neutralSeamMotion.IsBodyLegal(seamMonster.Position,seamMonster.Radius))
        throw new InvalidOperationException("Neutral return overlaps solid");
    if(seamMonster.Phase==NeutralObjectives.CampPhase.Guard)break;
}
Check(seamMonster.Position==seamMonster.Home&&seamMonster.Health==seamMonster.MaxHealth,"Neutral resets to validated home");
Check(neutralSeam.TryAttackObjective(neutralSeamFight,neutralSeamFight.PlayerAt(2).Hero,seamMonster,10f,10000f),
    "Actual constrained-map neutral can be defeated");
uint seamRespawn=seamMonster.RespawnAt;
while(neutralSeamFight.TickIndex<seamRespawn-1)neutralSeamFight.Advance(Vector2.Zero,false);
Check(!seamMonster.Alive,"Constrained neutral cannot respawn early");
neutralSeamFight.Advance(Vector2.Zero,false);
Check(seamMonster.Alive&&seamMonster.Position==seamMonster.Home&&
    neutralSeamMotion.IsBodyLegal(seamMonster.Position,seamMonster.Radius),"Respawn on exact validated home");
bool badHome=false,badSpirit=false,badLeashHome=false;
try
{
    var invalidCamp=new NeutralObjectives(riverRules,new[]{new Vector2(-10,-2),new Vector2(-10,2)},campRules,
        new[]{new NeutralObjectives.CampSite(seamCenter,new[]{syntheticLeashBodies[0].Center},false,true)},1,15);
    invalidCamp.ConfigureMotion(neutralSeamMotion,true);
}
catch(ArgumentException){badHome=true;}
try
{
    var invalidSpirit=new NeutralObjectives(riverRules,new[]{syntheticLeashBodies[0].Center,new Vector2(-10,2)},campRules,
        new[]{new NeutralObjectives.CampSite(seamCenter,new[]{seamCenter},false,true)},1,15);
    invalidSpirit.ConfigureMotion(neutralSeamMotion,true);
}
catch(ArgumentException){badSpirit=true;}
try
{
    var invalidLeashHome=new NeutralObjectives(riverRules,new[]{new Vector2(-10,-2),new Vector2(-10,2)},campRules,
        new[]{new NeutralObjectives.CampSite(seamCenter,new[]{new Vector2(-6,0)},false,true)},1,15);
    invalidLeashHome.ConfigureMotion(neutralSeamMotion,true);
}
catch(ArgumentException){badLeashHome=true;}
Check(badHome&&badSpirit&&badLeashHome,"Blocked or out-of-leash authored neutral spawn rejected");

var neutralFixture = new NeutralObjectives(riverRules, new[] { new Vector2(-10, -2), new Vector2(-10, 2) },
    campRules, new[] { new NeutralObjectives.CampSite(new Vector2(0, -20), new[] { new Vector2(0, -20) }, false, true) },
    1, 15);
var campMotion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30, 30), .5f, 20f, 2f);
var campFight = new OfflineSkirmish(campMotion, 3,
    roster.ToDictionary(h => h.Id, h => new OfflineSkirmish.BasicAttack(7.5f, 10f, 1f)),
    5f, 0f, 30f, 120f, neutrals: neutralFixture);
// A distant camp may be scouted, but its hidden lifetime/position
// must not influence the tactical target returned to either side.
var hiddenCamp = neutralFixture.Monsters[0];
campFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
Check(campFight.TryKnownCamp(1,hiddenCamp,out var scoutHome,out var campTarget) &&
    scoutHome==hiddenCamp.Home && campTarget==null,"Unseen live camp exposes only its home");
Check(!neutralFixture.TryAttackObjective(campFight,campFight.PlayerAt(7).Hero,hiddenCamp,100f,1f),
    "Targeted objective attack cannot disclose a hidden camp");
Check(!neutralFixture.TryAutoAttack(campFight,campFight.PlayerAt(7).Hero,100f,1f),
    "Autoattack cannot select a hidden camp");
hiddenCamp.Health=0;
Check(campFight.TryKnownCamp(1,hiddenCamp,out var deadHome,out var deadTarget) &&
    deadHome==scoutHome && deadTarget==null,"Unseen dead camp gives identical scouting intent");
Check(!campFight.TryKnownCamp(0,hiddenCamp,out _,out _),"Observed empty camp is not selected");
hiddenCamp.Health=hiddenCamp.MaxHealth;
Check(campFight.TryKnownCamp(0,hiddenCamp,out var observedHome,out var observedTarget) &&
    observedHome==hiddenCamp.Position && observedTarget==hiddenCamp,"Visible live camp can be selected");
// Near enough for a shot, but concealed by a bush: tap aiming must
// not reveal either neutral or minion positions. Directed shots may hit.
var hiddenAt=new Vector2(0,-17);
var hiddenBrush=new[]{new OfflineSkirmish.Brush(hiddenAt,new Vector2(1f,1f))};
var isolatedNeutral=new NeutralObjectives(riverRules,new[]{new Vector2(-10,-2),new Vector2(-10,2)},
    campRules,new[]{new NeutralObjectives.CampSite(hiddenAt,new[]{hiddenAt},false,true)},1,15);
var aimMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var aimFight=new OfflineSkirmish(aimMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(7.5f,10f,1f)),
    5f,0f,30f,120f,kits:new Dictionary<int,OfflineSkirmish.KitSpec>{{3,testKit}},neutrals:isolatedNeutral);
aimFight.ConfigureBrush(hiddenBrush,1.5f,heroVision,creepVision);
Check(!aimFight.CanSeePoint(0,hiddenAt,.48f)&&!aimFight.TryTapAim(1,out _),
    "Tap projectile cannot disclose a nearby concealed neutral");
aimMotion.DashHero(2,Vector2.UnitY,2.7f);
Check(aimFight.CanSeePoint(0,hiddenAt,.48f)&&aimFight.TryTapAim(1,out var neutralAim)&&neutralAim.LengthSquared()>0f,
    "Same brush scout permits legitimate neutral tap aim");
var labelNeutral=new NeutralObjectives(riverRules,new[]{new Vector2(-10,-2),new Vector2(-10,2)},campRules,
    new[]{new NeutralObjectives.CampSite(hiddenAt,new[]{hiddenAt},false,true),
      new NeutralObjectives.CampSite(new Vector2(4,-18),new[]{new Vector2(4,-18)},false,true)},1,15);
var labelMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30,30),.5f,20f,2f);
var labelFight=new OfflineSkirmish(labelMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5f,0f,30f,120f,neutrals:labelNeutral);
labelFight.ConfigureBrush(hiddenBrush,1.5f,heroVision,creepVision);
var labelOrigin=labelFight.PlayerAt(2).Hero.Position;
Check(labelNeutral.ClosestActiveCamp(labelOrigin,9f)==0 &&
      labelNeutral.ClosestActiveCamp(labelOrigin,9f,labelFight,0)==1,
      "Hidden closer camp cannot suppress caption for a visible farther camp");
labelMotion.DashHero(2,Vector2.UnitY,2.7f);
Check(labelNeutral.ClosestActiveCamp(labelFight.PlayerAt(2).Hero.Position,9f,labelFight,0)==0,
      "Caption switches only when closer camp is actually observed");


var aimWave=new LaneCombat.CreepData{enabled=true,per_wave=2,lanes=new[]{0f},first_wave_sec=1,
    wave_interval_sec=30,wave_gap_x=.9f,spawn_offset=1.8f,lane_spawn_frac=.5f,hp_max=100,
    move_speed=0,body_radius=.45f,attack_range=.9f,attack_cooldown=1,aggro_range=1,late_max_mult=1};
var aimLanes=new LaneCombat(new[]{new LaneObjectives.Building(0,new(0,-30),100f,true,false),
    new LaneObjectives.Building(1,new(0,30),100f,true,false)},new[]{1f,1f},aimWave,towerRules,towerRules,30f);
var waveAimMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(32,32),.5f,20f,2f);
var waveAimFight=new OfflineSkirmish(waveAimMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(7.5f,10f,1f)),
    5f,0f,30f,120f,lanes:aimLanes,kits:new Dictionary<int,OfflineSkirmish.KitSpec>{{3,testKit}});
waveAimFight.ConfigureBrush(hiddenBrush,1.5f,heroVision,creepVision);
for(int t=0;t<MatchMotion.TickRate;t++)waveAimFight.Advance(Vector2.Zero,false);
var hiddenCreep=aimLanes.Creeps.First(c=>c.Team==1);
hiddenCreep.Position=hiddenAt;
Check(!waveAimFight.CanSeePoint(0,hiddenAt,.45f)&&!waveAimFight.TryTapAim(1,out _),
    "Tap projectile cannot disclose a nearby concealed minion");
waveAimMotion.DashHero(2,Vector2.UnitY,2.7f);
Check(waveAimFight.CanSeePoint(0,hiddenAt,.45f)&&waveAimFight.TryTapAim(1,out var creepAim)&&creepAim.LengthSquared()>0f,
    "Same brush scout permits legitimate minion tap aim");
waveAimFight.EnableSkillVisuals(0);
waveAimMotion.DashHero(2,-Vector2.UnitY,2.7f);
Check(!waveAimFight.CanSeePoint(0,hiddenAt,.45f),"Scout leaves concealment before lethal hit");
aimLanes.DamageCreep(hiddenCreep,1000f);
Check(!aimLanes.TryCreepDeathCue(hiddenCreep.Id,out _),"Hidden minion death emits no presentation coordinates");
var seenCreep=aimLanes.Creeps.First(c=>c.Team==1&&c.Health>0f);
seenCreep.Position=hiddenAt;
waveAimMotion.DashHero(2,Vector2.UnitY,2.7f);
aimLanes.DamageCreep(seenCreep,1000f);
Check(aimLanes.TryCreepDeathCue(seenCreep.Id,out var corpsePoint)&&corpsePoint==hiddenAt,
    "Witnessed minion death publishes only lawful point");
waveAimMotion.DashHero(2,-Vector2.UnitY,2.7f);
Check(!aimLanes.TryCreepDeathCue(seenCreep.Id,out _),"Previously witnessed minion death disappears with lost vision");


// A Guardian statue occupies the court before first spawn, but neither
// an invisible collider nor a duplicate can survive its defeat/respawn.
var guardianLayout=map.GetProperty("strazh");
var guardianRadius=guardianLayout.GetProperty("radius").GetSingle();
var guardianCircle=new MapMotion.Circle(Vector2.Zero,guardianRadius,ReadRules(guardianLayout));
var retiredTower=new MapMotion.Circle(new Vector2(8,0),1f,new MapMotion.ObstacleRules{blocks_movement=true,is_destructible=true});
var lifecycleMotion=new MatchMotion(roster,new[]{retiredTower,guardianCircle},fieldHalf,.5f,5f,1.6f);
var lifecycleBoss=new GuardianEncounter(new GuardianEncounter.Data{hp_max=100,attack_range=7,attack_damage=1,
    attack_cooldown=1,attack_windup_sec=1,attack_impact_sec=.2f,attack_half_angle_deg=45,leash_sec=2,
    spawn_sec=.5f,respawn_sec=2,blessing_waves=1,blessing_pick_sec=1},Vector2.Zero,guardianRadius,5f);
var lifecycleLanes=new LaneCombat(buildings,Enumerable.Repeat(1f,buildings.Count).ToArray(),
    waveRules,towerRules,towerRules,core,routes);
var lifecycleNeutrals=new NeutralObjectives(riverRules,new[]{new Vector2(-10,-2),new Vector2(-10,2)},campRules,
    new[]{new NeutralObjectives.CampSite(new Vector2(0,-20),new[]{new Vector2(0,-20)},false,true)},1,15);
var lifecycleFight=new OfflineSkirmish(lifecycleMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5f,0f,30f,120f,lanes:lifecycleLanes,guardian:lifecycleBoss,neutrals:lifecycleNeutrals);
Check(!lifecycleBoss.Alive && lifecycleBoss.BodyPresent &&
    lifecycleMotion.MoveOtherBody(Vector2.Zero,Vector2.Zero,.5f).Length()>guardianRadius,
    "Pre-spawn statue and obstacle agree");
while(lifecycleFight.TickIndex<lifecycleBoss.NextSpawn)lifecycleFight.Advance(Vector2.Zero,false);
Check(lifecycleBoss.Alive && lifecycleBoss.BodyPresent,"First Guardian appearance retains its body");
Check(lifecycleBoss.ReceiveHit(lifecycleFight,lifecycleFight.PlayerAt(2).Hero,lifecycleBoss.MaxHealth),
    "First legitimate hit kills Guardian");
Check(!lifecycleBoss.BodyPresent && lifecycleMotion.MoveOtherBody(Vector2.Zero,Vector2.Zero,.5f)==Vector2.Zero,
    "Guardian death immediately opens the court");
lifecycleMotion.RemoveObstacle(retiredTower.Center,retiredTower.Radius);
lifecycleMotion.DashHero(2,Vector2.UnitY,5f);
lifecycleMotion.DashHero(7,-Vector2.UnitY,5f);
Check(lifecycleMotion.HeroAt(2).Position.Length()<.001f&&lifecycleMotion.HeroAt(7).Position.Length()<.001f,
    "Both teams traverse former boss body before respawn");
uint due=lifecycleBoss.NextSpawn;
while(lifecycleFight.TickIndex<due-1)lifecycleFight.Advance(Vector2.Zero,false);
var displacedCreep=lifecycleLanes.Creeps.First(c=>c.Health>0);
displacedCreep.Position=Vector2.Zero;
var displacedMonster=lifecycleNeutrals.Monsters[0];
displacedMonster.Position=Vector2.Zero;
lifecycleFight.Advance(Vector2.Zero,false);
Check(lifecycleBoss.Alive && lifecycleBoss.BodyPresent && lifecycleFight.TickIndex==due,
    "Guardian collision returns on scheduled respawn tick");
foreach(int i in new[]{2,7})
    Check(MapMotion.Legal(lifecycleMotion.HeroAt(i).Position,.5f,new[]{guardianCircle},fieldHalf-new Vector2(.5f)),
        "Respawn expels overlapping hero legally");
Check(!MatchMotion.OverlapsBody(displacedCreep.Position,lifecycleLanes.KitCreepRadius,Vector2.Zero,guardianRadius-.001f),
    "Respawn expels overlapping creep");
Check(!MatchMotion.OverlapsBody(displacedMonster.Position,displacedMonster.Radius,Vector2.Zero,guardianRadius-.001f),
    "Respawn expels overlapping monster");
Check(!lifecycleMotion.SetObstacleActive(Vector2.Zero,guardianRadius,true) &&
    lifecycleMotion.MoveOtherBody(retiredTower.Center,Vector2.Zero,.5f)==retiredTower.Center,
    "Restoration is idempotent and never revives a destroyed tower");
Check(lifecycleBoss.ReceiveHit(lifecycleFight,lifecycleFight.PlayerAt(7).Hero,lifecycleBoss.MaxHealth) &&
    !lifecycleBoss.BodyPresent && lifecycleMotion.MoveOtherBody(Vector2.Zero,Vector2.Zero,.5f)==Vector2.Zero,
    "Second defeat opens the court without duplicate colliders");

var minorCamp = neutralFixture.Monsters[0];
Check(neutralFixture.IsMinorCamp(0) && !neutralFixture.IsHasteCamp(0) &&
    Math.Abs(minorCamp.MaxHealth - campRules.hp * campRules.minor_hp_mult) < .001f, "Minor camp type and scaled health");
campFight.ApplyLaneDamage(2, 20f, -1);
var hurtHp = campFight.PlayerAt(2).Health;
var rewardCount = 0;
neutralFixture.AwardXp = (_, amount) => { if (amount == 15) rewardCount++; };
Check(neutralFixture.TryAttackObjective(campFight, campFight.PlayerAt(2).Hero, minorCamp, 7.5f, 1000f),
    "Minor camp can be cleared");
Check(!minorCamp.Alive && rewardCount == 1 && campFight.PlayerAt(2).Health == hurtHp &&
    neutralFixture.MovementMultiplier(2, campFight.TickIndex) == 1f, "Minor camp grants XP without heal or haste");
// Leave the camp after clearing it: otherwise standing bots can attack
// the monster on its very first respawn tick.
for (int j = 0; j < 5; j++) campMotion.DashHero(j, Vector2.UnitY, 15f);
var respawn = minorCamp.RespawnAt;
Check(respawn == SkillTiming.Ticks(campRules.minor_respawn_sec), "Minor camp respawns according to separate timer");
while (campFight.TickIndex < respawn - 1) campFight.Advance(Vector2.Zero, false);
Check(!minorCamp.Alive, "Minor camp cannot respawn early");
campFight.Advance(Vector2.Zero, false);
Check(minorCamp.Alive && minorCamp.Health == minorCamp.MaxHealth, "Minor camp respawns at full health");
// Production typed-wave configuration (the same file read by Unity/bench).
var typed=JsonSerializer.Deserialize<LaneCombat.CreepData>(File.ReadAllText(authoredCreepPath),jsonOptions)!;
Check(typed.melee!=null&&typed.ranged!=null&&typed.siege!=null&&typed.per_wave==3,"Production wave has real melee/ranged/siege composition");
typed.move_speed=0f; // isolate wave lifecycle from spontaneous tower destruction in this fixture
var typedMotion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var typedDefense=new LaneCombat.DefenseData {gates=true,hero_damage_mult_without_creeps=1,creep_damage_mult=1};
var typedLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),typed,typedDefense,typedDefense,core,routes);
var typedFight=new OfflineSkirmish(typedMotion,3,
    roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,1200f,lanes:typedLanes);
Check(typedLanes.Creeps.Count==0,"No unit is spawned at match creation");
uint firstWave=(uint)(typedLanes.FirstWaveSeconds*MatchMotion.TickRate);
while(typedFight.TickIndex<firstWave-1)typedFight.Advance(Vector2.Zero,false);
Check(typedLanes.Creeps.Count==0,"No early wave");
typedFight.Advance(Vector2.Zero,false);
Check(typedLanes.Creeps.Count==20,"Exactly 3 per side lane and 4 per mid lane per faction");
foreach(int team in new[]{0,1})
foreach(int route in new[]{0,1,2})
{
    var units=typedLanes.Creeps.Where(c=>c.Team==team&&c.Route==route).ToArray();
    var expected=route==1?new[]{LaneCombat.CreepKind.Melee,LaneCombat.CreepKind.Ranged,
        LaneCombat.CreepKind.Ranged,LaneCombat.CreepKind.Ranged}:
        new[]{LaneCombat.CreepKind.Melee,LaneCombat.CreepKind.Ranged,LaneCombat.CreepKind.Siege};
    Check(units.Select(c=>c.Kind).SequenceEqual(expected),"Actual ordered wave types on both sides and each lane");
    Check(units[0].AttackRange<units[1].AttackRange&&units[1].MaxHealth<units[0].MaxHealth,
        "Distinct ranged combat and durability");
    if(route!=1)
    {
        Check(units[1].AttackRange<=units[2].AttackRange&&units[0].MaxHealth<units[2].MaxHealth,"Real siege stats");
        Check(units[2].XpMultiplier==(route==0?typed.siege!.xp_mult*typed.exp_lane_siege_mult:typed.siege!.xp_mult)&&
            units[2].GoldMultiplier==(route==2?typed.siege!.gold_mult*typed.gold_lane_siege_mult:typed.siege!.gold_mult),
            "Siege income specializes both factions on the physical EXP/Gold lanes");
    }
}
uint sec(int value)=>(uint)(value*MatchMotion.TickRate);
Check(typedLanes.LaneReward(0,LaneCombat.CreepKind.Siege,sec(120)-1).Xp==typed.exp_lane_siege_mult&&
      typedLanes.LaneReward(0,LaneCombat.CreepKind.Siege,sec(120)).Xp==typed.exp_boost_mult&&
      typedLanes.LaneReward(0,LaneCombat.CreepKind.Siege,sec(300)-1).Xp==typed.exp_boost_mult&&
      typedLanes.LaneReward(0,LaneCombat.CreepKind.Siege,sec(300)).Xp==1f,"Exact EXP boost boundary");
Check(typedLanes.LaneReward(2,LaneCombat.CreepKind.Siege,sec(299)).Gold>1f&&
      typedLanes.LaneReward(2,LaneCombat.CreepKind.Siege,sec(300)).Gold==1f&&
      typedLanes.LaneReward(2,LaneCombat.CreepKind.Melee,sec(120)).Gold==1f,
      "Gold lane bonus is siege-only and ends at configured time");
// Arrange three existing mid units at real combat distances, beyond melee but
// within ranged reach. Kill irrelevant fixture units to isolate target choice.
var meleeUnit=typedLanes.Creeps.First(c=>c.Team==0&&c.Route==1&&c.Kind==LaneCombat.CreepKind.Melee);
var rangedUnit=typedLanes.Creeps.First(c=>c.Team==0&&c.Route==1&&c.Kind==LaneCombat.CreepKind.Ranged);
var enemySiege=typedLanes.Creeps.First(c=>c.Team==1&&c.Route==1&&c.Kind==LaneCombat.CreepKind.Ranged);
foreach(var c in typedLanes.Creeps)
    if(c!=meleeUnit&&c!=rangedUnit&&c!=enemySiege)typedLanes.DamageCreep(c,10000f);
meleeUnit.Position=new Vector2(0,-2);rangedUnit.Position=new Vector2(0,2);enemySiege.Position=Vector2.Zero;
uint beforeAttack=typedFight.TickIndex;
typedFight.Advance(Vector2.Zero,false);
Check(rangedUnit.AttackTick>beforeAttack&&meleeUnit.AttackTick<=beforeAttack&&enemySiege.Health<enemySiege.MaxHealth,
    "Ranged unit really attacks outside melee reach");
int[] redExpTowers=Enumerable.Range(0,typedLanes.Objectives.BuildingCount).Where(i=>
    typedLanes.Objectives.BuildingAt(i).Team==1&&typedLanes.Objectives.BuildingAt(i).Route==0&&
    !typedLanes.Objectives.BuildingAt(i).IsCore).OrderBy(i=>typedLanes.Objectives.BuildingAt(i).Tier).ToArray();
typedLanes.Objectives.Hit(redExpTowers[0],0,10000f,false,true,typedFight.TickIndex);
Check(!typedLanes.Objectives.LaneBreached(1,0),"Outer turret alone does not empower waves");
foreach(int i in redExpTowers.Skip(1))typedLanes.Objectives.Hit(i,0,10000f,false,true,typedFight.TickIndex);
Check(typedLanes.Objectives.LaneBreached(1,0)&&!typedLanes.Objectives.LaneBreached(1,2),"Breach is lane-specific");
uint nextWave=firstWave+(uint)(typed.wave_interval_sec*MatchMotion.TickRate);
while(typedFight.TickIndex<nextWave)typedFight.Advance(Vector2.Zero,false);
Check(typedLanes.Creeps.Count(c=>c.Team==0&&c.Route==0&&c.Super&&!c.Empowered)==3&&
      !typedLanes.Creeps.Any(c=>c.Team==1&&c.Super)&&!typedLanes.Creeps.Any(c=>c.Route!=0&&c.Super),
      "Destroyed final tier creates true enhanced melee/ranged/siege only in the attacking team's lane");
Check(typedLanes.WaveSize(1,sec(299))==4&&typedLanes.WaveSize(1,sec(300))==3&&
      typedLanes.WaveSize(0,sec(120))==3&&typedLanes.WaveSize(2,sec(120))==3,
      "Fast early mid composition ends on authored clock, side lanes unchanged");
// Production tower shield / target lock. Run an actual hostile basic hit in
// range of a tower already attacking a minion, then leave/return and test reset.
var typedTower=JsonSerializer.Deserialize<LaneCombat.DefenseData>(File.ReadAllText(
    Path.Combine(Path.GetDirectoryName(authoredCreepPath)!,"tower.json")),jsonOptions)!;
int outerIndex=buildings.FindIndex(b=>b.Team==0&&!b.IsCore&&b.Route==1&&b.Tier==0);
int innerIndex=buildings.FindIndex(b=>b.Team==0&&!b.IsCore&&b.Route==1&&b.Tier==1);
var shieldRules=new LaneObjectives(buildings,true,1f,1f,1f,typedTower.early_guard_sec,typedTower.early_guard_mult,
    typedTower.outer_shield_sec,typedTower.outer_shield_hp);
Check(shieldRules.ShieldAt(outerIndex,0)==typedTower.outer_shield_hp&&shieldRules.ShieldAt(innerIndex,0)==0f,
    "Temporary energy shield only on outer turrets");
float hp0=shieldRules.BuildingAt(outerIndex).Health;
float hit=shieldRules.Hit(outerIndex,1,25f,false,true,0,out float absorbed);
Check(hit==25f&&absorbed==25f&&shieldRules.BuildingAt(outerIndex).Health==hp0,
    "Early shield absorbs actual attack without replacing tower health");
float remaining=shieldRules.ShieldAt(outerIndex,0);
shieldRules.Hit(outerIndex,1,remaining+10f,false,true,0,out absorbed);
Check(absorbed==remaining&&shieldRules.ShieldAt(outerIndex,0)==0f&&shieldRules.BuildingAt(outerIndex).Health==hp0-10f,
    "Shield exhaustion spills only excess into tower HP");
int otherOuter=buildings.FindIndex(b=>b.Team==1&&!b.IsCore&&b.Route==2&&b.Tier==0);
uint expire=sec((int)typedTower.outer_shield_sec);
Check(shieldRules.ShieldAt(otherOuter,expire-1)==typedTower.outer_shield_hp&&shieldRules.ShieldAt(otherOuter,expire)==0f,
    "Untouched shield expires on exact configured clock");
shieldRules.Hit(otherOuter,0,10f,false,true,expire,out absorbed);
Check(absorbed==0f&&shieldRules.BuildingAt(otherOuter).Health==hp0-10f,"No shield damage or income after expiry");

var lockCreep=new LaneCombat.CreepData{enabled=true,per_wave=1,first_wave_sec=1f/MatchMotion.TickRate,
    wave_interval_sec=300,spawn_offset=3.2f,hp_max=1000,move_speed=0,body_radius=.45f,
    attack_range=.01f,attack_damage=0,attack_cooldown=1,aggro_range=1,late_max_mult=1};
var lockTower=new LaneCombat.DefenseData{gates=true,attack_range=5,vision_range=7,
    attack_damage=20,attack_cooldown=1,hero_ramp_per_hit=.3f,hero_ramp_max=2.2f,creep_damage_mult=1,
    hero_damage_mult_without_creeps=1,outer_shield_sec=300,outer_shield_hp=500,shield_gold_per_damage=.1f};
var lockCore=new LaneCombat.DefenseData{attack_range=0,attack_damage=0};
var lockRoster=Enumerable.Range(1,10).Select(i=>new MatchMotion.HeroSpec(i,i<=5?0:1,(i-1)%5-2,1000,0,.5f)).ToArray();
PreparationChecks.Run(Check,buildings,routes,fieldHalf,spawnZ,spawnX,core,coreX,
    new MatchEconomy.Config(Rules<MatchEconomy.EconomyRules>("economy"),Rules<MatchEconomy.ProgressionRules>("progression"),
        Rules<MatchEconomy.ItemRules>("items"),Rules<MatchEconomy.BountyRules>("bounty")));
SiegeRulesChecks.Run(Check,buildings,routes,lockRoster,fieldHalf,spawnZ,spawnX,core,
    Rules<LaneCombat.CreepData>("creep"),Rules<LaneCombat.DefenseData>("tower"),Rules<LaneCombat.DefenseData>("core"));
var lockMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var lockLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),lockCreep,lockTower,lockCore,core,routes);
var lockFight=new OfflineSkirmish(lockMotion,6,lockRoster.ToDictionary(h=>h.Id,h=>
    new OfflineSkirmish.BasicAttack(h.Id==6?2f:.01f,10f,1f)),5f,0f,30f,1200f,lanes:lockLanes);
lockFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
SymmetryNavigation.CheckGuardianTransit(Check,map,granitStats,routes,transitBodies,fieldHalf);
lockFight.ConfigureEconomy(new MatchEconomy.Config(Rules<MatchEconomy.EconomyRules>("economy"),
    Rules<MatchEconomy.ProgressionRules>("progression"),Rules<MatchEconomy.ItemRules>("items")),
    lockRoster.ToDictionary(h=>h.Id,h=>"tank"),core,4f,coreX:coreX);
LaneCombat.StructureHit? hitAudit=null;
lockLanes.StructureDamaged+=impact=>hitAudit=impact;
int goldStart=lockFight.Economy!.Gold(5);
Check(lockLanes.KitHitBuilding(outerIndex,1,100f,0,5,lockFight)&&
    lockFight.Economy.Gold(5)==goldStart+10&&lockLanes.Objectives.BuildingAt(outerIndex).Health==hp0,
    "Actual hero damage to shield grants exactly configured individual gold");
Check(hitAudit is { } hitResult && hitResult.ShieldGoldMilli==10000 && hitResult.Shield==100f &&
      hitResult.Hp==0f && hitResult.HeroIndex==5 && hitResult.CreepId==0 && hitResult.Index==outerIndex,
      "Shield diagnostics report applied damage and wallet credit");
lockFight.Advance(Vector2.Zero,false);
var enemyWave=lockLanes.Creeps.First(c=>c.Team==1&&c.Route==1);
var defendAt=buildings[outerIndex].Position;
enemyWave.Position=defendAt+new Vector2(1f,0f);
lockFight.Advance(Vector2.Zero,false);
Check(lockLanes.DefenseCreepTarget(outerIndex)==enemyWave.Id&&lockLanes.DefenseHeroTarget(outerIndex)<0,
    "Tower really acquires minion before hero");
void MoveTo(int hero,Vector2 point)
{
    Vector2 delta=point-lockMotion.HeroAt(hero).Position;
    if(delta.LengthSquared()>0f)lockMotion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
}
MoveTo(0,defendAt+new Vector2(0f,1.5f));
MoveTo(5,defendAt+new Vector2(0f,2.7f));
float victimHealth=lockFight.PlayerAt(0).Health;
lockFight.Advance(Vector2.Zero,true);
Check(lockFight.PlayerAt(0).Health<victimHealth&&lockLanes.DefenseHeroTarget(outerIndex)==5&&
      lockLanes.DefenseCreepTarget(outerIndex)<0,"Actual hostile hero strike interrupts minion lock");
Check(lockLanes.TryLocalTowerThreat(outerIndex,lockFight,5,out var warningRadius,out var focused12)&&
    Math.Abs(warningRadius-5.5f)<.001f&&focused12&&lockLanes.FocusedTower(5,lockMotion.HeroAt(5))==outerIndex,
    "Tower warning includes the hero body and retaliation despite a living wave");
Check(!lockLanes.TryLocalTowerThreat(outerIndex,lockFight,0,out _,out _)&&
    !lockLanes.TryLocalTowerThreat(-1,lockFight,5,out _,out _)&&
    !lockLanes.TryLocalTowerThreat(outerIndex,lockFight,100,out _,out _),
    "No remote opponent focus info or invalid tower/hero lookups");
Check(lockLanes.FocusedTower(6,lockMotion.HeroAt(6))<0,"Nearby ally cannot inherit a lock");
float raiderHp=lockFight.PlayerAt(5).Health;
while(lockFight.TickIndex<32)lockFight.Advance(Vector2.Zero,false);
float firstHit=raiderHp-lockFight.PlayerAt(5).Health;
Check(firstHit>0f&&lockLanes.DefenseHeroTarget(outerIndex)==5&&enemyWave.Health>0f,
    "Retaliation hits the real enemy hero while minion remains alive");
float afterFirst=lockFight.PlayerAt(5).Health;
while(lockFight.TickIndex<62)lockFight.Advance(Vector2.Zero,false);
Check(afterFirst-lockFight.PlayerAt(5).Health>firstHit,"Repeated turret hits ramp on the same hero");
MoveTo(5,new Vector2(24,24));lockFight.Advance(Vector2.Zero,false);
Check(lockLanes.DefenseHeroTarget(outerIndex)<0,"Leaving radius clears turret hero lock immediately");
Check(lockLanes.FocusedTower(5,lockMotion.HeroAt(5))<0,"AI retreat ends on lost target");
while(lockFight.TickIndex<92)lockFight.Advance(Vector2.Zero,false);
Check(lockLanes.DefenseCreepTarget(outerIndex)==enemyWave.Id,"After retreat tower reacquires living minion");
lockLanes.DamageCreep(enemyWave,10000f);
lockFight.Advance(Vector2.Zero,false);
Check(lockLanes.DefenseCreepTarget(outerIndex)<0,"Destroyed minion invalidates locked target");
Check(LaneCombat.LaneRole(0)==ArenaRole.Exp&&LaneCombat.LaneRole(1)==ArenaRole.Mid&&
      LaneCombat.LaneRole(2)==ArenaRole.Gold,"Canonical role routes agree with wave reward specialization");
MoveTo(5,defendAt+new Vector2(0f,2.7f));
lockFight.Advance(Vector2.Zero,true);
Check(lockLanes.DefenseHeroTarget(outerIndex)==5,"Reentering visible raider can be acquired again");
lockFight.GrantInvisibility(5,2f);
Check(!lockFight.CanSeeHero(0,5),"Fixture raider invisibility is authoritative");
lockFight.Advance(Vector2.Zero,false);
Check(lockLanes.DefenseHeroTarget(outerIndex)<0,"Turret loses concealed/invisible targets rather than disclosing coordinates");
Check(lockLanes.TryLocalTowerThreat(outerIndex,lockFight,5,out _,out var concealed12)&&!concealed12,
    "Releasing the real lock clears the focus warning");
lockLanes.Objectives.Hit(outerIndex,1,1000000f,false,true,lockFight.TickIndex);
Check(!lockLanes.TryLocalTowerThreat(outerIndex,lockFight,5,out _,out _),"A fallen tower shows no warning");
var wardMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var wardLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),lockCreep,typedTower,lockCore,core,routes);
var wardFight=new OfflineSkirmish(wardMotion,6,lockRoster.ToDictionary(h=>h.Id,h=>
    new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,1200f,lanes:wardLanes);
wardFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
var ward=wardLanes.Objectives;
int baseIndex=buildings.FindIndex(b=>b.Team==0&&!b.IsCore&&b.Route==1&&b.Tier==2);
ward.Hit(outerIndex,1,10000f,false,true,0);
Check(ward.GuardFraction(innerIndex,0)==1f&&ward.GuardFraction(baseIndex,0)==0f,
    "Premature outer loss fortifies the next same-lane turret only");
float innerHealth=ward.BuildingAt(innerIndex).Health;
ward.Hit(innerIndex,1,20f,false,true,0);
Check(ward.BuildingAt(innerIndex).Health==innerHealth-20f*typedTower.inner_guard_damage_mult,
    "Inner guard reduces actual incoming damage");
uint guardEnd=sec((int)typedTower.inner_guard_duration_sec);
Check(ward.GuardFraction(innerIndex,guardEnd-1)>0&&ward.GuardFraction(innerIndex,guardEnd)==0f,
    "Inner defense expires exactly");
ward.Hit(innerIndex,1,10000f,false,true,0);
Check(ward.BaseWardPending(baseIndex)&&!ward.BaseWardPending(innerIndex),"Inner loss arms one-time base ward");
wardFight.Advance(Vector2.Zero,false);
var wardEnemy=wardLanes.Creeps.First(c=>c.Team==1&&c.Route==1);
var wardAlly=wardLanes.Creeps.First(c=>c.Team==0&&c.Route==1);
var wardPoint=ward.BuildingAt(baseIndex).Position;
wardAlly.Position=wardPoint+new Vector2(1f,0f);
wardFight.Advance(Vector2.Zero,false);
Check(ward.BaseWardPending(baseIndex),"Friendly wave cannot trigger base ward");
wardEnemy.Position=wardPoint+new Vector2(1.8f,0f);
Vector2 heroBefore=wardPoint+new Vector2(1.8f,1.8f);
var wardDelta=heroBefore-wardMotion.HeroAt(5).Position;
wardMotion.DashHero(5,Vector2.Normalize(wardDelta),wardDelta.Length());
wardFight.Advance(Vector2.Zero,false);
Check(!ward.BaseWardPending(baseIndex)&&ward.BaseWardPulseTick(baseIndex)==wardFight.TickIndex&&
    wardEnemy.Health<=wardEnemy.MaxHealth*(1f-typedTower.base_ward_damage_fraction)+.01f&&
    wardAlly.Health==wardAlly.MaxHealth,"Next actual enemy wave triggers a single damaging area pulse");
Check(Vector2.Distance(wardMotion.HeroAt(5).Position,wardPoint)>Vector2.Distance(heroBefore,wardPoint)&&
      MapMotion.Legal(wardMotion.HeroAt(5).Position,.5f,Array.Empty<MapMotion.Circle>(),fieldHalf-new Vector2(.5f)),
      "Pulse really pushes enemy hero to legal endpoint");
uint fired=ward.BaseWardPulseTick(baseIndex);
float hpAfterWard=wardEnemy.Health;
wardEnemy.Position=wardPoint+new Vector2(1.8f,0f);
wardFight.Advance(Vector2.Zero,false);
Check(ward.BaseWardPulseTick(baseIndex)==fired&&wardEnemy.Health>=hpAfterWard,"Defensive pulse cannot fire twice");
// Production reward rules must survive the actual lethal hit and settlement
// for both sides, not just return a multiplier in a formula test.
var payCfg=Rules<LaneCombat.CreepData>("creep");payCfg.move_speed=0f;payCfg.attack_damage=0f;
var payTower=new LaneCombat.DefenseData{gates=true,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
var payMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var payLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),payCfg,payTower,lockCore,core,routes);
var payFight=new OfflineSkirmish(payMotion,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5f,0f,30f,1200f,lanes:payLanes);
var goldRule=Rules<MatchEconomy.EconomyRules>("economy");var xpRule=Rules<MatchEconomy.ProgressionRules>("progression");
payFight.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    lockRoster.ToDictionary(h=>h.Id,h=>"tank"),core,4f,coreX:coreX);
var payEconomy=payFight.Economy!;
void PayMove(int hero,Vector2 point)
{
    Vector2 delta=point-payMotion.HeroAt(hero).Position;
    if(delta.LengthSquared()>0f)payMotion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
}
foreach(int second in new[]{10,130,310})
{
    while(payFight.TickIndex<sec(second))payFight.Advance(Vector2.Zero,false);
    foreach(int recipientTeam in new[]{0,1})
    foreach(int route in new[]{0,1,2})
    {
        int hero=recipientTeam*5;
        var unit=payLanes.Creeps.Where(c=>c.Team==1-recipientTeam&&c.Route==route&&
            c.Kind==(route==1&&second<300?LaneCombat.CreepKind.Ranged:LaneCombat.CreepKind.Siege))
            .OrderByDescending(c=>c.Id).First();
        var homePos=payMotion.HeroAt(hero).Position;
        PayMove(hero,Vector2.Zero);unit.Position=Vector2.Zero;
        int original=payEconomy.Gold(hero);double beforeXp=payEconomy.Xp(hero);
        int other=payEconomy.Gold(5-hero);
        payLanes.DamageCreep(unit,100000f,hero);payLanes.FlushEconomy(payFight);
        Check(Math.Abs(payEconomy.Gold(hero)-original-goldRule.creep_last_hit_gold*unit.GoldMultiplier)<=1f&&
            Math.Abs(payEconomy.Xp(hero)-beforeXp-xpRule.xp_creep*unit.XpMultiplier)<.001&&payEconomy.Gold(5-hero)==other,
            "Actual XP/Gold payout on both sides, before/during/after lane bonus window");
        int after=payEconomy.Gold(hero);payLanes.FlushEconomy(payFight);
        Check(payEconomy.Gold(hero)==after,"Repeated settlement cannot duplicate typed wave reward");
        PayMove(hero,homePos);
    }
}
// Typed jungle uses the production map and the real reward/cooldown/combat
// path. Legacy camps in the earlier tests retain their old spawn semantics.
var jungleSites=map.GetProperty("side_camps").GetProperty("sites").EnumerateArray().Select(c=>
    NeutralObjectives.CampSite.FromReward(Pos(c.GetProperty("center")),
        c.GetProperty("members").EnumerateArray().Select(Pos).ToArray(),c.GetProperty("reward").GetString()!)).ToArray();
var jungleRiver=Rules<NeutralObjectives.RiverData>("river_spirit");
var jungle= new NeutralObjectives(jungleRiver,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),
    campRules,jungleSites,1,15);
var jungleMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var jungleFight=new OfflineSkirmish(jungleMotion,1,lockRoster.ToDictionary(h=>h.Id,h=>
    new OfflineSkirmish.BasicAttack(h.Id==1?3f:.01f,10f,1f)),5f,0f,30f,1200f,neutrals:jungle);
jungleFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
jungleFight.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    lockRoster.ToDictionary(h=>h.Id,h=>"tank"),core,4f,coreX:coreX);
uint campFirst=sec((int)campRules.initial_spawn_sec);
Check(jungle.Monsters.All(m=>!m.Alive&&m.Phase==NeutralObjectives.CampPhase.SpawnPending&&m.RespawnAt==campFirst),
    "Actual typed camp dormant until configured initial spawn");
while(jungleFight.TickIndex<campFirst-1)jungleFight.Advance(Vector2.Zero,false);
Check(jungle.Monsters.All(m=>!m.Alive),"No early jungle farm");
jungleFight.Advance(Vector2.Zero,false);
Check(jungle.Monsters.All(m=>m.Alive&&m.Health==m.MaxHealth),"Every typed camp spawns full on exact tick");
void JungleMove(int hero,Vector2 point)
{
    Vector2 delta=point-jungleMotion.HeroAt(hero).Position;
    if(delta.LengthSquared()>0f)jungleMotion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
}
float originalCdr=jungleFight.SkillCooldownFactor(0,1);
foreach(var kind in new[]{NeutralObjectives.CampKind.Purple,NeutralObjectives.CampKind.Orange})
{
    int site=Array.FindIndex(jungleSites,x=>x.Kind==kind);
    var members=jungle.Monsters.Where((m,i)=>jungle.KindAt(i)==kind&&
        Vector2.Distance(m.Home,jungleSites[site].Center)<campRules.leash_radius).ToArray();
    JungleMove(0,jungleSites[site].Center);
    Check(members.Length==2&&jungle.TryAttackObjective(jungleFight,jungleFight.PlayerAt(0).Hero,members[0],8f,10000f),
        "Actual first buff monster killed");
    Check((kind==NeutralObjectives.CampKind.Purple?jungle.PurpleUntil(0):jungle.OrangeUntil(0))==0&&members[0].RespawnAt==0,
        "Partial camp kill grants no duplicate buff and waits for remaining monster");
    Check(jungle.TryAttackObjective(jungleFight,jungleFight.PlayerAt(0).Hero,members[1],8f,10000f),
        "Actual second buff monster killed");
    uint end=kind==NeutralObjectives.CampKind.Purple?jungle.PurpleUntil(0):jungle.OrangeUntil(0);
    Check(end==jungleFight.TickIndex+sec((int)campRules.buff_duration_sec)&&members.All(m=>m.RespawnAt==
        jungleFight.TickIndex+sec((int)campRules.buff_respawn_sec)),"Completion grants one timed buff and coordinated respawn");
    Check(!jungle.TryAttackObjective(jungleFight,jungleFight.PlayerAt(0).Hero,members[1],8f,10000f),
        "Dead camp cannot pay twice");
}
Check(Math.Abs(jungleFight.SkillCooldownFactor(0,1)-originalCdr*campRules.purple_cooldown_mult)<.0001f&&
      jungle.PurpleCooldownFactor(0,jungle.PurpleUntil(0))==1f&&jungle.OrangeHeroDamage(0,jungle.OrangeUntil(0))==0f,
      "Purple modifies actual skill cooldown, both buffs expire on exact tick");
int specialSite=Array.FindIndex(jungleSites,x=>x.Kind==NeutralObjectives.CampKind.Special);
var specialMonster=jungle.Monsters.First((m)=>m.Home==jungleSites[specialSite].Members[0]);
JungleMove(0,jungleSites[specialSite].Center);
int priorGold=jungleFight.Economy!.Gold(0);
Check(jungle.TryAttackObjective(jungleFight,jungleFight.PlayerAt(0).Hero,specialMonster,8f,10000f)&&
    jungleFight.Economy.Gold(0)-priorGold>=campRules.special_gold,
    "Special camp awards real bonus gold");
JungleMove(0,Vector2.Zero);JungleMove(5,new Vector2(0,1.5f));
float orangeVictimHp=jungleFight.PlayerAt(5).Health;
float expectedOrange=10f*jungleFight.LevelPower(0)+campRules.orange_damage;
jungleFight.Advance(Vector2.Zero,true);
Check(Math.Abs(orangeVictimHp-jungleFight.PlayerAt(5).Health-expectedOrange)<.01f&&
    jungle.MovementMultiplier(5,jungleFight.TickIndex)==campRules.orange_slow_mult,
    "Orange buff increases actual hero basic hit and applies timed movement slow");
jungleFight.ApplyGuardianDamage(0,100000f);
Check(!jungleFight.PlayerAt(0).Alive&&jungle.PurpleUntil(0)==0&&jungle.OrangeUntil(0)==0,
    "Death clears actor buffs");
var invMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var invLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),lockCreep,payTower,lockCore,core,routes);
var invNeutrals=new NeutralObjectives(jungleRiver,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),
    campRules,jungleSites,1,15);
var invFight=new OfflineSkirmish(invMotion,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5f,0f,30f,1200f,lanes:invLanes,neutrals:invNeutrals);
void InvMove(int hero,Vector2 point)
{
    Vector2 delta=point-invMotion.HeroAt(hero).Position;
    if(delta.LengthSquared()>0f)invMotion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
}
foreach(int team in new[]{0,1})
{
    int hero=team*5;
    var ownCamp=jungleSites.First(x=>Vector2.Dot(x.Center,invMotion.HeroAt(hero).Position)>0).Center;
    var foreignCamp=new Vector2(-ownCamp.Y,-ownCamp.X);
    InvMove(hero,foreignCamp);
    Check(invNeutrals.InvasionDamageFactor(invFight,hero,0)==campRules.invasion_damage_mult&&
        invNeutrals.InvasionDamageFactor(invFight,hero,sec(300))==1f,"Enemy jungle penalty ends at 5 minutes, both factions");
    float health=invFight.PlayerAt(hero).Health;
    invFight.ApplyLaneDamage(hero,100,1-team);
    Check(Math.Abs(health-invFight.PlayerAt(hero).Health-120f)<.01f,"Actual hostile damage is amplified inside jungle");
    InvMove(hero,ownCamp);
    Check(invNeutrals.InvasionDamageFactor(invFight,hero,0)==1f,"Own jungle has no invader penalty");
    InvMove(hero,Vector2.Zero);
    Check(invNeutrals.InvasionDamageFactor(invFight,hero,0)==1f,"Mid corridor is not enemy jungle");
    InvMove(hero,routes[0].TeamAt(1-team,routes[0].Length*.25f));
    Check(invNeutrals.InvasionDamageFactor(invFight,hero,0)==1f,"Side lane is not enemy jungle");
}
// Production Turtle/Lord lifecycle with actual simulation clock. The
// minion fixture stays empty until the Lord is captured, then enables
// production wave data; only ordinary minion speed is zero to isolate Lord.
var bossCfg=Rules<LaneCombat.CreepData>("creep");bossCfg.enabled=false;bossCfg.move_speed=0f;
var bossMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var bossDef=new LaneCombat.DefenseData {gates=true,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
var bossLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),bossCfg,bossDef,bossDef,core,routes);
var turtle=new NeutralObjectives(jungleRiver,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),campRules,jungleSites,1,15);
var lordPos=Pos(map.GetProperty("strazh").GetProperty("pos"));
var lordData=Rules<GuardianEncounter.Data>("strazh");
var boss=new GuardianEncounter(lordData,lordPos,map.GetProperty("strazh").GetProperty("radius").GetSingle(),
    map.GetProperty("strazh").GetProperty("lair_radius").GetSingle());
var bossFight=new OfflineSkirmish(bossMotion,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(h.Id==1?3f:.01f,10f,1f)),
    5f,0f,30f,1200f,lanes:bossLanes,guardian:boss,neutrals:turtle);
bossFight.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
bossFight.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    lockRoster.ToDictionary(h=>h.Id,h=>"tank"),core,4f,coreX:coreX);
void BossMove(int hero,Vector2 point)
{
    Vector2 delta=point-bossMotion.HeroAt(hero).Position;
    if(delta.LengthSquared()>0f)bossMotion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
}
void ToTick(uint due){while(bossFight.TickIndex<due&&!bossFight.Ended)bossFight.Advance(Vector2.Zero,false);}
uint earlyDue=sec((int)jungleRiver.first_sec);
ToTick(earlyDue-1);
Check(turtle.Spirit==null&&!boss.Alive,"No objective prematurely spawned");
bossFight.Advance(Vector2.Zero,false);
var firstTurtle=turtle.Spirit!;
Check(firstTurtle.Alive&&firstTurtle.Home==Pos(map.GetProperty("spirit_sites")[0])&&!boss.Alive,
    "Turtle first exact tick near EXP pit; Lord not spawned independently");
BossMove(0,firstTurtle.Home+new Vector2(0,1.8f));
Check(turtle.TryAttackObjective(bossFight,bossFight.PlayerAt(0).Hero,firstTurtle,5f,20f),"Actual Turtle aggro");
float heroHp0=bossFight.PlayerAt(0).Health;
ToTick(bossFight.TickIndex+sec(2));
Check(bossFight.PlayerAt(0).Health<heroHp0,"Turtle windup resolves a real damaging attack");
BossMove(0,new Vector2(-24,-24));
ToTick(bossFight.TickIndex+sec(7));
Check(firstTurtle.Phase==NeutralObjectives.CampPhase.Guard&&firstTurtle.Position==firstTurtle.Home&&
    firstTurtle.Health==firstTurtle.MaxHealth,"Turtle returns and resets instead of being replaced");
BossMove(0,firstTurtle.Home+new Vector2(0,1.2f));
int turtleGold=bossFight.Economy!.Gold(0);int allyGold=bossFight.Economy.Gold(1);
Check(turtle.TryAttackObjective(bossFight,bossFight.PlayerAt(0).Hero,firstTurtle,5f,10000f)&&turtle.SpiritKills(0)==1,
    "Actual Turtle capture resolved once");
uint firstCapture=bossFight.TickIndex;
Check(bossFight.Economy.Gold(0)>turtleGold&&bossFight.Economy.Gold(1)>allyGold&&
    bossFight.ActiveNeutralShield(0)==jungleRiver.turtle_killer_shield&&
    bossFight.ActiveNeutralShield(1)==jungleRiver.turtle_team_shield&&
    turtle.TurtleAdaptiveAttack(bossFight,0)>0f&&turtle.TurtleAdaptiveAttack(bossFight,1)==0f,
    "Capture gives team economy and team shield; only killer has adaptive attack");
Check(!turtle.TryAttackObjective(bossFight,bossFight.PlayerAt(0).Hero,firstTurtle,5f,10000f)&&turtle.SpiritKills(0)==1,
    "Duplicate lethal hit cannot pay twice");
BossMove(0,new Vector2(-24,-24));
bossFight.ApplyGuardianDamage(0,jungleRiver.turtle_killer_shield+5f);
uint quiet=bossFight.TickIndex;
Check(bossFight.ActiveNeutralShield(0)==0f&&turtle.TurtleAdaptiveAttack(bossFight,0)==0f,"Broken shield removes adaptive attack");
ToTick(quiet+sec((int)jungleRiver.turtle_recharge_sec)-1);
Check(bossFight.ActiveNeutralShield(0)==0f,"No premature Turtle shield recharge");
bossFight.Advance(Vector2.Zero,false);
Check(bossFight.ActiveNeutralShield(0)==jungleRiver.turtle_killer_shield&&turtle.TurtleAdaptiveAttack(bossFight,0)>0f,
    "Actual killer shield and damage bonus recharge after quiet clock");
uint secondDue=firstCapture+sec((int)jungleRiver.turtle_respawn_sec);
ToTick(secondDue-1);Check(!turtle.Spirit!.Alive,"No early Turtle respawn");
bossFight.Advance(Vector2.Zero,false);
Check(turtle.Spirit!.Alive&&turtle.Spirit!=firstTurtle&&turtle.SpiritSpawns==2,"Second Turtle after actual kill relative timer");
var secondTurtle=turtle.Spirit;
BossMove(0,secondTurtle.Home+new Vector2(0,1.2f));
Check(turtle.TryAttackObjective(bossFight,bossFight.PlayerAt(0).Hero,secondTurtle,5f,10000f),"Second actual capture");
BossMove(0,new Vector2(-24,-24));
uint thirdDue=bossFight.TickIndex+sec((int)jungleRiver.turtle_respawn_sec);
ToTick(thirdDue);Check(turtle.Spirit!.Alive&&turtle.SpiritSpawns==3&&!boss.Alive,"Third Turtle and no simultaneous Lord");
var thirdTurtle=turtle.Spirit;
BossMove(0,thirdTurtle.Home+new Vector2(0,1.2f));
Check(turtle.TryAttackObjective(bossFight,bossFight.PlayerAt(0).Hero,thirdTurtle,5f,10000f),"Third actual capture");
uint lordDue=turtle.LordForecastAt;
Check(turtle.TurtleFinished&&lordDue>=sec((int)jungleRiver.lord_earliest_sec)&&lordDue>bossFight.TickIndex,
    "Late third capture defers actual Lord unlock");
BossMove(0,new Vector2(-24,-24));
ToTick(lordDue-1);
Check(!boss.Alive&&turtle.SpiritSpawns==3&&!turtle.Spirit!.Alive,"No fourth Turtle or premature Lord");
bossFight.Advance(Vector2.Zero,false);
Check(boss.Alive&&boss.LordMode&&bossFight.TickIndex==lordDue&&!turtle.Spirit!.Alive,
    "Actual Lord unlocks on coordinated clock after Turtle phase");
// Break one enemy outer tower and verify weakest-lane selection.
int weakOuter=Enumerable.Range(0,bossLanes.Objectives.BuildingCount).First(i=>
    bossLanes.Objectives.BuildingAt(i).Team==1&&!bossLanes.Objectives.BuildingAt(i).IsCore&&bossLanes.Objectives.BuildingAt(i).Route==0&&
    bossLanes.Objectives.BuildingAt(i).Tier==0);
int weakInner=Enumerable.Range(0,bossLanes.Objectives.BuildingCount).First(i=>
    bossLanes.Objectives.BuildingAt(i).Team==1&&!bossLanes.Objectives.BuildingAt(i).IsCore&&bossLanes.Objectives.BuildingAt(i).Route==0&&
    bossLanes.Objectives.BuildingAt(i).Tier==1);
bossLanes.Objectives.Hit(weakOuter,0,10000f,false,true,bossFight.TickIndex);
BossMove(0,lordPos+new Vector2(0,2f));
Check(boss.ReceiveHit(bossFight,bossFight.PlayerAt(0).Hero,100000f)&&!boss.Alive&&
    boss.Reward(0).Route==0&&!boss.Reward(0).Selecting&&boss.Reward(1).Remaining==0,"Actual Lord capture selects weakest lane; only winning team");
Check(!boss.ReceiveHit(bossFight,bossFight.PlayerAt(0).Hero,100000f),"Lord capture cannot pay twice");
Check(boss.NextSpawn==bossFight.TickIndex+sec(180)&&boss.RecentCapture(bossFight.TickIndex,8)&&
      !boss.RecentCapture(bossFight.TickIndex+sec(8),8),"Normal Lord return time and exact HUD notice window");
BossMove(0,new Vector2(-24,-24));
bossCfg.enabled=true;
uint start=sec((int)bossCfg.first_wave_sec),interval=sec((int)bossCfg.wave_interval_sec);
uint nextLordWave=start+((bossFight.TickIndex-start)/interval+1)*interval;
ToTick(nextLordWave);
var alliedLord=bossLanes.Creeps.Single(c=>c.IsLord);
Check(alliedLord.Team==0&&alliedLord.Route==0&&alliedLord.MaxHealth>bossCfg.hp_max&&
    alliedLord.BodyRadius==bossCfg.lord_body_radius&&alliedLord.MoveSpeed==bossCfg.lord_move_speed,
    "Captured Lord spawns real unique allied siege actor on next wave");
Check(bossLanes.Creeps.Where(c=>c.Team==0&&!c.IsLord).Select(c=>c.Route).Distinct().Count()==3&&
    bossLanes.Creeps.Where(c=>c.Team==0&&!c.IsLord).All(c=>c.Empowered),"Lord also empowers ordinary allied waves");
float progress=routes[0].TeamProgress(0,alliedLord.Position);
ToTick(nextLordWave+sec(2));
Check(routes[0].TeamProgress(0,alliedLord.Position)>progress+1f,"Lord actually marches along selected route");
float innerBefore=bossLanes.Objectives.BuildingAt(weakInner).Health;
ToTick(nextLordWave+sec(27));
Check(alliedLord.LordChargeUsed&&bossLanes.Objectives.BuildingAt(weakInner).Health<innerBefore,
    "Marching Lord really charges and damages enemy turret");
uint chargeOnce=alliedLord.LordChargeTick;
ToTick(nextLordWave+sec(32));
Check(bossLanes.Creeps.All(c=>!c.IsLord||c.Id==alliedLord.Id)&&alliedLord.LordChargeTick==chargeOnce,
    "Next empowered wave cannot respawn a duplicate Lord or repeat charge");
if(alliedLord.Health>0f)
{
    BossMove(5,alliedLord.Position+new Vector2(0,.8f));float health=alliedLord.Health;
    Check(bossLanes.TryHeroAttack(bossFight.PlayerAt(5).Hero,2f,25f,bossFight.TickIndex,5,bossFight)&&alliedLord.Health<health,
        "Enemy can actually target and damage marching Lord");
}
// Production objective spell is a real accepted external command and a
// recorded replay action, not an unconditional scripted last hit.
(OfflineSkirmish Fight,NeutralObjectives Jungle) RetributionFixture()
{
    var campData=JsonSerializer.Deserialize<NeutralObjectives.CampData>(map.GetProperty("side_camps").GetRawText(),jsonOptions)!;
    campData.initial_spawn_sec=1;
    var n=new NeutralObjectives(jungleRiver,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),
        campData,jungleSites,1,15);
    var m=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
    var waveCfg=new LaneCombat.CreepData{enabled=false,lanes=new[]{-18f,0f,18f}};
    var l=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),waveCfg,bossDef,bossDef,core,routes);
    var sim=new OfflineSkirmish(m,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(h.Id==1?3f:.01f,12f,1f)),
        5f,0f,30f,45f,lanes:l,neutrals:n);
    var classes=new[]{"assassin","fighter","marksman","mage","tank"};
    sim.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
        lockRoster.ToDictionary(h=>h.Id,h=>classes[(h.Id-1)%5]),core,4f,coreX:coreX);
    sim.ConfigureMapRoles(60f,15f,3f);
    sim.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
    Vector2 delta=jungleSites[0].Center-m.HeroAt(0).Position;
    m.DashHero(0,Vector2.Normalize(delta),delta.Length());
    return (sim,n);
}
var (retriFight,retriJungle)=RetributionFixture();
var retriTape=new ReplayTape(1,0,Enumerable.Range(0,10).ToArray(),"retri-fixture",false);
retriFight.EnableReplayRecording(retriTape);
while(retriFight.TickIndex<sec(1))retriFight.Advance(Vector2.Zero,false);
Check(!retriFight.TryRetribution(1)&&retriJungle.RetributionReadyAt(1)==0,"Non-jungler cannot cast Retribution");
float beforeCamp=retriJungle.Monsters.Where(c=>c.Alive).Sum(c=>c.Health);
float actualRetri=retriJungle.RetributionDamage(retriFight.TickIndex);
Check(retriFight.TryRetribution(0)&&Math.Abs(beforeCamp-retriJungle.Monsters.Where(c=>c.Alive).Sum(c=>c.Health)-actualRetri)<.01f,
    "Actual jungler spell damages a visible neutral monster at configured scale");
uint readyRetri=retriJungle.RetributionReadyAt(0);
Check(readyRetri==retriFight.TickIndex+sec((int)campRules.retribution_cooldown_sec)&&!retriFight.TryRetribution(0),
    "Retribution cooldown checked; rejected repeat not recorded");
Check(Math.Abs(retriJungle.RetributionDamage(sec(180))-
    (campRules.retribution_base+3*campRules.retribution_per_minute)*campRules.retribution_scale)<.01f,
    "Configured neutral damage scales with elapsed whole match minutes");
while(!retriFight.Ended)retriFight.Advance(Vector2.Zero,true);
Check(retriTape.Complete&&retriTape.ActionCount==1,"Exactly one accepted Retribution recorded in real match tape");
using(var retriBytes=new MemoryStream())
{
    retriTape.Save(retriBytes);retriBytes.Position=0;
    var rebuilt=RetributionFixture().Fight;var retriPlayer=new ReplayPlayer(ReplayTape.Load(retriBytes),rebuilt);
    while(retriPlayer.Step()&&!retriPlayer.Complete){}
    Check(retriPlayer.Complete&&!retriPlayer.Diverged&&rebuilt.ReplayDigest()==retriFight.ReplayDigest(),
        "Saved full replay reproduces actual accepted Retribution");
}
// Lord evolved health and escort mitigation use actual damage rules.
var evolved=new LaneCombat.Creep(99999,new LaneObjectives.WaveSpawn(0,routes[1].lane,Vector2.Zero,bossCfg.hp_max,1f,1,0),
    bossCfg,LaneCombat.CreepKind.Lord,bossCfg.lord,1f,1f,lordEvolved:true);
Check(evolved.LordEvolved&&evolved.MaxHealth>=bossCfg.hp_max*bossCfg.lord!.hp_mult*bossCfg.lord_evolved_hp_mult-.001f,
    "Evolved Lord has real late HP scaling");
BossMove(0,Vector2.Zero);float beforeEvolved=evolved.Health;
bossLanes.DamageCreep(evolved,100f,match:bossFight);
Check(beforeEvolved-evolved.Health<100f&&beforeEvolved-evolved.Health>=100f*(1f-bossCfg.lord_evolved_defense_base-5*bossCfg.lord_evolved_defense_per_ally)-.01f,
    "Evolved Lord reduces actual incoming damage near allies within configured bounds");
foreach(var route in routes)
foreach(int team in new[]{0,1})
{
    Vector2 loc=route.TeamAt(team,bossCfg.lord_spawn_lead);
    for(int tick=0;tick<2000;tick++)
    {
        Vector2 delta=route.Forward(team,loc)-loc;
        if(delta.LengthSquared()<.00001f)break;
        loc=MapMotion.Move(loc,Vector2.Normalize(delta)*Math.Min(.075f,delta.Length()),bossCfg.lord_body_radius,
            staticBodies,fieldHalf,.5f);
    }
    Check(route.TeamProgress(team,loc)>route.Length-1f,"Actual authored route permits enlarged Lord body transit");
}
// Live Turtle must not be overwritten by a nominal respawn deadline, and
// an active late contest defers Lord until the explicit grace limit.
var shortRiver=Rules<NeutralObjectives.RiverData>("river_spirit");
shortRiver.first_sec=1f;shortRiver.turtle_respawn_sec=2f;shortRiver.lord_earliest_sec=6f;
shortRiver.turtle_contest_grace_sec=2f;shortRiver.turtle_quiet_sec=5f;
var lateTurtle=new NeutralObjectives(shortRiver,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),
    campRules,jungleSites,1,15);
var shortLordData=Rules<GuardianEncounter.Data>("strazh");shortLordData.spawn_sec=1f;
var lateLord=new GuardianEncounter(shortLordData,lordPos,map.GetProperty("strazh").GetProperty("radius").GetSingle(),
    map.GetProperty("strazh").GetProperty("lair_radius").GetSingle());
var lateMotion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
float arenaLimit=map.GetProperty("max_match_sec").GetSingle();
Check(arenaLimit==1800&&map.GetProperty("max_practice_sec").GetSingle()==1200&&
      SkillTiming.Ticks(arenaLimit)==ReplayTape.MaxFrames,"Arena supports late objectives and full replays with a separate training limit");
var lateFight=new OfflineSkirmish(lateMotion,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5f,0f,30f,arenaLimit,guardian:lateLord,neutrals:lateTurtle);
while(lateFight.TickIndex<sec(1))lateFight.Advance(Vector2.Zero,false);
var living=lateTurtle.Spirit!;
while(lateFight.TickIndex<sec(4))lateFight.Advance(Vector2.Zero,false);
Check(lateTurtle.Spirit==living&&living.Alive&&lateTurtle.SpiritSpawns==1&&!lateLord.Alive,"Living Turtle is never overwritten by nominal respawn timer");
while(lateFight.TickIndex<sec(6)-1)lateFight.Advance(Vector2.Zero,false);
var lateDelta=living.Position+new Vector2(0,1.5f)-lateMotion.HeroAt(0).Position;
lateMotion.DashHero(0,Vector2.Normalize(lateDelta),lateDelta.Length());
Check(lateTurtle.TryAttackObjective(lateFight,lateFight.PlayerAt(0).Hero,living,5f,10f),"Late contest hit really accepted");
lateFight.Advance(Vector2.Zero,false);
Check(living.Alive&&!lateLord.Alive&&!lateTurtle.TurtleFinished,"Ongoing late contest does not overlap Lord");
while(lateFight.TickIndex<sec(8)-1)lateFight.Advance(Vector2.Zero,false);
Check(living.Alive&&!lateLord.Alive,"Explicit late contest grace respected");
lateFight.Advance(Vector2.Zero,false);
Check(!living.Alive&&lateLord.Alive&&lateTurtle.TurtleFinished&&lateTurtle.SpiritKills(0)==0&&lateTurtle.SpiritKills(1)==0,
    "Grace expiry retires Turtle without payout and spawns Lord without overlap");
SiegeRulesChecks.CheckLordClock(Check,lateFight,lateLord,lateMotion);
SiegeRulesChecks.CheckReplayDuration(Check,arenaLimit,lockRoster,fieldHalf,spawnZ,spawnX);
// Stage07: the production role flags, not hero archetype names, govern real
// wallet settlement. Use a stationary authored three-route match to isolate it.
var stage7Motion=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var stage7Creep=new LaneCombat.CreepData{enabled=false,lanes=new[]{-18f,0f,18f}};
var stage7Def=new LaneCombat.DefenseData{gates=false,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
var stage7Lanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),stage7Creep,stage7Def,stage7Def,core,routes);
var stage7Recall=new OfflineSkirmish.RecallData{enabled=true,channel_sec=1f,cooldown_sec=1f,FountainX=coreX,
    FountainZ=core,FountainRadius=4.5f,FountainRegenFraction=.06f,regen_delay_sec=300};
var stage7Sim=new OfflineSkirmish(stage7Motion,5,lockRoster.ToDictionary(h=>h.Id,h=>
    new OfflineSkirmish.BasicAttack(h.Id==5?2.5f:.01f,10f,.5f)),5f,0f,30f,1200f,lanes:stage7Lanes,recallData:stage7Recall);
var stage7Classes=new[]{"assassin","fighter","marksman","mage","tank"};
// Characterize exact distance ties independently of navigation and team.
// Swap the IDs of EXP and Gold while preserving roles and physical slots.
foreach(bool swap in new[]{false,true})
{
    var slots=new[]{-14,-1,1,14,0};
    var tied=lockRoster.Select(h=>{
        int k=(h.Id-1)%5;
        int id=swap && k is 1 or 2 ? h.Id+(k==1?1:-1) : h.Id;
        return new MatchMotion.HeroSpec(id,h.Team,slots[k],1000,0,.5f);
    }).ToArray();
    var tieMotion=new MatchMotion(tied,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,20f,1f);
    var tieLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),stage7Creep,stage7Def,stage7Def,core,routes);
    var tieFight=new OfflineSkirmish(tieMotion,5,tied.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(1f,10f,1f)),
        5f,0f,30f,60f,lanes:tieLanes);
    tieFight.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
        tied.ToDictionary(h=>h.Id,h=>stage7Classes[Array.IndexOf(slots,(int)h.Slot)]),core,4.5f,coreX:coreX);
    tieFight.ConfigureMapRoles(60f,15f,3f);
    var wallet=tieFight.Economy!;
    for(int team=0;team<2;team++)
    {
        int a=5*team+1,b=a+1,roam=a+3;
        int ga=wallet.TotalGold(a),gb=wallet.TotalGold(b);
        tieFight.CreditEconomyCreep(1-team,tieMotion.HeroAt(roam).Position,roam,1f,1f,.65f,.2f);
        int da=wallet.TotalGold(a)-ga,db=wallet.TotalGold(b)-gb;
        Check(da>db && tieFight.PositionRole(a)==(swap?ArenaRole.Gold:ArenaRole.Exp),
            "Exact Roam transfer tie currently follows sorted ID on either side");
        Check(Math.Abs(da+db-goldRule.creep_last_hit_gold*(.65f*1.2f+.35f))<2f,
            "Roam transfer pays one finisher bonus across two equidistant laners");
    }
}
stage7Sim.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items"),Rules<MatchEconomy.BountyRules>("bounty")),
    lockRoster.ToDictionary(h=>h.Id,h=>stage7Classes[(h.Id-1)%5]),core,4.5f,coreX:coreX);
stage7Sim.ConfigureMapRoles(60f,15f,3f);
stage7Sim.ConfigureTally(10f,10f);
stage7Sim.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
var e7=stage7Sim.Economy!;
var home7=Enumerable.Range(0,10).Select(i=>stage7Motion.HeroAt(i).Position).ToArray();
void Move7(int hero,Vector2 point)
{
    Vector2 delta=point-stage7Motion.HeroAt(hero).Position;
    if(delta.LengthSquared()>0f)stage7Motion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
}
void To7(uint tick){while(stage7Sim.TickIndex<tick&&!stage7Sim.Ended)stage7Sim.Advance(Vector2.Zero,false);}
bool GoldNear7(int i,int start,float wanted)=>Math.Abs(e7.Gold(i)-start-wanted)<=1f;
bool XpNear7(int i,double start,double wanted)=>Math.Abs(e7.Xp(i)-start-wanted)<.001;
Check(e7.MapRolesEnabled&&stage7Sim.PositionRole(0)==ArenaRole.Jungle&&stage7Sim.PositionRole(4)==ArenaRole.Roam,
    "Authored roles activate economy without substituting class for position");
for(int team=0;team<2;team++)
{
    int j=team*5,l=j+1,r=j+4;
    Move7(j,new Vector2(-1,0));Move7(l,new Vector2(1,0));Move7(r,new Vector2(0,1.5f));
    int gj=e7.Gold(j),gl=e7.Gold(l),gr=e7.Gold(r);double xj=e7.Xp(j),xl=e7.Xp(l),xr=e7.Xp(r);
    stage7Sim.CreditEconomyCreep(1-team,Vector2.Zero,j,1f,1f,.65f,.2f);
    Check(GoldNear7(j,gj,0)&&XpNear7(j,xj,0)&&GoldNear7(l,gl,goldRule.creep_last_hit_gold)&&
        XpNear7(l,xl,xpRule.xp_creep)&&GoldNear7(r,gr,goldRule.creep_last_hit_gold*goldRule.roam_shared_fraction)&&
        XpNear7(r,xr,xpRule.xp_creep*goldRule.roam_shared_fraction),
        "Early jungle cannot steal shared lane payout; Roam income independent on both sides");
    gj=e7.Gold(j);gr=e7.Gold(r);xj=e7.Xp(j);xr=e7.Xp(r);
    stage7Sim.CreditEconomyCamp(j,Vector2.Zero);
    Check(GoldNear7(j,gj,goldRule.camp_last_hit_gold)&&XpNear7(j,xj,xpRule.xp_camp)&&
        GoldNear7(r,gr,goldRule.camp_last_hit_gold*goldRule.roam_shared_fraction)&&
        XpNear7(r,xr,xpRule.xp_camp*goldRule.roam_shared_fraction)&&e7.JungleStacks(j)==1,
        "Real camp reward, independent roam share and exactly one jungle stack");
    Move7(l,home7[l]);Move7(r,home7[r]);gj=e7.Gold(j);xj=e7.Xp(j);
    stage7Sim.CreditEconomyCreep(1-team,Vector2.Zero,j,1f,1f,.65f,.2f);
    Check(GoldNear7(j,gj,goldRule.creep_last_hit_gold*goldRule.jungle_solo_lane_fraction)&&
        XpNear7(j,xj,xpRule.xp_creep*goldRule.jungle_solo_lane_fraction),"Early solo jungler gets reduced minion reward");
    Move7(j,home7[j]);Move7(r,Vector2.Zero);gr=e7.Gold(r);xr=e7.Xp(r);
    stage7Sim.CreditEconomyCreep(1-team,Vector2.Zero,r,1f,1f,.65f,.2f);
    Check(GoldNear7(r,gr,goldRule.creep_last_hit_gold*goldRule.roam_solo_fraction)&&
        XpNear7(r,xr,xpRule.xp_creep*goldRule.roam_solo_fraction),"Roam solo penalty in first eight minutes");
    Move7(r,home7[r]);
}
Check(e7.JungleAdaptiveAttack(0)>0f&&e7.JungleStacks(4)==0,"Jungle blessing adds actual attack only to jungle role");
for(int i=0;i<50;i++)e7.CreditJungleStack(0);
Check(e7.JungleStacks(0)==goldRule.jungle_max_stacks&&
    Math.Abs(e7.Bonus(0).AttackDamage-e7.JungleAdaptiveAttack(0))<.001f,"Jungle blessing capped and applied to real stats");
int survivorGold=e7.Gold(1),foeGold=e7.Gold(6);double survivorXp=e7.Xp(1),foeXp=e7.Xp(6);
e7.GrantHeroKill(0,5,new[]{1,1,6,0,5,-1,99});
Check(GoldNear7(1,survivorGold,goldRule.hero_kill_gold*goldRule.assist_gold_fraction)&&
    e7.Xp(1)>survivorXp&&e7.Gold(6)==foeGold&&e7.Xp(6)==foeXp,
    "One valid assist earns gold and XP once; enemy/duplicate/invalid ignored");
// Equal income must not trigger the far-behind bonus; intentional, large
// team deficit should improve the actual kill payout without exceeding cap.
var bounty7=new MatchEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items"),Rules<MatchEconomy.BountyRules>("bounty")),4);
for(int i=0;i<4;i++){bounty7.Open(i,"assassin",i/2);bounty7.AssignMapRole(i,i%2==0?ArenaRole.Jungle:ArenaRole.Exp);}
int flat=bounty7.Gold(0);
bounty7.GrantHeroKill(0,2);
Check(bounty7.Gold(0)-flat==goldRule.hero_kill_gold&&bounty7.JungleStacks(0)==1,
    "Equal/small gold gap gives normal kill payout and one real jungle kill stack");
bounty7.GrantMapGold(2,10000);bounty7.GrantMapGold(3,10000);
flat=bounty7.Gold(0);
bounty7.GrantHeroKill(0,2);
Check(bounty7.Gold(0)-flat>goldRule.hero_kill_gold&&bounty7.Gold(0)-flat<=goldRule.hero_kill_gold*goldRule.bounty_gold_max,
    "Large gold deficit gives bounded actual comeback gold");
float earlyResp7=bounty7.RespawnSeconds(0,sec(100));
var legacy7=new MatchEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),1);
legacy7.Open(0,"assassin",0);legacy7.GrantXp(0,bounty7.Xp(0));
Check(Math.Abs(earlyResp7-legacy7.RespawnSeconds(0,sec(100))*goldRule.early_respawn_multiplier)<.001f&&
    Math.Abs(bounty7.RespawnSeconds(0,sec(1080))-legacy7.RespawnSeconds(0,sec(1080)))<.001f,
    "Respawn reduction is actual and limited to the first eighteen minutes");
int totalBefore=e7.TotalGold(0);int walletBefore=e7.Gold(0);
e7.GrantMapGold(0,1000);totalBefore=e7.TotalGold(0);walletBefore=e7.Gold(0);
int item7=e7.BotItem(0);
Check(stage7Sim.TryBuyItem(0,item7)&&e7.TotalGold(0)==totalBefore&&e7.Gold(0)<walletBefore,
    "Lifetime match gold is not confused with unspent wallet");
To7(sec(300));Move7(0,Vector2.Zero);Move7(1,new Vector2(1,0));
double x0=e7.Xp(0),x1=e7.Xp(1);
stage7Sim.CreditEconomyCreep(1,Vector2.Zero,0,1f,1f,.65f,.2f);
Check(e7.Xp(0)>x0&&e7.Xp(1)>x1,"Jungle restriction expires at five-minute boundary");
Move7(0,home7[0]);Move7(1,home7[1]);To7(sec(480));Move7(4,Vector2.Zero);
int g4=e7.Gold(4);double x4=e7.Xp(4);
stage7Sim.CreditEconomyCreep(1,Vector2.Zero,4,1f,1f,.65f,.2f);
Check(GoldNear7(4,g4,goldRule.creep_last_hit_gold)&&XpNear7(4,x4,xpRule.xp_creep),"Roam solo penalty expires at eight-minute boundary");
// Actual damage earns constrained roaming income, not repeated animation.
Move7(5,new Vector2(0,5));g4=e7.Gold(4);x4=e7.Xp(4);
To7(stage7Sim.TickIndex+sec(1));
Check(e7.Gold(4)-g4>=goldRule.roam_reveal_gold&&e7.Xp(4)-x4>=goldRule.roam_reveal_xp,
    "Sole Roam source earns scouting reward through real team vision");
Move7(5,new Vector2(0,2));g4=e7.Gold(4);x4=e7.Xp(4);
stage7Sim.Advance(Vector2.Zero,true);
Check(e7.Gold(4)>=g4+(int)goldRule.roam_damage_gold&&e7.Xp(4)>=x4+goldRule.roam_damage_xp,
    "Roam's applied hero hit earns configured damage income");
int firstDamageGold=e7.Gold(4);To7(stage7Sim.TickIndex+sec(1));stage7Sim.Advance(Vector2.Zero,true);
Check(e7.Gold(4)-firstDamageGold<=2,"Repeat hit inside cooldown does not pay another damage reward");
Move7(5,home7[5]);Move7(4,home7[4]);
foreach(int team in new[]{0,1})foreach(int hero in Enumerable.Range(team*5,5))
    Check(Vector2.Distance(home7[hero],(team==0?-1f:1f)*new Vector2(coreX,core))<=stage7Recall.FountainRadius,
        "All actual spawn slots inside own recovery zone");
stage7Sim.ApplyLaneDamage(4,300f,1);float h7=stage7Sim.PlayerAt(4).Health;
To7(stage7Sim.TickIndex+sec(1));
Check(stage7Sim.PlayerAt(4).Health>h7&&stage7Sim.PlayerAt(4).Health<=stage7Sim.MaxHealth(4),
    "Actual fountain restores damaged ally without overheal");
stage7Sim.ApplyLaneDamage(4,100000f,1);uint resp7=stage7Sim.PlayerAt(4).RespawnAt;
To7(resp7-1);Check(!stage7Sim.PlayerAt(4).Alive,"No early respawn");
To7(resp7);Check(stage7Sim.PlayerAt(4).Alive&&stage7Sim.PlayerAt(4).Health==stage7Sim.MaxHealth(4)&&
    Vector2.Distance(stage7Sim.PlayerAt(4).Hero.Position,home7[4])<.001,"Actual respawn uses own spawn at exact timer and full health");
// A real core hit concludes the match, after which all economy/commands stop.
int endCore=buildings.FindIndex(b=>b.Team==1&&b.IsCore);
Check(stage7Lanes.Objectives.Hit(endCore,0,100000f,true,true,stage7Sim.TickIndex)>0&&stage7Sim.Ended,
    "Core destruction determines a real winner");
stage7Sim.Advance(Vector2.Zero,false);
var final7=stage7Sim.FinalResult!;
Check(final7!=null&&final7.CoreDestroyed&&final7.Winner==0&&final7.Players.Count==10&&e7.Frozen&&
    final7.Players[4].Gold==e7.TotalGold(4)&&final7.Players[4].Deaths>=1,"One immutable final match snapshot");
string digest7=stage7Sim.ReplayDigest();uint tick7=stage7Sim.TickIndex;
e7.GrantMapGold(4,1000);e7.GrantXp(4,5000);e7.Advance(tick7+900);
stage7Sim.ApplyLaneDamage(4,100000,1);
Check(!stage7Sim.TryRetribution(0)&&!stage7Sim.TryBuyItem(4,7)&&!stage7Sim.TrySendTacticalSignal(4,TacticalSignalKind.Attack,Vector2.Zero),
    "Ended match refuses further player actions");
stage7Sim.Advance(Vector2.One,true);
Check(ReferenceEquals(final7,stage7Sim.FinalResult)&&stage7Sim.TickIndex==tick7&&stage7Sim.ReplayDigest()==digest7,
    "Ended combat, rewards, result and digest cannot mutate");

// Stage08 explicit skill object policy is exercised through real casts and
// lane/neutral HP; ordinary projectiles cannot be free turret damage.
(OfflineSkirmish Fight,MatchMotion Motion,LaneCombat Lanes) Ability8(string hero,bool waves=false,OfflineSkirmish.KitSpec? kitOverride=null)
{
    var m=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
    var c=Rules<LaneCombat.CreepData>("creep");c.enabled=waves;c.move_speed=0;c.attack_damage=0;c.first_wave_sec=1f/MatchMotion.TickRate;
    var d=new LaneCombat.DefenseData{gates=false,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
    var l=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),c,d,d,core,routes);
    var f=new OfflineSkirmish(m,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
        5f,0f,30f,60f,lanes:l,kits:new Dictionary<int,OfflineSkirmish.KitSpec>{{1,kitOverride??Rules<OfflineSkirmish.KitSpec>("hero_"+hero)}});
    f.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
    f.EnableCombatAudit();
    return(f,m,l);
}
void Move8(MatchMotion m,int hero,Vector2 point)
{
    var direction=point-m.HeroAt(hero).Position;
    if(direction.LengthSquared()>0f)m.DashHero(hero,Vector2.Normalize(direction),direction.Length());
}
foreach(var hero in new[]{"iskra","gorn"})
{
    var (f,m,l)=Ability8(hero);
    int target=otherOuter;
    var b=l.Objectives.BuildingAt(target);float before=b.Health;
    // Near enemy turret, no wave or hero in projectile path.
    Vector2 offset=Vector2.Normalize(b.Position)*-4f;
    Move8(m,0,b.Position+offset);
    Vector2 aim=b.Position-m.HeroAt(0).Position;
    f.Advance(Vector2.Zero,false,extraSkill:1,extraAim:aim);
    for(int tick=0;tick<45;tick++)f.Advance(Vector2.Zero,false);
    Check(f.HeroSkillCue(0,1)>0&& (hero=="gorn"?l.Objectives.BuildingAt(target).Health<before:
        l.Objectives.BuildingAt(target).Health==before),
        "Explicit authored siege hammer can hit turret; ordinary Iskra projectile cannot");
    Check(hero=="gorn"?f.CombatAuditAt(0).BuildingDamage>0:f.CombatAuditAt(0).BuildingDamage==0,
        "Audit credits only actually applied structure damage");
}
var (area8,areaMotion8,areaLanes8)=Ability8("iskra",true);
area8.Advance(Vector2.Zero,false);
Move8(areaMotion8,0,new Vector2(-4,0));
var target8=areaLanes8.Creeps.First(c=>c.Team==1);
target8.Position=Vector2.Zero;
float areaBefore=target8.Health;
Vector2 aim8=(target8.Position-areaMotion8.HeroAt(0).Position)/10f;
area8.Advance(Vector2.Zero,false,extraSkill:3,extraAim:aim8);
for(int tick=0;tick<60;tick++)area8.Advance(Vector2.Zero,false);
Check(area8.HeroSkillCue(0,3)>0&&target8.Health<areaBefore&&area8.CombatAuditAt(0).MinionDamage>0,
    "Real area skill damages lane minion and records actual minion contribution");
var (lock8,lockMotion8,lockLanes8)=Ability8("iskra",true);
lock8.Advance(Vector2.Zero,false);
Move8(lockMotion8,0,new Vector2(-4,0));
var aimed8=lockLanes8.Creeps.First(c=>c.Team==1);
aimed8.Position=Vector2.Zero;
float lockBefore=aimed8.Health;
lock8.Advance(Vector2.Zero,false,extraSkill:2,extraAim:-Vector2.UnitX);
Check(lock8.HeroSkillCue(0,2)==0&&aimed8.Health==lockBefore,"Directed unit skill cannot silently lock behind aim");
lock8.Advance(Vector2.Zero,false,extraSkill:2,extraAim:Vector2.UnitX);
Check(lock8.HeroSkillCue(0,2)>0&&aimed8.Health<lockBefore&&aimed8.StunnedUntil>lock8.TickIndex,
    "Visible minion is a real allowed target and receives actual control");
var (heroOnly8,heroOnlyMotion8,heroOnlyLanes8)=Ability8("tikhon",true);
heroOnly8.Advance(Vector2.Zero,false);Move8(heroOnlyMotion8,0,new Vector2(-4,0));
var noTarget8=heroOnlyLanes8.Creeps.First(c=>c.Team==1);noTarget8.Position=Vector2.Zero;
float onlyBefore8=noTarget8.Health;
heroOnly8.Advance(Vector2.Zero,false,extraSkill:3,extraAim:Vector2.UnitX);
Check(heroOnly8.HeroSkillCue(0,3)==0&&noTarget8.Health==onlyBefore8,
    "Explicit hero-only targeted control cannot target minions");

var (verdict8,verdictMotion8,verdictLanes8)=Ability8("granit");
Move8(verdictMotion8,0,Vector2.Zero);Move8(verdictMotion8,5,new Vector2(1.5f,0));
float xBefore8=verdictMotion8.HeroAt(5).Position.X;
var verdictSpec8=Rules<OfflineSkirmish.KitSpec>("hero_granit").skills[2];
float verdictHp8=verdict8.PlayerAt(5).Health;
verdict8.Advance(Vector2.Zero,false,extraSkill:3,extraAim:Vector2.UnitX);
Check(verdict8.PlayerAt(5).Health==verdictHp8,"Gromhard verdict respects windup before first hit");
for(int k=0;k<26;k++)verdict8.Advance(Vector2.Zero,false);
float pulled8=verdictMotion8.HeroAt(5).Position.X;
Check(Math.Abs(xBefore8-pulled8-Math.Abs(verdictSpec8.map_forced_distance))<.02f&&
    verdictMotion8.IsBodyLegal(verdictMotion8.HeroAt(5).Position,.5f)&&verdict8.PlayerAt(5).Health<verdictHp8,
    "Actual Gromhard verdict pulls once on first impact rather than every damage tick");
for(int k=0;k<30;k++)verdict8.Advance(Vector2.Zero,false);
Check(Math.Abs(verdictMotion8.HeroAt(5).Position.X-pulled8)<.001f,"Three-hit verdict cannot repeatedly displace a hero");
var (pull8,pullMotion8,pullLanes8)=Ability8("gorn");
Move8(pullMotion8,0,new Vector2(-3,0));Move8(pullMotion8,5,new Vector2(2,0));
float xPull8=pullMotion8.HeroAt(5).Position.X;
pull8.Advance(Vector2.Zero,false,extraSkill:3,extraAim:new Vector2(.5f,0));
for(int k=0;k<24;k++)pull8.Advance(Vector2.Zero,false);
Check(xPull8-pullMotion8.HeroAt(5).Position.X>.5f&&xPull8-pullMotion8.HeroAt(5).Position.X<.8f,
    "Actual Gorn area pulls a target toward the center once");
var start8=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var hStart8=start8.HeroAt(0);var inward8=Vector2.Normalize(-hStart8.Position);
var wall8center=hStart8.Position+inward8*2f;
var wall8=new MatchMotion(lockRoster,new[]{new MapMotion.Circle(wall8center,.5f)},fieldHalf,.5f,spawnZ,1.6f,spawnX);
wall8.EnableConstrainedMap();
wall8.ForceHero(0,inward8,4f);
Check(Vector2.Distance(hStart8.Position,wall8.HeroAt(0).Position)<1.01f&&wall8.IsBodyLegal(wall8.HeroAt(0).Position,.5f)&&
    wall8.HeroAt(0).Facing==hStart8.Facing,"Forced movement stops before real wall and preserves facing");
var (stealth8,stealthMotion8,stealthLanes8)=Ability8("mgla");
Move8(stealthMotion8,0,Vector2.Zero);Move8(stealthMotion8,5,new Vector2(2,0));
Check(stealth8.CanSeeHero(1,0),"Enemy normally sees nearby assassin");
stealth8.Advance(Vector2.Zero,false,extraSkill:3);
Check(stealth8.HeroVisibility(1,0)==OfflineSkirmish.VisibilityState.Invisible,"Actual authored cloak hides assassin on cast");
for(int k=0;k<40;k++)stealth8.Advance(Vector2.Zero,false);
Check(stealth8.CanSeeHero(1,0),"Actual cloak expires and normal visibility returns");

// The group healing budget is measured from real applied HP, not a
// UI label or a blanket nerf to single-target support.
var (heal8,healMotion8,healLanes8)=Ability8("tikhon");
for(int j=0;j<3;j++){Move8(healMotion8,j,new Vector2(j-1,0));heal8.ApplyLaneDamage(j,500f,1);}
float beforeHeal8=Enumerable.Range(0,3).Sum(j=>heal8.PlayerAt(j).Health);
heal8.Advance(Vector2.Zero,false,extraSkill:1);
float cured8=Enumerable.Range(0,3).Sum(j=>heal8.PlayerAt(j).Health)-beforeHeal8;
var tikhonHeal8=Rules<OfflineSkirmish.KitSpec>("hero_tikhon").skills[0];
Check(Math.Abs(cured8-tikhonHeal8.amount*tikhonHeal8.map_heal_budget)<.01&&
    Math.Abs(heal8.CombatAuditAt(0).Heal-cured8)<.01,"Real group healing shares its bounded pool");
var (soloHeal8,soloMotion8,soloLanes8)=Ability8("tikhon");
Move8(soloMotion8,0,Vector2.Zero);soloHeal8.ApplyLaneDamage(0,500f,1);
float beforeSolo8=soloHeal8.PlayerAt(0).Health;
soloHeal8.Advance(Vector2.Zero,false,extraSkill:1);
Check(Math.Abs(soloHeal8.PlayerAt(0).Health-beforeSolo8-tikhonHeal8.amount)<.01,
    "A lone wounded ally still receives the full original heal");
// Skill objects are real simulation state; temporary collision is visible to
// every player as public geometry, never a hidden caster coordinate.
var (barrier8,barrierMotion8,barrierLanes8)=Ability8("gorn");
Move8(barrierMotion8,0,new Vector2(-5,0));
barrier8.Advance(Vector2.Zero,false,extraSkill:3,extraAim:new Vector2(.5f,0));
for(int k=0;k<12;k++)barrier8.Advance(Vector2.Zero,false);
Check(barrier8.MapBarrierCount==1&&barrier8.HeroSkillCue(0,3)>0,"Actual Gorn cast creates a temporary visible solid barrier on free ground");
var body8=barrier8.MapBarrierAt(0);var startBarrier8=barrierMotion8.HeroAt(0);
var stop8=barrierMotion8.DashDestination(0,Vector2.UnitX,7f,MapMotion.AbilityTravel.GroundStop);
var teleport8=barrierMotion8.DashDestination(0,Vector2.UnitX,7f,MapMotion.AbilityTravel.Teleport);
Check(stop8.X<body8.Position.X-body8.Radius&&teleport8.X>body8.Position.X+body8.Radius&&
    barrierMotion8.IsBodyLegal(stop8,startBarrier8.Spec.BodyRadius)&&barrierMotion8.IsBodyLegal(teleport8,startBarrier8.Spec.BodyRadius),
    "Normal motion stops at temporary geometry; explicitly permitted teleport crosses to legal endpoint");
while(barrier8.TickIndex<body8.ExpiresAt-1)barrier8.Advance(Vector2.Zero,false);
Check(barrier8.MapBarrierCount==1,"Temporary geometry persists until exact tick");
barrier8.Advance(Vector2.Zero,false);
Check(barrier8.MapBarrierCount==0&&barrierMotion8.DashDestination(0,Vector2.UnitX,7f,MapMotion.AbilityTravel.GroundStop).X>body8.Position.X,
    "Temporary geometry expires and navigation opens");
var (blocked8,blockedMotion8,blockedLanes8)=Ability8("gorn");
Move8(blockedMotion8,0,new Vector2(-5,0));Move8(blockedMotion8,5,new Vector2(-1,0));
blocked8.Advance(Vector2.Zero,false,extraSkill:3,extraAim:new Vector2(.5f,0));
for(int k=0;k<13;k++)blocked8.Advance(Vector2.Zero,false);
Check(blocked8.MapBarrierCount==0&&blocked8.HeroSkillCue(0,3)>0&&blockedMotion8.IsBodyLegal(blockedMotion8.HeroAt(5).Position,.5f),
    "Occupied geometry is rejected without suppressing valid damage field");
// Dynamic geometry survives permanent tower colliders being removed.
var geom8=new MatchMotion(lockRoster,new[]{new MapMotion.Circle(new Vector2(6,0),1,new MapMotion.ObstacleRules{is_destructible=true})},fieldHalf,.5f,spawnZ,1.6f,spawnX);
geom8.EnableConstrainedMap();
Check(geom8.TryAddTemporaryBarrier(new MapMotion.Circle(Vector2.Zero,1),30,0),"Legal temporary collider accepted");
geom8.RemoveObstacle(new Vector2(6,0),1);
Check(geom8.TemporaryBarriers.Count==1&&!geom8.IsBodyLegal(Vector2.Zero,.5f)&&geom8.IsBodyLegal(new Vector2(6,0),.5f),
    "Destroying permanent building keeps active temporary collider");
geom8.ExpireTemporaryBarriers(30);
Check(geom8.IsBodyLegal(Vector2.Zero,.5f),"Collider removal restores exact legal geometry");
// Separate flight channel: flight over low wall but not teleport or leap
// unless each rule is independently enabled.
var flightRules8=new MapMotion.ObstacleRules{allows_flight=true};
var flightObstacles8=new[]{new MapMotion.Circle(Vector2.Zero,1,flightRules8)};
Vector2 FlightDest8(MapMotion.AbilityTravel travel)=>MapMotion.AbilityDestination(new Vector2(-3,0),Vector2.UnitX,6,.5f,flightObstacles8,new Vector2(10),.5f,travel);
Check(FlightDest8(MapMotion.AbilityTravel.Flight).X>2.9f&&FlightDest8(MapMotion.AbilityTravel.Teleport).X<0&&
    FlightDest8(MapMotion.AbilityTravel.Leap).X<0&&FlightDest8(MapMotion.AbilityTravel.GroundStop).X<0,
    "Flight has independent crossing policy and legal end; no unrestricted teleport");
// Trap arms, grants configured team sight independent of the caster, then
// only an enemy hero physically entering it starts the original effect.
var (trap8,trapMotion8,trapLanes8)=Ability8("omela");
Move8(trapMotion8,0,new Vector2(-5,0));
trap8.Advance(Vector2.Zero,false,extraSkill:2,extraAim:new Vector2(.5f,0));
for(int k=0;k<13;k++)trap8.Advance(Vector2.Zero,false);
Check(trap8.KitFieldCount==1&&trap8.KitFieldArmed(0)&&!trap8.KitFieldDealingDamage(0),
    "Trap is armed but does not deal damage without an enemy hero");
Move8(trapMotion8,0,new Vector2(-13,-12));Move8(trapMotion8,5,new Vector2(1,0));
float trapBefore8=trap8.PlayerAt(5).Health;
Check(trap8.CanSeeHero(0,5),"Armed scouting trap is actual vision source away from caster");
trap8.Advance(Vector2.Zero,false);
Check(!trap8.KitFieldArmed(0)&&trap8.KitFieldDealingDamage(0)&&trap8.PlayerAt(5).Health<trapBefore8,
    "Enemy entry triggers real damage and root once");
uint startedTrap8=trap8.KitFieldAt(0).StartsAt;
for(int k=0;k<10;k++)trap8.Advance(Vector2.Zero,false);
Check(trap8.KitFieldAt(0).StartsAt==startedTrap8,"Standing in trap cannot trigger again");
for(int k=0;k<50;k++)trap8.Advance(Vector2.Zero,false);
Check(trap8.KitFieldCount==0,"Triggered trap is removed after actual effect");
var (idleTrap8,idleTrapMotion8,idleTrapLanes8)=Ability8("omela");
Move8(idleTrapMotion8,0,new Vector2(-5,0));
idleTrap8.Advance(Vector2.Zero,false,extraSkill:2,extraAim:new Vector2(.5f,0));
for(int tick=0;tick<200;tick++)idleTrap8.Advance(Vector2.Zero,false);
Check(idleTrap8.KitFieldCount==0&&idleTrap8.CombatAuditAt(0).MinionDamage==0,"Unused trap expires without phantom damage");
// Real summon uses the existing lane unit health/targeting layer, follows
// assigned owner, deals damage only to visible enemies and expires without
// a duplicated lane reward.
var (summon8,summonMotion8,summonLanes8)=Ability8("strizh");
summon8.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    lockRoster.ToDictionary(h=>h.Id,h=>"marksman"),core,4.5f,coreX:coreX);
Move8(summonMotion8,0,Vector2.Zero);
summon8.Advance(Vector2.Zero,false,extraSkill:3);
var pet8=summonLanes8.Creeps.Single(c=>c.IsSummon);
Check(pet8.SummonOwner==0&&pet8.Health>0&&pet8.SummonSight>0&&summonMotion8.IsBodyLegal(pet8.Position,pet8.BodyRadius),
    "Actual Strizh cast creates legal attackable scouting summon");
Vector2 petStart8=pet8.Position;
Move8(summonMotion8,0,new Vector2(-4,0));
for(int k=0;k<20;k++)summon8.Advance(Vector2.Zero,false);
Check(Vector2.DistanceSquared(pet8.Position,petStart8)>.2f&&summonMotion8.IsBodyLegal(pet8.Position,pet8.BodyRadius),
    "Summon actually follows its owner on legal terrain");
Move8(summonMotion8,5,summonMotion8.HeroAt(0).Position+new Vector2(0,1.5f));
float petVictim8=summon8.PlayerAt(5).Health;
for(int k=0;k<55;k++)summon8.Advance(Vector2.Zero,false);
Check(pet8.AttackTick>0&&summon8.PlayerAt(5).Health<petVictim8,"Summon attacks a visible enemy with actual HP loss");
int goldPet8=summon8.Economy!.Gold(5);double xpPet8=summon8.Economy.Xp(5);
summonLanes8.DamageCreep(pet8,100000f,5,summon8);summonLanes8.FlushEconomy(summon8);
Check(!summonLanes8.Creeps.Any(c=>c.IsSummon)&&summon8.Economy.Gold(5)==goldPet8&&summon8.Economy.Xp(5)==xpPet8,
    "A slain summon is attackable but cannot pay normal wave gold or XP");
var (expiryPet8,expiryMotion8,expiryLanes8)=Ability8("strizh");
Move8(expiryMotion8,0,Vector2.Zero);
expiryPet8.Advance(Vector2.Zero,false,extraSkill:3);
var expiryUnit8=expiryLanes8.Creeps.Single(c=>c.IsSummon);
while(expiryPet8.TickIndex<expiryUnit8.SummonExpiresAt)expiryPet8.Advance(Vector2.Zero,false);
Check(!expiryLanes8.Creeps.Any(c=>c.IsSummon),"Summon expiry removes combat and scouting source on exact tick");

float TravelCast8(string mode,bool allowFlight,bool allowTeleport)
{
    var m=new MatchMotion(lockRoster,new[]{new MapMotion.Circle(Vector2.Zero,1,new MapMotion.ObstacleRules
    {allows_flight=allowFlight,allows_teleport=allowTeleport})},fieldHalf,.5f,spawnZ,1.6f,spawnX);
    var c=Rules<LaneCombat.CreepData>("creep");c.enabled=false;
    var d=new LaneCombat.DefenseData{gates=false,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
    var l=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),c,d,d,core,routes);
    var skill=Rules<OfflineSkirmish.KitSpec>("hero_lada");skill.skills[0].movement_mode=mode;
    var f=new OfflineSkirmish(m,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
        5f,0f,30f,60f,lanes:l,kits:new Dictionary<int,OfflineSkirmish.KitSpec>{{1,skill}});
    f.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
    Move8(m,0,new Vector2(-3,0));
    f.Advance(Vector2.Zero,false,extraSkill:1,extraAim:Vector2.UnitX);
    Check(f.HeroSkillCue(0,1)>0&&m.IsBodyLegal(m.HeroAt(0).Position,m.HeroAt(0).Spec.BodyRadius),
        "Actual configured flight/teleport skill lands at a legal point");
    return m.HeroAt(0).Position.X;
}
Check(TravelCast8("flight",true,false)>0&&TravelCast8("flight",false,true)<0&&
    TravelCast8("teleport",false,true)>0&&TravelCast8("teleport",true,false)<0,
    "Real cast mode obeys independent flight and teleport rules");

var signalRoster8=lockRoster.Select(h=>new MatchMotion.HeroSpec(h.Id,h.Team,h.Slot,h.MaxHealth,4f,h.BodyRadius)).ToArray();
var signalMotion8=new MatchMotion(signalRoster8,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var sw8=Rules<LaneCombat.CreepData>("creep");sw8.enabled=false;
var sd8=new LaneCombat.DefenseData{gates=false,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
var signalLanes8=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),sw8,sd8,sd8,core,routes);
var signal8=new OfflineSkirmish(signalMotion8,1,signalRoster8.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5,0,30,60,lanes:signalLanes8);
var signalClasses8=new[]{"mage","fighter","marksman","assassin","support"};
signal8.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    signalRoster8.ToDictionary(h=>h.Id,h=>signalClasses8[(h.Id-1)%5]),core,4.5f,coreX:coreX);
signal8.ConfigureMapRoles(60,15,3);signal8.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true);
signal8.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
Move8(signalMotion8,0,new Vector2(-4,-2));Move8(signalMotion8,1,new Vector2(-3,0));Move8(signalMotion8,2,new Vector2(-4,1));
float signalDist8=signalMotion8.HeroAt(1).Position.Length();
Check(signal8.TrySendTacticalSignal(0,TacticalSignalKind.Attack,Vector2.Zero),"Actual human pings attack point");
signal8.Advance(Vector2.Zero,false);
Check(signal8.Intent(1)==OfflineSkirmish.BotIntent.Signal&&signal8.Intent(2)==OfflineSkirmish.BotIntent.Signal&&
    signalMotion8.HeroAt(1).Position.Length()<signalDist8,"Two eligible allied bots actually approach attack ping");
Check(!Enumerable.Range(5,5).Any(i=>signal8.Intent(i)==OfflineSkirmish.BotIntent.Signal),
    "Enemy bots never react to private allied signal");
for(int k=0;k<31;k++)signal8.Advance(Vector2.Zero,false);
Check(signal8.TrySendTacticalSignal(0,TacticalSignalKind.Retreat,signalMotion8.HeroAt(1).Position),
    "Actual human can replace tactical direction after cooldown");
float beforeHome8=Vector2.Distance(signalMotion8.HeroAt(1).Position,new Vector2(-coreX,-core));
signal8.Advance(Vector2.Zero,false);
Check(signal8.Intent(1)==OfflineSkirmish.BotIntent.Retreat&&
    Vector2.Distance(signalMotion8.HeroAt(1).Position,new Vector2(-coreX,-core))<beforeHome8,
    "Allied bot retreats toward safe base in response to real signal");
// Armed trap visibility is independent of caster; placement does not leak
// or choose enemy targets before a physical trigger.
var (shadowPet8,shadowMotion8,shadowLanes8)=Ability8("strizh");
shadowPet8.ConfigureBrush(new[]{new OfflineSkirmish.Brush(Vector2.Zero,new Vector2(1.3f,1.3f),1),
    new OfflineSkirmish.Brush(new Vector2(1.9f,0),new Vector2(.5f,.5f),2)},1.5f,heroVision,creepVision);
Move8(shadowMotion8,0,new Vector2(-4,0));Move8(shadowMotion8,5,Vector2.Zero);
shadowPet8.Advance(Vector2.Zero,false,extraSkill:3);
var shadowUnit8=shadowLanes8.Creeps.Single(c=>c.IsSummon);
float hiddenHp8=shadowPet8.PlayerAt(5).Health;
for(int k=0;k<25;k++)shadowPet8.Advance(Vector2.Zero,false);
Check(!shadowPet8.CanSeeHero(0,5)&&shadowPet8.PlayerAt(5).Health==hiddenHp8&&shadowUnit8.AttackTick==0,
    "Summon cannot acquire a hidden enemy through brush");
shadowUnit8.Position=new Vector2(1.9f,0);
Check(shadowUnit8.SummonSight>1.9f && !shadowPet8.CanSeeHero(0,5),"Scout cannot reveal the neighbouring brush");
shadowUnit8.Position=new Vector2(.98f,0);
Check(!shadowPet8.InBrush(0) && shadowPet8.CanSeeHero(0,5),"Living scouting summon in same brush supplies team vision");
shadowUnit8.Position=new Vector2(1.36f,0);
Check(!shadowPet8.CanSeeHero(0,5),"Summon leaving brush loses that sight immediately");
shadowPet8.ApplyLaneDamage(0,100000f,1);
shadowPet8.Advance(Vector2.Zero,false);
Check(!shadowLanes8.Creeps.Any(c=>c.IsSummon),"Owner death removes summoned fighting and vision source");

// Retain the general ally-shield contract even though the new Granit
// loadout no longer uses Stone Skin. Configure a test-only guard fixture
// from Gorn's still-authored self shield.
var guardSpec8=Rules<OfflineSkirmish.KitSpec>("hero_gorn");
var ward8=guardSpec8.skills[1];
ward8.map_guard_ally_fraction=.5f;ward8.map_guard_ally_range=5f;
var (guard8,guardMotion8,guardLanes8)=Ability8("gorn",kitOverride:guardSpec8);
Move8(guardMotion8,0,Vector2.Zero);Move8(guardMotion8,1,new Vector2(2,0));
guard8.ApplyLaneDamage(1,250f,1);
guard8.Advance(Vector2.Zero,false,extraSkill:2);
 Check(Math.Abs(guard8.PlayerAt(0).Shield-ward8.amount)<.01f&&
    Math.Abs(guard8.PlayerAt(1).Shield-ward8.amount*ward8.map_guard_ally_fraction)<.01f,
    "Configured guard protects the caster and weakest nearby ally with bounded separate shield");
float guardAllyHP8=guard8.PlayerAt(1).Health;
guard8.ApplyLaneDamage(1,50f,1);
Check(guard8.PlayerAt(1).Health==guardAllyHP8&&guard8.CombatAuditAt(0).ShieldAbsorbed>=50f,
    "Auxiliary shield absorbs real damage and credits the guarding hero");

// Stationary fixture faces down, but a basic lands on the enemy above.
// Check the fourth-hit sector against real opponents on both sides.
var (cleave12,poseMotion12,_)=Ability8("ratibor");
cleave12.EnableSkillVisuals(cleave12.LocalTeam);
Move8(poseMotion12,0,Vector2.Zero);
Move8(poseMotion12,5,new Vector2(0f,.42f));
Move8(poseMotion12,6,new Vector2(.6f,1.35f));
Move8(poseMotion12,7,new Vector2(0f,-1.5f));
poseMotion12.FaceHero(0,-Vector2.UnitY);
float front12=cleave12.PlayerAt(6).Health, back12=cleave12.PlayerAt(7).Health;
cleave12.Advance(Vector2.Zero,true);
Check(cleave12.TryContactFacing(0,out float face12,out bool wasCast12)&&!wasCast12&&
    MathF.Abs(face12-MathF.PI*.5f)<.01f&&poseMotion12.HeroAt(0).Facing<0,
    "Contact animation points at visible target without rotating movement");
cleave12.Advance(Vector2.Zero,false);
Check(!cleave12.TryContactFacing(0,out _,out _),"Contact is never replayed on an idle tick");
while(cleave12.TickIndex<90)cleave12.Advance(Vector2.Zero,true);
Check(cleave12.PlayerAt(6).Health==front12&&cleave12.PlayerAt(7).Health==back12,
    "First three attacks do not hit bystanders");
cleave12.Advance(Vector2.Zero,true);
Check(cleave12.PlayerAt(6).Health<front12&&cleave12.PlayerAt(7).Health==back12,
    "Real Ratibor fourth hit cleaves the struck side while retreating");

var (charge8,chargeMotion8,chargeLanes8)=Ability8("ratibor");
Move8(chargeMotion8,0,new Vector2(-3,0));Move8(chargeMotion8,5,Vector2.Zero);
Check(charge8.TryAimPreview(2,Vector2.UnitX,out var chargeEnd8,out _)&&chargeEnd8.X<0&&chargeEnd8.X>-1.2f,
    "Visible enemy contact is reflected in actual charge preview");
float chargeTargetHP8=charge8.PlayerAt(5).Health;
charge8.Advance(Vector2.Zero,false,extraSkill:2,extraAim:Vector2.UnitX);
Check(charge8.HeroSkillCue(0,2)>0&&Vector2.Distance(chargeMotion8.HeroAt(0).Position,chargeEnd8)<.01f&&
    charge8.PlayerAt(5).Health<chargeTargetHP8&&charge8.VisualStatus(5).HasFlag(OfflineSkirmish.KitVisualStatus.Stun),
    "Actual Ratibor charge stops at contact and delivers its real damage and stun");
var (blindCharge8,blindChargeMotion8,blindChargeLanes8)=Ability8("ratibor");
blindCharge8.ConfigureBrush(new[]{new OfflineSkirmish.Brush(Vector2.Zero,new Vector2(1.25f,1.25f),3)},1.5f,heroVision,creepVision);
Move8(blindChargeMotion8,0,new Vector2(-3,0));Move8(blindChargeMotion8,5,Vector2.Zero);
Check(!blindCharge8.CanSeeHero(0,5)&&blindCharge8.TryAimPreview(2,Vector2.UnitX,out var blindEnd8,out _)&&blindEnd8.X>1f,
    "Aim preview does not leak hidden contact");
blindCharge8.Advance(Vector2.Zero,false,extraSkill:2,extraAim:Vector2.UnitX);
Check(blindChargeMotion8.HeroAt(0).Position.X<0&&blindCharge8.PlayerAt(5).Health<blindCharge8.MaxHealth(5),
    "A blind manually aimed charge may physically collide without automatic targeting");

Check(signal8.AlternateMapCombat&&signal8.AlternateMapCreepOrder,
    "Authored map alternates resolution order of heroes and creeps");
var reverseMotion=new MatchMotion(signalRoster8,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var reverseLanes=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),sw8,sd8,sd8,core,routes);
var reverseFight=new OfflineSkirmish(reverseMotion,1,signalRoster8.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5,0,30,60,lanes:reverseLanes);
reverseFight.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true,reverseInitiative:true);
for (uint tick=0;tick<signal8.TickIndex;tick++) reverseFight.Advance(Vector2.Zero,false);
int redPriority8=0,bluePriority8=0;
for(int i=0;i<64;i++)
{
    Check(signal8.TickIndex==reverseFight.TickIndex && signal8.RedFirst!=reverseFight.RedFirst,
        "Counterfactual flips every initiative tick without changing seed");
    reverseFight.Advance(Vector2.Zero,false);
    if(signal8.RedFirst)redPriority8++;else bluePriority8++;
    signal8.Advance(Vector2.Zero,false);
}
Check(redPriority8==32&&bluePriority8==32,"The deterministic combat schedule gives equal first-side priority");
var patrolMotion16=new MatchMotion(signalRoster8,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);

var patrolLanes16=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),sw8,independentTower,sd8,core,routes);
var patrol16=new OfflineSkirmish(patrolMotion16,1,signalRoster8.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
    5,0,30,60,lanes:patrolLanes16);
patrol16.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    signalRoster8.ToDictionary(h=>h.Id,h=>signalClasses8[(h.Id-1)%5]),core,4.5f,coreX:coreX);
patrol16.ConfigureMapRoles(60,15,3);patrol16.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true);
var response16=Rules<OfflineSkirmish.TacticsRules>("bot");
int roam16=Enumerable.Range(0,5).Single(i=>patrol16.PositionRole(i)==ArenaRole.Roam);
int gold16=Enumerable.Range(0,5).Single(i=>patrol16.PositionRole(i)==ArenaRole.Gold);
Move8(patrolMotion16,roam16,new Vector2(-1,0));
Move8(patrolMotion16,gold16,new Vector2(-1,-1));
patrol16.ConfigureBrush(new[]{new OfflineSkirmish.Brush(Vector2.One,Vector2.One),
    new OfflineSkirmish.Brush(new Vector2(-2,-2),Vector2.One)},1.5f,heroVision,creepVision);
Check(patrol16.EscortCover(roam16,gold16,response16)==Vector2.One &&
    patrol16.EscortCover(gold16,roam16,response16)==null && patrol16.EscortCover(roam16,5,response16)==null,
    "Roamer screens the gold laner in forward cover without needing an enemy target");
Move8(patrolMotion16,gold16,new Vector2(-12,-12));
Check(patrol16.EscortCover(roam16,gold16,response16)==null,"Roamer releases cover after the ally leaves");
var outer16=buildings.First(b=>b.Team==0&&!b.IsCore && !b.Inner);
var dir16=Vector2.Normalize(-outer16.Position);
for(int i=0;i<5;i++)Move8(patrolMotion16,i,new Vector2(-spawnX,-spawnZ));
Move8(patrolMotion16,roam16,outer16.Position+dir16*10f);
Move8(patrolMotion16,5,outer16.Position+dir16);
Check(patrol16.TryGuardLane(roam16,response16,out var defend16) && defend16==patrolMotion16.HeroAt(5).Position,
    "Available roamer responds to a visible attacker on an unattended tower");
Move8(patrolMotion16,gold16,outer16.Position+dir16*2);
Check(!patrol16.TryGuardLane(roam16,response16,out _),"An ally at the tower prevents a redundant rotation");
foreach(string tank8 in new[]{"granit","ratibor"})
{
    var (group8,groupMotion8,groupLanes8)=Ability8(tank8);
    var spec8=Rules<OfflineSkirmish.KitSpec>("hero_"+tank8);
    Move8(groupMotion8,0,Vector2.Zero);Move8(groupMotion8,1,new Vector2(2,0));
    float hpGroup8=group8.PlayerAt(0).Health;
    group8.ApplySummonDamage(0,100f,1,5);
    Check(Math.Abs(hpGroup8-group8.PlayerAt(0).Health-100f*(1f-spec8.map_group_guard_reduction))<.01f&&
        Math.Abs(group8.CombatAuditAt(0).GuardPrevented-100f*spec8.map_group_guard_reduction)<.01f&&group8.TeamGuardActive(0),
        "Grouped frontline passive reduces real enemy-hero damage and records prevented amount");
    hpGroup8=group8.PlayerAt(0).Health;
    group8.ApplyLaneDamage(0,100f,1);
    Check(Math.Abs(hpGroup8-group8.PlayerAt(0).Health-100f)<.01f,"Hero guard does not grant free tower diving protection");
    Move8(groupMotion8,1,new Vector2(-14,-14));hpGroup8=group8.PlayerAt(0).Health;
    group8.ApplySummonDamage(0,100f,1,5);
    Check(!group8.TeamGuardActive(0)&&Math.Abs(hpGroup8-group8.PlayerAt(0).Health-100f)<.01f,
        "An isolated tank loses group guard rather than gaining unconditional armor");
}

// MAP-001 stage 09: exercise actual two-team authority and serialized
// packet boundary rather than a presentation-only hidden flag.
(OfflineSkirmish Fight,MatchMotion Motion,LaneCombat Lanes,MapMatchAuthority Authority) Authority9(bool wall=false,Vector2? bush=null,int watcher=0,BattlePlan? plan=null,bool support=false)
{
    var roster=lockRoster.Select(h=>new MatchMotion.HeroSpec(h.Id,h.Team,h.Slot,h.MaxHealth,4,h.BodyRadius)).ToArray();
    var m=new MatchMotion(roster,wall?new[]{occludingRock}:Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
    var c=Rules<LaneCombat.CreepData>("creep");c.enabled=false;
    var d=new LaneCombat.DefenseData{gates=false,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
    var l=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),c,d,d,core,routes);
    var f=new OfflineSkirmish(m,watcher+1,roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(3f,50f,1f)),
        5f,0f,30f,60f,lanes:l,kits:roster.ToDictionary(h=>h.Id,h=>Rules<OfflineSkirmish.KitSpec>(
            support&&h.Id==2?"hero_tikhon":"hero_granit")));
    f.ConfigureBrush(wall?Array.Empty<OfflineSkirmish.Brush>():new[]{new OfflineSkirmish.Brush(bush??Vector2.Zero,new Vector2(1.3f,1.3f),1)},1.5f,heroVision,creepVision);
    f.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true);
    var income=Rules<MatchEconomy.EconomyRules>("economy");income.starting_gold=2000;
    var classOrder=new[]{"fighter","marksman","mage","assassin","tank"};
    if (plan.HasValue) income.loadout!.roam_unlock=1f;
    f.ConfigureEconomy(new MatchEconomy.Config(income,Rules<MatchEconomy.ProgressionRules>("progression"),
        Rules<MatchEconomy.ItemRules>("items")),roster.ToDictionary(h=>h.Id,
            h=>plan.HasValue?classOrder[(h.Id-1)%5]:"tank"),core,4.5f,coreX:coreX);
    if (plan.HasValue) f.ConfigureMapRoles(60f,15f,3f,plan.Value);
    return(f,m,l,new MapMatchAuthority(f,Enumerable.Range(0,10).ToArray()));
}
// Shield strength, expiry and attribution must belong to the same cast.
{
    var (game, world, _, server) = Authority9(bush:new Vector2(-14,-18), plan:default(BattlePlan).With(1,5),support:true);
    game.EnableCombatAudit();
    Move8(world,0,new Vector2(2,0));
    Move8(world,1,Vector2.Zero);
    Check(server.TryConnect(server.InviteCredential(1),out var support), "Shield caster connects");
    var allyWard = new MapInputCommand(1,server.Tick,Vector2.Zero,skill:2,aim:Vector2.UnitX);
    Check(server.Submit(support,MapMatchWire.EncodeInput(allyWard))==MapMatchAuthority.SubmitStatus.Accepted,
        "Support casts a ward towards the allied fighter");
    server.Step();
    var loadout = Rules<MatchEconomy.EconomyRules>("economy").loadout!;
    float barrier = game.MaxHealth(0)*loadout.aegis, granted = game.PlayerAt(0).Shield;
    Check(granted>barrier && !game.TryBattleSpell(0) && game.SpellReady(0)==0 && game.PlayerAt(0).Shield==granted,
        "A redundant barrier preserves the ally's ward and its own cooldown");
    game.ApplyGuardianDamage(0,granted-5f);
    Check(game.CombatAuditAt(1).ShieldAbsorbed>0 && game.CombatAuditAt(0).ShieldAbsorbed==0,
        "The original ally keeps credit for blocked damage");
    uint expires = server.Tick+SkillTiming.Ticks(loadout.duration[5]);
    Check(game.TryBattleSpell(0) && Math.Abs(game.PlayerAt(0).Shield-barrier)<.01f,
        "A stronger personal barrier replaces a depleted ward");
    while(server.Tick<expires&&!server.Ended)server.Step();
    Check(game.PlayerAt(0).Shield==0, "A new barrier cannot inherit a longer ward duration");
}
// The private QA client asks for a slot action. Only the authoritative
// match applies its effect and cooldown.
{
    var plan = default(BattlePlan).With(0,(int)ArenaRole.Roam+1).With(1,5).With(8,1);
    var (game, world, _, server) = Authority9(bush:new Vector2(-14,-18), plan:plan);
    Move8(world,0,Vector2.Zero);
    Move8(world,1,new Vector2(-2,0));
    Move8(world,5,new Vector2(6,0));
    game.ApplyGuardianDamage(0,200);
    string ticket = server.InviteCredential(0);
    Check(server.TryConnect(ticket,out var local), "Utility owner connects");
    Check(server.TryConnect(server.InviteCredential(5),out var foe), "Utility observer connects");
    byte[] Packet(Guid client) => server.TrySnapshot(client,out var data) ? data : throw new InvalidOperationException();
    MapSnapshot Read(Guid client) => MapMatchWire.DecodeSnapshot(Packet(client));
    byte[] Request(uint sequence, MapCommandAction action) =>
        MapMatchWire.EncodeInput(new MapInputCommand(sequence,server.Tick,Vector2.Zero,action:action));
    var own = Read(local);
    Check(own.BattleSpell == 5 && own.SpellReady == 0 && own.RegenReady == 0 && own.VeilReady == sec(1) &&
        Read(foe).BattleSpell == 7 && Read(foe).VeilReady == uint.MaxValue,
        "Only the requesting seat receives its spell and utility unlocks.");
    foreach (var action in new[] { MapCommandAction.BattleSpell, MapCommandAction.Regenerate, MapCommandAction.Cloak })
    {
        Check(!new MapInputCommand(1,0,Vector2.Zero,action:action,arg:1).Valid &&
            !new MapInputCommand(1,0,Vector2.Zero,action:action,value:1).Valid &&
            !new MapInputCommand(1,0,Vector2.Zero,action:action,point:Vector2.One).Valid &&
            !new MapInputCommand(1,0,Vector2.Zero,action:action,skill:1).Valid &&
            !new MapInputCommand(1,0,Vector2.Zero,action:action,aim:Vector2.UnitX).Valid &&
            !new MapInputCommand(1,0,Vector2.Zero,action:action,recall:true).Valid,
            "An extra action cannot inject a skill, effect or recall.");
        var aimed = new MapInputCommand(1,0,Vector2.Zero,action:action,skillTarget:new CombatTarget(AttackMode.Camp,0));
        Check(action==MapCommandAction.BattleSpell ?
            server.Submit(local,MapMatchWire.EncodeInput(aimed))==MapMatchAuthority.SubmitStatus.Invalid : !aimed.Valid,
            "Barrier, recovery and cloak cannot carry a jungle spell target.");
        byte[] bad = Request(1,action);
        bad[31] = 1; // v4 first byte of Arg, following Action
        Check(server.Submit(local,bad)==MapMatchAuthority.SubmitStatus.Invalid,
            "Unexpected utility arguments fail on the actual wire.");
    }
    foreach ((int offset,int value) in new[] { (65,12), (65,0), (69,int.MaxValue), (73,int.MaxValue), (77,int.MaxValue) })
    {
        byte[] bad = Packet(local); // v4 spell ID and three UInt32 deadlines
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(offset),value);
        Check(!new MapSnapshotPlayback().Accept(bad),"Invalid spell, role or deadline in a local snapshot.");
    }
    var old = Packet(local);
    old[0] = 3;
    Check(!new MapSnapshotPlayback().Accept(old),"An obsolete projection cannot be interpreted as a v4 frame.");
    var cloak = Request(1,MapCommandAction.Cloak);
    Check(server.Submit(local,cloak)==MapMatchAuthority.SubmitStatus.Invalid &&
        server.Submit(foe,cloak)==MapMatchAuthority.SubmitStatus.Invalid, "Locked or absent cloak rejected.");
    var cast = Request(1,MapCommandAction.BattleSpell);
    Check(server.Submit(local,cast)==MapMatchAuthority.SubmitStatus.Accepted,
        "Equipment determines the next spell on the server.");
    server.Step();
    own = Read(local);
    Check(own.SpellReady>server.Tick && own.SpellReady==game.SpellReady(0) && Read(foe).SpellReady==0 &&
        game.PlayerAt(0).Shield>0 && server.Submit(local,cast)==MapMatchAuthority.SubmitStatus.Duplicate &&
        server.Submit(local,Request(2,MapCommandAction.BattleSpell))==MapMatchAuthority.SubmitStatus.Invalid,
        "The actual barrier and its private cooldown commit once.");
    float health = game.PlayerAt(0).Health;
    Check(server.Submit(local,Request(2,MapCommandAction.Regenerate))==MapMatchAuthority.SubmitStatus.Accepted,
        "Recovery uses a separate action.");
    server.Step();
    Check(game.PlayerAt(0).Health>health && Read(local).RegenReady==game.RegenReady(0) &&
        server.Submit(local,Request(3,MapCommandAction.Regenerate))==MapMatchAuthority.SubmitStatus.Invalid,
        "Recovery heals on the server and cannot restart during cooldown.");
    while (server.Tick<sec(1)) server.Step();
    bool SeesPair(MapSnapshot view) => view.Entities.Count(e=>e.Kind==MapEntityKind.Hero && e.Id is 0 or 1)==2;
    Check(SeesPair(Read(foe)) && server.Submit(local,Request(3,MapCommandAction.Cloak))==MapMatchAuthority.SubmitStatus.Accepted,
        "Cloak opens at the projected tick with both allies initially visible.");
    server.Step();
    Check(SeesPair(Read(local)) && Read(foe).Entities.All(e=>e.Kind!=MapEntityKind.Hero || e.Id is not (0 or 1)) &&
        Read(local).VeilReady==game.VeilReady(0) && Read(local).VeilReady>server.Tick,
        "Group cloak removes both living allies from the opposing projection.");
    Check(server.TryConnect(ticket,out var resumed) && Read(resumed).SpellReady==own.SpellReady &&
        Read(resumed).RegenReady==game.RegenReady(0) && Read(resumed).VeilReady==game.VeilReady(0) &&
        Read(resumed).AcknowledgedSequence==3,"Reconnect restores all three committed cooldowns and sequence.");
    Console.WriteLine("PASS network spell, recovery and cloak on projected seats with cooldowns and reconnect.");
}
// Camera edges, touch ownership and team-limited effects. A preview at a
// secret position must not change the view sent to either team.
{
    var edgeCamera=new MinimapCamera(fieldHalf,centers,lens);
    Check(edgeCamera.ProjectEdge(-2*fieldHalf,2*fieldHalf,out var from,out var to)&&
        Vector2.Distance(from,Vector2.UnitY)<.00001f&&Vector2.Distance(to,Vector2.UnitX)<.00001f,
        "Ground footprint clips at two opposite corners");
    Check(!edgeCamera.ProjectEdge(-2*fieldHalf,-3*fieldHalf,out _,out _)&&
        !edgeCamera.ProjectEdge(new Vector2(float.NaN,0),Vector2.Zero,out _,out _),
        "Off-map camera edges are clipped, not projected onto map borders");
    Check(edgeCamera.ProjectEdge(new Vector2(-fieldHalf.X*2,0),new Vector2(0,fieldHalf.Y),out from,out to)&&
        Vector2.Distance(from,new Vector2(0,.25f))<.00001f&&Vector2.Distance(to,new Vector2(.5f,0f))<.00001f,
        "Oblique ground ray keeps its true intersection");
    foreach(float ui in new[]{.5f,1f,1.5f,2f})
        Check(MinimapCamera.MarkerScale(216*ui,ui)==ui && MinimapCamera.MarkerScale(300*ui,ui)>ui &&
            MinimapCamera.MarkerScale(360*ui,ui)==1.25f*ui,"Icon scale tracks the panel with bounded growth");
    foreach(int hz in new[]{30,60,90})
    foreach(int side in new[]{0,1})
    foreach(bool wall in new[]{false,true})
    {
        int watcher=side*5,other=5-watcher;
        var center=new Vector2(0,side==0?3:-3);
        var (match,motion,_,server)=Authority9(wall,center,watcher);
        var subject=new MinimapCamera(fieldHalf,centers,lens);
        Check(server.TryConnect(server.InviteCredential(watcher),out var peer),"Connect viewing side");
        Check(server.TryConnect(server.InviteCredential(other),out var mover),"Connect hidden side");
        Move8(motion,watcher,-center);
        Move8(motion,other,center);
        var playback=new MapSnapshotPlayback();
        var heard=new List<string>();
        var sound=new Rubezh.Preview.CombatSoundEvents(match,watcher,Enumerable.Repeat("granit",10).ToArray(),1f,17f);
        var observer=wall ? CameraFocusMode.Replay : CameraFocusMode.Spectator;
        var toward=subject.Project(center);
        var edge=new Vector2(216);
        int hiddenFrames=0;
        var cue=new OfflineSkirmish.SkillVisualCue(OfflineSkirmish.SkillVisualKind.Link,other,1,watcher,
            center,-center,1f,1f,true);
        Check(subject.Begin(9,toward,0),"Capture map pointer");
        for(int frame=0;frame<hz;frame++)
        {
            if(frame%(hz/30)==0)
            {
                int step=frame/(hz/30);
                var command=new MapInputCommand((uint)step+1,server.Tick,
                    Vector2.UnitX*(step<15 ? .3f : -.3f),skill:(byte)(wall&&step==0?2:0));
                Check(server.Submit(mover,MapMatchWire.EncodeInput(command))==MapMatchAuthority.SubmitStatus.Accepted,
                    "Hidden movement accepted by the same authority");
                server.Step();
                sound.AfterTick((name,_)=>heard.Add(name));
                Check(server.TrySnapshot(peer,out var packet)&&playback.Accept(packet)&&
                    playback.Current!.Effects.Length==0,"No hidden burst in the observer snapshot");
            }
            if(frame<hz/2)
            {
                subject.Move(9,toward+new Vector2(.1f*frame/hz,0),edge,12);
                Check(!subject.ToggleExpanded()&&subject.Owns(9),"A second pointer cannot steal or resize a held map");
            }
            if(frame==hz/2)subject.End(9,toward,edge,12,0,false);
            subject.FollowOnMovement();
            subject.ResolveFocus(-center,true,-center,null,1f/hz,observer);
            Check((frame<hz/2?subject.Mode==CameraFocusMode.MinimapFocus:subject.Mode==observer)&&
                !match.CanSeeHero(side,other)&&!match.AttackPreview(watcher,new CombatTarget(AttackMode.Hero,other),out _,out _)
                &&!playback.TryPosition(MapEntityKind.Hero,other,.5f,out _)&&heard.Count==0,
                "No enemy marker, interpolation, attack hint or local sound while hidden");
            Check(Rubezh.Preview.TeamView.Refresh(match,side,ref cue)&&cue.Owner<0&&cue.Origin==cue.Point&&!cue.HasOrigin,
                "Visible victim may keep impact but must lose hidden caster identity and beam");
            hiddenFrames++;
        }
        Check(!wall||match.HeroSkillCue(other,2)>0,"Hidden caster really used the skill behind a rock");
        Move8(motion,other,center+Vector2.UnitX*5);
        server.Step();
        sound.AfterTick((name,_)=>heard.Add(name));
        Check(match.CanSeeHero(side,other)&&server.TrySnapshot(peer,out var visible)&&playback.Accept(visible)&&
            playback.TryPosition(MapEntityKind.Hero,other,.5f,out var reappeared)&&reappeared==motion.HeroAt(other).Position&&
            heard.Count==0&&Rubezh.Preview.TeamView.Refresh(match,side,ref cue)&&cue.Owner<0,
            "Reappearance starts at current position and cannot restore a historical beam or sound");
        var fresh=new OfflineSkirmish.SkillVisualCue(OfflineSkirmish.SkillVisualKind.Link,watcher,1,other,
            -center,motion.HeroAt(other).Position,1f,1f,true);
        Check(Rubezh.Preview.TeamView.Refresh(match,side,ref fresh)&&fresh.HasOrigin,
            "A new link between visible heroes remains readable");
        Move8(motion,other,center);
        server.Step();
        Check(!Rubezh.Preview.TeamView.Refresh(match,side,ref fresh)&&
            server.TrySnapshot(peer,out var concealed)&&playback.Accept(concealed)&&
            !playback.TryPosition(MapEntityKind.Hero,other,.25f,out _),
            "The same link and interpolated hero disappear together on a second loss of sight");
        Check(subject.Begin(11,subject.Project(centers[2]),100),"Select a lane while moving");
        subject.FollowOnMovement();
        Check(subject.End(11,subject.Project(centers[2]),edge,12,100,false)==2,
            "Joystick cannot cancel a valid lane selection");
        Console.WriteLine($"JADE_VISION_OK side={side} cover={(wall?"rock":"brush")} hz={hz} hidden_frames={hiddenFrames} leaked=0");
    }
}
// A defence flash is recipient-specific. Moving into the brush must
// withdraw a shot immediately, and moving the camera cannot restore it.
{
    var m17=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
    var c17=Rules<LaneCombat.CreepData>("creep");c17.enabled=false;
    var l17=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),c17,lockTower,lockCore,core,routes);
    var f17=new OfflineSkirmish(m17,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),
        5f,0f,30f,60f,lanes:l17,kits:lockRoster.ToDictionary(h=>h.Id,h=>Rules<OfflineSkirmish.KitSpec>("hero_granit")));
    var hide17=defendAt+new Vector2(0,4);
    f17.ConfigureBrush(new[]{new OfflineSkirmish.Brush(hide17,Vector2.One)},1.5f,heroVision,creepVision);
    f17.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true);
    var a17=new MapMatchAuthority(f17,Enumerable.Range(0,10).ToArray());
    Check(a17.TryConnect(a17.InviteCredential(0),out Guid seat17),"Tower shot recipient");
    MapEntityView Tower17()
    {
        if(!a17.TrySnapshot(seat17,out var data))throw new InvalidOperationException();
        return MapMatchWire.DecodeSnapshot(data).Entities.Single(e=>e.Kind==MapEntityKind.Building&&e.Id==outerIndex);
    }
    Move8(m17,5,defendAt+new Vector2(0,2));
    Check(Tower17().AttackAt==0,"No unearned tower flash before first attack");
    a17.Step();
    Check(Tower17().AttackAt==f17.TickIndex && f17.TickIndex>0,"A witnessed shot survives snapshot encoding");
    Move8(m17,5,hide17);a17.Step();
    Check(!f17.CanSeeHero(0,5)&&Tower17().AttackAt==0,"Shot history vanishes when the target enters cover");
    Move8(m17,5,defendAt+new Vector2(0,1.8f));
    for(int t=0;t<10;t++)a17.Step();
    Check(Tower17().AttackAt==0,"Tower flash expires after its nine-tick window");
}

var (net9,netMotion9,netLanes9,auth9)=Authority9();
string blue9=auth9.InviteCredential(0),red9=auth9.InviteCredential(5);
Check(blue9!=red9&&!auth9.TryConnect(new string('A',44),out _),"Match credentials are distinct and unauthenticated seats rejected");
Check(auth9.TryConnect(blue9,out Guid peerBlue9),"Blue seat authenticates");
Check(auth9.TryConnect(red9,out Guid peerRed9),"Red seat authenticates");
MapSnapshot Snap9(Guid peer)
{
    if(!auth9.TrySnapshot(peer,out var packet))throw new InvalidOperationException("Snapshot authorize");
    return MapMatchWire.DecodeSnapshot(packet);
}
Check(Snap9(peerBlue9).Seat==0&&Snap9(peerRed9).Seat==5&&Snap9(peerRed9).Team==1,
    "The authenticated connection, not client fields, binds team and actor");
Check(!auth9.TrySnapshot(Guid.NewGuid(),out var denied9)&&denied9.Length==0,"Unauthenticated snapshot returns no bytes");
// Advance to invalidate the initial connection snapshots, then compare
// independent same-tick worlds, not a stale projection cache.
var (hiddenA9,hiddenMotionA9,hiddenLanesA9,hiddenAuthA9)=Authority9();
var (hiddenB9,hiddenMotionB9,hiddenLanesB9,hiddenAuthB9)=Authority9();
Check(hiddenAuthA9.TryConnect(hiddenAuthA9.InviteCredential(0),out Guid hiddenPeerA9),"First concealed fixture");
Check(hiddenAuthB9.TryConnect(hiddenAuthB9.InviteCredential(0),out Guid hiddenPeerB9),"Second concealed fixture");
Move8(hiddenMotionA9,0,new Vector2(-4,0));Move8(hiddenMotionA9,5,Vector2.Zero);
Move8(hiddenMotionB9,0,new Vector2(-4,0));Move8(hiddenMotionB9,5,new Vector2(.27f,.32f));
Check(hiddenAuthA9.TrySnapshot(hiddenPeerA9,out byte[] hidden9)&&!hiddenA9.CanSeeHero(0,5),"Hidden actor fixture");
Check(hiddenAuthB9.TrySnapshot(hiddenPeerB9,out byte[] hiddenChanged9)&&!hiddenB9.CanSeeHero(0,5)&&hidden9.SequenceEqual(hiddenChanged9),
    "Two independent concealed world coordinates yield byte-identical enemy packet");
Move8(netMotion9,0,new Vector2(-4,0));Move8(netMotion9,5,new Vector2(.27f,.32f));auth9.Step();
Check(Snap9(peerBlue9).Entities.All(e=>e.Kind!=MapEntityKind.Hero||e.Id!=5)&&
    Snap9(peerRed9).Entities.Any(e=>e.Kind==MapEntityKind.Hero&&e.Id==5),
    "Concealed hero does not exist in opposing decoded packet, but ally sees self");
var view9=new MapSnapshotPlayback();Check(view9.Accept(hiddenChanged9),"Client accepts filtered full snapshot");
Move8(netMotion9,1,new Vector2(.9f,0));
auth9.Step();
Check(auth9.TrySnapshot(peerBlue9,out byte[] reveal9)&&net9.CanSeeHero(0,5)&&view9.Accept(reveal9)&&
    view9.TryPosition(MapEntityKind.Hero,5,.5f,out var revealPosition9)&&revealPosition9==netMotion9.HeroAt(5).Position,
    "Shared allied brush sight reveals actual opponent on client");
Move8(netMotion9,1,new Vector2(-13,-12));auth9.Step();
Check(!net9.CanSeeHero(0,5)&&auth9.TrySnapshot(peerBlue9,out byte[] vanish9)&&view9.Accept(vanish9)&&
    !view9.TryPosition(MapEntityKind.Hero,5,.25f,out _)&&!view9.Accept(reveal9),
    "Camera interpolation cannot retain vanished opponent, stale snapshot rejected");
Move8(netMotion9,0,new Vector2(-8,-8));Move8(netMotion9,5,new Vector2(8,8));
var posBlue9=netMotion9.HeroAt(0).Position;var posRed9=netMotion9.HeroAt(5).Position;
var effectPlayback9=new MapSnapshotPlayback();
Check(auth9.TrySnapshot(peerRed9,out var beforeEffect9)&&effectPlayback9.Accept(beforeEffect9),"Client establishes pre-cast baseline");
var bCmd9=new MapInputCommand(1,auth9.Tick,Vector2.UnitX,action:MapCommandAction.Signal,arg:2,point:new Vector2(1,2));
var rCmd9=new MapInputCommand(1,auth9.Tick,-Vector2.UnitY,skill:2);
byte[] bc9=MapMatchWire.EncodeInput(bCmd9),rc9=MapMatchWire.EncodeInput(rCmd9);
Check(auth9.Submit(peerBlue9,bc9)==MapMatchAuthority.SubmitStatus.Accepted&&
    auth9.Submit(peerRed9,rc9)==MapMatchAuthority.SubmitStatus.Accepted,"Independent seat commands accepted");
Check(auth9.Submit(peerBlue9,bc9)==MapMatchAuthority.SubmitStatus.Duplicate,"Duplicate queued command rejected");
auth9.Step();
Check(netMotion9.HeroAt(0).Position.X>posBlue9.X&&netMotion9.HeroAt(5).Position.Y<posRed9.Y&&
    net9.HeroSkillCue(5,2)>0&&net9.HeroSkillCue(0,2)==0,
    "Both authenticated heroes independently move and cast through shared simulation");
Check(Snap9(peerBlue9).AcknowledgedSequence==1&&Snap9(peerRed9).AcknowledgedSequence==1&&
    Snap9(peerBlue9).Signals.Length==1&&Snap9(peerRed9).Signals.Length==0,
    "Commands acknowledged after tick; private tactical signals filtered by team");
Check(auth9.Submit(peerBlue9,bc9)==MapMatchAuthority.SubmitStatus.Duplicate,"Processed command cannot execute twice");
Check(auth9.TrySnapshot(peerRed9,out var castPacket9)&&effectPlayback9.Accept(castPacket9)&&
    effectPlayback9.NewEffects.Any(e=>e.Cue.Owner==5)&&Snap9(peerBlue9).Effects.All(e=>e.Cue.Owner!=5),
    "Skill effect is delivered to entitled view, hidden origin excluded from opponent packet");
auth9.Step();
Check(auth9.TrySnapshot(peerRed9,out var repeatEffect9)&&effectPlayback9.Accept(repeatEffect9)&&
    effectPlayback9.NewEffects.All(e=>e.Cue.Owner!=5),"Buffered skill event does not play twice on repeated snapshots");
uint cue9=net9.HeroSkillCue(5,2);
for(int i=0;i<15;i++)auth9.Step();
Check(net9.HeroSkillCue(5,2)==cue9,"Ability request one-shot despite held input");
var idle9=netMotion9.HeroAt(0).Position;auth9.Step();
Check(netMotion9.HeroAt(0).Position==idle9,"Movement and basic attack expire after lost input");
Check(auth9.Submit(peerBlue9,new byte[]{1,1})==MapMatchAuthority.SubmitStatus.Invalid,"Truncated packet rejected");
Check(auth9.Submit(peerBlue9,bc9.Concat(new byte[]{1}).ToArray())==MapMatchAuthority.SubmitStatus.Invalid,"Trailing arbitrary data rejected");
var malformed9=(byte[])bc9.Clone();malformed9[10]=0;malformed9[11]=0;malformed9[12]=0xC0;malformed9[13]=0x7F;
Check(auth9.Submit(peerBlue9,malformed9)==MapMatchAuthority.SubmitStatus.Invalid,"NaN direction rejected");
Check(auth9.Submit(peerBlue9,MapMatchWire.EncodeInput(new MapInputCommand(2,auth9.Tick+1,Vector2.Zero)))==
    MapMatchAuthority.SubmitStatus.Stale,"Future observed tick rejected");
Move8(netMotion9,0,new Vector2(-coreX,-core));
int money9=net9.Economy!.Gold(0);int otherMoney9=net9.Economy.Gold(5);
byte[] purchase9=MapMatchWire.EncodeInput(new MapInputCommand(2,auth9.Tick,Vector2.Zero,action:MapCommandAction.Buy,arg:9));
Check(auth9.Submit(peerBlue9,purchase9)==MapMatchAuthority.SubmitStatus.Accepted,"Purchase is an input, not a balance claim");
auth9.Step();
int afterPurchase9=net9.Economy.Gold(0);
Check(net9.Economy.EquipmentAt(0,0)==9&&money9-afterPurchase9==400&&net9.Economy.Gold(5)==otherMoney9,
    "Authority alone applies actual purchase to correct wallet");
Check(auth9.TryConnect(blue9,out Guid newBlue9)&&newBlue9!=peerBlue9&&!auth9.TrySnapshot(peerBlue9,out _),
    "Reconnect invalidates old authenticated session");
Check(auth9.Submit(newBlue9,purchase9)==MapMatchAuthority.SubmitStatus.Duplicate&&Snap9(newBlue9).AcknowledgedSequence==2&&
    net9.Economy.Gold(0)==afterPurchase9,"Reconnect preserves transaction sequence, no duplicate debit/reward");
auth9.Disconnect(peerBlue9);
Check(auth9.TrySnapshot(newBlue9,out _),"Stale disconnect cannot evict resumed connection");

// Real neutral payout through the packet boundary, with reconnect/replay.
var netCampData9=JsonSerializer.Deserialize<NeutralObjectives.CampData>(map.GetProperty("side_camps").GetRawText(),jsonOptions)!;
netCampData9.initial_spawn_sec=1;
var netNeutrals9=new NeutralObjectives(jungleRiver,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),
    netCampData9,jungleSites,1,15);
var netCampMotion9=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
var netCampWaves9=new LaneCombat.CreepData{enabled=false,lanes=new[]{-18f,0f,18f}};
var netCampLanes9=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),netCampWaves9,bossDef,bossDef,core,routes);
var netCampFight9=new OfflineSkirmish(netCampMotion9,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,12f,1f)),
    5f,0f,30f,60f,lanes:netCampLanes9,neutrals:netNeutrals9,kits:lockRoster.ToDictionary(h=>h.Id,h=>Rules<OfflineSkirmish.KitSpec>("hero_granit")));
var netCampRoles9=new[]{"assassin","fighter","marksman","mage","tank"};
netCampFight9.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
    lockRoster.ToDictionary(h=>h.Id,h=>netCampRoles9[(h.Id-1)%5]),core,4f,coreX:coreX);
netCampFight9.ConfigureMapRoles(60f,15f,3f);
netCampFight9.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
netCampFight9.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true);
var netCampAuth9=new MapMatchAuthority(netCampFight9,Enumerable.Range(0,10).ToArray());
string jungleTicket9=netCampAuth9.InviteCredential(0);
Check(netCampAuth9.TryConnect(jungleTicket9,out Guid junglePeer9),"Jungle seat authenticates");
Move8(netCampMotion9,0,jungleSites[0].Center);
while(netCampAuth9.Tick<sec(1))netCampAuth9.Step();
var victimCamp9=netNeutrals9.Monsters.OrderBy(m=>Vector2.Distance(m.Position,netCampMotion9.HeroAt(0).Position)).First();
victimCamp9.Health=1; // controlled fixture: one legitimate finishing hit remains
int priorCampGold9=netCampFight9.Economy!.Gold(0),priorKills9=netNeutrals9.CampKills;
int campIndex9=netNeutrals9.Monsters.ToList().IndexOf(victimCamp9);
byte[] staleChoice9=MapMatchWire.EncodeInput(new MapInputCommand(1,netCampAuth9.Tick,Vector2.Zero,
    action:MapCommandAction.BattleSpell,target:new CombatTarget(AttackMode.Camp,campIndex9),skillTarget:new CombatTarget(AttackMode.Creep,42)));
Check(netCampAuth9.Submit(junglePeer9,staleChoice9)==MapMatchAuthority.SubmitStatus.Accepted,
    "An explicit creep alias can expire in transit");
netCampAuth9.Step();
Check(victimCamp9.Alive && netCampFight9.SpellReady(0)==0 && netNeutrals9.CampKills==priorKills9,
    "A lost spell target cannot silently select an in-range camp or spend cooldown");
byte[] capture9=MapMatchWire.EncodeInput(new MapInputCommand(2,netCampAuth9.Tick,Vector2.Zero,attack:true,pressed:true,
    action:MapCommandAction.BattleSpell,target:new CombatTarget(AttackMode.Hero,5),skillTarget:new CombatTarget(AttackMode.Camp,campIndex9)));
Check(MapMatchWire.TryDecodeInput(capture9,out var spellPacket9) && spellPacket9.Target.Mode==AttackMode.Hero &&
    spellPacket9.SkillTarget.Mode==AttackMode.Camp && spellPacket9.SkillTarget.Id==campIndex9,
    "Holding attack on a hero cannot redirect a separately queued jungle spell");
Check(netCampAuth9.Submit(junglePeer9,capture9)==MapMatchAuthority.SubmitStatus.Accepted&&
    netCampAuth9.Submit(junglePeer9,capture9)==MapMatchAuthority.SubmitStatus.Duplicate,"Actual objective input is queued only once");
netCampAuth9.Step();
int paidOnce9=netCampFight9.Economy.Gold(0);
Check(!victimCamp9.Alive&&netNeutrals9.CampKills==priorKills9+1&&paidOnce9>priorCampGold9,
    "Real server retribution settles camp reward exactly once");
Check(netCampAuth9.TryConnect(jungleTicket9,out Guid resumedJungle9)&&
    netCampAuth9.Submit(resumedJungle9,capture9)==MapMatchAuthority.SubmitStatus.Duplicate,"Reconnect rejects captured objective replay");
netCampAuth9.Step();
Check(netNeutrals9.CampKills==priorKills9+1&&netCampFight9.Economy.Gold(0)==paidOnce9,
    "No second objective payoff after reconnect");
Check(netCampAuth9.TrySnapshot(resumedJungle9,out var paidPacket9)&&MapMatchWire.DecodeSnapshot(paidPacket9).Gold==paidOnce9,
    "Client observes server-settled wallet, not client-reported award");

foreach(bool redPriority9 in new[]{false,true})
{
    var river9=Rules<NeutralObjectives.RiverData>("river_spirit");river9.first_sec=1;
    var camps9=JsonSerializer.Deserialize<NeutralObjectives.CampData>(map.GetProperty("side_camps").GetRawText(),jsonOptions)!;
    camps9.initial_spawn_sec=30;
    var n9=new NeutralObjectives(river9,map.GetProperty("spirit_sites").EnumerateArray().Select(Pos).ToArray(),camps9,jungleSites,1,15);
    var motion9=new MatchMotion(lockRoster,Array.Empty<MapMotion.Circle>(),fieldHalf,.5f,spawnZ,1.6f,spawnX);
    var lw9=new LaneCombat.CreepData{enabled=false,lanes=new[]{-18f,0f,18f}};
    var ln9=new LaneCombat(buildings,Enumerable.Repeat(.5f,buildings.Count).ToArray(),lw9,bossDef,bossDef,core,routes);
    var boss9=new GuardianEncounter(Rules<GuardianEncounter.Data>("strazh"),lordPos,
        map.GetProperty("strazh").GetProperty("radius").GetSingle(),map.GetProperty("strazh").GetProperty("lair_radius").GetSingle());
    var match9=new OfflineSkirmish(motion9,1,lockRoster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,12f,1f)),
        5f,0f,30f,60f,lanes:ln9,guardian:boss9,neutrals:n9,kits:lockRoster.ToDictionary(h=>h.Id,h=>Rules<OfflineSkirmish.KitSpec>("hero_granit")));
    match9.ConfigureEconomy(new MatchEconomy.Config(goldRule,xpRule,Rules<MatchEconomy.ItemRules>("items")),
        lockRoster.ToDictionary(h=>h.Id,h=>netCampRoles9[(h.Id-1)%5]),core,4f,coreX:coreX);
    match9.ConfigureMapRoles(60f,15f,3f);
    match9.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,heroVision,creepVision);
    match9.ConfigureBotTactics(Rules<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true);
    var server9=new MapMatchAuthority(match9,Enumerable.Range(0,10).ToArray());
    Check(server9.TryConnect(server9.InviteCredential(0),out Guid seat0)&&server9.TryConnect(server9.InviteCredential(5),out _),
        "Both teams have authenticated objective inputs");
    Check(server9.TryConnect(server9.InviteCredential(5),out Guid seat5),"Red reconnect establishes its actual seat");
    while(server9.Tick<sec(1))server9.Step();
    var turtle9=n9.Spirit??throw new InvalidOperationException("Network Turtle not spawned");
    Move8(motion9,0,turtle9.Home+new Vector2(0,1.5f));Move8(motion9,5,turtle9.Home-new Vector2(0,1.5f));
    while(match9.RedFirst!=redPriority9)server9.Step();
    turtle9.Health=1;
    byte[] claim=MapMatchWire.EncodeInput(new MapInputCommand(1,server9.Tick,Vector2.Zero,action:MapCommandAction.BattleSpell));
    // Deliver the losing side's input first: arrival order must not decide ownership.
    Guid first=redPriority9?seat0:seat5,second=redPriority9?seat5:seat0;
    Check(server9.Submit(first,claim)==MapMatchAuthority.SubmitStatus.Accepted&&server9.Submit(second,claim)==MapMatchAuthority.SubmitStatus.Accepted,
        "Simultaneous objective claims accepted as independent inputs");
    server9.Step();
    int winner=redPriority9?1:0;
    Check(!turtle9.Alive&&n9.SpiritKills(winner)==1&&n9.SpiritKills(1-winner)==0,
        "Exactly one team receives contested objective, deterministic priority alternates both ways");
    Check(server9.Submit(first,claim)==MapMatchAuthority.SubmitStatus.Duplicate&&server9.Submit(second,claim)==MapMatchAuthority.SubmitStatus.Duplicate,
        "Neither team can replay settled objective input");
}

var (transportSim9,transportMotion9,transportLanes9,transportAuth9)=Authority9();
using(var server9=new MapLoopbackHost(transportAuth9))
{
    using var clientBlue9=new MapLoopbackClient(server9.Port,transportAuth9.InviteCredential(0));
    using var clientRed9=new MapLoopbackClient(server9.Port,transportAuth9.InviteCredential(5));
    var packetBlue9=MapMatchWire.DecodeSnapshot(clientBlue9.Snapshot());
    var packetRed9=MapMatchWire.DecodeSnapshot(clientRed9.Snapshot());
    Check(packetBlue9.Team==0&&packetRed9.Team==1,"Actual TCP loopback peers get opposite filtered snapshots");
    Check(clientBlue9.Send(new MapInputCommand(1,packetBlue9.Tick,Vector2.UnitX,skill:2))==MapMatchAuthority.SubmitStatus.Accepted,
        "Input crosses real framed transport");
    MapSnapshot applied9=packetBlue9;
    for(int tries=0;tries<50&&applied9.AcknowledgedSequence!=1;tries++){Thread.Sleep(10);applied9=MapMatchWire.DecodeSnapshot(clientBlue9.Snapshot());}
    Check(applied9.AcknowledgedSequence==1&&applied9.Tick>packetBlue9.Tick&&applied9.SkillCooldowns[1]>0,
        "Fixed host tick executes real skill and returns authoritative acknowledgement");
    using var resumed9=new MapLoopbackClient(server9.Port,transportAuth9.InviteCredential(0));
    Check(MapMatchWire.DecodeSnapshot(resumed9.Snapshot()).AcknowledgedSequence==1&&
        resumed9.Send(new MapInputCommand(1,applied9.Tick,Vector2.UnitX,skill:2))==MapMatchAuthority.SubmitStatus.Duplicate,
        "Actual TCP reconnect restores state and rejects replayed input");
    bool oldRejected9=false;try{clientBlue9.Snapshot();}catch(IOException){oldRejected9=true;}catch(InvalidDataException){oldRejected9=true;}
    Check(oldRejected9,"Old transport session cannot query after reconnect");
}

// Pinned TLS verifies the intended endpoint before any invite is sent.
var (_,_,_,tlsAuth9)=Authority9();
using(var privateKey9=System.Security.Cryptography.RSA.Create(2048))
{
    var req9=new System.Security.Cryptography.X509Certificates.CertificateRequest(
        "CN=localhost",privateKey9,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1);
    var san9=new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder();san9.AddDnsName("localhost");req9.CertificateExtensions.Add(san9.Build());
    using var cert9=req9.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddMinutes(10));
    byte[] pin9=System.Security.Cryptography.SHA256.HashData(cert9.RawData);
    using var tlsServer9=new MapLoopbackHost(tlsAuth9,certificate:cert9);
    bool wrongPin9=false;
    try{using var rejected9=new MapLoopbackClient(tlsServer9.Port,tlsAuth9.InviteCredential(0),new byte[32]);}
    catch(System.Security.Authentication.AuthenticationException){wrongPin9=true;}
    catch(IOException){wrongPin9=true;}
    Check(wrongPin9,"Wrong certificate pin fails TLS before authentication");
    using var tlsBlue9=new MapLoopbackClient(tlsServer9.Port,tlsAuth9.InviteCredential(0),pin9);
    using var tlsRed9=new MapLoopbackClient(tlsServer9.Port,tlsAuth9.InviteCredential(5),pin9);
    Check(MapMatchWire.DecodeSnapshot(tlsBlue9.Snapshot()).Team==0&&MapMatchWire.DecodeSnapshot(tlsRed9.Snapshot()).Team==1,
        "Pinned encrypted TCP delivers authorized team-specific view");
    bool badTicket9=false;
    try{using var failed9=new MapLoopbackClient(tlsServer9.Port,new string('A',44),pin9);}
    catch(UnauthorizedAccessException){badTicket9=true;}
    Check(badTicket9,"TLS alone grants no seat without valid match credential");
    using var qaClient9=new MapQaClientSession(tlsServer9.Port,tlsAuth9.InviteCredential(0),pin9);
    MapSnapshot? qaFrame9=null;int qaGeneration9=0;
    for(int tries=0;tries<100&&qaFrame9==null;tries++)
    {
        Thread.Sleep(10);
        if(qaClient9.TakeSnapshot(out var wire,out qaGeneration9))qaFrame9=MapMatchWire.DecodeSnapshot(wire);
    }
    Check(qaFrame9?.Seat==0&&qaGeneration9>0,"Background client receives actual encrypted seat view");
    Check(qaClient9.Queue(skill:2),"UI action is queued without blocking on the socket");
    MapSnapshot? skillFrame9=null;
    for(int tries=0;tries<150&&skillFrame9==null;tries++)
    {
        Thread.Sleep(10);
        if(qaClient9.TakeSnapshot(out var wire,out _)&&MapMatchWire.DecodeSnapshot(wire) is {} frame&&frame.SkillCooldowns[1]>0)
            skillFrame9=frame;
    }
    Check(skillFrame9?.SkillCooldowns[1]>0,"Client queue drives actual server cast on fixed tick");
    // Displace the session and release the replacement. The QA client will
    // reconnect using the same secret and its new full server acknowledgement.
    using(var interrupt9=new MapLoopbackClient(tlsServer9.Port,tlsAuth9.InviteCredential(0),pin9))
        Check(MapMatchWire.DecodeSnapshot(interrupt9.Snapshot()).Seat==0,"Transport interruption replaces old session");
    bool resumedClient9=false;
    for(int tries=0;tries<250&&!resumedClient9;tries++)
    {
        Thread.Sleep(10);
        if(qaClient9.TakeSnapshot(out var wire,out var generation)&&generation>qaGeneration9)
        {
            var resumedFrame=MapMatchWire.DecodeSnapshot(wire);
            resumedClient9=resumedFrame.Seat==0&&resumedFrame.AcknowledgedSequence>=skillFrame9!.AcknowledgedSequence;
        }
    }
    Check(resumedClient9,"Background client automatically reconnects with authoritative sequence recovery");
}

// The nine distinct launch heroes cover five positions. Only marksman
// and assassin have a single option and have to appear on both teams.
{
    var rosterClasses = new[]{"tank","marksman","mage","support","fighter","tank","fighter","mage","assassin"};
    var launchCandidates = Enumerable.Range(0,rosterClasses.Length).ToArray();
    foreach(int chosen in launchCandidates)
    {
        var teamsSeen = new HashSet<string>();
        for(int draftSeed=100;draftSeed<132;draftSeed++)
        {
            int[] picks = ArenaRoles.DraftMatch(rosterClasses,launchCandidates,draftSeed,chosen,2);
            int[] again = ArenaRoles.DraftMatch(rosterClasses,launchCandidates,draftSeed,chosen,2);
            Check(picks.SequenceEqual(again) && picks.Length==10 && picks[2]==chosen,"Selected hero and seeded draft");
            Check(picks.Distinct().Count()==8,"Only singleton roles mirror");
            Check(picks.Take(5).Select(h=>ArenaRoles.ForClass(rosterClasses[h])).Distinct().Count()==5 &&
                picks.Skip(5).Select(h=>ArenaRoles.ForClass(rosterClasses[h])).Distinct().Count()==5,"Every role represented");
            teamsSeen.Add(string.Join(",",picks));
        }
        Check(teamsSeen.Count>1,"Varied opponents");
    }
    Check(launchCandidates.SequenceEqual(Enumerable.Range(0,9)),"Draft cannot reorder the picker");
}
Console.WriteLine($"THREE_LANE_RULES_OK {checks} assertions");

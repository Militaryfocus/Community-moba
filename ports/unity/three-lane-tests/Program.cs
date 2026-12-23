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
Vector2 Pos(JsonElement el)=>new(el[0].GetSingle(),el[1].GetSingle());
for(int r=0;r<3;r++)
{
    var route=routes[r];
    Check(route.Length>50 && route.Length<90,"Route length");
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
var buildings=map.GetProperty("towers").EnumerateArray()
    .Select(t=>new LaneObjectives.Building(t.GetProperty("team").GetInt32(),Pos(t.GetProperty("pos")),100f,false,
        t.GetProperty("inner").GetBoolean(),t.GetProperty("route").GetInt32(),t.GetProperty("tier").GetInt32())).ToList();
float core=map.GetProperty("core_z").GetSingle();
buildings.Add(new LaneObjectives.Building(0,new(0,-core),100f,true,false));
buildings.Add(new LaneObjectives.Building(1,new(0,core),100f,true,false));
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
Console.WriteLine($"THREE_LANE_RULES_OK {checks} assertions");

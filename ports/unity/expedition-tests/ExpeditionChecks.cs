using System;
using System.IO;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Kind=Rubezh.Simulation.OfflineSkirmish.CourseKind;
namespace Rubezh.Simulation
{
    internal static class VerifyPass
    {
        public class Stats
        {
            public float hp_max{get;set;}
            public float move_speed{get;set;}
            public float body_radius{get;set;}
            public float attack_damage{get;set;}
            public float attack_cooldown{get;set;}
            public float attack_range{get;set;}
        }

        public static void Main(string[] args)
        {
            int n=0;
            var options=new JsonSerializerOptions{IncludeFields=true};
            string root=AppContext.BaseDirectory;
            string Data(string key)=>File.ReadAllText(Path.Combine(root,"balance",key+".json"));
            T Read<T>(string file)=>JsonSerializer.Deserialize<T>(Data(file),options)!;
            var ids=new[]{130,131,1,132,133,134,135,2,136,137};
            var specs=JsonDocument.Parse(Data("heroes")).RootElement.GetProperty("order").EnumerateArray()
                .Select(id=>Data("hero_"+id.GetString())).ToArray();
            if(specs.Length!=12)throw new Exception("incomplete roster");
            var classes=specs.Select(json=>JsonDocument.Parse(json).RootElement.GetProperty("role").GetString()!).ToArray();
            var map=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"arena_three_lane.json"))).RootElement;
            bool compare=args.Contains("--boss-experiment"),chapters=args.Contains("--chapters");
            int tier=compare?2:args.Contains("--master")?2:args.Contains("--veteran")?1:0;
            OfflineSkirmish Fresh(Kind kind,int j,int leg,int difficulty,bool longer=false,bool mirror=false,bool reverse=false)
            {
                var picks=ArenaRoles.DraftMatch(classes,Enumerable.Range(0,12).ToArray(),6731,j,2);
                if(mirror)picks[7]=j;
                var roles=new Dictionary<int,string>();
                var heroes=new List<MatchMotion.HeroSpec>();
                var configs=new Dictionary<int,OfflineSkirmish.BasicAttack>();
                var kits=new Dictionary<int,OfflineSkirmish.KitSpec>();
                for(int seat=0;seat<10;seat++)
                {
                    int k=ids[seat];
                    string json=specs[picks[seat]];
                    roles[k]=JsonDocument.Parse(json).RootElement.GetProperty("role").GetString()!;
                    var ss=JsonSerializer.Deserialize<Stats>(json,options)!;
                    kits[k]=JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(json,options)!;
                    heroes.Add(new MatchMotion.HeroSpec(k,(seat/5)^leg,seat%5-2,ss.hp_max,ss.move_speed,ss.body_radius));
                    configs[k]=new OfflineSkirmish.BasicAttack(ss.attack_range,ss.attack_damage,ss.attack_cooldown);
                }

                var cfg=Read<LaneCombat.DefenseData>("tower");
                var core=Read<LaneCombat.DefenseData>("core");
                var buildings=new List<LaneObjectives.Building>();
                var radii=new List<float>();
                foreach(var t in map.GetProperty("towers").EnumerateArray())
                {
                    buildings.Add(new LaneObjectives.Building(t.GetProperty("team").GetInt32(),new Vector2(t.GetProperty("pos")[0].GetSingle(),t.GetProperty("pos")[1].GetSingle()),cfg.hp_max,false,t.GetProperty("inner").GetBoolean(),t.GetProperty("route").GetInt32(),t.GetProperty("tier").GetInt32()));
                    radii.Add(t.GetProperty("radius").GetSingle());
                }
                for(int team=0;team<2;team++){
                    buildings.Add(new LaneObjectives.Building(team,new Vector2(29.6475f,29.6475f)*(team==0?-1:1),core.hp_max,true,false));radii.Add(1.8f);
                }
                if(reverse){buildings.Reverse();radii.Reverse();}
                ArenaRoute[] routes=JsonSerializer.Deserialize<ArenaRoute[]>(map.GetProperty("routes"),options)!;
                var lanes=new LaneCombat(buildings,radii,Read<LaneCombat.CreepData>("creep"),cfg,core,29.6475f,routes);
                var obstacles=new List<MapMotion.Circle>();
                foreach(string key in new[]{"stones","towers","obstacles"})
                    if(map.TryGetProperty(key,out var os))
                    foreach(var b in os.EnumerateArray())obstacles.Add(new MapMotion.Circle(new Vector2(b.GetProperty("pos")[0].GetSingle(),b.GetProperty("pos")[1].GetSingle()),b.GetProperty("radius").GetSingle(),
                        b.TryGetProperty("rules",out var rs)?JsonSerializer.Deserialize<MapMotion.ObstacleRules>(rs,options):null));
                var sim=new OfflineSkirmish(new MatchMotion(heroes,obstacles,new Vector2(35.5f,35.5f),.5f,27.7383f,1.6f,27.7383f),
                    1,configs,5f,.6f,30f,1800,kits:kits,lanes:lanes);
                var economy = new MatchEconomy.Config(Read<MatchEconomy.EconomyRules>("economy"),Read<MatchEconomy.ProgressionRules>("progression"),Read<MatchEconomy.ItemRules>("items"),Read<MatchEconomy.BountyRules>("bounty"));
                sim.ConfigureEconomy(economy, roles, 29.6475f, 4.5f,Read<SkillUpgradeState.Rules>("upgrade_choices"),6731,29.6475f);
                var brushes=map.GetProperty("brushes").EnumerateArray().Select(b=>new OfflineSkirmish.Brush(
                    new Vector2(b.GetProperty("pos")[0].GetSingle(),b.GetProperty("pos")[1].GetSingle()),
                    new Vector2(b.GetProperty("radii")[0].GetSingle(),b.GetProperty("radii")[1].GetSingle()),b.GetProperty("group").GetInt32())).ToArray();
                sim.ConfigureBrush(brushes,1.5f,11,7,.33f);
                sim.ConfigureHardControl(Read<HardControlChain.Rules>("control"));
                sim.ConfigureBotTactics(Read<OfflineSkirmish.TacticsRules>("bot"),laneCare:true,waveSiege:true,firstWaveOpening:true);

                sim.ConfigureTally(10,10);
                var rules=map.GetProperty("chronicles").Deserialize<OfflineSkirmish.CourseRules>(options)!;
                rules.giant_long_warning=longer;
                sim.StartCourse(kind,1,difficulty,rules);
                return sim;
            }
            int forts=0,giants=0,stories=0,duels=0;
            int[] passed=new int[2],melee=new int[2];
            int[] wonSide=new int[12];
            var idsByHero=specs.Select(json=>JsonDocument.Parse(json).RootElement.GetProperty("id").GetString()!).ToArray();
            int Index(string id)=>Array.IndexOf(idsByHero,id);
            if(!compare&&!chapters&&tier==0)
            {
                OfflineSkirmish.CheckGuardAssessment((kind,hero,team,difficult,reverse)=>Fresh(kind,Index(hero),team,difficult,false,false,reverse));
                if(args.Contains("--guard"))return;
                OfflineSkirmish.CheckCourseEdges((kind,hero,team,difficult,reverse)=>Fresh(kind,Index(hero),team,difficult,false,true,reverse));
                if(args.Contains("--edges"))return;
            }
            foreach(var kind in compare?new[]{Kind.Colossus}:chapters?new[]{Kind.Chapter}:
                new[]{Kind.Chapter,Kind.Duel,Kind.Colossus,Kind.Fortress})
            for(int trial=0;trial<(compare?2:1);trial++)
            foreach(int reaction in compare?new[]{-1,0,6,12}:new[]{-1})
            for(int j=0;j<12;j++)
            for(int leg=0;leg<2;leg++)
            {
                var sim=Fresh(kind,j,leg,tier,trial>0);
                var lanes=sim.Lanes!;
                var hero=idsByHero[j];
                uint detected=0;int lastAttack=0;
                var c=sim.Expedition!;
                if(sim.Economy!.Gold(c.Me)!=sim.Economy.Gold(c.Rival)&&kind==Kind.Duel)throw new Exception("duel gold");
                int towers=Enumerable.Range(0,lanes.Objectives.BuildingCount).Count(i=>
                    !lanes.Objectives.BuildingAt(i).IsCore && lanes.Objectives.BuildingAt(i).Health>0);
                if(towers!=(c.OpenSide?2:0))throw new Exception("unexpected towers");
                var start=sim.Economy.TotalGold(0);
                bool ran=false;int phase=0,barriers=0;var axis=OfflineSkirmish.CourseAxis*(leg==0?1:-1);
                int[] order=hero switch{
                  "granit"=>new[]{1,2,3}, "mgla"=>new[]{3,2,1}, "omela"=>new[]{2,1,3}, "gorn"=>new[]{2,3,1},
                  "asteria"=>new[]{3,1,2},"ratibor"=>new[]{3,2,1},"tikhon"=>new[]{1,2,3},"veya"=>new[]{2,3,1},
                  "strizh"=>new[]{2,1,3},"iskra"=>new[]{2,1,3},"lada"=>new[]{1,3,2},_=>new[]{1,2,3}};
                while(!sim.Ended&&sim.TickIndex<30*1741){
                   int t=(int)sim.TickIndex;
                   if(t%15==0&&sim.CanShop(0)){
                     var id=sim.ShopDecision(0,out var why);if(id!=0)sim.TryBuyItem(0,id,why);
                   }
                   if(kind==Kind.Fortress&&!c.InBreak&&sim.CanShop(0))throw new Exception("shop between waves");
                   var me=sim.PlayerAt(0).Hero.Position;
                   var enemy=sim.PlayerAt(c.Rival);
                   var delta=enemy.Hero.Position-me;var dist=delta.Length();
                   var dir=dist>0?delta/dist:axis;
                   var move=dist>2.2f?dir:Vector2.Zero;
                   if(kind==Kind.Duel&&!enemy.Alive)move=axis;
                   if(c.Defence){
                      var target=lanes.Creeps.Where(k=>k.Team!=leg&&k.Health>0).OrderBy(k=>Vector2.Dot(k.Position,axis)).FirstOrDefault();
                      var destination=target!=null?target.Position:enemy.Alive?enemy.Hero.Position:-axis*9;
                      move=(destination-me).Length()>=1.6f?Vector2.Normalize(destination-me):Vector2.Zero;
                   }
                   if(c.Threats!=lastAttack){lastAttack=c.Threats;detected=0;}
                   bool danger=c.Giant&&c.Warning!=OfflineSkirmish.StoneAttack.Rest&&OfflineSkirmish.InDanger(c,me);
                   if(danger&&c.SeenWarning&&detected==0)detected=sim.TickIndex;
                   if(danger&&(reaction<0||detected>0&&sim.TickIndex-detected>=reaction)){
                       move=c.Warning is OfflineSkirmish.StoneAttack.Wave or OfflineSkirmish.StoneAttack.Cleave?OfflineSkirmish.CourseCross:-dir;ran=true;
                   }
                   bool chapter=kind==Kind.Chapter;
                   if(chapter&&c.Goal&&hero=="mgla")move=-axis;
                   int delay=chapter?26:14;
                   int slot=(t>=6&&(t-6)%delay==0)?order[(t-6)/delay%3]:0;
                   Vector2? aim=null;
                   if(chapter)
                   {
                       // These are normal controls. Aim the wall behind the target,
                       // close the gap in two dashes and cast the cry from inside range.
                       if(hero=="gorn"&&slot==3)aim=dir*((dist+2f)/8f);
                       if(hero=="klin")
                       {
                           move=Vector2.Zero;
                           if(slot==1||slot==2)aim=dir*(dist*(slot==1?.5f:1f)/(slot==1?6f:4f));
                       }
                       if(hero=="ratibor"&&slot==3&&dist>4)slot=0;
                   }
                   sim.Advance(move,!chapter,extraSkill:slot,extraAim:aim,attackPressed:t%30==0);
                   if(t==0&&sim.Economy.TotalGold(0)>start+1)throw new Exception("credit for disabled towers");
                   phase=Math.Max(phase,c.Phase);
                   barriers=Math.Max(barriers,sim.MapBarrierCount);
                }
                bool won=sim.WinningTeam==leg;
                Console.WriteLine($"{kind} {hero} {leg} {won} t={sim.TickIndex} clear={c.Clear} phase={phase} rocks={barriers} cast={c.CastMask} victims={c.Victims} heal={sim.CombatAuditAt(0).HealAlly} ward={sim.CombatAuditAt(0).ShieldAlly} control={sim.CombatAuditAt(0).ControlExtensionTicks} evaded={ran} steps={c.StepCount} hint={c.Hint} reason={c.Reason}");
                if(!sim.Ended||sim.FinalResult==null||sim.IsRecordingReplay)throw new Exception("end state");
                if(kind==Kind.Fortress && won && c.Clear==20)forts++;
                if(kind==Kind.Colossus && won && phase==3 && barriers>0 && ran)giants++;
                if(kind==Kind.Chapter && won && c.Goal)stories++;
                if(kind==Kind.Duel && sim.TickIndex<=300*MatchMotion.TickRate)duels++;
                if(compare)
                {
                    if(reaction==6)
                    {
                        if(leg==0)wonSide[j]=0;
                        if(won)wonSide[j]++;
                        if(wonSide[j]==2){passed[trial]++;if(sim.BasicReach(0)<=2.5f)melee[trial]++;}
                    }
                    Console.WriteLine($"BOS-07 {hero} side={leg} windup={(trial==0?23:29)} reaction={reaction} win={won} exits={c.Dodged.Sum()} attacksPerMinute={(c.Attempts.Count-c.Cancelled)*1800d/sim.TickIndex:0.00}");
                    if(c.Attempts.Count!=c.Threats)throw new Exception("unaccounted windup");
                }
                n++;
            }
            Console.WriteLine($"Scenarios {n}, victories for fortress {forts}, giant {giants}, chapter {stories}, duels within limit {duels}");
            if(compare)
            {
                Console.WriteLine($"BOS-07 paired +6 ticks: 23={passed[0]} ({melee[0]} melee), 29={passed[1]} ({melee[1]} melee), threshold={passed[1]>=3&&melee[1]>=1}");
                if(n!=192)throw new Exception("incomplete trial matrix");
            }
            else if(stories!=24||!chapters&&(n!=96||tier==0&&(forts<2||giants<2)||duels!=24))
                throw new Exception("scenario regression");
        }
    }
}

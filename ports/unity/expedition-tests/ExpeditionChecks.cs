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

        public static void Main()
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
            int forts=0,giants=0,stories=0,duels=0;
            foreach(var kind in new[]{Kind.Chapter,Kind.Duel,Kind.Colossus,Kind.Fortress})
            for(int j=0;j<12;j++)
            for(int leg=0;leg<2;leg++)
            {
                var picks=ArenaRoles.DraftMatch(classes,Enumerable.Range(0,12).ToArray(),6731,j,2);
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
                var hero=kits[1].id;
                sim.ConfigureTally(10,10);
                sim.StartCourse(kind,1,0,map.GetProperty("chronicles").Deserialize<OfflineSkirmish.CourseRules>(options)!);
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
                      var aim=target!=null?target.Position:enemy.Alive?enemy.Hero.Position:-axis*9;
                      move=(aim-me).Length()>=1.6f?Vector2.Normalize(aim-me):Vector2.Zero;
                   }
                   if(c.Giant&&c.Warning!=OfflineSkirmish.StoneAttack.Rest&&OfflineSkirmish.InDanger(c,me)){
                       move=c.Warning is OfflineSkirmish.StoneAttack.Wave or OfflineSkirmish.StoneAttack.Cleave?OfflineSkirmish.CourseCross:-dir;ran=true;
                   }
                   bool chapter=kind==Kind.Chapter;
                   if(chapter&&c.Goal&&hero=="mgla")move=-axis;
                   int delay=chapter?26:14;
                   int slot=(t>=6&&(t-6)%delay==0)?order[(t-6)/delay%3]:0;
                   sim.Advance(move,!chapter,extraSkill:slot,extraAim:null,attackPressed:t%30==0);
                   if(t==0&&sim.Economy.TotalGold(0)>start+1)throw new Exception("credit for disabled towers");
                   phase=Math.Max(phase,c.Phase);
                   barriers=Math.Max(barriers,sim.MapBarrierCount);
                }
                bool won=sim.WinningTeam==leg;
                Console.WriteLine($"{kind} {hero} {leg} {won} t={sim.TickIndex} clear={c.Clear} phase={phase} rocks={barriers} cast={c.CastMask} victims={c.Victims} heal={sim.CombatAuditAt(0).HealAlly} ward={sim.CombatAuditAt(0).ShieldAlly} control={sim.CombatAuditAt(0).ControlExtensionTicks} evaded={ran}");
                if(!sim.Ended||sim.FinalResult==null||sim.IsRecordingReplay)throw new Exception("end state");
                if(kind==Kind.Fortress && won && c.Clear==20)forts++;
                if(kind==Kind.Colossus && won && phase==3 && barriers>0 && ran)giants++;
                if(kind==Kind.Chapter && won && c.Goal)stories++;
                if(kind==Kind.Duel && sim.TickIndex<=300*MatchMotion.TickRate)duels++;
                n++;
            }
            Console.WriteLine($"Scenarios {n}, victories for fortress {forts}, giant {giants}, chapter {stories}, duels within limit {duels}");
            if(n!=96||forts<2||giants<2||stories!=24||duels!=24)throw new Exception("scenario regression");
        }
    }
}

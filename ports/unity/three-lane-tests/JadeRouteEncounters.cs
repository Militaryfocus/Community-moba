using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;

// Use the actual v4 collision bodies and all 20 cover ellipses. Stations
// are seeded once with PracticePlace. Every crossing uses the movement solver.
internal static class JadeRouteEncounters
{
    internal static void Run(Action<bool,string> check,JsonElement map,MapMotion.Circle[] bodies,
        ArenaRoute[] routes,List<LaneObjectives.Building> buildings,JsonElement granit,
        LaneCombat.DefenseData tower)
    {
        float Read(string name)=>map.GetProperty(name).GetSingle();
        Vector2 Pair(JsonElement e)=>new(e[0].GetSingle(),e[1].GetSingle());
        var half=new Vector2(Read("half_width"),Read("half_length"));
        float radius=granit.GetProperty("body_radius").GetSingle();
        float speed=granit.GetProperty("move_speed").GetSingle();
        var roster=Enumerable.Range(0,10).Select(i=>new MatchMotion.HeroSpec(i+1,i/5,i%5-2,1500,0,radius)).ToArray();
        MatchMotion Motion()=>new(roster,bodies,half,.5f,Read("hero_spawn_z"),Read("hero_spawn_spacing"),Read("hero_spawn_x"));
        var zones=map.GetProperty("brushes").EnumerateArray().Select(e=>new OfflineSkirmish.Brush(
            Pair(e.GetProperty("pos")),Pair(e.GetProperty("radii")),e.GetProperty("group").GetInt32())).ToArray();
        var radii=map.GetProperty("towers").EnumerateArray().Select(t=>t.GetProperty("radius").GetSingle())
            .Concat(new[]{Read("core_radius"),Read("core_radius")}).ToArray();
        OfflineSkirmish Arena(MatchMotion motion,int actor,LaneCombat? lanes=null)
        {
            var sim=new OfflineSkirmish(motion,actor+1,roster.ToDictionary(h=>h.Id,h=>
                new OfflineSkirmish.BasicAttack(h.Id==actor+1?2.2f:.01f,12,1)),5,0,30,1200,lanes:lanes);
            sim.ConfigureBrush(zones,Read("brush_reveal_sec"),Read("hero_sight_radius"),
                Read("creep_sight_radius"),Read("brush_transition_sec"));
            return sim;
        }
        check(zones.Length==20&&buildings.Count==20,"20 bushes, 18 towers and 2 cores required");
        int shifted=0;
        foreach(var zone in zones)
        for(int axis=0;axis<4;axis++)
        for(int team=0;team<2;team++)
        {
            int actor=team*5+2,foe=(1-team)*5+2;
            var motion=Motion();motion.EnableConstrainedMap();
            var game=Arena(motion,actor);
            string label=$"group {zone.Group}, axis {axis}, side {team}";
            Vector2 start=default,inside=default,enemy=default;
            bool approach=false;
            // Keep each approach within its own quadrant. An edge abutting
            // rock is not a doorway. Both combatants need legal footprints.
            for(int n=0;n<=44;n++)
            {
                int angle=(n+1)/2*(n%2==0?2:-2);
                float theta=(axis*90+angle)*MathF.PI/180;
                var dir=new Vector2(MathF.Cos(theta),MathF.Sin(theta));
                var edge=zone.Center+dir/(dir/zone.Radii).Length();
                start=edge+dir*.25f;inside=edge-dir*.25f;enemy=edge+dir*1.52f;
                if(zones.Any(z=>z.Contains(enemy)||z.Contains(start))||!zone.Contains(inside)||
                    !motion.IsBodyLegal(enemy,radius)||!motion.IsBodyLegal(start,radius)||!motion.IsBodyLegal(inside,radius)||
                    !motion.ClearSight(enemy,inside)||Vector2.Distance(motion.ForceOtherBody(start,-dir,.5f,radius),inside)>.001f)continue;
                approach=true;
                if(n!=0)shifted++;
                if(team==0)Console.WriteLine($"JADE_EDGE group={zone.Group} axis={axis} offset_deg={angle}");
                break;
            }
            check(approach,"Missing legal approach "+label);
            motion.PracticePlace(actor,start,inside-start);motion.PracticePlace(foe,enemy,start-enemy);
            check(!game.InBrush(actor)&&game.CanSeeHero(1-team,actor),"Visible outside "+label);
            void Cross(Vector2 end)
            {
                game.CaptureBrushTransitions();
                var delta=end-motion.HeroAt(actor).Position;
                motion.DashHero(actor,Vector2.Normalize(delta),delta.Length());
                game.ApplyBrushTransitions();
                check(Vector2.Distance(motion.HeroAt(actor).Position,end)<.001f,"Collision at "+label);
            }
            Cross(inside);
            check(game.InBrush(actor)&&game.CanSeeHero(1-team,actor),"Transition grace "+label);
            for(int i=0;i<SkillTiming.Ticks(Read("brush_transition_sec"));i++)game.Advance(Vector2.Zero,false);
            check(game.IsConcealedByBrush(actor),"Conceal after entry "+label);
            float hp=game.PlayerAt(foe).Health;
            game.Advance(Vector2.Zero,true);
            check(game.PlayerAt(foe).Health<hp&&game.CanSeeHero(1-team,actor),"Attack and reveal "+label);
            for(int i=0;i<SkillTiming.Ticks(Read("brush_reveal_sec"));i++)game.Advance(Vector2.Zero,false);
            check(game.IsConcealedByBrush(actor),"Conceal after attack "+label);
            Cross(start);
            check(!game.InBrush(actor)&&game.CanSeeHero(1-team,actor),"Visible on exit "+label);
        }
        Console.WriteLine($"JADE_COVER_OK 20 x 4 x 2, adjusted approaches per team={shifted/2}");

        // Separate setup for every tower. Keep a single durable enemy wave
        // close by so a hostile hit must actually change its active target.
        for(int index=0;index<18;index++)
        {
            var b=buildings[index];
            int team=b.Team,attacker=(1-team)*5+2,defender=team*5+2;
            var motion=Motion();
            var cfg=new LaneCombat.CreepData{enabled=true,per_wave=1,first_wave_sec=1f/MatchMotion.TickRate,
                wave_interval_sec=300,spawn_offset=3.2f,hp_max=4000,move_speed=0,body_radius=.45f,
                attack_range=.01f,attack_cooldown=1,aggro_range=1,late_max_mult=1};
            var lanes=new LaneCombat(buildings,radii,cfg,tower,new LaneCombat.DefenseData(),Read("core_z"),routes);
            var game=Arena(motion,attacker,lanes);
            for(int j=0;j<18;j++)
                if(buildings[j].Team==team && buildings[j].Route==b.Route && buildings[j].Tier<b.Tier)
                    lanes.Objectives.Hit(j,1-team,100000,false,true,0);
            check(!lanes.Objectives.IsProtected(index)&&!motion.IsBodyLegal(b.Position,radius),"Exposed live tower "+index);
            game.Advance(Vector2.Zero,false);
            var wave=lanes.Creeps.First(c=>c.Team!=team&&c.Route==b.Route);
            var toward=Vector2.Normalize(routes[b.Route].TeamAt(team,routes[b.Route].TeamProgress(team,b.Position)+4)-b.Position);
            wave.Position=b.Position+toward*2.35f;
            check(motion.IsBodyLegal(wave.Position,wave.BodyRadius),"Wave location "+index);
            game.Advance(Vector2.Zero,false);
            check(lanes.DefenseCreepTarget(index)==wave.Id,"Wave lock "+index);
            motion.PracticePlace(defender,b.Position+toward*2.55f,toward);
            motion.PracticePlace(attacker,b.Position+toward*4.25f,-toward);
            float hp=game.PlayerAt(defender).Health;
            game.Advance(Vector2.Zero,true);
            check(game.PlayerAt(defender).Health<hp&&lanes.DefenseHeroTarget(index)==attacker&&
                lanes.DefenseCreepTarget(index)<0,"Defense aggro "+index);
            hp=game.PlayerAt(attacker).Health;
            while(game.TickIndex<33)game.Advance(Vector2.Zero,false);
            check(game.PlayerAt(attacker).Health<hp&&lanes.DefenseHeroTarget(index)==attacker,"Attacker takes tower hit "+index);
            motion.ResetHero(attacker);
            while(game.TickIndex<64)game.Advance(Vector2.Zero,false);
            check(lanes.DefenseHeroTarget(index)<0&&lanes.DefenseCreepTarget(index)==wave.Id,$"Wave reacquired {index} hero {lanes.DefenseHeroTarget(index)} creep {lanes.DefenseCreepTarget(index)} expected {wave.Id} hp {wave.Health} point {wave.Position} tower {b.Position}");
            lanes.Objectives.Hit(index,1-team,100000,false,true,game.TickIndex);
            check(lanes.Objectives.BuildingAt(index).Health==0&&motion.IsBodyLegal(b.Position,radius),"Rubble "+index);
            var end=b.Position+toward*1.5f;
            check(Vector2.Distance(motion.ForceOtherBody(b.Position-toward*1.5f,toward,3f,radius),end)<.001f,
                "Pass through rubble "+index);
        }
        Console.WriteLine("JADE_TOWERS_OK 18 waves, retaliations, releases, reacquisitions and rubble crossings");

        var runners=roster.Select(h=>new MatchMotion.HeroSpec(h.Id,h.Team,h.Slot,h.MaxHealth,speed,radius)).ToArray();
        foreach(var route in routes)
        for(int team=0;team<2;team++)
        {
            var walk=new MatchMotion(runners,bodies,half,.5f,Read("hero_spawn_z"),Read("hero_spawn_spacing"),Read("hero_spawn_x"));
            walk.EnableConstrainedMap();
            int seat=team*5+2;
            var input=new Dictionary<int,Vector2>();
            var home=walk.HeroAt(seat).Position;
            var position=home;
            foreach(var goal in new[]{route.TeamAt(team,20f),home})
            {
                var nav=new MapMotion.BotDetour();
                float step=speed/MatchMotion.TickRate;
                int ticks=0;
                for(;ticks<30*MatchMotion.TickRate&&Vector2.Distance(position,goal)>.4f;ticks++)
                {
                    var dir=nav.Steer(position,goal-position,step,0,radius,bodies,half-new Vector2(radius));
                    nav.Observe(position,dir,step);
                    input[runners[seat].Id]=dir;
                    walk.Advance(input);
                    position=walk.HeroAt(seat).Position;
                    check(walk.IsBodyLegal(position,radius),"Illegal base transit");
                }
                check(Vector2.Distance(position,goal)<=.4f,$"Base transit {team} {route.id} to {goal} stalled at {position}");
                Console.WriteLine($"JADE_GATE side={team} route={route.id} return={goal==home} ticks={ticks}");
            }
        }
        Console.WriteLine("JADE_BASE_OK 2 x 3 exits and returns");
    }
}

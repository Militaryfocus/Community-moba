using System.Numerics;
using Rubezh.Simulation;

internal static class SiegeRulesChecks
{
    internal static void CheckLordClock(Action<bool,string> check,OfflineSkirmish fight,
        GuardianEncounter boss,MatchMotion motion)
    {
        static uint Sec(int n)=>(uint)n*MatchMotion.TickRate;
        void AdvanceTo(uint target)
        {
            while(fight.TickIndex<target&&!fight.Ended)fight.Advance(Vector2.Zero,false);
            check(fight.TickIndex==target&&!fight.Ended,"Late match remains playable at the objective deadline");
        }
        void Move(Vector2 pos)
        {
            var delta=pos-motion.HeroAt(0).Position;
            motion.DashHero(0,Vector2.Normalize(delta),delta.Length());
        }
        void Capture(uint delay)
        {
            Move(boss.Position+new Vector2(0,2f));
            check(boss.ReceiveHit(fight,fight.PlayerAt(0).Hero,100000f)&&
                !boss.Alive&&boss.NextSpawn==fight.TickIndex+delay,"Death sets the correct return deadline");
            check(boss.RecentCapture(fight.TickIndex+Sec(8)-1,8)&&!boss.RecentCapture(fight.TickIndex+Sec(8),8),
                "HUD capture notice is independent of the respawn interval");
            Move(new Vector2(-24,-24));
        }
        Move(new Vector2(-24,-24));
        uint evolve=Sec(18*60);
        check(!boss.LordEvolvedAt(evolve-1)&&boss.LordEvolvedAt(evolve)&&
            boss.RespawnDelay(evolve-1)==Sec(180)&&boss.RespawnDelay(evolve)==Sec(150),
            "Allied evolution and neutral return use the same exact phase change");
        AdvanceTo(evolve-1);
        Capture(Sec(180));
        uint first=boss.NextSpawn;
        AdvanceTo(first-1);
        check(!boss.Alive&&boss.NextSpawn==first,"Evolution cannot retroactively shorten an existing countdown");
        AdvanceTo(first);
        check(boss.Alive,"Pre-evolution capture actually respawns at 180 seconds");
        Capture(Sec(150));
        uint second=boss.NextSpawn;
        AdvanceTo(second-1);
        check(!boss.Alive,"Late objective stays absent until its scheduled tick");
        AdvanceTo(second);
        check(boss.Alive&&boss.Health==boss.MaxHealth,"Late capture actually respawns full at 150 seconds");
    }

    internal static void CheckReplayDuration(Action<bool,string> check,float seconds,MatchMotion.HeroSpec[] roster,
        Vector2 half,float spawnZ,float spawnX)
    {
        OfflineSkirmish Create()=>new(new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),half,.5f,spawnZ,1.6f,spawnX),
            1,roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(.01f,1f,1f)),5f,0f,30f,seconds);
        var source=Create();
        var tape=new ReplayTape(1,0,Enumerable.Range(0,10).ToArray(),"arena-clock",false);
        source.EnableReplayRecording(tape);
        while(!source.Ended)source.Advance(Vector2.Zero,false,extraAim:Vector2.One);
        check(tape.Complete&&!tape.Invalid&&tape.FrameCount==ReplayTape.MaxFrames,
            "A match at the time limit records all frames");
        using var buffer=new MemoryStream();
        tape.Save(buffer);
        check(buffer.Length<=ReplayTape.MaxFileBytes,"The full recording still fits the original file budget");
        buffer.Position=0;
        var rebuilt=Create();
        var player=new ReplayPlayer(ReplayTape.Load(buffer),rebuilt);
        while(player.Step()&&!player.Complete){}
        check(player.Complete&&!player.Diverged&&source.ReplayDigest()==rebuilt.ReplayDigest(),
            "Every checkpoint and final state reproduce after the full clock runs out");
    }

    internal static void Run(Action<bool,string> check, List<LaneObjectives.Building> buildings,
        ArenaRoute[] routes, MatchMotion.HeroSpec[] roster, Vector2 half, float spawnZ, float spawnX, float coreZ,
        LaneCombat.CreepData wave, LaneCombat.DefenseData tower, LaneCombat.DefenseData core)
    {
        static bool Near(float a,float b)=>Math.Abs(a-b)<.001f;
        int outer=buildings.FindIndex(b=>b.Team==0&&!b.IsCore&&b.Route==0&&b.Tier==0);
        int home=buildings.FindIndex(b=>b.Team==0&&b.IsCore);
        var radii=Enumerable.Repeat(.5f,buildings.Count).ToArray();
        LaneCombat Create()=>new(buildings,radii,wave,tower,core,coreZ,routes);
        var original=wave.lanes;
        var normal=Create();
        check(ReferenceEquals(wave.lanes,original),"Route layout cannot mutate shared balance data");
        check(normal.FirstWaveSeconds==10f&&wave.wave_interval_sec==30f,"One match clock for the wave and the bots");
        uint start=SkillTiming.Ticks(wave.march_from_sec);
        float front=normal.MarchSpeed(0,start-1);
        check(front>normal.MarchSpeed(1,start-1)&&Near(front,normal.MarchSpeed(2,start-1)),
            "Side formations compensate for both longer paths");
        check(Near(normal.MarchSpeed(0,start),front*(1+wave.march_per_min_frac))&&
              Near(normal.MarchSpeed(0,start+60*MatchMotion.TickRate-1),normal.MarchSpeed(0,start))&&
              Near(normal.MarchSpeed(0,start+60*MatchMotion.TickRate),front*(1+2*wave.march_per_min_frac))&&
              Near(normal.MarchSpeed(0,1200*MatchMotion.TickRate),front*wave.march_max_mult),
              "March speed changes on exact minute boundaries and respects the cap");
        check(Near(LaneObjectives.WavePower(1200*MatchMotion.TickRate,wave.late_start_sec,wave.late_per_min_frac,wave.late_max_mult),
            wave.late_max_mult),"Late wave strength caps independently of march speed");

        float period=core.repair_interval_sec;
        core.repair_interval_sec=0;
        bool rejected=false;
        try{Create();}catch(ArgumentException){rejected=true;}
        check(rejected,"A recovering core requires a valid pulse interval");
        core.repair_interval_sec=period;
        wave.first_wave_sec=1f/MatchMotion.TickRate;
        wave.march_from_sec=2f/MatchMotion.TickRate;
        wave.attack_damage=0;
        tower.attack_damage=0; // isolate the core from nearby T3 fire
        var lanes=Create();
        var motion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),half,.5f,spawnZ,1.6f,spawnX);
        var sim=new OfflineSkirmish(motion,6,roster.ToDictionary(h=>h.Id,h=>
            new OfflineSkirmish.BasicAttack(h.Id==6?2f:.01f,10f,1f)),5f,0f,30f,1200f,lanes:lanes);
        void Until(uint tick)
        {
            while(sim.TickIndex<tick&&!sim.Ended)sim.Advance(Vector2.Zero,false);
            check(sim.TickIndex==tick,"Siege fixture stays live until the requested tick");
        }
        void Move(int hero,Vector2 point)
        {
            var delta=point-motion.HeroAt(hero).Position;
            motion.DashHero(hero,Vector2.Normalize(delta),delta.Length());
        }
        Until(1);
        var escort=lanes.Creeps.First(c=>c.Team==1&&c.Route==0);
        var stray=lanes.Creeps.First(c=>c.Team==1&&c.Route==1);
        check(Near(escort.MoveSpeed,front)&&Near(stray.MoveSpeed,wave.move_speed),"Spawned units use their own lane speed");
        var firstTower=buildings[outer].Position;
        stray.Position=firstTower;
        var rules=lanes.Objectives;
        float ShieldHit()
        {
            float before=rules.ShieldAt(outer,sim.TickIndex);
            lanes.KitHitBuilding(outer,1,100,sim.TickIndex);
            return before-rules.ShieldAt(outer,sim.TickIndex);
        }
        check(!lanes.BotHasTowerCover(1,firstTower,tower.attack_range)&&
            Near(ShieldHit(),100*tower.hero_damage_mult_without_creeps),
            "A displaced minion cannot open the next lane's tower for a player or bot");
        escort.Position=firstTower;
        check(lanes.BotHasTowerCover(1,firstTower,tower.attack_range)&&Near(ShieldHit(),100),
            "Matching escorts restore normal siege damage");
        var origin=buildings[home].Position;
        escort.Position=origin+Vector2.UnitX;
        Until(2);
        check(Near(escort.MoveSpeed,front*(1+wave.march_per_min_frac)),"Active waves adopt the clock change exactly once");
        check(lanes.DefenseCreepTarget(home)==escort.Id,"Core fires on an approaching wave first");
        check(!lanes.KitHitBuilding(home,1,100,sim.TickIndex)&&rules.CoreRepairAt(home)==0,
            "A protected core takes no damage and starts no recovery timer");

        Move(0,origin+new Vector2(0,1.5f));
        Move(5,origin+new Vector2(0,2.7f));
        sim.Advance(Vector2.Zero,true);
        check(lanes.DefenseHeroTarget(home)==5&&lanes.DefenseCreepTarget(home)<0,
            "An attack on the defender interrupts the core's minion lock");
        check(lanes.TryLocalTowerThreat(home,sim,5,out var reach,out var focused)&&focused&&
            Near(reach,core.attack_range+.5f)&&lanes.FocusedTower(5,motion.HeroAt(5))==home,
            "HUD and retreat AI see the same local core lock and range");
        uint cycle=lanes.DefenseCycle(home);
        float before=sim.PlayerAt(5).Health;
        Until(2+cycle);
        float first=before-sim.PlayerAt(5).Health;
        check(Near(first,core.attack_damage),"Core respects cooldown on a switch to an aggressor");
        before=sim.PlayerAt(5).Health;
        Until(2+2*cycle);
        check(Near(before-sim.PlayerAt(5).Health,first*(1+core.hero_ramp_per_hit)),
            "Core escalates damage on a repeated hit");
        Move(5,Vector2.Zero);
        sim.Advance(Vector2.Zero,false);
        check(lanes.DefenseHeroTarget(home)<0,"Exiting core range clears the lock during cooldown");

        foreach(int i in Enumerable.Range(0,buildings.Count).Where(i=>buildings[i].Team==0&&
            !buildings[i].IsCore&&buildings[i].Route==1).OrderBy(i=>buildings[i].Tier))
            rules.Hit(i,1,10000,false,true,sim.TickIndex);
        check(!rules.IsProtected(home),"Breaching a full route unlocks the objective");
        check(lanes.ChooseLordRoute(1)==1&&lanes.ChooseEscortRoute(1)==0,
            "The siege leader selects the breach and a healing escort selects the strongest intact route");
        rules.Hit(outer,1,10000,false,true,sim.TickIndex);
        check(lanes.ChooseLordRoute(1)==1&&lanes.ChooseEscortRoute(1)==2,
            "The escort follows remaining enemy tower HP, independent of the breach");
        escort.Position=origin;
        float hp=rules.BuildingAt(home).Health;
        lanes.KitHitBuilding(home,1,10,sim.TickIndex);
        check(Near(hp-rules.BuildingAt(home).Health,10),"An escort from any route supports the final push");
        escort.Health=0;
        hp=rules.BuildingAt(home).Health;
        lanes.KitHitBuilding(home,1,10,sim.TickIndex);
        check(Near(hp-rules.BuildingAt(home).Health,10*core.hero_damage_mult_without_creeps),
            "A dead escort immediately restores core fortification");
        uint due=sim.TickIndex+SkillTiming.Ticks(core.repair_delay_sec);
        hp=rules.BuildingAt(home).Health;
        Until(due-1);
        check(rules.CoreRepairAt(home)==due&&Near(hp,rules.BuildingAt(home).Health),
            "No early repair while the quiet period is active");
        rules.Hit(home,0,1,false,true,sim.TickIndex);
        Until(due);
        float pulse=buildings[home].MaxHealth*core.repair_fraction;
        check(Near(rules.BuildingAt(home).Health,hp+pulse)&&rules.CoreRepairAt(home)==due+SkillTiming.Ticks(period),
            "Invalid damage does not postpone recovery, first pulse schedules the next");
        uint next=rules.CoreRepairAt(home);
        rules.Hit(home,1,1,false,true,next);
        rules.RepairCore(home,next);
        check(Near(rules.BuildingAt(home).Health,hp+pulse-1)&&rules.CoreRepairAt(home)==next+SkillTiming.Ticks(core.repair_delay_sec),
            "Real damage wins on the exact recovery tick");
        for(int i=0;i<20&&rules.CoreRepairAt(home)>0;i++)rules.RepairCore(home,rules.CoreRepairAt(home));
        check(rules.BuildingAt(home).Health==buildings[home].MaxHealth&&rules.CoreRepairAt(home)==0,
            "Recovery stops at the original maximum");
        rules.Hit(home,1,10000,false,true,10000);
        rules.RepairCore(home,20000);
        check(rules.Winner==1&&rules.BuildingAt(home).Health==0&&rules.CoreRepairAt(home)==0,
            "Victory is terminal and destroyed cores cannot recover");
    }
}

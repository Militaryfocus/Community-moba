using System.Numerics;
using Rubezh.Simulation;

internal static class ReplayMarkerChecks
{
    // One deterministic match with controlled timing, real manual attacks,
    // a tower death, two neutral captures, a respawn and a final core hit.
    private static OfflineSkirmish Match(float towerDamage=20)
    {
        var slots=new[]{0,-2,-1,1,2};
        var roster=Enumerable.Range(1,10).Select(i=>new MatchMotion.HeroSpec(i,i<=5?0:1,slots[(i-1)%5],100,0,.5f)).ToArray();
        var motion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),new Vector2(30),.5f,2,7);
        var lane=new LaneCombat(new[]{
            new LaneObjectives.Building(1,new Vector2(2,-2),100,false,false),
            new LaneObjectives.Building(1,new Vector2(0,4),100,true,false)},
            new[]{.5f,.5f},new LaneCombat.CreepData(),
            new LaneCombat.DefenseData{attack_range=4,attack_damage=towerDamage,attack_cooldown=5,hero_damage_mult_without_creeps=1},
            new LaneCombat.DefenseData(),4);
        var guardian=new GuardianEncounter(new GuardianEncounter.Data{hp_max=50,attack_range=8,attack_damage=1,
            attack_cooldown=120,attack_windup_sec=60,attack_half_angle_deg=45,leash_sec=10,
            spawn_sec=1,respawn_sec=180,blessing_waves=1},new Vector2(-2,0),.5f,8);
        var idleCamp=new Vector2(20,20);
        var neutrals=new NeutralObjectives(new NeutralObjectives.RiverData{first_sec=2,interval_sec=40,last_sec=2,
            hp=50,body_radius=.5f,attack_range=.1f,damage=1,cooldown_sec=10,contest_min_team=2},
            new[]{new Vector2(1,-2),new Vector2(-1,2)},
            new NeutralObjectives.CampData{hp=50,body_radius=.5f,chase_speed=1,return_speed=1,leash_radius=2,respawn_sec=50},
            new[]{new NeutralObjectives.CampSite(idleCamp,new[]{idleCamp},false)},0,1);
        return new OfflineSkirmish(motion,1,roster.ToDictionary(h=>h.Id,h=>
            new OfflineSkirmish.BasicAttack(h.Id==1?10f:.01f,200,.25f)),5,0,30,45,
            lanes:lane,guardian:guardian,neutrals:neutrals);
    }

    internal static void Run(Action<bool,string> check)
    {
        const int hz=MatchMotion.TickRate;
        var sim=Match();
        var plan=default(BattlePlan).With(1,11);
        var tape=new ReplayTape(31,0,Enumerable.Range(0,10).ToArray(),"marker-coverage",false,plan);
        sim.EnableReplayRecording(tape);
        while(!sim.Ended)
        {
            if(sim.TickIndex==hz||sim.TickIndex==24*hz)
                check(sim.TrySendTacticalSignal(0,TacticalSignalKind.Attention,Vector2.One),"Record an external replay command");
            var target=(sim.TickIndex+1) switch
            {
                8*hz=>new CombatTarget(AttackMode.Hero,5),
                12*hz=>new CombatTarget(AttackMode.Spirit),
                16*hz=>new CombatTarget(AttackMode.Guardian),
                29*hz=>new CombatTarget(AttackMode.Structure,0),
                37*hz=>new CombatTarget(AttackMode.Structure,1),
                _=>default
            };
            sim.Advance(Vector2.Zero,target.Active,target:target);
        }
        check(tape.Complete&&tape.MarkerCount==6&&sim.CoreDestroyed&&tape.FrameCount==37*hz,
            $"Real combat produces six replay markers, got {tape.MarkerCount} at {tape.FrameCount} ticks");
        using var buffer=new MemoryStream();
        tape.Save(buffer);
        buffer.Position=0;
        var saved=ReplayTape.Load(buffer);
        check(saved.MarkerCount==6&&saved.ActionCount==2&&saved.Plan.Code==plan.Code,
            "The event index round-trips with the loadout and player actions");
        var expected=new[]{(8*hz,ReplayEvent.Kill),(12*hz,ReplayEvent.River),(16*hz,ReplayEvent.Guardian),
            (20*hz+1,ReplayEvent.Death),(29*hz,ReplayEvent.Tower),(37*hz,ReplayEvent.Siege)};
        var rebuilt=Match();
        var player=new ReplayPlayer(saved,rebuilt);
        check(player.BeginSeek()&&!player.BeginSeek(),"Only one forward preview can be active");
        player.AdvanceSeek();
        check(player.Frame==ReplayPlayer.SeekTicksPerFrame&&player.Seeking.HasValue,"Seeking has a fixed per-frame budget");
        player.CancelSeek();
        int paused=player.Frame;
        player.AdvanceSeek();
        check(player.Frame==paused&&player.Seeking==null,"Stopping a preview retains the verified playback position");
        foreach(var (tick,kind) in expected)
        {
            check(player.NextStop is {} mark&&mark.Tick==tick&&mark.Has(kind)&&player.BeginSeek(),
                $"Next stop is {kind} at the actual event tick");
            while(player.Seeking.HasValue)
            {
                int prior=player.Frame;
                player.AdvanceSeek();
                check(!player.Diverged&&player.Frame>prior&&player.Frame-prior<=ReplayPlayer.SeekTicksPerFrame,
                    "Seeking advances sequentially through bounded verified batches");
            }
            check(rebuilt.TickIndex==tick-5*hz&&player.Frame==rebuilt.TickIndex&&player.Preview?.Tick==tick,
                "The selected preview stays focused even when another event occurs within the five-second lead");
            if(kind==ReplayEvent.Kill)
                check(rebuilt.TacticalSignals(0).Count==1,"Seeking applies the intervening signal");
        }
        check(!player.BeginSeek(),"Repeated presses cannot loop on the final preview");
        while(player.Step()&&!player.Complete){}
        check(player.Complete&&!player.Diverged&&rebuilt.ReplayDigest()==sim.ReplayDigest(),
            "Forward previews and ordinary playback converge to the same final state");

        var altered=new ReplayPlayer(saved,Match(100));
        check(altered.BeginSeek(),"Mismatched fixture starts before its first checkpoint");
        altered.AdvanceSeek();
        check(altered.Diverged&&!altered.Seeking.HasValue&&altered.Frame==1,
            "An unexpected death stops playback at the diverging event, even during a seek");
    }
}

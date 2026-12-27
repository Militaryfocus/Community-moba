using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Rubezh.Preview;

internal static class KitChecks
{
    internal static void Run(string balance)
    {
        Require(MobileRenderBudget.CappedResolution(2048,903)==(1633,720), "Huawei QA cap preserves aspect");
        Require(MobileRenderBudget.CappedResolution(903,2048)==(720,1633), "Portrait startup preserves aspect");
        Require(MobileRenderBudget.CappedResolution(1280,720)==(1280,720), "Native 720p unchanged");
        Require(MobileRenderBudget.CappedResolution(960,540)==(960,540), "Never upsample lower resolution");
        Require(MobileRenderBudget.CappedResolution(2400,1080)==(1600,720), "Exact wide phone aspect");
        Require(MobileRenderBudget.CappedResolution(2048,903,600)==(1361,600), "Fallback 600 preserves aspect");
        Require(MobileRenderBudget.CappedResolution(2048,903,540)==(1225,540), "Fallback 540 preserves aspect");
        Require(MobileRenderBudget.CappedResolution(800,450,540)==(800,450), "Fallback never upsamples");
        var report=new DevicePerformanceReport{version="qa-ver"};
        Require(report.ValidFor("qa-ver")&&!report.ValidFor("older"),"Device report cannot mix versions");
        for(int i=0;i<95;i++)report.Frame(16,false);
        for(int i=0;i<4;i++)report.Frame(40,true);
        report.Frame(280,true);
        report.Frame(double.NaN,false);report.Frame(0,false);report.Frame(-1,false);report.Frame(double.PositiveInfinity,false);
        Require(report.frames==100&&report.humanFrames==95&&report.spectateFrames==5,"Report counts only finite positive active frames");
        Require(report.budget30==95&&report.budget60==95&&report.PercentileUpper95()==16&&report.worstMs==280,"Report p95 and frame budgets use measured frame time");
        Require(report.Summary().Contains("GPU ms: n/a (0 samples)"),"Unsupported counters stay unavailable");
        report.Window(30,2,20,2,512,2,80,2,1000,2,100,250);
        report.Window(10,1,0,0,0,1,50,1,600,1,120,240);
        Require(report.cpuSamples==3&&report.gpuSamples==2&&report.allocSamples==3&&report.managedFirst==100&&report.managedLast==120&&report.managedPeak==120&&report.unityFirst==250&&report.unityLast==240&&report.unityPeak==250&&report.unityMemorySamples==2,"Window statistics retain valid sample counts and memory range");
        report.MatchCompleted();Require(report.completedMatches==1,"Completed game is counted independently from frames");
        Require(report.ValidFor("qa-ver"),"Complete report invariants");
        var reportOptions=new JsonSerializerOptions{IncludeFields=true};
        var restored=JsonSerializer.Deserialize<DevicePerformanceReport>(JsonSerializer.Serialize(report,reportOptions),reportOptions);
        Require(restored!=null&&restored.ValidFor("qa-ver")&&restored.Summary()==report.Summary(),"Versioned primitive report fields round-trip with the same measurements");
        Require(report.Summary().Contains("5v5 p95 upper ms: n/a"),"Missing fights stay unavailable");
        for(int i=0;i<19;i++)report.FightFrame(16,5,5,true);
        report.FightFrame(280,5,5,true);
        report.FightFrame(40,5,4,true);
        report.FightFrame(40,5,5,false);
        Require(report.ValidFor("qa-ver") && report.fullFightFrames==20 && report.Summary().Contains("5v5 p95 upper ms: 16"),
            "Full fight p95 excludes missing heroes and idle frames");
        report.FightFrame(251,5,5,true);
        Require(report.Summary().Contains("5v5 p95 upper ms: >250"),"Full fight overflow");
        report.fullFightHistogram[3]++;
        Require(!report.ValidFor("qa-ver"),"Corrupt fight histogram rejected");
        report.fullFightHistogram[3]--;
        report.histogram[1]++;
        Require(!report.ValidFor("qa-ver"),"Corrupt saved histogram rejected");
        Require(MobileFrameRatePolicy.CompatibleTarget(59.94,60)==60&&MobileFrameRatePolicy.CompatibleTarget(90,60)==45,
            "Requested frame cap respects native refresh divisors");
        Require(MobileFrameRatePolicy.CompatibleTarget(120,60)==60&&MobileFrameRatePolicy.CompatibleTarget(119.88,120)==120,
            "High refresh reports compatible targets, not achieved FPS");
        Require(MobileFrameRatePolicy.Next(60,60)==30&&MobileFrameRatePolicy.Next(90,60)==90&&MobileFrameRatePolicy.Next(120,60)==120,
            "Only compatible high frame choices are shown");
        Require(MobileFrameRatePolicy.AvailableRequest(60,120)==60&&MobileFrameRatePolicy.AvailableRequest(double.NaN,90)==60,
            "Stale or unknown display mode clamps advanced requests to default");
        Require(!MobileFrameRatePolicy.SupportsHigh(144,120)&&!MobileFrameRatePolicy.SupportsHigh(double.PositiveInfinity,90),
            "No false high-FPS capability based on nondivisible or invalid refresh");
        var stress=new DeviceStressRun("qa-ver",60,60);
        stress.Frame(1000);Require(stress.Report.frames==0,"Soak excludes lobby frames");
        Require(stress.BeginMatch()&&!stress.BeginMatch(),"Exactly one active match per soak");
        for(int i=0;i<60*20*30;i++)stress.Frame(1000.0/30);
        Require(stress.FinishMatch()&&!stress.FinishMatch()&&stress.Report.completedMatches==1,"Match completion counted once");
        stress.Frame(5000);Require(stress.Report.frames==36000,"Scene transitions excluded");
        stress.Interrupt();Require(stress.BeginMatch(),"Next bot match can continue soak");
        for(int i=0;i<60*40*30+2;i++)stress.Frame(1000.0/30);
        Require(stress.Completed&&!stress.Running&&stress.Report.ElapsedMs>=DeviceStressRun.GoalMs&&stress.Interruptions==1,
            "60 active minutes require actual frames across matches");
        long completedFrames=stress.Report.frames;stress.Frame(1000);stress.Stop();
        Require(stress.Report.frames==completedFrames&&!stress.Stopped&&!stress.BeginMatch(),"Completed result is immutable");
        var stoppedStress=new DeviceStressRun("qa-ver",90,90);
        stoppedStress.BeginMatch();stoppedStress.Frame(1000);stoppedStress.Stop();
        Require(stoppedStress.Stopped&&!stoppedStress.Completed&&stoppedStress.Summary().Contains("STOPPED"),"Manual cancellation never masquerades as a completed soak");
        var jade=new DeviceStressRun("qa-ver",30,30,20);
        Require(jade.BeginMatch()&&jade.MatchSeed==77900&&jade.FrameBudget=="INCOMPLETE","Short run needs a full sample");
        jade.Thermal(1);jade.Memory(12,21);
        for(int i=0;i<9000;i++)jade.Frame(i%3==0?34:33);
        Require(jade.FinishMatch()&&jade.First.frames==9000&&jade.Last.frames==0,"First 5 minutes");
        jade.Frame(99999);jade.Thermal(6);
        Require(jade.BeginMatch()&&jade.MatchSeed==77937&&jade.MatchSeed==stress.MatchSeed,"Same seed progression across test modes");
        for(int i=0;i<18000;i++)jade.Frame(i%3==0?34:33);
        jade.Thermal(3);jade.Memory(24,42);
        for(int i=0;i<9000;i++)jade.Frame(i%3==0?34:33);
        Require(jade.Completed&&jade.RemainingMs==0&&jade.Report.frames==36000&&jade.FrameBudget=="PASS"&&
            jade.Last.frames==9000&&jade.First.thermalPeak==1&&jade.Last.thermalPeak==3&&jade.Report.thermalPeak==3&&
            jade.First.unityPeak==21&&jade.Last.unityPeak==42&&jade.Summary().Contains("20 MIN: COMPLETED"),
            "20 minute measurement, background exclusion, thermal and memory separation");
        foreach(int variant in new[]{0,1,2,3})
        {
            var other=new DeviceStressRun("qa-ver",30,variant==3?60:30,20);
            other.BeginMatch();
            if(variant==2)other.Interrupt();
            for(int i=0;i<40000&&other.Running;i++)
                other.Frame(variant==0?35:variant==1&&i%10==0?42:33);
            Require(other.Completed&&other.FrameBudget==(variant==3?"N/A":variant==2?"INCOMPLETE":"FAIL"),
                "Check mean, long tail, interruption and different frame cap independently");
        }
        Console.WriteLine("PASS 20 / 60 minute QA accounting, first and last windows, interruptions and frame limits (synthetic timings)");
        var wireReport=new DevicePerformanceReport{version="0.1.1"};
        wireReport.Frame(16,false);wireReport.Frame(35,true);wireReport.MatchCompleted();
        wireReport.Window(10,1,0,0,200,1,50,1,600,1,120,240);
        var wire=ArenaQaTelemetrySnapshot.Create(wireReport,"fa1ef960-15c7-4a56-a9f1-bee71028db01",1,"gameplay","active",
            60,60,60,"Model\n","Android","GPU","Vulkan",0,0);
        Require(wire!=null&&wire.metrics.frames==2&&wire.metrics.humanFrames==1&&wire.metrics.spectateFrames==1&&
            wire.metrics.p95UpperMs==35&&wire.metrics.gpuSamples==0&&wire.model=="Model","Bounded QA upload retains measured aggregates, not raw frames or control characters");
        Require(ArenaQaTelemetrySnapshot.Create(wireReport,"not-uuid",1,"gameplay","active",60,60,60,"","","","",0,0)==null,
            "Telemetry rejects non-session identifier");
        string wireJson=JsonSerializer.Serialize(wire,new JsonSerializerOptions{IncludeFields=true});
        Require(!wireJson.Contains("histogram")&&!wireJson.Contains("deviceId")&&!wireJson.Contains("account")&&!wireJson.Contains("input"),
            "QA wire allowlist excludes raw histogram, identifiers, account and input");
        var exitWire=new ArenaQaExitSnapshot{reason=5,exitStatus=9,importance=100,matchedPreviousMarker=true,
            previousVersion="0.1.1",exitAgeSecondsAtCollection=16,exitSamplePssKiB=1024,exitSampleRssKiB=2048,
            hasCheckpoint=true,checkpoint=new ArenaQaExitCheckpoint{phase="gameplay",secondsSinceStart=60,
                processPssKiB=4096,nativeHeapAllocatedBytes=32768,deviceAvailableMemoryBytes=123456,
                managedExceptions=1,managedErrors=1,unityLowMemorySignals=0,deviceLowMemory=false}};
        Require(exitWire.NormalizeAndValidate(),"Bounded Android exit DTO accepts matched process and memory samples");
        wire!.exit=exitWire;
        Require(JsonSerializer.Serialize(wire,new JsonSerializerOptions{IncludeFields=true})==wireJson,
            "Ordinary QA boot/gameplay serializer never includes the optional exit diagnostic");
        exitWire.previousVersion="0.1.1\n";Require(!exitWire.NormalizeAndValidate(),"Reject invalid previous build");
        exitWire.previousVersion="0.1.1";exitWire.matchedPreviousMarker=false;
        Require(!exitWire.NormalizeAndValidate(),"Never associate a build with an unmatched process");
        exitWire.previousVersion="unknown";Require(!exitWire.NormalizeAndValidate(),"Unmatched process cannot carry checkpoint");
        exitWire.hasCheckpoint=false;Require(exitWire.NormalizeAndValidate()&&exitWire.checkpoint!.phase=="unknown"&&
            exitWire.checkpoint.processPssKiB==0,"Unknown previous build carries only valid exit reason, no stale memory checkpoint");
        exitWire.exitSampleRssKiB=-1;Require(!exitWire.NormalizeAndValidate(),"Reject negative exit memory");
        Console.WriteLine("PASS: sanitized Android exit DTO and independent backward-compatible telemetry.");
        var governor=new MobileRenderBudget.Governor();
        for(int i=0;i<180;i++) Require(!governor.Observe(1f/45f,true),"Stable 45 FPS cannot downgrade");
        Require(governor.Level==0,"Default render tier remains 720");
        for(int i=0;i<150;i++) Require(!governor.Observe(1f/22f,false),"Do not resize during a gesture");
        Require(governor.Pending&&governor.Level==0,"Sustained low FPS may reduce shading while the gesture keeps resolution fixed");
        Require(governor.Observe(1f/22f,true)&&governor.Cap==600,"Sustained low FPS requests first tier on release");
        Require(!governor.Observe(2f,true),"Pause/stall does not advance quality tier");
        for(int i=0;i<65;i++) Require(!governor.Observe(1f/22f,true),"Second tier must wait a fresh full window");
        for(int i=0;i<4;i++) governor.Observe(1f/22f,true);
        Require(governor.Level==2&&governor.Cap==540,"Second sustained window requests 540");
        for(int i=0;i<120;i++) Require(!governor.Observe(1f/22f,true),"No downgrade below safe minimum");
        var recovered=new MobileRenderBudget.Governor();
        for(int i=0;i<100;i++) recovered.Observe(1f/22f,false);
        for(int i=0;i<180;i++) recovered.Observe(1f/45f,false);
        Require(!recovered.Observe(1f/45f,true)&&recovered.Level==0,"Recovered frame rate cancels deferred fallback");
        Require(!recovered.Pending,"Recovered quality window clears pending resize");
        for(int i=0;i<120;i++) Require(!recovered.Observe(1f/30f,true),"Stable 30 FPS retains current quality");
        var ring=SkillFieldRingLayout.Create();
        Require(ring.Vertices.Length==96 && ring.Indices.Length==288,"Field mesh stays in fixed low-poly budget");
        Require(SkillFieldRingLayout.Opacity(true)>SkillFieldRingLayout.Opacity(false) &&
            SkillFieldRingLayout.Opacity(true)<1f && SkillFieldRingLayout.Opacity(false)>0f,
            "Active and warning rings differ but remain transparent");
        float ringArea=0;
        for(int i=0;i<ring.Indices.Length;i+=3)
        {
            var a=ring.Vertices[ring.Indices[i]];
            var b=ring.Vertices[ring.Indices[i+1]];
            var c=ring.Vertices[ring.Indices[i+2]];
            var u=b-a;var v=c-a;
            float area=MathF.Abs(u.X*v.Y-u.Y*v.X)*.5f;
            Require(area>0f,"Non-degenerate field triangle");
            ringArea+=area;
            // Each triangle stays entirely in its angular sector; its
            // projection on the sector axis cannot enter the empty center.
            var axis=Vector2.Normalize(a+b+c);
            Require(Vector2.Dot(a,axis)>.43f && Vector2.Dot(b,axis)>.43f &&
                Vector2.Dot(c,axis)>.43f,"No triangle covers the field interior");
        }
        Require(ringArea < MathF.PI*.25f*.23f,"Less than 23 percent of disk area drawn");
        Console.WriteLine("PASS: 96 field annulus triangles, empty center, bounded translucent alpha.");
        var ids = new[] { "iskra", "granit", "lada", "strizh", "mgla", "tikhon", "omela", "gorn", "ratibor", "veya", "klin", "asteria" };
        var configs = new Dictionary<string, OfflineSkirmish.KitSpec>();
        foreach (var id in ids)
        {
            var path = Path.Combine(balance, $"hero_{id}.json");
            var spec = JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(File.ReadAllText(path),
                new JsonSerializerOptions { IncludeFields = true }) ?? throw new Exception($"Missing {id}");
            Require(spec.id == id && spec.skills.Length == 3, $"Invalid {id} data");
            configs[id] = spec;
        }
        LiveKitChecks.Run(balance, configs);
        CheckCastDecisions(balance,configs);
        CheckProgression(balance,configs);

        foreach (var (id, kit) in configs)
        for (var slot = 1; slot <= 3; slot++)
        {
            var sim = Fixture(kit);
            sim.EnableSkillVisuals(0);
            sim.Advance(Vector2.Zero, false);
            var skill = kit.skills[slot - 1];
            var aim = Vector2.UnitY;
            if (skill.kind == "heal") sim.ApplyLaneDamage(0, 100f, 1);
            if (skill.kind == "shield") aim = Vector2.Zero;
            if (skill.kind == "aoe") aim = skill.place_frac > 0f ? aim / skill.range : Vector2.Zero;
            Cast(sim, slot, aim);
            var castTick = sim.TickIndex;
            Require(sim.SkillCue(slot) == castTick, $"{id}/{slot}: no authoritative cue");
            Require(sim.SkillCooldown(slot) > 0f, $"{id}/{slot}: cooldown did not start");
            Require(sim.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Cast && c.Owner==0 && c.Slot==slot),
                $"{id}/{slot}: no visual cast event");
            Cast(sim, slot, aim);
            Require(sim.SkillCue(slot) == castTick, $"{id}/{slot}: cast during cooldown");
            Require(!sim.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Cast && c.Owner==0 && c.Slot==slot),
                $"{id}/{slot}: rejected cast emitted a fresh visual");
        }

        // MAP-001 NAV-002/003: actual original hero configs select
        // different movement policies, yet the same preview/apply endpoint.
        var terrain=new MapMotion.Circle(Vector2.Zero,1f,new MapMotion.ObstacleRules
            { blocks_movement=true,allows_dash=true,allows_teleport=true });
        foreach(var (id,slot,cross) in new[]{("ratibor",2,false),("strizh",2,false),("lada",1,true),("mgla",1,true)})
        {
            var fight=Fixture(configs[id],spawnDepth:4f,obstacles:new[]{terrain},constrained:true,moveSpeed:0f);
            Require(fight.TryAimPreview(slot,Vector2.UnitY,out var preview,out _),id+": valid terrain aim preview");
            Cast(fight,slot,Vector2.UnitY);
            var landed=fight.PlayerAt(0).Hero.Position;
            Require(Vector2.Distance(preview,landed)<.0001f,id+": cast matches terrain preview");
            Require(cross?landed.Y>1.55f:landed.Y< -1.55f,id+": configured wall passage respected");
            Require(MapMotion.Legal(landed,.55f,new[]{terrain},new Vector2(39f)),id+": legal endpoint");
        }
        var visionWall=new MapMotion.Circle(Vector2.Zero,.8f,new MapMotion.ObstacleRules
            {blocks_movement=true,blocks_vision=true,blocks_projectile=true});
        var passKit=JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(
            File.ReadAllText(Path.Combine(balance,"hero_iskra.json")),new JsonSerializerOptions{IncludeFields=true})!;
        passKit.skills[0].range=8.5f; // other opponent slots lie outside tap range
        var obstructed=Fixture(passKit,spawnDepth:4f,obstacles:new[]{visionWall},constrained:true,moveSpeed:0f);
        obstructed.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,8.2f,7f,.33f);
        Require(!obstructed.CanSeeHero(0,1)&&!obstructed.CanSeeHero(1,0),"Configured vision blocker hides across teams");
        // Production Iskra is pass-through: no universal wall rule. It may
        // hit a hidden target with a manually directed shot, not select it.
        Require(!obstructed.TryTapAim(1,out _),"Tap does not select hidden opponent through terrain");
        Cast(obstructed,1,Vector2.UnitY);
        for(int tick=0;tick<30;tick++)obstructed.Advance(Vector2.Zero,false);
        Require(obstructed.PlayerAt(1).Health<1000f,"Configured pass-through blind shot can hit");
        var stopKit=JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(
            File.ReadAllText(Path.Combine(balance,"hero_iskra.json")),new JsonSerializerOptions{IncludeFields=true})!;
        stopKit.skills[0].projectile_terrain="stop";
        var stopFight=Fixture(stopKit,spawnDepth:4f,obstacles:new[]{visionWall},constrained:true,moveSpeed:0f);
        Require(stopFight.TryAimPreview(1,Vector2.UnitY,out var end,out _) && end.Y<0f,"Stopping projectile preview clips at wall");
        Cast(stopFight,1,Vector2.UnitY);
        for(int tick=0;tick<30;tick++)stopFight.Advance(Vector2.Zero,false);
        Require(stopFight.PlayerAt(1).Health==1000f&&stopFight.KitProjectileCount==0,"Stopping projectile cannot damage behind blocker");
        var boltCfg=stopKit.skills[0].Bolt;
        var swept=new BoltMotion.State(new Vector2(0,4),Vector2.UnitY,1);
        var start=new Vector2(0,-4);
        var entry=MapMotion.ProjectileEntry(start,swept.Position,boltCfg.Radius,new[]{visionWall});
        Require(BoltMotion.ImpactScore(swept,boltCfg,new Vector2(0,-2.5f),.2f,start,entry)<entry,
            "Target before a blocking wall still receives first swept contact");
        Require(float.IsPositiveInfinity(BoltMotion.ImpactScore(swept,boltCfg,new Vector2(0,2.5f),.2f,start,entry)),
            "Target behind a blocking wall is excluded even on a large step");
        Console.WriteLine("PASS: MAP-001 per-hero ground/leap/phase preview and casting, independent vision/projectile channels.");

        var ratibor = Fixture(configs["ratibor"]);
        ratibor.ApplyLaneDamage(0, 700f, 1);
        Require(MathF.Abs(ratibor.PlayerAt(0).Shield - 120f) < .001f, "Ratibor passive must use original maximum-HP fraction");
        ratibor.ApplyLaneDamage(0, 100f, 1);
        Require(MathF.Abs(ratibor.PlayerAt(0).Shield - 20f) < .001f, "Ratibor passive cannot refresh during internal cooldown");

        var lada = Fixture(configs["lada"]);
        lada.ApplyLaneDamage(0, 100f, 1);
        Cast(lada, 3, Vector2.Zero);
        Require(MathF.Abs(lada.PlayerAt(0).Health - 1000f) < .001f, "Lada heal may not exceed full health");

        var tikhon = Fixture(configs["tikhon"]);
        tikhon.EnableSkillVisuals(0);
        tikhon.ApplyLaneDamage(2, 200f, 1);
        Cast(tikhon, 2, Vector2.Zero);
        Require(tikhon.PlayerAt(0).Shield == 0f && tikhon.PlayerAt(2).Shield == configs["tikhon"].skills[1].amount,
            "Tikhon shield must select weakest living ally in range");
        Require(tikhon.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Shield &&
            c.Owner==0 && c.Target==2 && c.Amount==configs["tikhon"].skills[1].amount),
            "Shield visual follows actual chosen ally and amount");
        Require((tikhon.VisualStatus(2)&OfflineSkirmish.KitVisualStatus.Guard)!=0,"Shield status active");
        tikhon.ApplyLaneDamage(0,200f,1);
        float beforeHeal=tikhon.PlayerAt(0).Health;
        Cast(tikhon,1,Vector2.Zero);
        float healed=tikhon.PlayerAt(0).Health-beforeHeal;
        Require(healed>0f && tikhon.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Heal &&
            c.Owner==0 && c.Target==0 && MathF.Abs(c.Amount-healed)<.01f),
            "Heal visual reports effective health gain, not nominal skill power");

        // Current Gromhard: real delayed hook, progressive ground-safe pull,
        // one-impact slam and three timed ultimate pulses.
        var hook=Fixture(configs["granit"],spawnDepth:3f,moveSpeed:0f);
        var origin=hook.PlayerAt(0).Hero.Position;
        var hookStart=hook.PlayerAt(1).Hero.Position;
        Cast(hook,1,Vector2.UnitY);
        Require(hook.KitProjectileCount==0 && hook.PlayerAt(1).Health==1000f,"Hook windup before throw");
        for(int t=0;t<45;t++)hook.Advance(Vector2.Zero,false);
        Require(hook.PlayerAt(1).Health<1000f && Vector2.Distance(hook.PlayerAt(1).Hero.Position,origin)<Vector2.Distance(hookStart,origin)-1f,"Hook hits and pulls enemy toward caster");
        var hookWall=Fixture(configs["granit"],spawnDepth:3f,moveSpeed:0f,obstacles:new[]{visionWall},constrained:true);
        Cast(hookWall,1,Vector2.UnitY);for(int t=0;t<45;t++)hookWall.Advance(Vector2.Zero,false);
        Require(hookWall.PlayerAt(1).Health==1000f,"Hook cannot cross projectile-blocking terrain");
        var slam=Fixture(configs["granit"],spawnDepth:1f,moveSpeed:0f);
        Cast(slam,2,Vector2.Zero);Require(slam.PlayerAt(1).Health==1000f,"Hammer damage waits for impact");
        for(int t=0;t<15;t++)slam.Advance(Vector2.Zero,false);
        Require(slam.PlayerAt(1).Health<1000f && (slam.VisualStatus(1)&OfflineSkirmish.KitVisualStatus.Stun)!=0,"Hammer impact stuns nearby enemy");
        var ult=Fixture(configs["granit"],spawnDepth:1.2f,moveSpeed:0f);
        Cast(ult,3,Vector2.Zero);float prior=ult.PlayerAt(1).Health;int hits=0;
        for(int t=0;t<65;t++){ult.Advance(Vector2.Zero,false);float next=ult.PlayerAt(1).Health;if(next<prior-.01f)hits++;prior=next;}
        Require(hits==3,"Ultimate deals exactly three timed hits");
        Console.WriteLine("PASS: Gromhard throw windup, hook pull and wall, slam stun, three-hit ultimate.");
        var hidden = Fixture(configs["granit"],spawnDepth:12f);
        hidden.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,.5f,.5f);
        hidden.EnableSkillVisuals(1);
        Require(!hidden.CanSeeHero(1,0),"Fixture caster hidden from opposing team");
        Cast(hidden,2,Vector2.Zero);
        Require(hidden.SkillCue(2)==hidden.TickIndex && hidden.SkillVisuals.Count==0,
            "Hidden hammer cast does not leak to enemy presentation");

        var hiddenBolt = Fixture(configs["gorn"], spawnDepth: 4f);
        hiddenBolt.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(), 1.5f, 3.5f, 3.5f);
        Cast(hiddenBolt, 1, Vector2.UnitY);
        Require(hiddenBolt.KitProjectileCount == 1, "Bolt must persist after cast");
        for (int step=0; step<12 && hiddenBolt.KitProjectileCount>0 &&
            !hiddenBolt.KitProjectileVisible(0,1); step++)
            hiddenBolt.Advance(Vector2.Zero,false);
        Require(hiddenBolt.KitProjectileCount==1 && hiddenBolt.KitProjectileVisible(0,1) &&
            !hiddenBolt.CanSeeHero(1,0), "Bolt reaches vision while hostile caster is concealed");
        Require(hiddenBolt.KitProjectileVisualOwner(0,1)==(-1,true),
            "Visible hostile projectile must not identify unseen caster");
        Require(hiddenBolt.KitProjectileVisualOwner(0,0)==(0,false),
            "Allied projectile retains signature color");

        var hiddenField = Fixture(configs["gorn"], spawnDepth:4f);
        hiddenField.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,3.5f,3.5f);
        Cast(hiddenField,3,Vector2.UnitY);
        Require(hiddenField.KitFieldCount==1 && hiddenField.KitFieldVisible(0,1) &&
            !hiddenField.CanSeeHero(1,0), "Field placed in enemy vision from concealed caster");
        Require(hiddenField.KitFieldVisualOwner(0,1)==(-1,true),
            "Visible hostile field must not identify unseen caster");
        Require(hiddenField.KitFieldVisualOwner(0,0)==(0,false),
            "Allied field retains signature color");

        var seen = Fixture(configs["gorn"],spawnDepth:4f);
        seen.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12f,12f);
        Cast(seen,1,Vector2.UnitY);
        Cast(seen,3,Vector2.UnitY);
        Require(seen.CanSeeHero(1,0) && seen.KitProjectileVisualOwner(0,1)==(0,true) &&
            seen.KitFieldVisualOwner(0,1)==(0,true), "Seen hostile caster retains signature color");

        // A real projectile hit can explicitly reveal a target; ordinary
        // projectiles above do not. This opt-in fixture does not rebalance
        // the production hero configuration.
        OfflineSkirmish.KitSpec CopyKit(string id)=>JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(
            JsonSerializer.Serialize(configs[id],new JsonSerializerOptions{IncludeFields=true}),
            new JsonSerializerOptions{IncludeFields=true})!;
        var revealKit=CopyKit("iskra");
        revealKit.skills[0].vision_reveal_sec=1f;
        var revealMatch=Fixture(revealKit,spawnDepth:4f,moveSpeed:0f);
        revealMatch.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,.5f,.5f);
        Require(!revealMatch.CanSeeHero(0,1),"Unseen target before explicit projectile");
        Cast(revealMatch,1,Vector2.UnitY);
        for(int k=0;k<50 && revealMatch.PlayerAt(1).Health>=1000f;k++)
            revealMatch.Advance(Vector2.Zero,false);
        Require(revealMatch.PlayerAt(1).Health<1000f &&
            revealMatch.HeroVisibility(0,1)==OfflineSkirmish.VisibilityState.Revealed,
            "Confirmed projectile hit applies configured reveal outside ordinary sight");
        for(int k=0;k<30;k++)revealMatch.Advance(Vector2.Zero,false);
        Require(!revealMatch.CanSeeHero(0,1),"Configured reveal expires exactly");
        var scoutKit=CopyKit("gorn");
        scoutKit.skills[2].vision_radius=5f;
        scoutKit.skills[2].vision_reveals_brush=true;
        var scoutMatch=Fixture(scoutKit,spawnDepth:4f,moveSpeed:0f);
        scoutMatch.ConfigureBrush(new[]{new OfflineSkirmish.Brush(new Vector2(0,4),new Vector2(1,1))},1.5f,.5f,.5f);
        Require(!scoutMatch.CanSeeHero(0,1),"Scout target concealed before casting");
        Cast(scoutMatch,3,Vector2.UnitY);
        Require(!scoutMatch.CanSeeHero(0,1),"Scouting field windup confers no premature sight");
        for(int k=0;k<30 && !scoutMatch.CanSeeHero(0,1);k++)scoutMatch.Advance(Vector2.Zero,false);
        Require(scoutMatch.CanSeeHero(0,1)&&!scoutMatch.CanSeeHero(1,0),"Active scouting source reveals bush only to owning team");
        scoutMatch.ApplyLaneDamage(0,10000f,1);
        Require(!scoutMatch.PlayerAt(0).Alive && scoutMatch.CanSeeHero(0,1),"Configured active scouting field has its independent lifetime");
        for(int k=0;k<40;k++)scoutMatch.Advance(Vector2.Zero,false);
        Require(!scoutMatch.CanSeeHero(0,1),"Expired scouting field no longer provides vision");
        var stealthKit=CopyKit("mgla");
        stealthKit.skills[2].invisibility_sec=1f;
        var stealth=Fixture(stealthKit,moveSpeed:0f);
        stealth.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12f,12f);
        Require(stealth.CanSeeHero(1,0),"Target visible in normal sight");
        Cast(stealth,3,Vector2.Zero);
        Require(stealth.HeroVisibility(1,0)==OfflineSkirmish.VisibilityState.Invisible &&
            stealth.CanSeeHero(0,0),"Confirmed haste skill grants configured invisibility");
        Cast(stealth,2,Vector2.UnitY);
        Require(stealth.HeroVisibility(1,0)!=OfflineSkirmish.VisibilityState.Invisible,"Actual offensive skill ends ordinary invisibility");
        var badVision=CopyKit("mgla");badVision.skills[2].invisibility_sec=float.NaN;
        bool rejectedVision=false;try{_=Fixture(badVision);}catch(ArgumentException){rejectedVision=true;}
        Require(rejectedVision,"Reject nonfinite vision configuration");
        Console.WriteLine("PASS: configured projectile reveal and skill invisibility, witnessed versus hidden target state.");

        var strizh = Fixture(configs["strizh"]);
        Cast(strizh, 3, Vector2.Zero);
        var before = strizh.PlayerAt(0).Hero.Position;
        strizh.Advance(Vector2.UnitX, false);
        Require(Vector2.Distance(before, strizh.PlayerAt(0).Hero.Position) > 5f / MatchMotion.TickRate,
            "Strizh haste must affect the real motion step");

        var mgla = Fixture(configs["mgla"]);
        mgla.EnableSkillVisuals(0);
        Cast(mgla, 2, Vector2.UnitY);
        Require((mgla.VisualStatus(1)&OfflineSkirmish.KitVisualStatus.Root)!=0,"Root status follows real timer");
        Require(mgla.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Link && c.Target==1),
            "Targeted skill visual points to actual enemy");
        var rootedAt = mgla.PlayerAt(1).Hero.Position;
        for (int i = 0; i < 10; i++) mgla.Advance(Vector2.Zero, false);
        Require(mgla.PlayerAt(1).Hero.Position == rootedAt, "Mgla root must immobilize the target");

        // A genuine Ratibor warcry remains control even after the
        // provocateur loses vision; no hidden exact-coordinate steering.
        var taunt=Fixture(configs["ratibor"],spawnDepth:1.3f);
        taunt.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12f,12f);
        Cast(taunt,3,Vector2.Zero);
        Require((taunt.VisualStatus(1)&OfflineSkirmish.KitVisualStatus.Taunt)!=0,"Actual warcry applies taunt to opponent");
        taunt.GrantInvisibility(0,.5f);
        var heldAt=taunt.PlayerAt(1).Hero.Position;
        Require(!taunt.CanSeeHero(1,0),"Provocateur loses opposing team sight");
        for(int k=0;k<4;k++)taunt.Advance(Vector2.UnitX,false);
        Require(taunt.PlayerAt(1).Hero.Position==heldAt &&
            (taunt.VisualStatus(1)&OfflineSkirmish.KitVisualStatus.Taunt)!=0,"Taunted bot holds instead of following hidden coordinates");
        taunt.RevealToTeam(1,0,.4f);
        taunt.Advance(Vector2.Zero,false);
        Require(taunt.PlayerAt(1).Hero.Position!=heldAt,"Taunted bot resumes permitted pursuit on reappearance");

        var playerTaunt=Fixture(configs["iskra"],configs["ratibor"],spawnDepth:1.3f);
        playerTaunt.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12f,12f);
        playerTaunt.BotSkillPolicy=new OfflineSkirmish.KitBotPolicy{skill_order=new[]{3}};
        playerTaunt.Advance(Vector2.Zero,false);
        Require((playerTaunt.VisualStatus(0)&OfflineSkirmish.KitVisualStatus.Taunt)!=0,"Enemy warcry applies same control to human");
        playerTaunt.GrantInvisibility(1,.5f);
        var playerHeld=playerTaunt.PlayerAt(0).Hero.Position;
        Require(!playerTaunt.CanSeeHero(0,1),"Enemy provocateur concealed");
        playerTaunt.Advance(Vector2.UnitX,true,extraSkill:1,extraAim:Vector2.UnitX);
        Require(playerTaunt.PlayerAt(0).Hero.Position==playerHeld && playerTaunt.SkillCue(1)==0 &&
            playerTaunt.PlayerAt(0).LastShot==0,"Hidden taunt holds human and blocks cast, attack and manual movement");
        playerTaunt.RevealToTeam(0,1,.4f);
        playerTaunt.Advance(Vector2.UnitX,false);
        var toward=playerTaunt.PlayerAt(1).Hero.Position-playerHeld;
        Require(Vector2.Dot(playerTaunt.PlayerAt(0).Hero.Position-playerHeld,toward)>0,"Human resumes forced movement toward seen provocateur");

        var attackTaunt=Fixture(configs["ratibor"],spawnDepth:.5f,moveSpeed:0f,attackReach:8f,attackCooldown:.1f);
        attackTaunt.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12f,12f);
        Cast(attackTaunt,3,Vector2.Zero);
        var seenShot=attackTaunt.PlayerAt(1).LastShot;
        Require(seenShot==attackTaunt.TickIndex,"Seen provocateur can receive forced basic attack");
        attackTaunt.GrantInvisibility(0,.5f);
        for(int k=0;k<5;k++)attackTaunt.Advance(Vector2.Zero,false);
        Require(attackTaunt.PlayerAt(1).LastShot==seenShot,"Hidden provocateur cannot receive forced basic attack or trigger fallback shot");
        attackTaunt.RevealToTeam(1,0,.4f);
        attackTaunt.Advance(Vector2.Zero,false);
        Require(attackTaunt.PlayerAt(1).LastShot>seenShot,"Forced basic attack resumes only on lawful detection");
        Console.WriteLine("PASS: actual taunt, hidden hold, both team perspectives, visible reappearance, attack gating.");

        var chainedKit = JsonSerializer.Deserialize<OfflineSkirmish.KitSpec>(
            File.ReadAllText(Path.Combine(balance, "hero_mgla.json")), new JsonSerializerOptions { IncludeFields = true })!;
        var chainRules = JsonSerializer.Deserialize<HardControlChain.Rules>(
            File.ReadAllText(Path.Combine(balance, "control.json")), new JsonSerializerOptions { IncludeFields = true })!;
        chainedKit.skills[1].cooldown = .1f; // synthetic casts inside the real window
        var chained = Fixture(chainedKit, spawnDepth: 1.3f);
        chained.ConfigureHardControl(chainRules);
        var fullRoot = chainedKit.skills[1].root_sec;
        foreach (var factor in chainRules.duration_factors)
        {
            Cast(chained, 2, Vector2.UnitY);
            Require(chained.SkillCue(2) == chained.TickIndex, "Counter fixture must land a fresh root.");
            uint ticks = SkillTiming.Ticks(Math.Min(fullRoot, Math.Max(chainRules.min_duration_sec, fullRoot * factor)));
            var position = chained.PlayerAt(1).Hero.Position;
            for (uint step = 1; step < ticks; ++step)
            {
                chained.Advance(Vector2.Zero, false);
                Require(chained.PlayerAt(1).Hero.Position == position, "Root must hold through its reduced duration.");
            }
            chained.Advance(Vector2.Zero, false);
            Require(chained.PlayerAt(1).Hero.Position != position, "A rooted bot must resume movement at the matching tick.");
        }

        var gorn = Fixture(configs["gorn"]);
        gorn.EnableSkillVisuals(0);
        Cast(gorn, 3, Vector2.UnitY / configs["gorn"].skills[2].range);
        Require(gorn.KitFieldCount == 1 && gorn.PlayerAt(1).Health == 1000f, "Gorn telegraph must give time before damage");
        while (gorn.TickIndex < gorn.KitFieldAt(0).StartsAt) gorn.Advance(Vector2.Zero, false);
        Require(gorn.PlayerAt(1).Health < 1000f, "Gorn field must damage after windup");
        Require(gorn.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Zone),
            "Area activation cue follows actual field windup");
        var arrow = Fixture(configs["strizh"]);
        arrow.EnableSkillVisuals(0);
        Cast(arrow, 1, Vector2.UnitY);
        Require(arrow.PlayerAt(1).Health == 1000f - configs["strizh"].skills[0].damage,
            "Strizh's original arrow damage must hit an actual opponent");
        Require(arrow.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Impact && c.Target==1),
            "Projectile visual confirms actual impact");

        var bots = Fixture(configs["tikhon"], configs["iskra"]);
        bots.EnableSkillVisuals(0);
        bots.BotSkillPolicy = JsonSerializer.Deserialize<OfflineSkirmish.KitBotPolicy>(
            File.ReadAllText(Path.Combine(balance, "bot.json")), new JsonSerializerOptions { IncludeFields = true });
        bots.Advance(Vector2.Zero, false);
        Require(bots.HeroSkillCue(1, 3) == bots.TickIndex && bots.KitFieldCount == 1,
            "Configured opponent must cast a simulated field before emitting its confirmed cue");
        Require(bots.SkillVisuals.Any(c=>c.Kind==OfflineSkirmish.SkillVisualKind.Cast && c.Owner==1 && c.Slot==3),
            "Visible bot cast gets same skill visual");
        var disabled=Fixture(configs["granit"]);
        Cast(disabled,2,Vector2.Zero);
        Require(disabled.SkillVisuals.Count==0,"Headless simulation doesn't collect visual events");
        Console.WriteLine("PASS: 36 confirmed cast visuals, 36 cooldown rejections, actual healing/shields, target/zone/projectile and hidden-cast visibility.");
        Console.WriteLine("PASS: original configuration for 36 skills, simulation-confirmed human and bot cues, cooldown and focused kit effects.");
    }

    private static void CheckCastDecisions(string balance,Dictionary<string,OfflineSkirmish.KitSpec> configs)
    {
        foreach(string id in new[]{"mgla","lada"})
        {
            foreach(float distance in new[]{1.5f,3.8f,6.9f})
            {
                var match=Fixture(configs[id],spawnDepth:distance*.5f,moveSpeed:0f);
                Require(match.TryTapAim(1,out var tap),id+" nearby tap");
                Require(match.TryAimPreview(1,tap,out var end,out float area)&&area>0f,id+" landing preview");
                match.Advance(Vector2.Zero,false,extraSkill:1);
                Require(Vector2.Distance(match.PlayerAt(0).Hero.Position,end)<.001f&&
                    match.PlayerAt(1).Health==1000f-configs[id].skills[0].damage,id+" tap overshot");
            }
            var drag=Fixture(configs[id],spawnDepth:4f,moveSpeed:0f);
            var from=drag.PlayerAt(0).Hero.Position;
            Cast(drag,1,Vector2.UnitX*.5f);
            Require(Math.Abs(Vector2.Distance(drag.PlayerAt(0).Hero.Position,from)-3.5f)<.001f,id+" short manual dash");
        }
        var strizh=Fixture(configs["strizh"],spawnDepth:1f,moveSpeed:0f);
        Require(strizh.TryTapAim(2,out var evasion)&&evasion==Vector2.Zero,"Roll should follow move input");
        var start=strizh.PlayerAt(0).Hero.Position;
        strizh.Advance(-Vector2.UnitY,false,extraSkill:2);
        Require(strizh.PlayerAt(0).Hero.Position.Y<start.Y-4f,"Escape tapped toward attacker");
        var policy=JsonSerializer.Deserialize<OfflineSkirmish.KitBotPolicy>(
            File.ReadAllText(Path.Combine(balance,"bot.json")),new JsonSerializerOptions{IncludeFields=true})!;
        var archer=Fixture(configs["iskra"],configs["strizh"],spawnDepth:1f,moveSpeed:0f,attackReach:7.5f);
        archer.BotSkillPolicy=policy;
        for(int tick=0;tick<3;tick++)archer.Advance(Vector2.Zero,false);
        Require(archer.HeroSkillCue(1,3)>0 && archer.HeroSkillCue(1,2)>0 &&
            archer.PlayerAt(1).Hero.Position.Y>5f,"Bot did not summon and kite in melee");

        foreach(var (id,slot) in new[]{("lada",3),("tikhon",1)})
        {
            var match=Fixture(configs[id],moveSpeed:0f);
            Cast(match,slot,Vector2.Zero);
            Require(match.SkillCue(slot)==0 && match.SkillCooldown(slot)==0,id+" empty heal spent cooldown");
            match.ApplyLaneDamage(0,75f,1);
            Cast(match,slot,Vector2.Zero);
            Require(match.PlayerAt(0).Health==1000f && match.SkillCue(slot)>0,id+" injured caster could not heal");
        }
        var support=Fixture(configs["tikhon"],moveSpeed:0f);
        support.ApplyLaneDamage(0,250,1);
        var ally=support.PlayerAt(2).Hero.Position;
        var direction=Vector2.Normalize(ally-support.PlayerAt(0).Hero.Position);
        Require(support.SkillNeedsDirection(2)&&support.TryAimPreview(2,direction,out var ward,out _)&&
            ward==ally,"Directed ward preview");
        Cast(support,2,Vector2.UnitY);
        Require(support.SkillCue(2)==0,"Invalid ally drag spent shield");
        Cast(support,2,direction);
        Require(support.PlayerAt(0).Shield==0 && support.PlayerAt(2).Shield==configs["tikhon"].skills[1].amount,
            "Ward ignored selected teammate");
        var defender=Fixture(configs["gorn"],moveSpeed:0f);
        Cast(defender,2,Vector2.Zero);
        Require(defender.PlayerAt(0).Shield==configs["gorn"].skills[1].amount,"Self ward");
        var wards=new OfflineSkirmish.KitSpec{id="ward_check",skills=new[]{
            configs["gorn"].skills[1],configs["tikhon"].skills[1],configs["tikhon"].skills[2]}};
        var layered=Fixture(wards,moveSpeed:0f);
        Cast(layered,1,Vector2.Zero);
        float stronger=layered.PlayerAt(0).Shield;
        Cast(layered,2,Vector2.Zero);
        Require(layered.PlayerAt(0).Shield==stronger && layered.SkillCue(2)==0 &&
            layered.SkillCooldown(2)==0,"Weaker ward replaced stronger protection or spent cooldown");

        // Two overlapping slows must expire separately, in either application order.
        foreach(bool strongFirst in new[]{true,false})
        {
            OfflineSkirmish.KitSkill Debuff(bool strong)=>new(){kind="target",range=12f,damage=1f,cooldown=1f,
                slow_sec=strong?.2f:1f, slow_mult=strong?.5f:.8f};
            var kit=new OfflineSkirmish.KitSpec{id="slow_check",skills=new[]{Debuff(strongFirst),Debuff(!strongFirst),Debuff(false)}};
            var combat=Fixture(kit,spawnDepth:4f,moveSpeed:3f);
            Cast(combat,1,Vector2.UnitY);
            Cast(combat,2,Vector2.UnitY);
            float Step()
            {
                var before=combat.PlayerAt(1).Hero.Position;
                combat.Advance(Vector2.Zero,false);
                return Vector2.Distance(combat.PlayerAt(1).Hero.Position,before);
            }
            Require(Math.Abs(Step()-.05f)<.001f,"Stronger slow must apply while active");
            while(combat.TickIndex<10)Step();
            Require(Math.Abs(Step()-.08f)<.001f,"Weaker slow extended stronger slow");
            while(combat.TickIndex<33)Step();
            Require(Math.Abs(Step()-.1f)<.001f,"Expired slow must release movement");
        }
        Console.WriteLine("PASS jump taps, drags, bot kiting, no-op heals, ally shield aim and independent slow timers.");
    }

    private static void Cast(OfflineSkirmish sim, int slot, Vector2 aim) =>
        sim.Advance(Vector2.Zero, false, false, extraSkill: slot, extraAim: aim);

    private static OfflineSkirmish Fixture(OfflineSkirmish.KitSpec kit, OfflineSkirmish.KitSpec? opponent = null, float spawnDepth = .5f,
        IReadOnlyList<MapMotion.Circle>? obstacles=null,bool constrained=false,float moveSpeed=5f,float attackReach=.01f,float attackCooldown=2f,
        float playerDamage=.001f,float? opponentReach=null)
    {
        var roster = new List<MatchMotion.HeroSpec>()
        {
            new MatchMotion.HeroSpec(1, 0, 0f, 1000f, moveSpeed, .55f),
            new MatchMotion.HeroSpec(3, 0, 1f, 1000f, moveSpeed, .55f),
            new MatchMotion.HeroSpec(2, 1, 0f, 1000f, moveSpeed, .55f)
        };
        var attacks = new Dictionary<int, OfflineSkirmish.BasicAttack>()
        {
            [1] = new OfflineSkirmish.BasicAttack(attackReach, playerDamage, attackCooldown),
            [2] = new OfflineSkirmish.BasicAttack(opponentReach??attackReach, .001f, attackCooldown),
            [3] = new OfflineSkirmish.BasicAttack(attackReach, .001f, attackCooldown)
        };
        for (int i = 0; i < 7; i++)
        {
            int id = i + 4;
            int team = i < 3 ? 0 : 1;
            float slot = i < 3 ? 2 + i : i - 2;
            roster.Add(new MatchMotion.HeroSpec(id, team, slot, 1000f, moveSpeed, .55f));
            attacks[id] = new OfflineSkirmish.BasicAttack(team==1?(opponentReach??attackReach):attackReach, .001f, attackCooldown);
        }
        var movement = new MatchMotion(roster, obstacles??Array.Empty<MapMotion.Circle>(), new Vector2(40f, 40f), 1f, spawnDepth, 6f);
        if(constrained) movement.EnableConstrainedMap();
        var kits = new Dictionary<int, OfflineSkirmish.KitSpec>() { [1] = kit };
        if (opponent != null) kits[2] = opponent;
        return new OfflineSkirmish(movement, 1, attacks, 6f, 0f, 30f, 120f, kits: kits);
    }

    private static void CheckProgression(string balance,IReadOnlyDictionary<string, OfflineSkirmish.KitSpec> kits)
    {
        T Load<T>(string name) where T:class => JsonSerializer.Deserialize<T>(
            File.ReadAllText(Path.Combine(balance,name+".json")),new JsonSerializerOptions{IncludeFields=true})??
            throw new InvalidDataException(name);
        MatchEconomy.Config Config(int slots,bool gear=true)
        {
            var rules=Load<MatchEconomy.EconomyRules>("economy");
            rules.item_slots=slots; rules.starting_gold=10000;
            rules.equipment_v2=gear;rules.reforge=gear;rules.adaptive_shop=gear;
            return new MatchEconomy.Config(rules,Load<MatchEconomy.ProgressionRules>("progression"),
                Load<MatchEconomy.ItemRules>("items"));
        }
        foreach(int slots in new[]{3,4,6})
        foreach(string role in new[]{"mage","tank","fighter","marksman","assassin","support"})
        {
            var config=Config(slots,false);
            var e=new MatchEconomy(config,1);
            e.Open(0,role);
            bool Buy(int id,bool alive=true,float distance=0f) =>e.TryBuy(0,id,alive,Vector2.UnitX*distance,Vector2.Zero,1f);
            int next=e.BotItem(0);
            Require(!Buy(next,false)&&!Buy(next,true,1.01f)&&!Buy(0)&&!Buy(-1)&&!Buy(257)&&!Buy(int.MaxValue),
                "Illegal purchase was accepted");
            Require(e.Gold(0)==10000&&e.OwnedCount(0)==0,"Illegal purchase changed the wallet");
            for(int i=0;i<slots;i++)
            {
                next=e.BotItem(0);
                Require(next>0&&Buy(next,true,1f)&&e.EquipmentAt(0,i)==next,"Role plan exhausted or item missing");
                int gold=e.Gold(0);
                Require(!Buy(next)&&e.Gold(0)==gold&&e.OwnedCount(0)==i+1,"Duplicate changed inventory");
            }
            int full=e.Gold(0);
            for(int item=1;item<=9;item++)Require(!Buy(item),"Extra slot accepted");
            Require(e.Gold(0)==full&&e.BotItem(0)==0&&e.EquipmentAt(0,slots)==0,"Full wallet changed");
            Require(e.Traits(0).armor==0&&e.Traits(0).attack_speed==0,"Control profile gained new stats");
        }
        {
            var config=Config(6);
            config.Economy.starting_gold=0;
            var e=new MatchEconomy(config,1);e.Open(0,"marksman");
            bool Buy(int item) =>e.TryBuy(0,item,true,Vector2.Zero,Vector2.Zero,1f);
            Require(e.Why(0,1)==MatchEconomy.Refusal.Gold&&!Buy(1)&&e.OwnedCount(0)==0&&e.Gold(0)==0,"Broke purchase");
            e.GrantMapGold(0,10000);
            Require(Buy(8)&&!Buy(264)&&Buy(2),"Prerequisite not enforced");
            Require(e.BotItem(0,true,false,false,out var reason)==6&&reason==MatchEconomy.PurchaseReason.VisibleHealing,
                "No counter for visible healing");
            Require(Buy(6)&&!Buy(257),"Upgraded unowned weapon");
            var before=e.Gold(0);var attack=e.Bonus(0).AttackDamage;
            Require(Buy(264)&&e.Gold(0)==before-420&&e.OwnedCount(0)==3&&e.EquipmentAt(0,0)==264&&
                e.Bonus(0).AttackDamage==attack&&Math.Abs(e.Traits(0).attack_speed-.08f)<.00001f,"Upgrade double-counted stats");
            Require(!Buy(264)&&!Buy(258)&&!Buy(8)&&e.Gold(0)==before-420,"Repeated enhancement");
            Require(e.Traits(0).Taken(100f,1000f,true,default)<100f&&e.Traits(0).Taken(100f,1000f,false,default)==100f,
                "Physical and magic mitigation should differ");
            Require(e.Traits(0).Taken(100f,1000f,true,new MatchEconomy.Effects{flat_pierce=30f})==100f,"Negative protection");
        }
        foreach(string id in new[]{"iskra","lada","strizh","ratibor","granit","mgla","omela","gorn","tikhon"})
        {
            var cfg=Config(3);cfg.Economy.hero_traits=id;
            var fight=Fixture(kits[id],spawnDepth:.7f,attackReach:4f,attackCooldown:.3f);
            fight.ConfigureEconomy(cfg,new Dictionary<int,string>{{1,"fighter"}},.7f,5f);
            Require(fight.TraitView(0).Experimental&&fight.TraitView(0).Count==0,"Dirty trait state on spawn");
            for(int tick=0;tick<21;tick++)fight.Advance(Vector2.Zero,true);
            if(id=="iskra")Require(fight.TraitView(0).Triggered&&fight.TraitView(0).Count==0,"Iskra third hit");
            if(id=="lada")Require(fight.TraitView(0).Count==3,"Lada melee charges");
            if(id=="ratibor")Require(fight.TraitView(0).Count==3,"Ratibor fourth hit not primed");
            for(int tick=0;tick<122;tick++)fight.Advance(Vector2.Zero,false);
            if(id=="lada")Require(fight.TraitView(0).Count==0,"Lada should lose stacks");
        }
        var legacy=Config(3,false);
        legacy.Economy.hero_passives=null;
        Require(new MatchEconomy(legacy,1).Enabled,"Classic wallet must accept a pre-trait economy.");
        void RejectPassive(Action<MatchEconomy.HeroPassives> change)
        {
            var cfg=Config(3);
            change(cfg.Economy.hero_passives!);
            try{_=new MatchEconomy(cfg,1);}
            catch(ArgumentException){return;}
            throw new InvalidOperationException("Accepted malformed hero_passives.");
        }
        RejectPassive(p=>p.veya_stack_limit=0);
        RejectPassive(p=>p.klin_health_fraction=float.NaN);
        RejectPassive(p=>p.asteria_haste_sec=float.PositiveInfinity);
        RejectPassive(p=>p.lada_window_sec=-1f);
        RejectPassive(p=>p.gorn_radius_m=0f);
        OfflineSkirmish Duel(string id,float damage=10f,float speed=0f,Action<MatchEconomy.HeroPassives>? tune=null)
        {
            var cfg=Config(6);
            tune?.Invoke(cfg.Economy.hero_passives!);
            cfg.Economy.hero_traits=id;
            var sim=Fixture(kits[id],spawnDepth:.8f,moveSpeed:speed,attackReach:4f,attackCooldown:.1f,playerDamage:damage,opponentReach:.01f);
            sim.ConfigureEconomy(cfg,new Dictionary<int,string>{{1,"fighter"}},.8f,5f);
            sim.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12f,12f);
            sim.EnableCombatAudit();
            return sim;
        }
        float Strike(OfflineSkirmish match)
        {
            float hp=match.PlayerAt(1).Health;
            for(int j=0;j<20;j++)
            {
                match.Advance(Vector2.Zero,true);
                if(match.PlayerAt(0).LastShot==match.TickIndex)return hp-match.PlayerAt(1).Health;
            }
            throw new InvalidOperationException("Failed to connect a primary hit.");
        }
        var quick=Duel("veya",tune:p=>p.veya_stack_limit=1);
        Strike(quick);Strike(quick);
        Require(quick.TraitView(0).Count==1,"Veya ignored configured stack cap.");
        var finisher=Duel("klin",tune:p=>{p.klin_health_fraction=.9f;p.klin_damage_multiplier=1.25f;});
        finisher.ApplyLaneDamage(1,100f,0);
        Require(Strike(finisher)==12.5f,"Klin ignored configured health threshold or attack multiplier.");
        var caster=Duel("asteria",tune:p=>p.asteria_hits=2);
        Strike(caster);Strike(caster);
        Require(caster.TraitView(0).Triggered&&caster.TraitView(0).Count==0,"Asteria ignored configured hit limit.");
        foreach(bool reveal in new[]{true,false})
        {
            var m=Duel("mgla");
            m.GrantInvisibility(0,1.5f);
            if(reveal)m.RevealToTeam(1,0,.5f);
            Require(Math.Abs(Strike(m)-(reveal?10f:11.2f))<.001f&&Math.Abs(Strike(m)-10f)<.001f,
                "Forced detection or duplicate stealth bonus");
            Require(m.CombatAuditAt(0).TraitProcs==(reveal?0:1),"Incorrect stealth accounting");
        }
        var chain=Duel("iskra");
        Require(Strike(chain)==10f&&Strike(chain)==10f&&Strike(chain)==11.5f,"Charge power on third confirmed hero hit");
        chain.GrantInvisibility(1,1f);
        for(int tick=0;tick<6;tick++)
        {
            chain.Advance(Vector2.Zero,true);
            Require(!chain.CanSeeHero(0,1),"Enemy left stealth during hidden-target test");
        }
        Require(chain.TraitView(0).Count==0,"Acquired a charge on an invisible enemy");
        var melee=Duel("lada");
        for(int n=1;n<=6;n++)
            Require(Math.Abs(Strike(melee)-(10f+.25f*Math.Min(n,4)))<.001f,"Lada's stack cap");
        for(int tick=0;tick<89;tick++)melee.Advance(Vector2.Zero,false);
        Require(melee.TraitView(0).Count==4&&Math.Abs(Strike(melee)-10.25f)<.001f,"Contact window expiry tick");
        melee.ApplyLaneDamage(0,10000f,1);
        Require(melee.TraitView(0).Count==0&&!melee.TraitView(0).Triggered,"Death retained temporary stacks");
        var moving=Duel("strizh",speed:5f);
        Require(Strike(moving)==10f&&Strike(moving)==10f,"Stationary archer received movement bonus");
        for(int tick=0;tick<8;tick++)moving.Advance(Vector2.UnitX,false);
        Require(Math.Abs(Strike(moving)-10.7f)<.001f,"Missing movement bonus");
        var bow=Duel("gorn",9f);
        Require(bow.TryBuyItem(0,8)&&bow.BasicPreview(0)==10f,"Purchase preview not reflected in combat");
        for(int arrow=1;arrow<=26;arrow++)
            Require(Strike(bow)==(arrow==25?15f:10f),"Deterministic critical sequence");
        var sword=Duel("gorn",99f);
        Require(sword.TryBuyItem(0,1),"Sword purchase");
        sword.ApplyLaneDamage(0,150f,1);
        float beforeHeal=sword.PlayerAt(0).Health;
        Require(Strike(sword)==100f&&Math.Abs(sword.PlayerAt(0).Health-beforeHeal-4f)<.01f,"Lifesteal on real damage");
        sword.ApplyLaneDamage(1,sword.PlayerAt(1).Health-10f,0);
        beforeHeal=sword.PlayerAt(0).Health;
        Require(Strike(sword)==10f&&Math.Abs(sword.PlayerAt(0).Health-beforeHeal-.4f)<.01f,"Overkill inflated lifesteal");
        var ward=Duel("tikhon");
        var ally=Vector2.Normalize(ward.PlayerAt(2).Hero.Position-ward.PlayerAt(0).Hero.Position);
        Cast(ward,2,ally);
        Require(ward.PlayerAt(2).Shield==220f&&ward.CombatAuditAt(0).AllyWards==1,"Ward recipient changed");
        ward.ApplyLaneDamage(2,30f,1);
        ward.ApplyLaneDamage(2,30f,1);
        Require(ward.CombatAuditAt(0).TimelyShields==1&&ward.CombatAuditAt(0).ShieldAbsorbed==60,
            $"Ward events {ward.CombatAuditAt(0).TimelyShields}, absorbed {ward.CombatAuditAt(0).ShieldAbsorbed}");
        for(int tick=0;tick<90;tick++)ward.Advance(Vector2.Zero,false);
        Require(ward.CombatAuditAt(0).WardOutcomes==1&&ward.CombatAuditAt(0).WardSurvivors==1,
            "Missing three-second ward outcome");
        Console.WriteLine("PASS 3/4/6 equipment slots, all role plans, refusal invariants, one reforge, counters, hero charges, detection, critical hits, lifesteal and ward survival.");
    }

    private static void Require(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }
}

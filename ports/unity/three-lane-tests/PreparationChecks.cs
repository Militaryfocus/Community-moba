using System.Numerics;
using Rubezh.Simulation;

internal static class PreparationChecks
{
    internal static void Run(Action<bool,string> check,List<LaneObjectives.Building> buildings,ArenaRoute[] routes,
        Vector2 half,float spawnZ,float spawnX,float coreZ,float coreX,MatchEconomy.Config economy)
    {
        var rules=economy.Economy.loadout??throw new InvalidOperationException("Match preparation rules are missing.");
        var classes=new[]{"fighter","marksman","mage","assassin","tank"};
        var roster=Enumerable.Range(1,10).Select(i=>new MatchMotion.HeroSpec(i,i<=5?0:1,(i-1)%5-2,1000,i==1?4:0,.5f)).ToArray();
        var attacks=roster.ToDictionary(h=>h.Id,h=>new OfflineSkirmish.BasicAttack(h.Id==1?3f:.01f,40f,1f));
        var roles=roster.ToDictionary(h=>h.Id,h=>classes[(h.Id-1)%5]);
        var radii=Enumerable.Repeat(.5f,buildings.Count).ToArray();
        var idle=new LaneCombat.DefenseData{gates=true,hero_damage_mult_without_creeps=1f,creep_damage_mult=1f};
        static bool Near(float x,float y)=>Math.Abs(x-y)<.003f;
        static uint Ticks(float s)=>SkillTiming.Ticks(s);
        static void Move(MatchMotion motion,int seat,Vector2 point)
        {
            var delta=point-motion.HeroAt(seat).Position;
            if(delta.LengthSquared()>.0001f)motion.DashHero(seat,Vector2.Normalize(delta),delta.Length());
        }
        static void AdvanceTo(OfflineSkirmish sim,uint tick)
        {
            while(sim.TickIndex<tick&&!sim.Ended)sim.Advance(Vector2.Zero,false);
            if(sim.TickIndex!=tick)throw new InvalidOperationException("Preparation fixture ended prematurely.");
        }
        (OfflineSkirmish Sim,MatchMotion Motion) Start(BattlePlan plan,bool vision=false,LaneCombat.CreepData? wave=null,int seconds=1800)
        {
            var lanes=new LaneCombat(buildings,radii,wave??new LaneCombat.CreepData(),idle,idle,coreZ,routes);
            var motion=new MatchMotion(roster,Array.Empty<MapMotion.Circle>(),half,.5f,spawnZ,1.6f,spawnX);
            var sim=new OfflineSkirmish(motion,1,attacks,5,0,30,seconds,lanes:lanes);
            sim.ConfigureEconomy(economy,roles,coreZ,4.5f,coreX:coreX);
            sim.ConfigureMapRoles(60,15,3,plan);
            if(vision)sim.ConfigureBrush(Array.Empty<OfflineSkirmish.Brush>(),1.5f,12,8);
            return (sim,motion);
        }
        static BattlePlan Spell(int id)=>default(BattlePlan).With(1,id);

        // The review is available only on a frozen result. The opening
        // frame, periodic settlements and exact final tick are all retained.
        {
            var (sim,motion)=Start(default,seconds:67);
            var wallet=sim.Economy!;
            long Team(int team)=>Enumerable.Range(0,sim.PlayerCount)
                .Where(i=>sim.PlayerAt(i).Hero.Spec.Team==team).Sum(i=>(long)wallet.TotalGold(i));
            long opening=Team(0);
            AdvanceTo(sim,Ticks(29));
            wallet.GrantMapGold(0,1000f);
            Move(motion,0,new Vector2(-coreX,-coreZ));
            check(sim.TryBuyItem(0,1)&&wallet.Gold(0)<wallet.TotalGold(0),"Gold review purchase fixture");
            AdvanceTo(sim,Ticks(30));
            long firstBlue=Team(0),firstRed=Team(1);
            check(sim.FinalResult==null&&firstBlue>firstRed,"The live game has no completed gold review");
            wallet.GrantMapGold(5,2000f);
            AdvanceTo(sim,Ticks(60));
            long secondBlue=Team(0),secondRed=Team(1);
            wallet.GrantMapGold(0,1300f);
            AdvanceTo(sim,Ticks(67));
            var result=sim.FinalResult!;
            var curve=result.GoldHistory;
            check(curve.Select(p=>p.Tick).SequenceEqual(new[]{0u,Ticks(30),Ticks(60),Ticks(67)})&&
                curve[0].Blue==opening&&curve[0].Difference==0,"Exact periodic and partial final gold samples");
            check(curve[1].Blue==firstBlue&&curve[1].Red==firstRed&&curve[1].Difference>0&&
                curve[2].Blue==secondBlue&&curve[2].Red==secondRed&&curve[2].Difference<0,
                "Team earnings keep spent gold and follow both lead changes");
            check(curve[3].Difference>0&&curve[3].Blue==result.Players.Where(p=>p.Team==0).Sum(p=>(long)p.Gold)&&
                curve[3].Red==result.Players.Where(p=>p.Team==1).Sum(p=>(long)p.Gold),
                "Final graph and scoreboard agree");
            sim.Advance(Vector2.Zero,false);
            check(ReferenceEquals(result,sim.FinalResult)&&curve.Count==4&&
                curve is IList<OfflineSkirmish.TeamGoldSample> { IsReadOnly:true },
                "Final gold review is immutable");
            foreach(int seconds in new[]{7,30})
            {
                var match=Start(default,seconds:seconds).Sim;
                AdvanceTo(match,Ticks(seconds));
                check(match.FinalResult!.GoldHistory.Select(p=>p.Tick).SequenceEqual(new[]{0u,Ticks(seconds)}),
                    $"No missing or duplicate final sample at {seconds}s");
            }
        }

        int count=1;
        var last=default(BattlePlan);
        for(int field=0;field<BattlePlan.Fields;field++)
        {
            int choices=BattlePlan.Choices(field);
            count*=choices;
            last=last.With(field,choices-1);
        }
        check(last.Code==count-1&&BattlePlan.Decode(last.Code,out var loaded)&&loaded.Code==last.Code&&
            !BattlePlan.Decode(-1,out _)&&!BattlePlan.Decode(count,out _),"Preparation code accepts precisely the legal range");
        foreach(var role in Enum.GetValues<ArenaRole>())
        {
            int seat=(int)role;
            var (sim,_)=Start(Spell(11).With(0,seat+1));
            check(sim.PositionRole(0)==role&&sim.PositionRole(seat)==ArenaRole.Exp&&
                Enumerable.Range(0,5).Select(sim.PositionRole).Distinct().Count()==5&&
                Enumerable.Range(5,5).All(i=>sim.PositionRole(i)==(ArenaRole)(i-5)),
                $"Selecting {role} swaps allies only and preserves one assigned seat per role");
            check(sim.BattleSpell(0)==(role==ArenaRole.Jungle?0:11)&&
                Enumerable.Range(0,5).Count(i=>sim.BattleSpell(i)==0)==1,"The jungle spell follows the actual position");
            int jungle=role==ArenaRole.Jungle?0:3;
            var wallet=sim.Economy!;
            for(int i=0;i<5;i++)wallet.CreditJungleStack(i);
            check(Enumerable.Range(0,5).All(i=>wallet.JungleStacks(i)==(i==jungle?1:0)),
                "Jungle income and combat use the same role assignment");
            bool locked=false;
            try{sim.ConfigureMapRoles(60,15,3);}catch(InvalidOperationException){locked=true;}
            check(locked,"A second assignment cannot overwrite the locked plan");
        }
        var offensive=Start(Spell(1).With(6,1).With(7,1)).Sim;
        var defensive=Start(Spell(1).With(6,2).With(7,2)).Sim;
        check(offensive.GetTargetPriority(0)==TargetPriority.Nearest&&defensive.GetTargetPriority(0)==TargetPriority.HealthPercent&&
            offensive.Economy!.BotItem(0)==economy.Economy.offensive_plans!.fighter[0]&&
            defensive.Economy!.BotItem(0)==economy.Economy.defensive_plans!.fighter[0],
            "Target preferences and class shop plans are applied before play");

        var baseline=Start(default).Sim.CombatAttributes(0);
        var striker=Start(default(BattlePlan).With(2,1).With(3,1)).Sim.CombatAttributes(0);
        var defender=Start(default(BattlePlan).With(2,2).With(3,2).With(5,2)).Sim.CombatAttributes(0);
        var runner=Start(default(BattlePlan).With(2,4).With(4,1)).Sim.CombatAttributes(0);
        check(Near(striker.Attack-baseline.Attack,2*rules.power),"Emblem and offensive talent both affect a basic attack");
        check(defender.PhysicalReduction>baseline.PhysicalReduction&&defender.MagicReduction>baseline.MagicReduction,
            "Defensive emblem and talents reduce both damage types");
        check(Near(runner.Speed-baseline.Speed,2*rules.pace)&&runner.Rate>baseline.Rate,
            "Movement and cadence bonuses reach the live hero attributes");
        foreach(float missing in new[]{0f, .5f, 50f})
        {
            var (sim,motion)=Start(default);
            sim.EnableCombatAudit();
            sim.Economy!.GrantMapGold(0,1000f);
            check(sim.TryBuyItem(0,1),"Equip lifesteal for combat audit");
            Move(motion,0,Vector2.Zero);
            Move(motion,5,new Vector2(2,0));
            sim.ApplyGuardianDamage(0,missing);
            float before=sim.PlayerAt(0).Health;
            sim.Advance(Vector2.Zero,true,target:new CombatTarget(AttackMode.Hero,5));
            float gain=sim.PlayerAt(0).Health-before;
            var audit=sim.CombatAuditAt(0);
            check(sim.PlayerAt(5).Health<sim.MaxHealth(5)&&
                (missing==0?gain==0:missing<1?Near(gain,missing):gain>1&&gain<missing)&&
                Near((float)audit.Heal,gain)&&Near((float)audit.HealSelf,gain)&&audit.HealAlly==0,
                $"Lifesteal credits only actual health restored, missing={missing}, gain={gain}, audit={audit.Heal}");
        }
        float Regeneration(BattlePlan plan)
        {
            var (sim,motion)=Start(plan);
            Move(motion,0,Vector2.Zero);
            check(!sim.TryRegenerate(0),"Full health cannot consume a recovery cooldown");
            sim.ApplyGuardianDamage(0,400f);
            float hp=sim.PlayerAt(0).Health;
            check(sim.TryRegenerate(0)&&sim.RegenReady(0)==Ticks(rules.regen_cooldown)&&!sim.TryRegenerate(0),
                "Recovery activates once and has an independent cooldown");
            AdvanceTo(sim,Ticks(rules.regen_duration));
            float gain=sim.PlayerAt(0).Health-hp;
            sim.Advance(Vector2.Zero,false);
            check(gain>0&&Near(sim.PlayerAt(0).Health,hp+gain),"Timed recovery stops after its last pulse");
            return gain;
        }
        check(Regeneration(default(BattlePlan).With(4,2).With(5,1))>Regeneration(default),
            "Recovery talents affect actual healing");

        for(int id=1;id<=11;id++)
        {
            var plan=Spell(id);
            var dead=Start(plan).Sim;
            dead.ApplyGuardianDamage(0,10000);
            check(!dead.PlayerAt(0).Alive&&!dead.TryBattleSpell(0)&&dead.SpellReady(0)==0&&
                !dead.TryRegenerate(0)&&!dead.TryGroupVeil(0),$"Death blocks spell {id} and support actions");

            var (sim,motion)=Start(plan);
            check(sim.BattleSpell(0)==id&&sim.SpellReady(0)==0,$"Spell {id} starts equipped and ready");
            if(id is 1 or 9)check(!sim.TryBattleSpell(0)&&sim.SpellReady(0)==0,
                $"Spell {id} requires an enemy target before it can consume a cooldown");
            if(id!=8)Move(motion,0,Vector2.Zero);
            motion.FaceHero(0,Vector2.UnitY);
            Move(motion,5,new Vector2(2,0));
            if(id==4)
            {
                Move(motion,1,new Vector2(-2,0));
                sim.ApplyGuardianDamage(0,300);sim.ApplyGuardianDamage(1,300);sim.ApplyGuardianDamage(2,300);
            }
            if(id==9)sim.ApplyGuardianDamage(5,350);
            var before=sim.PlayerAt(0);
            var foe=sim.PlayerAt(5);
            var stats=sim.CombatAttributes(0);
            check(sim.TryBattleSpell(0)&&sim.SpellReady(0)==Ticks(rules.cooldown[id])&&!sim.TryBattleSpell(0),
                $"Spell {id} commits once and immediately enters its configured cooldown");
            uint end=Ticks(rules.duration[id]);
            switch(id)
            {
                case 1:
                    check(sim.PlayerAt(5).Health<foe.Health&&Near(motion.HeroAt(5).Position.X,foe.Hero.Position.X+rules.push),
                        "Close projectile deals damage and displaces the target");
                    break;
                case 2:
                    check(sim.CombatAttributes(0).Rate>stats.Rate,"Fury speeds up basic attacks");
                    AdvanceTo(sim,end);
                    check(Near(sim.CombatAttributes(0).Rate,stats.Rate),"Fury expires on the configured tick");
                    break;
                case 3:
                    sim.Advance(Vector2.UnitY,false);
                    check(sim.SpellSprinting(0)&&motion.HeroAt(0).Position.Y>stats.Speed/MatchMotion.TickRate,
                        "Sprint moves the hero further per tick");
                    AdvanceTo(sim,end);
                    check(!sim.SpellSprinting(0)&&Near(sim.CombatAttributes(0).Speed,stats.Speed),"Sprint expires");
                    break;
                case 4:
                    float near=sim.PlayerAt(1).Health,far=sim.PlayerAt(2).Health;
                    sim.Advance(Vector2.Zero,false);
                    check(sim.PlayerAt(0).Health>before.Health&&sim.PlayerAt(1).Health>near&&Near(sim.PlayerAt(2).Health,far),
                        "Healing pulse restores the caster and nearby ally only");
                    break;
                case 5:
                    float shield=sim.MaxHealth(0)*rules.aegis;
                    check(Near(sim.PlayerAt(0).Shield,shield),"Ward grants a maximum-health shield");
                    sim.ApplyGuardianDamage(0,50);
                    check(Near(sim.PlayerAt(0).Shield,shield-50)&&Near(sim.PlayerAt(0).Health,before.Health),"Ward absorbs damage first");
                    AdvanceTo(sim,end);
                    check(sim.PlayerAt(0).Shield==0,"Unspent shield expires");
                    break;
                case 6:
                    check(!sim.TryBattleSpell(5)&&sim.SpellReady(5)==0,"Area control blocks an enemy spell");
                    AdvanceTo(sim,end+1);
                    check(sim.TryBattleSpell(5),"A controlled target can act again after the stun");
                    break;
                case 7:
                    sim.ApplySummonDamage(0,100,1,5);
                    check(before.Health-sim.PlayerAt(0).Health<100&&sim.PlayerAt(5).Health<foe.Health,
                        "Guard reduces and reflects an enemy hit");
                    break;
                case 8:
                    AdvanceTo(sim,end-1);
                    check(sim.HeroCastLocked(0)&&motion.HeroAt(0).Position==before.Hero.Position,"Arrival channels before movement");
                    AdvanceTo(sim,end);
                    var anchor=buildings.First(b=>!b.IsCore&&b.Team==0&&b.Route==0&&b.Tier==0);
                    check(!sim.HeroCastLocked(0)&&Near(Vector2.Distance(motion.HeroAt(0).Position,anchor.Position),rules.push),
                        "Arrival ends beside the surviving forward structure on the selected route");
                    break;
                case 9:
                    check(Near(foe.Health-sim.PlayerAt(5).Health,rules.finish+rules.missing*(sim.MaxHealth(5)-foe.Health)),
                        "Execution uses missing health and bypasses defense");
                    break;
                case 10:
                    check(sim.SpellImmune(0),"Purification opens the immunity window");
                    AdvanceTo(sim,end);
                    check(!sim.SpellImmune(0),"Control immunity expires");
                    break;
                case 11:
                    check(Near(motion.HeroAt(0).Position.Y-before.Hero.Position.Y,rules.dash),"Blink follows the facing direction");
                    break;
            }
        }
        // A saved plan is authoritative even if the device's choice has since changed.
        foreach(int field in Enumerable.Range(0,BattlePlan.Choices(9)))
        {
            var plan=Spell(5).With(0,5).With(2,4).With(3,2).With(4,1).With(5,2)
                .With(6,1).With(7,2).With(8,1).With(9,field);
            var (originalMatch,_)=Start(plan,true,seconds:126);
            var record=new ReplayTape(51,0,Enumerable.Range(0,10).ToArray(),"prepare",false,plan);
            originalMatch.EnableReplayRecording(record);
            check(originalMatch.TryBattleSpell(0),"Opening spell on tape");
            AdvanceTo(originalMatch,Ticks(rules.roam_unlock));
            check(originalMatch.TryGroupVeil(0),"Group utility on tape");
            AdvanceTo(originalMatch,Ticks(126));
            using var stream=new MemoryStream();
            record.Save(stream);stream.Position=0;
            var copy=ReplayTape.Load(stream);
            check(copy.Plan.Code==plan.Code&&copy.ActionCount==2,"Saved field, position, gear and commands");
            var (restored,_)=Start(copy.Plan,true,seconds:126);
            var player=new ReplayPlayer(copy,restored);
            while(player.Step()){}
            check(!player.Diverged&&player.Complete&&restored.ReplayDigest()==originalMatch.ReplayDigest(),
                $"Custom match round trip, field {field}");
            check(restored.FinalResult!.GoldHistory.SequenceEqual(originalMatch.FinalResult!.GoldHistory),
                $"Gold history is reproduced from the recorded match, field {field}");
        }
        {
            var tally=new MatchTally(new[]{0,0,0,1},10,12);
            tally.Support(0,1,1);tally.Support(0,2,1);tally.Support(0,3,11);
            tally.HitHero(3,1,4,4,10);
            var kill=tally.Death(3,0,13);
            check(kill.Killer==0&&kill.Helpers.SequenceEqual(new[]{1,2}),"Support and direct damage count once per helper");
            check(tally.Death(3,0,14).Helpers.Count==0,"Old healing no longer earns assists");
            tally.Support(0,1,25);tally.Death(0,3,26);
            check(tally.Death(3,0,27).Helpers.Count==0,"Death resets incoming assistance");
        }
        var (arrival,world)=Start(Spell(8));
        world.FaceHero(0,Vector2.UnitY);
        var original=world.HeroAt(0).Position;
        check(arrival.TryBattleSpell(0),"A second arrival finds a valid anchor");
        int index=buildings.FindIndex(b=>!b.IsCore&&b.Team==0&&b.Route==0&&b.Tier==0);
        arrival.Lanes!.Objectives.Hit(index,1,10000,false,true,0);
        AdvanceTo(arrival,Ticks(rules.duration[8]));
        check(world.HeroAt(0).Position==original&&!arrival.HeroCastLocked(0),"A destroyed anchor cancels the arrival");

        var (veil,group)=Start(Spell(4).With(0,(int)ArenaRole.Roam+1).With(8,1),true);
        Move(group,0,Vector2.Zero);Move(group,1,new Vector2(-2,0));Move(group,5,new Vector2(6,0));
        AdvanceTo(veil,Ticks(rules.roam_unlock)-1);
        check(!veil.TryGroupVeil(0)&&veil.CanSeeHero(1,1),"Group concealment is gated until its unlock");
        veil.Advance(Vector2.Zero,false);
        check(veil.TryGroupVeil(0)&&!veil.TryGroupVeil(0)&&!veil.CanSeeHero(1,0)&&!veil.CanSeeHero(1,1),
            "Roaming veil hides nearby allies and consumes its cooldown");
        AdvanceTo(veil,veil.TickIndex+Ticks(rules.veil_sec));
        check(veil.CanSeeHero(1,1),"The group becomes visible after concealment ends");

        var single=new LaneCombat.CreepData{enabled=true,per_wave=1,first_wave_sec=1f/MatchMotion.TickRate,
            wave_interval_sec=1800,hp_max=100,body_radius=.4f,attack_damage=10,attack_range=1,aggro_range=1,attack_cooldown=1};
        var gold=Start(default(BattlePlan).With(9,3),wave:single).Sim;
        var lane=gold.Lanes!;
        float TowerHp()=>lane.Objectives.BuildingAt(index).Health;
        float HeroHit()
        {
            float hp=TowerHp();
            lane.KitHitBuilding(index,1,10,gold.TickIndex,match:gold);
            return hp-TowerHp();
        }
        float armor=gold.FieldBalance.tower_armor;
        uint expiry=Ticks(gold.FieldBalance.tower_fade);
        check(gold.FieldVariant==3&&Near(HeroHit(),10f/(1+armor)),
            "The fortified battlefield reduces opening tower damage through the hero hit path");
        AdvanceTo(gold,1);
        var unit=lane.Creeps.Single(c=>c.Team==1&&c.Route==0);
        unit.Position=buildings[index].Position;
        float priorHp=TowerHp();
        AdvanceTo(gold,2);
        check(Near(priorHp-TowerHp(),single.attack_damage*gold.FieldTowerFactor),
            "An ordinary minion strike applies the same tower armor once");
        foreach(var c in lane.Creeps)lane.DamageCreep(c,c.Health,match:gold);
        AdvanceTo(gold,expiry/2);
        check(Near(HeroHit(),10f/(1+armor*.5f)),"Fortified tower armor fades with elapsed time");
        AdvanceTo(gold,expiry);
        check(Near(HeroHit(),10f),"Full siege damage resumes when the armor expires");
    }
}

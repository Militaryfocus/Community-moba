using System.Numerics;

namespace Rubezh.Simulation;

// The regular command loop remains in charge. Disable the lesson's opponent
// script so the tests can instead introduce one collision or control at a time.
public sealed partial class OfflineSkirmish
{
    internal static void TestContacts()
    {
        var errors=new List<Exception>();
        int cases=0;
        void Run(string hero,int test,Action<OfflineSkirmish> action)
        {
            try
            {
                var sim=FieldChecks.Scene(hero);
                sim.Training!.Battle!.End=1;
                sim.ConfigureBrush(Array.Empty<Brush>(),1,14,4);
                action(sim);
                cases++;
            }
            catch(Exception e)
            {
                Console.WriteLine($"FAIL {hero}/{test}: {e}");
                errors.Add(e);
            }
        }
        Run("granit",1,s=>s.GuardStack());
        for(int i=0;i<3;i++)Run("granit",2,s=>s.HookCast(i));
        for(int i=0;i<2;i++)Run("asteria",2,s=>s.SilkCast(i==0));
        Run("mgla",1,s=>s.BrushOpener());
        for(int i=0;i<2;i++)Run("iskra",2,s=>s.BlindOrb(i==0));
        Run("iskra",4,s=>s.ThirtyTicks());
        Run("ratibor",1,s=>s.FanAttack());
        for(int i=0;i<3;i++)Run("strizh",2,s=>s.DoubleHit(i));
        Run("strizh",3,s=>s.RollWall());
        for(int i=0;i<3;i++)Run("strizh",4,s=>s.BirdDeath(i));
        Run("omela",1,s=>s.TrapEntry());
        for(int i=0;i<2;i++)Run("omela",3,s=>s.TrapExpiry(i==0));
        Run("omela",4,s=>s.SecondPower(1.055f,226.825f));
        for(int i=0;i<3;i++)Run("gorn",2,s=>s.TowerBolt(i));
        Run("lada",4,s=>s.SecondPower(1.025f,205f));
        Run("lada",4,s=>s.FullHeal());
        for(int i=0;i<3;i++)Run("tikhon",1,s=>s.NeutralWard(i));
        for(int i=0;i<2;i++)Run("tikhon",4,s=>s.RealInterrupt(i==0));
        for(int i=0;i<4;i++)Run("veya",2,s=>s.DartStop(i));
        for(int i=0;i<2;i++)Run("klin",3,s=>s.PhaseWall(i==0));
        if(errors.Count!=0)throw new AggregateException(errors);
        Console.WriteLine($"CONTACT_MATRIX_OK cases={cases}");
    }
    private void Wall(Vector2 center,float size,bool allowsPhase=false)
    {
        var body=new MapMotion.Circle(center,size,new MapMotion.ObstacleRules
            {blocks_projectile=true,allows_teleport=allowsPhase});
        Expect(motion.TryAddTemporaryBarrier(body,TickIndex+1000,TickIndex),"wall must be legal");
    }
    private void GuardStack()
    {
        var d=Training!;
        int other=d.Battle!.Partner;
        Place(d.Ally,2);Place(other,3);
        Expect(Rough(TeamGuardDamageFactor(0,d.Enemy)*100,70)&&TeamGuardDamageFactor(d.Ally,d.Enemy)==1,"one guard cap");
        GrantInvisibility(d.Ally,5);GrantInvisibility(other,5);
        Expect(TeamGuardDamageFactor(0,d.Enemy,1)==1&&Rough(TeamGuardDamageFactor(0,d.Enemy),.7f),"no hidden ally in prediction");
        hp[d.Ally]=hp[other]=0f;
        Lanes!.PracticeMinion(0,Vector2.UnitX,200);
        Expect(TeamGuardDamageFactor(0,d.Enemy)==1,"creep does not enable guard");
    }
    private void HookCast(int variant)
    {
        var d=Training!;
        Place(d.Enemy,0,4);Place(d.Other,0,7);
        Lanes!.PracticeMinion(1,new Vector2(0,2),100);
        if(variant==1)Wall(new(0,3),.25f);
        StepLab(1,Vector2.UnitY);
        ToTick(9);Expect(KitProjectileCount==0,"hook before launch");
        if(variant==2)ApplyKitControl(0,new KitSkill{stun_sec=1},owner:d.Enemy);
        motion.FaceHero(0,Vector2.UnitX);
        ToTick(16);
        Expect((d.Hits==1)==(variant==0)&&d.SecondHits==0&&IsSuppressed(d.Enemy)==(variant==0)&&
            Lanes.Creeps[0].Health==Lanes.Creeps[0].MaxHealth,"first hero only");
        if(variant==0)Expect(forcedRevealThrough[d.Enemy]>TickIndex,"hook reveal");
    }
    private void SilkCast(bool minion)
    {
        var d=Training!;Place(d.Enemy,0,7);Place(d.Other,4,7);
        Wall(new(0,2),.4f);
        if(minion)Lanes!.PracticeMinion(1,new Vector2(0,4),100);
        Expect(ShotStop(1,Vector2.UnitY,out var point)==(minion?StopKind.Creep:StopKind.Hero)&&
            Rough(point.Y,minion?4:7),"silk preview");
        StepLab(1,Vector2.UnitY);ToTick(20);
        Expect(d.Hits==(minion?0:1)&&(d.CreepDamage>0)==minion,"silk impact");
    }
    private void BrushOpener()
    {
        int enemy=Training!.Enemy;
        ConfigureBrush(new[]{new Brush(Vector2.Zero,Vector2.One)},1,14,4);
        Expect(HeroVisibility(1,0)==VisibilityState.Concealed&&OnHeroStrike(0,enemy,100,true,out _)==100,"brush alone");
        GrantInvisibility(0,2);Expect(Rough(OnHeroStrike(0,enemy,100,true,out _),112)&&
            OnHeroStrike(0,enemy,100,true,out _)==100,"single opener");
        Clock(60);GrantInvisibility(0,2);RevealToTeam(1,0,1.2f);
        Expect(OnHeroStrike(0,enemy,100,true,out _)==100,"forced reveal");
    }
    private void BlindOrb(bool intercepted)
    {
        var d=Training!;
        int mgla=Enumerable.Range(0,PlayerCount).First(i=>motion.HeroAt(i).Spec.Team==1&&HeroKey(i)=="mgla");
        motion.ResetHero(d.Enemy);Place(mgla,0,6);
        ConfigureBrush(new[]{new Brush(new(0,6),Vector2.One)},1,14,4);
        Wall(new(0,2),.4f);
        if(intercepted)Lanes!.PracticeMinion(1,new Vector2(0,4),100);
        Expect(!CanSeeHero(0,mgla)&&InBrush(mgla),"hidden before orb");
        float start=hp[mgla];
        StepLab(1,Vector2.UnitY);ToTick(17);
        if(intercepted)
        {
            Expect(hp[mgla]==start&&d.CreepDamage>0&&forcedRevealThrough[mgla]==0&&!CanSeeHero(0,mgla),"orb intercepted");
            return;
        }
        uint until=forcedRevealThrough[mgla];
        Expect(until>TickIndex&&hp[mgla]<start&&until==combatHitTick[mgla]+36,"orb timer");
        ToTick(until-1);Expect(CanSeeHero(0,mgla),"orb tick 35");
        StepLab();Expect(!CanSeeHero(0,mgla),"orb tick 36");
    }
    private void ThirtyTicks()
    {
        var d=Training!;
        int third=d.Battle!.Responder;
        Place(d.Other,3,5);Place(third,-3,5);
        var before=hp[third];
        StepLab(3,Vector2.UnitY*.5f);
        ToTick(30);float unit=kitZones[0].Field.DamagePerTick;
        Place(d.Other,3.01f,5);ToTick(45);
        float perTick=IncomingDamage(third,unit,0,0,out _);
        Expect(Rough(before-hp[third],30*perTick),"middle contact count");
        Place(third,-3.01f,5);ToTick(75);
        Expect(d.Hits==60&&d.SecondHits==15&&Rough(before-hp[third],30*perTick)&&Rough(unit*15,20)&&
            Rough(unit*30,40)&&Rough(unit*60,80),"15/30/60");
    }
    private void FanAttack()
    {
        var d=Training!;
        int far=d.Battle!.Responder;
        void Flank(int i,float angle)
        {
            float radians=angle*MathF.PI/180;
            Place(i,1.9f*MathF.Sin(radians),1.9f*MathF.Cos(radians));
        }
        Place(d.Enemy,0,1.5f);Flank(d.Other,55);Flank(far,-65);
        motion.FaceHero(0,-Vector2.UnitY);
        for(int n=0;n<3;n++)KitBasicLanded(0,d.Enemy);
        Expect(Rough(KitBasicMultiplier(0),1.2f),"fourth basic");
        float primary=hp[d.Enemy],inside=hp[d.Other],outside=hp[far];
        KitBasicLanded(0,d.Enemy);
        Expect(hp[d.Enemy]==primary&&hp[d.Other]<inside&&hp[far]==outside&&KitBasicMultiplier(0)==1,"55/65 cone");
        shields[0]=300;shieldUntil[0]=300;hp[0]=559;KitAfterDamage(0);
        Expect(ActiveSkillShield(0)==300,"stronger shield");
    }
    private void DoubleHit(int variant)
    {
        var d=Training!;
        var creep=Lanes!.Creeps[0];
        creep.Position=new(0,3.8f);
        Place(d.Enemy,0,variant==2?3.2f:variant==1?5.5f:4.15f);
        if(variant==1)Lanes.PracticeMinion(1,new Vector2(0,3.93f),200);
        uint tick=0;
        StepLab(1,Vector2.UnitY);
        while(TickIndex<12)
        {
            if(d.CreepDamage>0&&tick==0)tick=TickIndex;
            StepLab();
        }
        if(variant==0)
            Expect(tick>0&&tick==combatHitTick[d.Enemy]&&d.Hits==1&&Rough((float)d.CreepDamage,150)&&
                Rough(d.Damage,IncomingDamage(d.Enemy,105,0,0,out _)),"pierce same tick "+tick+"/"+combatHitTick[d.Enemy]);
        if(variant==1)Expect(Rough((float)d.CreepDamage,255)&&d.Hits==0,"two creeps "+d.CreepDamage+" hits "+d.Hits);
        if(variant==2)Expect(d.Hits==1&&d.CreepDamage==0,"hero first");
    }
    private void RollWall()
    {
        var d=Training!;
        Wall(new(1.85f,0),.5f);
        OnHeroStrike(0,d.Enemy,70,true,out _);
        cooldown[0]=.9;
        Expect(KitAimPreview(2,Vector2.UnitX,out var shortEnd,out _)&&
            Rough(shortEnd.X,.8f)&&!NextShotFrom(shortEnd).Ready,"short roll "+shortEnd);
        Expect(KitAimPreview(2,Vector2.UnitY,out var clear,out _)&&
            Rough(clear.Y,4.5f)&&NextShotFrom(clear).Ready,"clear roll");
        StepLab(2,Vector2.UnitX);
        Expect(Vector2.Distance(shortEnd,motion.HeroAt(0).Position)<.01f&&d.Hits==0,"roll landing");
        ToTick(90);Expect(!NextShotFrom(clear).Ready,"bonus expired");
    }
    private void BirdDeath(int variant)
    {
        var skill=rosterKits[0].Spec!.skills[2];
        if(variant==0)
            for(int j=0;j<8;j++)
            {
                float angle=motion.HeroAt(0).Facing+j*MathF.PI/4f;
                Lanes!.PracticeMinion(0,new Vector2(MathF.Cos(angle),MathF.Sin(angle))*
                    (motion.HeroAt(0).Spec.BodyRadius+skill.map_summon_body+.55f),500);
            }
        StepLab(3);
        Expect(rosterKits[0].Hasted==121&&Rough(rosterKits[0].Haste,1.35f),"haste retained");
        if(variant==0){Expect(!Lanes!.Creeps.Any(c=>c.IsSummon),"blocked summon");return;}
        var unit=Lanes!.Creeps.Single(c=>c.IsSummon);
        Expect(unit.SummonSight==2.5f&&unit.Health==120&&unit.SummonLeash==6,"scout state");
        if(variant==1){hp[0]=0;Lanes.ExpireSummons(this,2);Expect(!Lanes.Creeps.Contains(unit),"owner died");}
        else
        {
            var enemy=Training!.Enemy;
            long gold=Economy!.GoldMilli(enemy);double xp=Economy.Xp(enemy);
            Lanes.DamageCreep(unit,130,enemy,this);Lanes.FlushEconomy(this);
            Expect(!Lanes.Creeps.Contains(unit)&&gold==Economy.GoldMilli(enemy)&&xp==Economy.Xp(enemy),"scout bounty");
        }
    }
    private void TrapEntry()
    {
        var d=Training!;
        StepLab(2,new(0,.32f));ToTick(11);
        Place(d.Enemy,0,3.2f);StepLab();
        var trap=kitZones.Single();
        Expect(trap.TrapTriggered&&!d.Battle!.Extra,"early entry");
        Place(d.Enemy,0,8);
        StepLab(3,new(0,.32f));ToTick(28);
        Place(d.Other,0,3.2f);Place(d.Enemy,1,3.2f);
        Expect(Rough(TrapBurst(trap,d.Enemy),0)&&Rough(TrapBurst(trap,d.Other),15),"personal trap burst");
        StepLab();
        Expect(Rough(TrapBurst(trap,d.Other),0)&&d.SecondHits==2,"no repeated burst");
    }
    private void TrapExpiry(bool onTime)
    {
        var d=Training!;
        ToTick(99);StepLab(2,new(0,.32f));ToTick(119);
        Lanes!.PracticeMinion(1,new Vector2(0,3.2f),400);
        ToTick(onTime?259u:260u);
        Expect(!kitZones[0].TrapTriggered&&kitZones[0].TrapExpiresAt==261,"creep trigger");
        Place(d.Enemy,0,3.2f);GrantInvisibility(d.Enemy,1);StepLab();
        Expect(d.Hits==(onTime?1:0)&&!CanSeeHero(0,d.Enemy)&&forcedRevealThrough[d.Enemy]==0&&
            (onTime?kitZones[0].TrapTriggered:kitZones.Count==0),"physical trap at "+TickIndex);
    }
    private void SecondPower(float value,float expected)
    {
        UpgradeTo(0,8);
        for(uint i=1;i<=3;i++)
        {
            Upgrades!.Advance(0,8,i,"mage",false);
            Expect(Upgrades.Pending(0) is {} p&&Upgrades.Choose(0,p.Level,SkillUpgradeState.Choice.Potency,i),"skill path");
        }
        var skill=rosterKits[0].Spec!.skills[2];
        reserves[0].Amount=ResourceKind(0)==SkillPool.Charge?0:ResourceLimit(0);
        float power=SkillPowerFactor(0,2,skill.name_key);
        Expect(Upgrades!.Rank(0,2)==2&&Rough(power,value)&&Rough(power*Math.Max(skill.amount,skill.damage),expected),"exceptional power "+power);
    }
    private void FullHeal()
    {
        int ally=Training!.Ally,second=Training.Battle!.Partner;
        Place(ally,1);Place(second,-1);
        for(int i=0;i<PlayerCount;i++){plans[i].Recovery=0;hp[i]=MaxHealth(i);}
        reserves[0].Amount=3;
        Expect(!TryKitCast(0,2,null,default)&&rosterKits[0].Ready[2]==0&&ResourceAmount(0)==3,"overheal cost");
        hp[0]-=300;hp[ally]-=100;hp[second]-=300;
        StepLab(3);
        Expect(Rough(MaxHealth(0)-hp[0],64)&&Rough(MaxHealth(ally)-hp[ally],0)&&
            Rough(MaxHealth(second)-hp[second],64)&&ResourceAmount(0)==0,"charged heal caps");
    }
    private void TowerBolt(int variant)
    {
        var board=Lanes!.Objectives;
        int target=Enumerable.Range(0,board.BuildingCount).First(i=>
            !board.BuildingAt(i).IsCore&&board.BuildingAt(i).Team==1&&board.BuildingAt(i).Route==1&&
            board.IsProtected(i)==(variant==0));
        var b=board.BuildingAt(target);
        Vector2 direction=Vector2.Normalize(b.Position);
        motion.PracticePlace(0,b.Position-direction*6,direction);
        int impacts=0;
        Lanes.StructureDamaged+=hit=>{if(hit.HeroIndex==0&&hit.Index==target&&hit.Hp+hit.Shield>0)impacts++;};
        if(variant==2)Lanes.PracticeMinion(1,b.Position-direction*3,500);
        StepLab(1,Vector2.Normalize(b.Position-motion.HeroAt(0).Position));ToTick(15);
        Expect(impacts==(variant==1?1:0)&&(Training!.CreepDamage>0)==(variant==2),"tower mask "+impacts);
    }
    private void NeutralWard(int variant)
    {
        var d=Training!;
        if(variant==0)hp[0]=MaxHealth(0)*.4f;
        ToTick(99);StepLab(2,variant==0?null:Vector2.UnitY,variant==0?-1:d.Ally);
        int ward=variant==0?0:d.Ally;
        Expect(ActiveSkillShield(ward)>0,"ward placement");
        if(variant==1)GrantNeutralShield(ward,300,200);
        ToTick(129);Clock(130);
        Damage(ward,10,1,source:d.Enemy,pure:true);
        Clock(131);Damage(ward,10,1,source:d.Enemy,pure:true);
        Expect(CombatAuditAt(0).TimelyShields==(variant==2?1:0),"first absorption attribution");
    }
    private void RealInterrupt(bool during)
    {
        var d=Training!;int enemy=d.Enemy;
        Expect(HeroKey(enemy)=="asteria","caster");
        Expect(TryKitCast(enemy,2,-Vector2.UnitY*.7f,default),"start channel");
        if(!during)rosterKits[enemy].CastingUntil+=5;
        ToTick(during?13u:102u);
        Expect((kitZones.Count>0)==during&&rosterKits[enemy].CastingUntil>TickIndex,"field vs lock");
        StepLab(3,Vector2.UnitY,enemy);
        Expect(CombatAuditAt(0).InterruptedCasts==(during?1:0)&&blockActionUntil[enemy]>TickIndex,"late stun");
    }
    private void DartStop(int variant)
    {
        int enemy=Training!.Enemy;
        motion.ResetHero(enemy);
        float radius=motion.HeroAt(enemy).Spec.BodyRadius;
        Wall(new(variant==2?.75f:0,4),radius);
        Place(enemy,variant==2?-.75f:0,variant==2?4:variant is 0 or 3?2:6);
        if(variant==3)GrantInvisibility(enemy,2);
        StopKind preview=ShotStop(1,Vector2.UnitY,out _);
        Expect(preview==(variant==0?StopKind.Hero:StopKind.Wall),"dart preview "+preview);
        StepLab(1,Vector2.UnitY);ToTick(13);
        bool hit=variant==0||variant==3;
        Expect((Training.Hits==1)==hit&&(rosterKits[enemy].Slowed>TickIndex)==hit&&
            (!hit||rosterKits[enemy].Slowed==combatHitTick[enemy]+33),"dart impact");
    }
    private void PhaseWall(bool wide)
    {
        motion.ClearTemporaryBarriers();
        motion.ResetHero(Training!.Enemy);
        Wall(new(2.55f,0),wide?1.1f:.4f,true);
        Expect(KitAimPreview(2,Vector2.UnitX,out var end,out float radius)&&Rough(radius,1.75f)&&
            (wide?end.X<1:Rough(end.X,4)),"phase preview "+end);
        Place(Training.Enemy,end.X,1);
        StepLab(2,Vector2.UnitX);
        Expect(Vector2.Distance(motion.HeroAt(0).Position,end)<.01f&&Training.Hits==1&&
            rosterKits[Training.Enemy].Slowed==28,"phase landing");
    }
}
